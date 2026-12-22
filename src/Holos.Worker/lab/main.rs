//! Experimental queue host for isolated integration testing only.
use holos_worker::{abp::RetryPolicy, managed::ManagedJobBridge, postgres::{execute_one, unsupported_waiting_count}};
use std::{path::PathBuf, time::Duration};
use tokio_postgres::{config::SslMode, NoTls};

#[tokio::main(flavor = "current_thread")]
async fn main() {
    if let Err(error) = run().await {
        eprintln!("worker_lab_failed: {error}");
        std::process::exit(1);
    }
}

async fn run() -> Result<(), Box<dyn std::error::Error>> {
    if std::env::var("HOLOS_WORKER_LAB").as_deref() != Ok("1") {
        return Err("HOLOS_WORKER_LAB=1 is required".into());
    }
    let config: tokio_postgres::Config = std::env::var("HOLOS_WORKER_TEST_DATABASE")?.parse()?;
    if config.get_ssl_mode() != SslMode::Disable { return Err("lab database must explicitly disable TLS".into()); }
    let types: Vec<String> = serde_json::from_str(&std::env::var("HOLOS_WORKER_JOB_TYPES_JSON")?)?;
    if types.is_empty() { return Err("no job types configured".into()); }
    let bridge = ManagedJobBridge {
        dotnet: PathBuf::from(std::env::var("HOLOS_WORKER_DOTNET").unwrap_or_else(|_| "dotnet".into())),
        assembly: PathBuf::from(std::env::var("HOLOS_WORKER_MANAGED_ASSEMBLY")?),
        timeout: Duration::from_secs(300),
    };
    let (mut db, connection) = config.connect(NoTls).await?;
    tokio::spawn(async move {
        if connection.await.is_err() { eprintln!("worker_lab_database_disconnected"); }
    });
    let policy = RetryPolicy::default();
    let mut last_unsupported = 0;
    let shutdown = shutdown_signal();
    tokio::pin!(shutdown);
    loop {
        tokio::select! {
            signal = &mut shutdown => { signal?; break; }
            result = execute_one(&mut db, &policy, &types, |job| bridge.execute(job)) => {
                match result {
                    Ok(true) => continue,
                    Ok(false) => {
                        let count = unsupported_waiting_count(&db, &types).await?;
                        if count != last_unsupported {
                            eprintln!("worker_lab_unsupported_due={count}");
                            last_unsupported = count;
                        }
                    },
                    Err(_) => return Err("queue processing failed".into()),
                }
            }
        }
        tokio::select! {
            signal = &mut shutdown => { signal?; break; }
            _ = tokio::time::sleep(Duration::from_secs(5)) => {}
        }
    }
    Ok(())
}

async fn shutdown_signal() -> std::io::Result<()> {
    #[cfg(unix)]
    {
        let mut term = tokio::signal::unix::signal(tokio::signal::unix::SignalKind::terminate())?;
        tokio::select! {
            result = tokio::signal::ctrl_c() => result,
            _ = term.recv() => Ok(()),
        }
    }
    #[cfg(not(unix))]
    { tokio::signal::ctrl_c().await }
}
