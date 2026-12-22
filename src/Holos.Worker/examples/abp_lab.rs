//! End-to-end test only. The database must be an isolated, migrated Holos fixture.
use holos_worker::{abp::RetryPolicy, managed::ManagedJobBridge, postgres::{execute_one, ExecutionResult}};
use std::{path::PathBuf, time::Duration};
use tokio_postgres::NoTls;

#[tokio::main(flavor = "current_thread")]
async fn main() {
    let url = std::env::var("HOLOS_WORKER_TEST_DATABASE").expect("isolated test database required");
    let (mut client, connection) = tokio_postgres::connect(&url, NoTls).await.unwrap();
    tokio::spawn(async move { connection.await.unwrap(); });
    let job_type = "HolosCoreOps.Modules.ElectronicInvoicing.Application.BackgroundJobs.FetchExternalDocumentJob, ElectronicInvoicing.Application".to_string();
    let insert = r#"INSERT INTO "AbpBackgroundJobs"
       ("JobType","JobArgs","TryCount","NextTryTime","IsAbandoned","Priority","CreationTime")
       VALUES ($1,$2,0,now(),false,0,now()) RETURNING "Id""#;
    let id: i64 = client.query_one(insert, &[&job_type, &r#"{"TenantId":1,"RequestId":-1}"#]).await.unwrap().get(0);
    let bridge = ManagedJobBridge { dotnet: PathBuf::from("dotnet"),
        assembly: PathBuf::from("/app/HolosCoreOps.Worker.dll"), timeout: Duration::from_secs(120) };
    let supported = vec![job_type.clone()];
    let policy = RetryPolicy::default();
    let ran = execute_one(&mut client, &policy, &supported, |job| bridge.execute(job)).await.unwrap();
    assert!(ran);
    assert!(client.query_opt(r#"SELECT 1 FROM "AbpBackgroundJobs" WHERE "Id"=$1"#, &[&id]).await.unwrap().is_none());
    let bad_id: i64 = client.query_one(insert, &[&job_type, &"{bad json"]).await.unwrap().get(0);
    assert!(execute_one(&mut client, &policy, &supported, |job| bridge.execute(job)).await.unwrap());
    let row = client.query_one(r#"SELECT "TryCount", "IsAbandoned", "NextTryTime" > now()
        FROM "AbpBackgroundJobs" WHERE "Id"=$1"#, &[&bad_id]).await.unwrap();
    assert_eq!(row.get::<_, i16>(0), 1);
    assert!(!row.get::<_, bool>(1));
    assert!(row.get::<_, bool>(2));
    client.execute(r#"DELETE FROM "AbpBackgroundJobs" WHERE "Id"=$1"#, &[&bad_id]).await.unwrap();
    let _ = ExecutionResult::Deferred;
    println!("Real ABP job dispatched and retry verified against isolated PostgreSQL.");
}
