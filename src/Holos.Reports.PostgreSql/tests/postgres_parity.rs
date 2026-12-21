use holos_reports_postgresql::{sales_invoices, ReportError, SalesReport};
use tokio_postgres::NoTls;

#[tokio::test]
#[ignore = "requires a disposable PostgreSQL database"]
async fn tenant_company_soft_delete_date_and_escaping() {
    let url = std::env::var("HOLOS_REPORT_TEST_DATABASE").expect("Use an isolated test database");
    let (db, connection) = tokio_postgres::connect(&url, NoTls).await.unwrap();
    tokio::spawn(async move { connection.await.unwrap() });
    db.batch_execute(r#"
        CREATE SCHEMA sales;
        CREATE TABLE sales."SalSalesInvoices" (
          "TenantId" int NOT NULL, "CompanyId" bigint NOT NULL,
          "InvoiceNumber" text NOT NULL, "InvoiceDate" timestamp with time zone NOT NULL,
          "Status" integer NOT NULL, "CustomerId" bigint NOT NULL,
          "SubTotal" numeric(18,2) NOT NULL, "TotalTax" numeric(18,2) NOT NULL,
          "TotalAmount" numeric(18,2) NOT NULL, "PaidAmount" numeric(18,2) NOT NULL,
          "IsDeleted" boolean NOT NULL);
        INSERT INTO sales."SalSalesInvoices" VALUES
          (1,10,'AB,"1"','2026-12-21 12:34:56',1,4,10.00,1.50,11.50,2.00,false),
          (1,11,'OTHER','2026-12-21',1,4,0,0,0,0,false),
          (2,10,'TENANT','2026-12-21',1,4,0,0,0,0,false),
          (1,10,'DELETED','2026-12-21',1,4,0,0,0,0,true),
          (1,10,'BEFORE','2026-12-20',1,4,0,0,0,0,false),
          (1,10,'AFTER','2026-12-22',1,4,0,0,0,0,false);
    "#).await.unwrap();
    db.batch_execute("SET TIME ZONE 'America/Guayaquil'").await.unwrap();
    let ids = [10];
    let request = SalesReport { tenant_id: 1, company_ids: &ids, date_from: Some("2026-12-21"),
        date_to: Some("2026-12-21"), max_bytes: 4096 };
    let bytes = sales_invoices(&db, &request).await.unwrap();
    assert_eq!(String::from_utf8(bytes).unwrap(),
        "CompanyId,InvoiceNumber,InvoiceDate,Status,CustomerId,SubTotal,TotalTax,TotalAmount,PaidAmount,BalanceDue\n10,\"AB,\"\"1\"\"\",2026-12-21 12:34:56,Posted,4,10.00,1.50,11.50,2.00,9.50\n");
    let ids11 = [11];
    let other_company = SalesReport { company_ids: &ids11, date_from: None, date_to: None, ..request };
    let other = String::from_utf8(sales_invoices(&db, &other_company).await.unwrap()).unwrap();
    assert!(other.contains("OTHER"));
    assert!(!other.contains("TENANT"));
    assert!(!other.contains("AB,"));
    let second_tenant = SalesReport { tenant_id: 2, company_ids: &ids, date_from: None, date_to: None, ..other_company };
    let second = String::from_utf8(sales_invoices(&db, &second_tenant).await.unwrap()).unwrap();
    assert!(second.contains("TENANT"));
    assert!(!second.contains("DELETED"));
    assert!(!second.contains("OTHER"));
    let small = SalesReport { max_bytes: 1, ..request };
    assert!(matches!(sales_invoices(&db, &small).await, Err(ReportError::TooLarge)));
    let empty = SalesReport { company_ids: &[], ..small };
    assert!(matches!(sales_invoices(&db, &empty).await, Err(ReportError::InvalidScope)));
    use std::io::Write;
    use std::process::{Command, Stdio};
    let mut cli = Command::new(env!("CARGO_BIN_EXE_holos_reports_postgresql"))
        .stdin(Stdio::piped()).stdout(Stdio::piped()).stderr(Stdio::piped()).spawn().unwrap();
    let request_json = r#"{"host":"localhost","port":5432,"database":"postgres","username":"postgres","password":"holoslab","tenant_id":1,"company_ids":[10],"date_from":"2026-12-21","date_to":"2026-12-21","max_bytes":4096}"#;
    cli.stdin.take().unwrap().write_all(request_json.as_bytes()).unwrap();
    // The connection task must keep running while the child reads PostgreSQL.
    let output = tokio::task::spawn_blocking(move || cli.wait_with_output().unwrap()).await.unwrap();
    assert!(output.status.success());
    assert_eq!(output.stdout, sales_invoices(&db, &request).await.unwrap());
    db.batch_execute(r#"
        INSERT INTO sales."SalSalesInvoices"
        SELECT 1,10,'F-' || n,'2026-12-21 12:34:56',1,4,10.00,1.50,11.50,2.00,false
        FROM generate_series(1,10000) AS n;
    "#).await.unwrap();
}
