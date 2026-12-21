//! Local disposable PostgreSQL benchmark; never use real credentials or data.
use holos_reports_postgresql::{sales_invoices, SalesReport};
use tokio_postgres::NoTls;
use std::time::Instant;

#[tokio::main(flavor = "current_thread")]
async fn main() {
    let connection = std::env::var("HOLOS_REPORT_TEST_DATABASE").expect("test database required");
    let (db, task) = tokio_postgres::connect(&connection, NoTls).await.expect("connect");
    tokio::spawn(async move { task.await.expect("connection"); });
    let ids = [10];
    let request = SalesReport { tenant_id: 1, company_ids: &ids,
        date_from: Some("2026-01-01"), date_to: Some("2026-12-31"), max_bytes: 100_000_000 };
    for i in 0..21 {
        let timer = Instant::now();
        let bytes = sales_invoices(&db, &request).await.expect("report");
        if i == 0 {
            std::fs::write("target/holos-rust-report.csv", &bytes).expect("output");
        } else {
            println!("{},{:.3}", bytes.len(), timer.elapsed().as_secs_f64() * 1000.0);
        }
    }
    if let Ok(status) = std::fs::read_to_string("/proc/self/status") {
        for line in status.lines().filter(|s| s.starts_with("VmRSS:") || s.starts_with("VmHWM:")) {
            eprintln!("{line}");
        }
    }
}
