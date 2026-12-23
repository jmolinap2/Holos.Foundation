"""Exercise duplicate keys, rollback, and competing writers on PostgreSQL."""
import subprocess
import time
import uuid

name = "holos-check-" + uuid.uuid4().hex[:10]


def sql(statement, check=True):
    result = subprocess.run(["docker", "exec", name, "psql", "-X", "-v", "ON_ERROR_STOP=1",
                             "-U", "postgres", "-d", "postgres", "-At", "-c", statement],
                            capture_output=True, text=True)
    if check and result.returncode:
        raise RuntimeError(result.stderr)
    return result


subprocess.run(["docker", "run", "--rm", "-d", "--name", name,
                "-e", "POSTGRES_PASSWORD=bench", "postgres:15-alpine"], check=True, capture_output=True)
try:
    for _ in range(60):
        if subprocess.run(["docker", "exec", name, "pg_isready", "-h", "127.0.0.1", "-U", "postgres"],
                          capture_output=True).returncode == 0:
            break
        time.sleep(0.25)
    else:
        raise RuntimeError("PostgreSQL did not start")

    sql("CREATE TABLE catalog (tenant int, code int, micros bigint NOT NULL, PRIMARY KEY(tenant,code))")
    sql("BEGIN; INSERT INTO catalog VALUES (1,1,55); ROLLBACK")
    assert sql("SELECT count(*) FROM catalog").stdout.strip() == "0"
    duplicate = sql("INSERT INTO catalog SELECT * FROM unnest(ARRAY[1,1],ARRAY[1,1],ARRAY[10,20]::bigint[]) ON CONFLICT (tenant,code) DO UPDATE SET micros=excluded.micros", check=False)
    assert duplicate.returncode and "cannot affect row a second time" in duplicate.stderr
    assert sql("SELECT count(*) FROM catalog").stdout.strip() == "0"

    for mode in ["merge", "conflict"]:
        sql("TRUNCATE catalog")
        first = subprocess.Popen(["docker", "exec", name, "psql", "-X", "-v", "ON_ERROR_STOP=1",
                                  "-U", "postgres", "-d", "postgres", "-c",
                                  "BEGIN; INSERT INTO catalog VALUES(1,1,10); SELECT pg_sleep(3); COMMIT"],
                                 stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            # Verify the INSERT is active before launching the competing writer.
            for _ in range(100):
                active = sql("SELECT count(*) FROM pg_stat_activity WHERE query LIKE 'BEGIN; INSERT INTO catalog%' AND wait_event = 'PgSleep'").stdout.strip()
                if active == "1":
                    break
                time.sleep(0.03)
            else:
                raise RuntimeError("First writer did not reach the barrier")
            statement = ("MERGE INTO catalog t USING (VALUES (1,1,20)) s(tenant,code,micros) "
                         "ON t.tenant=s.tenant AND t.code=s.code "
                         "WHEN MATCHED THEN UPDATE SET micros=s.micros "
                         "WHEN NOT MATCHED THEN INSERT VALUES(s.tenant,s.code,s.micros)"
                         if mode == "merge" else
                         "INSERT INTO catalog VALUES (1,1,20) ON CONFLICT (tenant,code) DO UPDATE SET micros=excluded.micros")
            second = sql(statement, check=False)
            first.communicate(timeout=10)
            assert first.returncode == 0
            if mode == "merge":
                assert second.returncode and "duplicate key" in second.stderr
                assert sql("SELECT micros FROM catalog").stdout.strip() == "10"
            else:
                assert second.returncode == 0
                assert sql("SELECT micros FROM catalog").stdout.strip() == "20"
            print(mode, "competing writer", "unique violation" if second.returncode else "committed")
        finally:
            if first.poll() is None:
                first.terminate()
                first.wait()
    print("duplicate keys and rollback verified")
finally:
    subprocess.run(["docker", "rm", "-f", name], check=False, capture_output=True)
