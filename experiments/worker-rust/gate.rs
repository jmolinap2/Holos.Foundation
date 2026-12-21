use std::sync::Mutex;

#[derive(Default)]
struct State {
    running: bool,
    pending: bool,
}

/// One owner executes scans. Wakes while running request one additional scan.
#[derive(Default)]
pub struct ScanGate {
    state: Mutex<State>,
}

impl ScanGate {
    pub fn request(&self) -> bool {
        let mut state = self.state.lock().expect("scan state poisoned");
        if state.running {
            state.pending = true;
            false
        } else {
            state.running = true;
            true
        }
    }

    /// Called by the owner even after a failed scan. Returns true for another pass.
    pub fn complete(&self) -> bool {
        let mut state = self.state.lock().expect("scan state poisoned");
        if !state.running {
            return false;
        }
        if state.pending {
            state.pending = false;
            true
        } else {
            state.running = false;
            false
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::{Arc, Barrier};
    use std::thread;

    #[test]
    fn burst_has_one_owner_and_one_additional_pass() {
        let gate = Arc::new(ScanGate::default());
        assert!(gate.request());
        let threads: Vec<_> = (0..16).map(|_| {
            let gate = gate.clone();
            thread::spawn(move || {
                for _ in 0..1000 { assert!(!gate.request()); }
            })
        }).collect();
        for t in threads { t.join().unwrap(); }
        assert!(gate.complete());
        assert!(!gate.complete());
        assert!(gate.request());
    }

    #[test]
    fn wake_racing_with_release_is_never_lost() {
        for _ in 0..1000 {
            let gate = Arc::new(ScanGate::default());
            assert!(gate.request());
            let barrier = Arc::new(Barrier::new(2));
            let other = gate.clone();
            let signal = barrier.clone();
            let producer = thread::spawn(move || {
                signal.wait();
                other.request()
            });
            barrier.wait();
            let continuation = gate.complete();
            let new_owner = producer.join().unwrap();
            assert_ne!(continuation, new_owner);
            assert!(!gate.complete());
            assert!(gate.request());
        }
    }

    #[test]
    fn completing_without_owner_is_harmless() {
        let gate = ScanGate::default();
        assert!(!gate.complete());
        assert!(gate.request());
        assert!(!gate.complete());
        assert!(!gate.complete());
        assert!(gate.request());
    }
}
