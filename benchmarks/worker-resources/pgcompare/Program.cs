using System.Diagnostics;
using System.Globalization;
using Npgsql;
using HolosCoreOps.Reporting.OnDemand.Processing;

await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("HOLOS_REPORT_TEST_DATABASE"));
await connection.OpenAsync();
for (int iteration = 0; iteration < 21; iteration++)
{
    var watch = Stopwatch.StartNew();
    using var buffer = new ReportCsvBuffer(100_000_000);
    buffer.AppendLine("CompanyId,InvoiceNumber,InvoiceDate,Status,CustomerId,SubTotal,TotalTax,TotalAmount,PaidAmount,BalanceDue");
    await using var command = new NpgsqlCommand("""
      SELECT "CompanyId", "InvoiceNumber", "InvoiceDate", "Status", "CustomerId",
        "SubTotal", "TotalTax", "TotalAmount", "PaidAmount"
      FROM sales."SalSalesInvoices"
      WHERE "TenantId" = 1 AND "CompanyId" = 10 AND NOT "IsDeleted"
        AND "InvoiceDate" >= timestamptz '2026-01-01 00:00:00+00'
        AND "InvoiceDate" < timestamptz '2027-01-01 00:00:00+00'
      ORDER BY "InvoiceDate", "InvoiceNumber"
      """, connection);
    await using var reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync())
    {
        var number = reader.GetString(1).Replace("\"", "\"\"");
        if (number.Contains(',') || number.Contains('"') || number.Contains('\n')) number = "\"" + number + "\"";
        var status = reader.GetInt32(3) switch { 0 => "Draft", 1 => "Posted", 2 => "Paid", 3 => "PartiallyPaid", 4 => "Cancelled", var n => n.ToString() };
        var total = reader.GetDecimal(7);
        var paid = reader.GetDecimal(8);
        buffer.AppendLine(string.Join(",", reader.GetInt64(0), number, reader.GetDateTime(2).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            status, reader.GetInt64(4), reader.GetDecimal(5).ToString(CultureInfo.InvariantCulture),
            reader.GetDecimal(6).ToString(CultureInfo.InvariantCulture), total.ToString(CultureInfo.InvariantCulture),
            paid.ToString(CultureInfo.InvariantCulture), (total-paid).ToString(CultureInfo.InvariantCulture)));
    }
    var bytes = buffer.ToArray();
    if (iteration == 0) File.WriteAllBytes("/out/holos-csharp-report.csv", bytes);
    else Console.WriteLine($"{bytes.Length},{watch.Elapsed.TotalMilliseconds:F3}");
}
if (File.Exists("/proc/self/status"))
    foreach (var line in File.ReadLines("/proc/self/status").Where(x => x.StartsWith("VmRSS:") || x.StartsWith("VmHWM:")))
        Console.Error.WriteLine(line);
