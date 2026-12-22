//! Inserts or checks one harmless job in an isolated, migrated Holos database.
use tokio_postgres::NoTls;

#[tokio::main(flavor = "current_thread")]
async fn main() {
    assert_eq!(std::env::var("HOLOS_WORKER_LAB").as_deref(), Ok("1"));
    let url = std::env::var("HOLOS_WORKER_TEST_DATABASE").unwrap();
    let (client, connection) = tokio_postgres::connect(&url, NoTls).await.unwrap();
    tokio::spawn(async move { connection.await.unwrap(); });
    let kind = "HolosCoreOps.Modules.ElectronicInvoicing.Application.BackgroundJobs.FetchExternalDocumentJob, ElectronicInvoicing.Application";
    match std::env::args().nth(1).as_deref() {
        Some("seed") => {
            let args = r#"{"TenantId":1,"RequestId":-1}"#;
            client.execute(r#"INSERT INTO "AbpBackgroundJobs"
                ("JobType","JobArgs","TryCount","NextTryTime","IsAbandoned","Priority","CreationTime")
                VALUES ($1,$2,0,now(),false,0,now())"#, &[&kind, &args]).await.unwrap();
        }
        Some("check") => {
            let row = client.query_one(r#"SELECT count(*) FROM "AbpBackgroundJobs" WHERE "JobType"=$1"#, &[&kind]).await.unwrap();
            assert_eq!(row.get::<_, i64>(0), 0, "job is still pending");
        }
        _ => panic!("use seed or check"),
    }
}
