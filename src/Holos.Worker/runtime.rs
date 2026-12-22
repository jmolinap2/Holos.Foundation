//! In-process periodic job host. Business handlers and persistence are supplied by the caller.
use std::{
    collections::HashSet,
    panic::{catch_unwind, AssertUnwindSafe},
    sync::{Arc, Condvar, Mutex},
    thread::{self, JoinHandle},
    time::{Duration, SystemTime},
};

pub type Job = Box<dyn FnMut(&StopToken) -> Result<(), String> + Send + 'static>;

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct JobStatus {
    pub name: String,
    pub attempts: u64,
    pub successes: u64,
    pub failures: u64,
    pub last_success: Option<SystemTime>,
    pub last_error: Option<String>,
    pub running: bool,
}

/// Definitions are configured before starting. Each job has its own thread and never overlaps itself.
pub struct JobDefinition {
    pub name: String,
    pub interval: Duration,
    pub run_on_start: bool,
    pub run: Job,
}

struct Shared {
    stopping: Mutex<bool>,
    wake: Condvar,
    statuses: Mutex<Vec<JobStatus>>,
}

/// Cooperative cancellation token. Running callbacks must check it or use cancellable I/O.
#[derive(Clone)]
pub struct StopToken(Arc<Shared>);
impl StopToken {
    pub fn is_cancelled(&self) -> bool {
        *self.0.stopping.lock().unwrap_or_else(|e| e.into_inner())
    }

    pub fn wait(&self, timeout: Duration) -> bool {
        let stopping = self.0.stopping.lock().unwrap_or_else(|e| e.into_inner());
        *self.0.wake.wait_timeout_while(stopping, timeout, |stop| !*stop)
            .unwrap_or_else(|e| e.into_inner()).0
    }
}

pub struct WorkerHost {
    shared: Arc<Shared>,
    threads: Vec<JoinHandle<()>>,
}

impl WorkerHost {
    pub fn start(jobs: Vec<JobDefinition>) -> Result<Self, &'static str> {
        let mut names = HashSet::new();
        for job in &jobs {
            if job.name.trim().is_empty() || job.interval.is_zero() || !names.insert(&job.name) {
                return Err("job names must be unique and intervals must be positive");
            }
        }
        let shared = Arc::new(Shared {
            stopping: Mutex::new(false),
            wake: Condvar::new(),
            statuses: Mutex::new(jobs.iter().map(|job| JobStatus {
                name: job.name.clone(), attempts: 0, successes: 0, failures: 0,
                last_success: None, last_error: None, running: false,
            }).collect()),
        });
        let mut threads = Vec::new();
        for (index, mut job) in jobs.into_iter().enumerate() {
            let job_shared = Arc::clone(&shared);
            let spawn = thread::Builder::new().name(format!("holos-{}", job.name)).spawn(move || {
                let shared = job_shared;
                let mut immediate = job.run_on_start;
                loop {
                    let stopping = shared.stopping.lock().unwrap_or_else(|e| e.into_inner());
                    let stopping = if immediate { stopping } else {
                        shared.wake.wait_timeout_while(stopping, job.interval, |stop| !*stop)
                            .unwrap_or_else(|e| e.into_inner()).0
                    };
                    immediate = false;
                    if *stopping { break; }
                    drop(stopping);
                    {
                        let mut statuses = shared.statuses.lock().unwrap_or_else(|e| e.into_inner());
                        statuses[index].running = true;
                        statuses[index].attempts += 1;
                    }
                    let result = catch_unwind(AssertUnwindSafe(|| (job.run)(&StopToken(Arc::clone(&shared)))));
                    let mut statuses = shared.statuses.lock().unwrap_or_else(|e| e.into_inner());
                    let status = &mut statuses[index];
                    status.running = false;
                    match result {
                        Ok(Ok(())) => {
                            status.successes += 1;
                            status.last_success = Some(SystemTime::now());
                            status.last_error = None;
                        }
                        Ok(Err(error)) => { status.failures += 1; status.last_error = Some(error); }
                        Err(_) => { status.failures += 1; status.last_error = Some("job panicked".into()); }
                    }
                }
            });
            match spawn {
                Ok(handle) => threads.push(handle),
                Err(_) => {
                    *shared.stopping.lock().unwrap_or_else(|e| e.into_inner()) = true;
                    shared.wake.notify_all();
                    for thread in threads { let _ = thread.join(); }
                    return Err("unable to start job thread");
                }
            }
        }
        Ok(Self { shared, threads })
    }

    pub fn statuses(&self) -> Vec<JobStatus> {
        self.shared.statuses.lock().unwrap_or_else(|e| e.into_inner()).clone()
    }

    /// Stops scheduling immediately and waits for running callbacks to return.
    pub fn shutdown(mut self) {
        self.stop_and_join();
    }

    fn stop_and_join(&mut self) {
        *self.shared.stopping.lock().unwrap_or_else(|e| e.into_inner()) = true;
        self.shared.wake.notify_all();
        for thread in self.threads.drain(..) { let _ = thread.join(); }
    }
}

impl Drop for WorkerHost {
    fn drop(&mut self) { self.stop_and_join(); }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::mpsc;

    #[test]
    fn rejects_duplicate_names_and_zero_period() {
        let job = || JobDefinition { name: "one".into(), interval: Duration::ZERO, run_on_start: false, run: Box::new(|_| Ok(())) };
        assert!(WorkerHost::start(vec![job()]).is_err());
        let job = || JobDefinition { name: "one".into(), interval: Duration::from_secs(1), run_on_start: false, run: Box::new(|_| Ok(())) };
        assert!(WorkerHost::start(vec![job(), job()]).is_err());
    }

    #[test]
    fn errors_do_not_stop_subsequent_runs_and_shutdown_stops_timer() {
        let (tx, rx) = mpsc::channel();
        let mut calls = 0;
        let host = WorkerHost::start(vec![JobDefinition {
            name: "retry".into(), interval: Duration::from_millis(10), run_on_start: true,
            run: Box::new(move |_| {
                calls += 1;
                tx.send(calls).unwrap();
                if calls == 1 { Err("temporary".into()) } else { Ok(()) }
            }),
        }]).unwrap();
        assert_eq!(rx.recv_timeout(Duration::from_secs(2)).unwrap(), 1);
        assert_eq!(rx.recv_timeout(Duration::from_secs(2)).unwrap(), 2);
        host.shutdown();
        assert!(rx.recv_timeout(Duration::from_millis(50)).is_err());
    }

    #[test]
    fn delayed_job_does_not_run_when_stopped() {
        let (tx, rx) = mpsc::channel();
        let host = WorkerHost::start(vec![JobDefinition {
            name: "delayed".into(), interval: Duration::from_secs(30), run_on_start: false,
            run: Box::new(move |_| { tx.send(()).unwrap(); Ok(()) }),
        }]).unwrap();
        host.shutdown();
        assert!(rx.try_recv().is_err());
    }

    #[test]
    fn shutdown_notifies_running_job() {
        let (tx, rx) = mpsc::channel();
        let host = WorkerHost::start(vec![JobDefinition {
            name: "long".into(), interval: Duration::from_secs(30), run_on_start: true,
            run: Box::new(move |stop| {
                tx.send(()).unwrap();
                assert!(stop.wait(Duration::from_secs(30)));
                Ok(())
            }),
        }]).unwrap();
        rx.recv_timeout(Duration::from_secs(2)).unwrap();
        host.shutdown();
    }

    #[test]
    fn slow_job_does_not_block_another_job() {
        let (started_tx, started_rx) = mpsc::channel();
        let (fast_tx, fast_rx) = mpsc::channel();
        let host = WorkerHost::start(vec![
            JobDefinition {
                name: "slow".into(), interval: Duration::from_secs(30), run_on_start: true,
                run: Box::new(move |stop| {
                    started_tx.send(()).unwrap();
                    stop.wait(Duration::from_secs(30));
                    Ok(())
                }),
            },
            JobDefinition {
                name: "fast".into(), interval: Duration::from_secs(30), run_on_start: true,
                run: Box::new(move |_| { fast_tx.send(()).unwrap(); Ok(()) }),
            },
        ]).unwrap();
        started_rx.recv_timeout(Duration::from_secs(2)).unwrap();
        fast_rx.recv_timeout(Duration::from_secs(2)).unwrap();
        host.shutdown();
    }

    #[test]
    fn panic_does_not_terminate_future_passes() {
        let (tx, rx) = mpsc::channel();
        let mut calls = 0;
        let host = WorkerHost::start(vec![JobDefinition {
            name: "panic".into(), interval: Duration::from_millis(10), run_on_start: true,
            run: Box::new(move |_| {
                calls += 1;
                if calls == 1 { panic!("test failure"); }
                tx.send(()).unwrap();
                Ok(())
            }),
        }]).unwrap();
        rx.recv_timeout(Duration::from_secs(2)).unwrap();
        let state = host.statuses();
        assert_eq!(state[0].failures, 1);
        host.shutdown();
    }
}
