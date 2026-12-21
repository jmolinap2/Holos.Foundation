//! PostgreSQL sales report candidate for parity testing with Holos.
//! The caller owns authentication, company authorization and job lifecycle.
use futures_util::{pin_mut, TryStreamExt};
use tokio_postgres::Client;
use std::error::Error;
use std::fmt;
use chrono::{Datelike, NaiveDateTime, Timelike};
use rust_decimal::Decimal;
use std::fmt::Write as _;

#[derive(Debug)]
pub enum ReportError {
    InvalidScope,
    TooLarge,
    Database(tokio_postgres::Error),
}

impl fmt::Display for ReportError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::InvalidScope => write!(f, "tenant and authorized company IDs are required"),
            Self::TooLarge => write!(f, "report exceeds configured size"),
            Self::Database(e) => write!(f, "database error: {e}"),
        }
    }
}
impl Error for ReportError {}
impl From<tokio_postgres::Error> for ReportError {
    fn from(e: tokio_postgres::Error) -> Self { Self::Database(e) }
}

/// Caller must supply company IDs that have already been authorized.
pub struct SalesReport<'a> {
    pub tenant_id: i32,
    pub company_ids: &'a [i64],
    pub date_from: Option<&'a str>,
    pub date_to: Option<&'a str>,
    pub max_bytes: usize,
}

const HEADER: &str = "CompanyId,InvoiceNumber,InvoiceDate,Status,CustomerId,SubTotal,TotalTax,TotalAmount,PaidAmount,BalanceDue\n";

/// Generates a candidate report within the caller's PostgreSQL session.
/// Dates are ISO yyyy-MM-dd and the last date is inclusive.
pub async fn sales_invoices(client: &Client, report: &SalesReport<'_>) -> Result<Vec<u8>, ReportError> {
    if report.tenant_id <= 0 || report.company_ids.is_empty() || report.company_ids.iter().any(|x| *x <= 0) {
        return Err(ReportError::InvalidScope);
    }
    let mut output = Vec::new();
    append(&mut output, HEADER.as_bytes(), report.max_bytes)?;
    // ABP's default soft-delete filter is explicit because SQL bypasses EF.
    let sql = r#"SELECT "CompanyId", "InvoiceNumber", "InvoiceDate" AT TIME ZONE 'UTC',
        "Status", "CustomerId", "SubTotal", "TotalTax", "TotalAmount", "PaidAmount"
        FROM sales."SalSalesInvoices"
        WHERE "TenantId" = $1 AND "CompanyId" = ANY($2) AND NOT "IsDeleted"
          AND ($3::text IS NULL OR "InvoiceDate" >= ($3::text::date::timestamp AT TIME ZONE 'UTC'))
          AND ($4::text IS NULL OR "InvoiceDate" < (($4::text::date + 1)::timestamp AT TIME ZONE 'UTC'))
        ORDER BY "InvoiceDate", "InvoiceNumber""#;
    let companies: Vec<i64> = report.company_ids.to_vec();
    let rows = client.query_raw(sql, [&report.tenant_id as &(dyn tokio_postgres::types::ToSql + Sync),
        &companies, &report.date_from, &report.date_to]).await?;
    pin_mut!(rows);
    let mut line = String::with_capacity(256);
    while let Some(row) = rows.try_next().await? {
        let company: i64 = row.try_get(0)?;
        let number: &str = row.try_get(1)?;
        let date: NaiveDateTime = row.try_get(2)?;
        let status_value: i32 = row.try_get(3)?;
        let status = match status_value {
            0 => "Draft", 1 => "Posted", 2 => "Paid",
            3 => "PartiallyPaid", 4 => "Cancelled", _ => "",
        };
        let customer: i64 = row.try_get(4)?;
        let subtotal: Decimal = row.try_get(5)?;
        let tax: Decimal = row.try_get(6)?;
        let total: Decimal = row.try_get(7)?;
        let paid: Decimal = row.try_get(8)?;
        line.clear();
        write!(&mut line, "{},", company).expect("writing to String");
        escape_into(&mut line, number);
        write!(&mut line, ",{:04}-{:02}-{:02} {:02}:{:02}:{:02},",
            date.year(), date.month(), date.day(), date.hour(), date.minute(), date.second())
            .expect("writing to String");
        if status.is_empty() { write!(&mut line, "{}", status_value).expect("writing to String"); }
        else { line.push_str(status); }
        writeln!(&mut line, ",{},{},{},{},{},{}", customer, subtotal, tax, total, paid, total - paid)
            .expect("writing to String");
        append(&mut output, line.as_bytes(), report.max_bytes)?;
    }
    Ok(output)
}

fn append(target: &mut Vec<u8>, source: &[u8], max: usize) -> Result<(), ReportError> {
    if source.len() > max.saturating_sub(target.len()) { return Err(ReportError::TooLarge); }
    target.extend_from_slice(source);
    Ok(())
}

fn escape_into(target: &mut String, value: &str) {
    if !value.contains([',', '"', '\n']) { target.push_str(value); return; }
    target.push('"');
    for part in value.split_inclusive('"') {
        target.push_str(part);
        if part.ends_with('"') { target.push('"'); }
    }
    target.push('"');
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn escape_csv() {
        let mut text = String::new();
        escape_into(&mut text, "a,\"b\"");
        assert_eq!(text, "\"a,\"\"b\"\"\"");
        text.clear();
        escape_into(&mut text, "á");
        assert_eq!(text, "á");
    }
    #[test]
    fn file_limit_is_checked_before_writing() {
        let mut data = vec![1, 2];
        assert!(matches!(append(&mut data, &[3, 4], 3), Err(ReportError::TooLarge)));
        assert_eq!(data, [1, 2]);
    }
}
