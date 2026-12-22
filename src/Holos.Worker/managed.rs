//! Launches the existing managed job implementation for one ABP job.
//! The managed worker must have its periodic workers and queue poller disabled.
use crate::postgres::{ExecutionResult, WaitingJob};
use std::{path::PathBuf, process::Stdio, time::Duration};
use tokio::{io::AsyncWriteExt, process::Command};

pub struct ManagedJobBridge {
    pub dotnet: PathBuf,
    pub assembly: PathBuf,
    pub timeout: Duration,
}

#[cfg(all(test, unix))]
mod tests {
    use super::*;
    use std::{fs, sync::atomic::{AtomicU64, Ordering}};
    static NEXT: AtomicU64 = AtomicU64::new(0);

    fn make_job() -> WaitingJob {
        WaitingJob { id: 1, job_type: "Example.Type, Example".into(), job_args: "{\"value\":1}".into(), try_count: 1 }
    }

    async fn run(script: &str, timeout: Duration) -> ExecutionResult {
        let path = std::env::temp_dir().join(format!("holos-managed-test-{}-{}.sh",
            std::process::id(), NEXT.fetch_add(1, Ordering::Relaxed)));
        fs::write(&path, script).unwrap();
        let bridge = ManagedJobBridge { dotnet: "/bin/sh".into(), assembly: path.clone(), timeout };
        let result = bridge.execute(make_job()).await;
        fs::remove_file(path).unwrap();
        result
    }

    #[tokio::test]
    async fn maps_exit_codes_and_timeout() {
        assert!(matches!(run("cat >/dev/null; exit 0", Duration::from_secs(2)).await, ExecutionResult::Succeeded));
        assert!(matches!(run("cat >/dev/null; exit 11", Duration::from_secs(2)).await, ExecutionResult::PermanentFailure));
        assert!(matches!(run("cat >/dev/null; exit 12", Duration::from_secs(2)).await, ExecutionResult::Deferred));
        assert!(matches!(run("cat >/dev/null; exit 10", Duration::from_secs(2)).await, ExecutionResult::RetryableFailure));
        assert!(matches!(run("while :; do :; done", Duration::from_millis(100)).await, ExecutionResult::RetryableFailure));
        let missing = ManagedJobBridge { dotnet: "/missing-holos-test-binary".into(), assembly: "/missing".into(), timeout: Duration::from_secs(1) };
        assert!(matches!(missing.execute(make_job()).await, ExecutionResult::Deferred));
    }
}

impl ManagedJobBridge {
    /// Executes one job. No arguments or connection strings are placed on the command line.
    pub async fn execute(&self, job: WaitingJob) -> ExecutionResult {
        let input = match serde_json::to_vec(&serde_json::json!({
            "JobType": job.job_type,
            "JobArgs": job.job_args
        })) {
            Ok(input) => input,
            Err(_) => return ExecutionResult::Deferred,
        };
        let mut child = match Command::new(&self.dotnet)
            .arg(&self.assembly).arg("--run-abp-job")
            .stdin(Stdio::piped()).stdout(Stdio::inherit()).stderr(Stdio::inherit())
            .kill_on_drop(true).spawn() {
                Ok(child) => child,
                Err(_) => {
                    eprintln!("worker_managed_start_failed");
                    return ExecutionResult::Deferred;
                },
            };
        let Some(mut stdin) = child.stdin.take() else { return ExecutionResult::Deferred; };
        let result = tokio::time::timeout(self.timeout, async {
            stdin.write_all(&input).await?;
            stdin.shutdown().await?;
            drop(stdin);
            child.wait().await
        }).await;
        match result {
            Ok(Ok(status)) => match status.code() {
                Some(0) => ExecutionResult::Succeeded,
                Some(11) => ExecutionResult::PermanentFailure,
                Some(12) => {
                    eprintln!("worker_managed_initialization_failed");
                    ExecutionResult::Deferred
                },
                _ => ExecutionResult::RetryableFailure,
            },
            Ok(Err(_)) => ExecutionResult::RetryableFailure,
            Err(_) => ExecutionResult::RetryableFailure,
        }
    }
}
