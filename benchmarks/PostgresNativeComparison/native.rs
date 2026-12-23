use std::{ffi::{c_char, c_int, c_void, CStr, CString}, fmt::Write};

#[repr(C)]
pub struct Row { tenant: i32, code: i32, micros: i64 }
#[link(name = "pq")]
extern "C" {
    fn PQconnectdb(info: *const c_char) -> *mut c_void;
    fn PQstatus(db: *mut c_void) -> c_int;
    fn PQfinish(db: *mut c_void);
    fn PQexec(db: *mut c_void, sql: *const c_char) -> *mut c_void;
    fn PQresultStatus(result: *mut c_void) -> c_int;
    fn PQclear(result: *mut c_void);
    fn PQgetvalue(result: *mut c_void, row: c_int, col: c_int) -> *const c_char;
    fn PQputCopyData(db: *mut c_void, data: *const c_char, len: c_int) -> c_int;
    fn PQputCopyEnd(db: *mut c_void, error: *const c_char) -> c_int;
    fn PQgetResult(db: *mut c_void) -> *mut c_void;
    fn PQexecPrepared(db: *mut c_void, name: *const c_char, count: c_int,
        values: *const *const c_char, lengths: *const c_int, formats: *const c_int, binary: c_int) -> *mut c_void;
    fn PQcmdTuples(result: *mut c_void) -> *const c_char;
}

#[no_mangle]
pub unsafe extern "C" fn batch(db: *mut c_void, rows: *const Row, count: i32, buffer: *mut u8, size: i32) -> i32 {
    if !(1..=1_000_000).contains(&count) || size != 60 + 28 * count { return -1; }
    let rows = std::slice::from_raw_parts(rows, count as usize);
    let mut bytes = std::slice::from_raw_parts_mut(buffer, size as usize);
    let lengths = [20 + 8 * count, 20 + 8 * count, 20 + 12 * count];
    let mut values = [std::ptr::null(); 3];
    for col in 0..3 {
        let (array, rest) = bytes.split_at_mut(lengths[col] as usize);
        bytes = rest;
        values[col] = array.as_ptr().cast::<c_char>();
        // int8 and int4 have PostgreSQL element OIDs 20 and 23.
        let header = [1, 0, if col == 2 { 20 } else { 23 }, count, 1];
        for (dst, field) in array[..20].chunks_exact_mut(4).zip(header) {
            dst.copy_from_slice(&field.to_be_bytes());
        }
        let width: i32 = if col == 2 { 8 } else { 4 };
        for (dst, row) in array[20..].chunks_exact_mut(width as usize + 4).zip(rows) {
            dst[..4].copy_from_slice(&width.to_be_bytes());
            match col {
                0 => dst[4..].copy_from_slice(&row.tenant.to_be_bytes()),
                1 => dst[4..].copy_from_slice(&row.code.to_be_bytes()),
                _ => dst[4..].copy_from_slice(&row.micros.to_be_bytes()),
            }
        }
    }
    let result = PQexecPrepared(db, b"bulk_write\0".as_ptr().cast(), 3, values.as_ptr(),
        lengths.as_ptr(), [1, 1, 1].as_ptr(), 0);
    if result.is_null() { return -1; }
    let affected = if PQresultStatus(result) == 1 {
        CStr::from_ptr(PQcmdTuples(result)).to_str().ok().and_then(|s| s.parse().ok()).unwrap_or(-1)
    } else { -1 };
    PQclear(result);
    affected
}

#[no_mangle]
pub unsafe extern "C" fn connect_db(info: *const c_char) -> *mut c_void {
    let db = PQconnectdb(info);
    if PQstatus(db) != 0 { PQfinish(db); return std::ptr::null_mut(); }
    db
}
#[no_mangle]
pub unsafe extern "C" fn close_db(db: *mut c_void) { PQfinish(db); }
#[no_mangle]
pub unsafe extern "C" fn execute(db: *mut c_void, sql: *const c_char) -> c_int {
    let result = PQexec(db, sql);
    if result.is_null() { return -1; }
    let status = PQresultStatus(result);
    PQclear(result);
    if status == 1 || status == 2 { 0 } else { -1 }
}
#[no_mangle]
pub unsafe extern "C" fn validate(db: *mut c_void, count: c_int) -> c_int {
    let query = CString::new(format!("SELECT count(*), count(*) FILTER (WHERE tenant <> 1 OR code < 1 OR code > {count} OR micros <> code::bigint * 1234567) FROM catalog")).unwrap();
    let result = PQexec(db, query.as_ptr());
    if result.is_null() { return -1; }
    let ok = PQresultStatus(result) == 2 &&
        CStr::from_ptr(PQgetvalue(result, 0, 0)).to_bytes() == count.to_string().as_bytes() &&
        CStr::from_ptr(PQgetvalue(result, 0, 1)).to_bytes() == b"0";
    PQclear(result);
    if ok { 0 } else { -1 }
}
#[no_mangle]
pub unsafe extern "C" fn upsert(db: *mut c_void, rows: *const Row, count: c_int) -> c_int {
    let mut data = String::with_capacity(count as usize * 40);
    for row in std::slice::from_raw_parts(rows, count as usize) {
        let _ = writeln!(data, "{}\t{}\t{}", row.tenant, row.code, row.micros);
    }
    let result = PQexec(db, b"COPY stage (tenant, code, micros) FROM STDIN WITH (FORMAT text)\0".as_ptr().cast());
    if result.is_null() { return -1; }
    let status = PQresultStatus(result);
    PQclear(result);
    if status != 4 || PQputCopyData(db, data.as_ptr().cast(), data.len() as c_int) != 1 ||
        PQputCopyEnd(db, std::ptr::null()) != 1 { return -1; }
    let result = PQgetResult(db);
    if result.is_null() { return -1; }
    let status = PQresultStatus(result);
    PQclear(result);
    if status != 1 { return -1; }
    execute(db, b"INSERT INTO catalog SELECT * FROM stage ON CONFLICT (tenant, code) DO UPDATE SET micros = excluded.micros\0".as_ptr().cast())
}
