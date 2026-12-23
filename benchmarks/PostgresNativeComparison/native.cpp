#include <libpq-fe.h>
#include <charconv>
#include <cstdint>
#include <string>
#include <cstring>
#include <cstdlib>
#include <endian.h>

struct Row { int32_t tenant; int32_t code; int64_t micros; };

// PostgreSQL binary arrays: dimension count, null flag, element OID, length, lower bound.
static void put32(char*& p, uint32_t value) {
    value = htobe32(value);
    std::memcpy(p, &value, 4);
    p += 4;
}

extern "C" int batch(PGconn* db, const Row* rows, int count, char* buffer, int size) {
    if (count <= 0 || count > 1000000 || size != 60 + 28 * count) return -1;
    int lengths[] = {20 + 8 * count, 20 + 8 * count, 20 + 12 * count};
    int formats[] = {1, 1, 1};
    const char* values[3];
    for (int col = 0; col < 3; ++col) {
        values[col] = buffer;
        for (int field : {1, 0, col == 2 ? 20 : 23, count, 1}) put32(buffer, field);
        for (int i = 0; i < count; ++i) {
            put32(buffer, col == 2 ? 8 : 4);
            if (col == 2) {
                auto amount = htobe64(rows[i].micros);
                std::memcpy(buffer, &amount, 8);
                buffer += 8;
            } else {
                put32(buffer, col == 0 ? rows[i].tenant : rows[i].code);
            }
        }
    }
    PGresult* result = PQexecPrepared(db, "bulk_write", 3, values, lengths, formats, 0);
    if (!result) return -1;
    int affected = PQresultStatus(result) == PGRES_COMMAND_OK ? std::atoi(PQcmdTuples(result)) : -1;
    PQclear(result);
    return affected;
}

extern "C" PGconn* connect_db(const char* connection) {
    PGconn* db = PQconnectdb(connection);
    if (PQstatus(db) != CONNECTION_OK) { PQfinish(db); return nullptr; }
    return db;
}
extern "C" void close_db(PGconn* db) { PQfinish(db); }
extern "C" int execute(PGconn* db, const char* sql) {
    PGresult* result = PQexec(db, sql);
    if (!result) return -1;
    auto status = PQresultStatus(result);
    bool ok = status == PGRES_COMMAND_OK || status == PGRES_TUPLES_OK;
    PQclear(result);
    return ok ? 0 : -1;
}
extern "C" int validate(PGconn* db, int count) {
    std::string query = "SELECT count(*), count(*) FILTER (WHERE tenant <> 1 OR code < 1 OR code > " +
        std::to_string(count) + " OR micros <> code::bigint * 1234567) FROM catalog";
    PGresult* result = PQexec(db, query.c_str());
    bool ok = result && PQresultStatus(result) == PGRES_TUPLES_OK &&
        std::to_string(count) == PQgetvalue(result, 0, 0) && std::string(PQgetvalue(result, 0, 1)) == "0";
    if (result) PQclear(result);
    return ok ? 0 : -1;
}
extern "C" int upsert(PGconn* db, const Row* rows, int count) {
    std::string data;
    data.reserve(count * 40);
    char buffer[32];
    for (int i = 0; i < count; ++i) {
        for (auto value : {int64_t(rows[i].tenant), int64_t(rows[i].code), rows[i].micros}) {
            auto result = std::to_chars(buffer, buffer + sizeof(buffer), value);
            data.append(buffer, result.ptr);
            data.push_back('\t');
        }
        data.back() = '\n';
    }
    PGresult* result = PQexec(db, "COPY stage (tenant, code, micros) FROM STDIN WITH (FORMAT text)");
    if (!result || PQresultStatus(result) != PGRES_COPY_IN) { if (result) PQclear(result); return -1; }
    PQclear(result);
    if (PQputCopyData(db, data.data(), static_cast<int>(data.size())) != 1 || PQputCopyEnd(db, nullptr) != 1) return -1;
    result = PQgetResult(db);
    if (!result || PQresultStatus(result) != PGRES_COMMAND_OK) { if (result) PQclear(result); return -1; }
    PQclear(result);
    return execute(db, "INSERT INTO catalog SELECT * FROM stage ON CONFLICT (tenant, code) DO UPDATE SET micros = excluded.micros");
}
