//! Isolated runner. Credentials are read from stdin and never written to logs.
use holos_reports_postgresql::{sales_invoices, SalesReport};
use serde::Deserialize;
use std::io::{self, Read, Write};
use tokio_postgres::NoTls;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Request {
    host: String,
    port: u16,
    database: String,
    username: String,
    password: String,
    tenant_id: i32,
    company_ids: Vec<i64>,
    date_from: Option<String>,
    date_to: Option<String>,
    max_bytes: usize,
}

#[tokio::main(flavor = "current_thread")]
async fn main() {
    if execute().await.is_err() {
        eprintln!("Report generation failed.");
        std::process::exit(1);
    }
}

async fn execute() -> Result<(), Box<dyn std::error::Error>> {
    let mut input = Vec::new();
    io::stdin().take(65537).read_to_end(&mut input)?;
    if input.len() > 65536 { return Err("Request too large".into()); }
    let request: Request = serde_json::from_slice(&input)?;
    let mut cfg = tokio_postgres::Config::new();
    cfg.host(&request.host).port(request.port).user(&request.username)
        .password(&request.password).dbname(&request.database);
    // This executable is only suitable for explicitly unencrypted local test databases.
    let (client, connection) = cfg.connect(NoTls).await?;
    tokio::spawn(async move { let _ = connection.await; });
    let report = SalesReport { tenant_id: request.tenant_id, company_ids: &request.company_ids,
        date_from: request.date_from.as_deref(), date_to: request.date_to.as_deref(),
        max_bytes: request.max_bytes };
    let bytes = sales_invoices(&client, &report).await?;
    io::stdout().write_all(&bytes)?;
    Ok(())
}
