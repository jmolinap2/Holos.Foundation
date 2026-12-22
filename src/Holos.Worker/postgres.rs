//! ABP queue health queries used by the native worker.
//! The caller supplies a connected client and owns TLS, timeouts and lifecycle.
use std::time::{SystemTime, UNIX_EPOCH};
use futures_util::FutureExt;
use tokio_postgres::{Client, Error};

#[derive(Debug, Clone, PartialEq)]
pub struct QueueStatus {
    pub pending: i64,
    pub abandoned: i64,
    pub high_retries: i64,
    pub oldest_job_type: Option<String>,
    pub oldest_age_seconds: f64,
}

impl QueueStatus {
    pub fn has_stalled_queue(&self) -> bool { self.oldest_age_seconds > 1800.0 }

    /// Builds the alerts emitted by Holos' operational queue monitor.
    pub fn alerts(&self) -> Vec<QueueAlert> {
        let mut alerts = Vec::new();
        if self.abandoned > 0 {
            alerts.push(QueueAlert {
                critical: false, key: "worker-abandoned-jobs", title: "Tareas de fondo abandonadas",
                message: format!("Hay {} tarea(s) abandonadas tras agotar sus reintentos (no se procesarán solas). Tarea más antigua pendiente: {}.",
                    self.abandoned, self.oldest_job_type.as_deref().unwrap_or("ninguna")),
            });
        }
        if self.high_retries > 0 {
            alerts.push(QueueAlert {
                critical: false, key: "worker-high-retries", title: "Tareas de fondo con muchos reintentos",
                message: format!("{} tarea(s) llevan 5 o más reintentos; algo las hace fallar (correo, SRI o base de datos).", self.high_retries),
            });
        }
        if self.has_stalled_queue() {
            alerts.push(QueueAlert {
                critical: true, key: "worker-queue-stuck", title: "Cola de tareas detenida",
                message: format!("La tarea pendiente más antigua tiene {:.0} minutos ({}); la cola cuenta {}. ¿Worker caído?",
                    self.oldest_age_seconds / 60.0, self.oldest_job_type.as_deref().unwrap_or("none"), self.pending),
            });
        }
        alerts
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct QueueAlert {
    pub critical: bool,
    pub key: &'static str,
    pub title: &'static str,
    pub message: String,
}

/// A waiting ABP job. Arguments may contain sensitive values and are not logged.
pub struct WaitingJob {
    pub id: i64,
    pub job_type: String,
    pub job_args: String,
    pub try_count: i16,
}

/// The executor must distinguish an invalid job type from a retryable execution failure.
pub enum ExecutionResult {
    Succeeded,
    RetryableFailure,
    PermanentFailure,
    /// The Rust host cannot execute this type. Leave the row untouched.
    Deferred,
}

/// Claims one due job within a transaction. This coordinates only with workers
/// that also acquire row locks. An unmodified ABP worker must not run against
/// the same queue. External side effects must be idempotent after a crash.
pub async fn execute_one<F, Fut>(
    client: &mut Client,
    policy: &crate::abp::RetryPolicy,
    supported_types: &[String],
    executor: F,
) -> Result<bool, Error>
where
    F: FnOnce(WaitingJob) -> Fut,
    Fut: std::future::Future<Output = ExecutionResult>,
{
    if supported_types.is_empty() { return Ok(false); }
    let now = SystemTime::now().duration_since(UNIX_EPOCH).unwrap_or_default().as_secs_f64();
    let transaction = client.transaction().await?;
    let row = transaction.query_opt(r#"
        SELECT "Id", "JobType", "JobArgs", "TryCount",
            extract(epoch FROM "CreationTime")::double precision
        FROM "AbpBackgroundJobs"
        WHERE NOT "IsAbandoned" AND "NextTryTime" <= to_timestamp($1) AND "JobType" = ANY($2)
        ORDER BY "Priority" DESC, "TryCount" ASC, "NextTryTime" ASC
        LIMIT 1 FOR UPDATE SKIP LOCKED"#, &[&now, &supported_types]).await?;
    let Some(row) = row else { transaction.commit().await?; return Ok(false); };
    let id: i64 = row.try_get(0)?;
    let previous: i16 = row.try_get(3)?;
    let created: f64 = row.try_get(4)?;
    let Some(attempt) = previous.checked_add(1) else {
        transaction.execute(r#"UPDATE "AbpBackgroundJobs" SET "IsAbandoned"=true WHERE "Id"=$1"#, &[&id]).await?;
        transaction.commit().await?;
        return Ok(true);
    };
    let job = WaitingJob { id, job_type: row.try_get(1)?, job_args: row.try_get(2)?, try_count: attempt };
    let result = match std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| executor(job))) {
        Ok(future) => std::panic::AssertUnwindSafe(future).catch_unwind().await
            .unwrap_or(ExecutionResult::RetryableFailure),
        Err(_) => ExecutionResult::RetryableFailure,
    };
    match result {
        ExecutionResult::Succeeded => {
            transaction.execute(r#"DELETE FROM "AbpBackgroundJobs" WHERE "Id"=$1"#, &[&id]).await?;
        }
        ExecutionResult::Deferred => {
            transaction.rollback().await?;
            return Ok(false);
        }
        failure => {
            let creation = if created >= 0.0 && created.is_finite() {
                std::time::Duration::try_from_secs_f64(created).ok().and_then(|d| UNIX_EPOCH.checked_add(d))
            } else { None };
            let last_try = UNIX_EPOCH.checked_add(std::time::Duration::from_secs_f64(now));
            let next = match (failure, creation, last_try) {
                (ExecutionResult::RetryableFailure, Some(created), Some(last)) =>
                    policy.next_retry(created, last, attempt as u32)
                        .and_then(|value| value.duration_since(UNIX_EPOCH).ok())
                        .map(|duration| duration.as_secs_f64()),
                _ => None,
            };
            if let Some(next) = next {
                transaction.execute(r#"UPDATE "AbpBackgroundJobs" SET "TryCount"=$2,
                    "LastTryTime"=to_timestamp($3), "NextTryTime"=to_timestamp($4) WHERE "Id"=$1"#,
                    &[&id, &attempt, &now, &next]).await?;
            } else {
                transaction.execute(r#"UPDATE "AbpBackgroundJobs" SET "TryCount"=$2,
                    "LastTryTime"=to_timestamp($3), "IsAbandoned"=true WHERE "Id"=$1"#,
                    &[&id, &attempt, &now]).await?;
            }
        }
    }
    transaction.commit().await?;
    Ok(true)
}

/// Matches the ABP store's waiting-job filter and ordering. This only reads;
/// callers must implement safe ownership before executing any returned item.
pub async fn waiting_jobs(client: &Client, limit: i64) -> Result<Vec<WaitingJob>, Error> {
    let now = SystemTime::now().duration_since(UNIX_EPOCH).unwrap_or_default().as_secs_f64();
    let limit = limit.max(0);
    let rows = client.query(r#"
        SELECT "Id", "JobType", "JobArgs", "TryCount"
        FROM "AbpBackgroundJobs"
        WHERE NOT "IsAbandoned" AND "NextTryTime" <= to_timestamp($1)
        ORDER BY "Priority" DESC, "TryCount" ASC, "NextTryTime" ASC
        LIMIT $2"#, &[&now, &limit]).await?;
    rows.into_iter().map(|row| Ok(WaitingJob {
        id: row.try_get(0)?, job_type: row.try_get(1)?,
        job_args: row.try_get(2)?, try_count: row.try_get(3)?,
    })).collect()
}

/// Counts due job types this host cannot dispatch. Arguments are never logged.
pub async fn unsupported_waiting_count(client: &Client, supported_types: &[String]) -> Result<i64, Error> {
    let now = SystemTime::now().duration_since(UNIX_EPOCH).unwrap_or_default().as_secs_f64();
    let row = client.query_one(r#"
        SELECT count(*) FROM "AbpBackgroundJobs"
        WHERE NOT "IsAbandoned" AND "NextTryTime" <= to_timestamp($1)
            AND NOT ("JobType" = ANY($2))"#, &[&now, &supported_types]).await?;
    row.try_get(0)
}

/// A heartbeat succeeds even when no jobs exist.
pub async fn heartbeat(client: &Client) -> Result<(), Error> {
    client.query_one(r#"SELECT EXISTS(SELECT 1 FROM "AbpBackgroundJobs")"#, &[]).await?;
    Ok(())
}

/// Reads one consistent snapshot of the host ABP queue.
pub async fn queue_status(client: &Client) -> Result<QueueStatus, Error> {
    let now = SystemTime::now().duration_since(UNIX_EPOCH).unwrap_or_default().as_secs_f64();
    let row = client.query_one(r#"
        SELECT count(*) FILTER (WHERE NOT "IsAbandoned"),
               count(*) FILTER (WHERE "IsAbandoned"),
               count(*) FILTER (WHERE NOT "IsAbandoned" AND "TryCount" >= 5),
               (SELECT "JobType" FROM "AbpBackgroundJobs" WHERE NOT "IsAbandoned"
                ORDER BY "CreationTime" LIMIT 1),
               COALESCE((SELECT GREATEST(0::double precision,
                    EXTRACT(EPOCH FROM (to_timestamp($1) - "CreationTime"))::double precision)
                FROM "AbpBackgroundJobs" WHERE NOT "IsAbandoned"
                ORDER BY "CreationTime" LIMIT 1), 0::double precision)
        FROM "AbpBackgroundJobs""#, &[&now]).await?;
    Ok(QueueStatus {
        pending: row.try_get(0)?, abandoned: row.try_get(1)?, high_retries: row.try_get(2)?,
        oldest_job_type: row.try_get(3)?, oldest_age_seconds: row.try_get(4)?,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use tokio_postgres::NoTls;

    #[tokio::test]
    #[ignore = "requires an empty disposable PostgreSQL database"]
    async fn queue_counts_oldest_and_missing_table() {
        let url = std::env::var("HOLOS_WORKER_TEST_DATABASE").expect("disposable database required");
        let (mut client, connection) = tokio_postgres::connect(&url, NoTls).await.unwrap();
        tokio::spawn(async move { connection.await.unwrap(); });
        assert!(heartbeat(&client).await.is_err());
        client.batch_execute(r#"
          CREATE TABLE "AbpBackgroundJobs" (
            "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            "IsAbandoned" boolean NOT NULL, "TryCount" smallint NOT NULL,
            "JobType" text NOT NULL, "JobArgs" text NOT NULL DEFAULT '{}',
            "CreationTime" timestamptz NOT NULL, "Priority" smallint NOT NULL DEFAULT 0,
            "NextTryTime" timestamptz NOT NULL DEFAULT now(), "LastTryTime" timestamptz NULL);
        "#).await.unwrap();
        heartbeat(&client).await.unwrap();
        let empty = queue_status(&client).await.unwrap();
        assert_eq!(empty.pending, 0);
        assert_eq!(empty.abandoned, 0);
        assert!(!empty.has_stalled_queue());
        assert!(empty.alerts().is_empty());
        client.batch_execute(r#"
          INSERT INTO "AbpBackgroundJobs" ("IsAbandoned", "TryCount", "JobType", "CreationTime", "Priority", "NextTryTime") VALUES
            (false,5,'old',now() - interval '31 minutes',1,now() - interval '3 minutes'),
            (false,1,'recent',now() - interval '1 minute',1,now() - interval '1 minute'),
            (true,9,'abandoned',now() - interval '3 hours',5,now()),
            (false,0,'future',now(),9,now() + interval '1 hour');
        "#).await.unwrap();
        let loaded = queue_status(&client).await.unwrap();
        assert_eq!(loaded.pending, 3);
        assert_eq!(loaded.abandoned, 1);
        assert_eq!(loaded.high_retries, 1);
        assert_eq!(loaded.oldest_job_type.as_deref(), Some("old"));
        assert!(loaded.has_stalled_queue());
        let alerts = loaded.alerts();
        assert_eq!(alerts.len(), 3);
        assert_eq!(alerts[0].key, "worker-abandoned-jobs");
        assert_eq!(alerts[1].key, "worker-high-retries");
        assert_eq!(alerts[2].key, "worker-queue-stuck");
        assert!(alerts[2].critical);
        let waiting = waiting_jobs(&client, 10).await.unwrap();
        assert_eq!(waiting.len(), 2);
        assert_eq!(waiting[0].job_type, "recent");
        assert_eq!(waiting[1].job_type, "old");
        assert_eq!(waiting_jobs(&client, 1).await.unwrap().len(), 1);
        assert!(waiting_jobs(&client, 0).await.unwrap().is_empty());
        let policy = crate::abp::RetryPolicy::default();
        let supported: Vec<String> = ["old", "recent", "concurrent-a", "concurrent-b", "panic", "cancel"]
            .iter().map(|s| s.to_string()).collect();
        client.batch_execute(r#"INSERT INTO "AbpBackgroundJobs"
          ("IsAbandoned", "TryCount", "JobType", "CreationTime", "Priority", "NextTryTime")
          VALUES (false,0,'unknown',now(),10,now())"#).await.unwrap();
        assert_eq!(unsupported_waiting_count(&client, &supported).await.unwrap(), 1);
        assert!(!execute_one(&mut client, &policy, &[], |_| async { ExecutionResult::Succeeded }).await.unwrap());
        assert!(execute_one(&mut client, &policy, &supported, |job| async move {
            assert_eq!(job.job_type, "recent");
            assert_eq!(job.try_count, 2);
            ExecutionResult::Succeeded
        }).await.unwrap());
        assert!(execute_one(&mut client, &policy, &supported, |job| async move {
            assert_eq!(job.job_type, "old");
            assert_eq!(job.try_count, 6);
            ExecutionResult::RetryableFailure
        }).await.unwrap());
        assert!(!execute_one(&mut client, &policy, &supported, |_| async { ExecutionResult::Succeeded }).await.unwrap());
        let retried = client.query_one(r#"SELECT "TryCount", "LastTryTime" IS NOT NULL,
          "NextTryTime" > now() FROM "AbpBackgroundJobs" WHERE "JobType"='old'"#, &[]).await.unwrap();
        assert_eq!(retried.get::<_, i16>(0), 6);
        assert!(retried.get::<_, bool>(1));
        assert!(retried.get::<_, bool>(2));
        client.batch_execute(r#"UPDATE "AbpBackgroundJobs" SET "NextTryTime"=now() WHERE "JobType"='old'"#).await.unwrap();
        assert!(execute_one(&mut client, &policy, &supported, |_| async { ExecutionResult::PermanentFailure }).await.unwrap());
        let abandoned = client.query_one(r#"SELECT "IsAbandoned", "TryCount" FROM "AbpBackgroundJobs" WHERE "JobType"='old'"#, &[]).await.unwrap();
        assert!(abandoned.get::<_, bool>(0));
        assert_eq!(abandoned.get::<_, i16>(1), 7);

        client.batch_execute(r#"INSERT INTO "AbpBackgroundJobs"
          ("IsAbandoned", "TryCount", "JobType", "CreationTime", "Priority", "NextTryTime")
          VALUES (false,0,'concurrent-a',now(),1,now()),(false,0,'concurrent-b',now(),1,now())"#).await.unwrap();
        let (mut second, second_connection) = tokio_postgres::connect(&url, NoTls).await.unwrap();
        tokio::spawn(async move { second_connection.await.unwrap(); });
        let (started_tx, started_rx) = tokio::sync::oneshot::channel();
        let (finish_tx, finish_rx) = tokio::sync::oneshot::channel();
        let first = execute_one(&mut client, &policy, &supported, |job| async move {
            started_tx.send(job.id).unwrap();
            finish_rx.await.unwrap();
            ExecutionResult::Succeeded
        });
        let another = async {
            let first_id = started_rx.await.unwrap();
            let mut second_id = None;
            let processed = execute_one(&mut second, &policy, &supported, |job| {
                second_id = Some(job.id);
                async { ExecutionResult::Succeeded }
            }).await.unwrap();
            assert!(processed);
            assert_ne!(Some(first_id), second_id);
            finish_tx.send(()).unwrap();
        };
        let (first_result, ()) = tokio::join!(first, another);
        assert!(first_result.unwrap());
        assert!(!execute_one(&mut client, &policy, &supported, |_| async { ExecutionResult::Succeeded }).await.unwrap());

        client.batch_execute(r#"INSERT INTO "AbpBackgroundJobs"
          ("IsAbandoned", "TryCount", "JobType", "CreationTime", "Priority", "NextTryTime")
          VALUES (false,0,'panic',now(),1,now())"#).await.unwrap();
        assert!(execute_one(&mut client, &policy, &supported, |_| async {
            panic!("simulated handler panic");
        }).await.unwrap());
        let panicked = client.query_one(r#"SELECT "TryCount", "IsAbandoned", "NextTryTime" > now()
          FROM "AbpBackgroundJobs" WHERE "JobType"='panic'"#, &[]).await.unwrap();
        assert_eq!(panicked.get::<_, i16>(0), 1);
        assert!(!panicked.get::<_, bool>(1));
        assert!(panicked.get::<_, bool>(2));

        client.batch_execute(r#"INSERT INTO "AbpBackgroundJobs"
          ("IsAbandoned", "TryCount", "JobType", "CreationTime", "Priority", "NextTryTime")
          VALUES (false,0,'cancel',now(),1,now())"#).await.unwrap();
        {
            let (started_tx, started_rx) = tokio::sync::oneshot::channel();
            let execution = execute_one(&mut client, &policy, &supported, |_| async {
                started_tx.send(()).unwrap();
                std::future::pending::<ExecutionResult>().await
            });
            tokio::pin!(execution);
            tokio::select! {
                _ = &mut execution => panic!("unfinished job unexpectedly completed"),
                result = started_rx => result.unwrap(),
            }
        }
        let cancelled = client.query_one(r#"SELECT "TryCount", "IsAbandoned"
          FROM "AbpBackgroundJobs" WHERE "JobType"='cancel'"#, &[]).await.unwrap();
        assert_eq!(cancelled.get::<_, i16>(0), 0);
        assert!(!cancelled.get::<_, bool>(1));
        assert!(!execute_one(&mut client, &policy, &supported, |_| async { ExecutionResult::Deferred }).await.unwrap());
        let deferred = client.query_one(r#"SELECT "TryCount", "IsAbandoned"
          FROM "AbpBackgroundJobs" WHERE "JobType"='cancel'"#, &[]).await.unwrap();
        assert_eq!(deferred.get::<_, i16>(0), 0);
        assert!(!deferred.get::<_, bool>(1));
        let unknown = client.query_one(r#"SELECT "TryCount", "IsAbandoned"
          FROM "AbpBackgroundJobs" WHERE "JobType"='unknown'"#, &[]).await.unwrap();
        assert_eq!(unknown.get::<_, i16>(0), 0);
        assert!(!unknown.get::<_, bool>(1));
    }
}
