"""Run the three clients sequentially against a disposable PostgreSQL server."""
from pathlib import Path
import statistics
import subprocess
import argparse
import uuid

folder = Path(__file__).resolve().parent
parser = argparse.ArgumentParser()
parser.add_argument("--persistent", action="store_true")
parser.add_argument("--verify", action="store_true")
args = parser.parse_args()
name = "holos-pg-" + uuid.uuid4().hex[:10]
image = "holos-postgres-compare"


def docker(*args):
    return subprocess.check_output(["docker", *args], text=True).strip()


docker("network", "create", name)
try:
    docker("run", "--rm", "-d", "--name", name, "--network", name,
           "-e", "POSTGRES_PASSWORD=bench", "postgres:15-alpine")
    docker("run", "--rm", "-d", "--name", name+"-client", "--network", name,
           "-v", f"{folder}:/src:ro", "-w", "/work", "-e", "LD_LIBRARY_PATH=/work",
           "-e", f"BENCH_PERSISTENT={int(args.persistent)}",
           "-e", f"BENCH_VERIFY={int(args.verify)}",
           "-e", f"BENCH_POSTGRES=Host={name};Username=postgres;Password=bench;Database=postgres",
           "-e", f"BENCH_LIBPQ=postgresql://postgres:bench@{name}/postgres", image, "sleep", "1800")
    def client(*args):
        return docker("exec", name+"-client", *args)

    client("cp", "/src/Program.cs", "/src/NativeComparison.csproj", ".")
    client("g++", "-std=c++20", "-O3", "-shared", "-fPIC", "-I/usr/include/postgresql",
           "/src/native.cpp", "-lpq", "-o", "libcppnative.so")
    client("rustc", "-O", "--crate-type", "cdylib", "/src/native.rs", "-o", "librustnative.so")
    client("dotnet", "build", "-c", "Release", "-p:NuGetAudit=false")
    print(docker("exec", name, "pg_isready"))
    if args.verify:
        for mode in ["direct", "merge"]:
            for language in ["csharp", "rust", "cpp"]:
                print(client("dotnet", "bin/Release/net11.0/NativeComparison.dll",
                             language, "500", mode), flush=True)
        raise SystemExit(0)
    print("engine,mode,rows,median_ms,p95_ms,managed_bytes,peak_bytes,warm_bytes")
    for count in [500, 5000]:
        results = {}
        for cycle in range(3):
            for i in range(3):
                for j in range(3):
                    mode = ["copy", "direct", "merge"][(i+cycle) % 3]
                    lang = ["csharp", "rust", "cpp"][(i+j) % 3]
                    line = client("dotnet", "bin/Release/net11.0/NativeComparison.dll",
                                  lang, str(count), mode)
                    print(line, flush=True)
                    results.setdefault((lang,mode), []).append(list(map(float,line.split(",")[3:])))
        for key, runs in sorted(results.items()):
            ms, p95, allocated, peak, rss = map(statistics.median, zip(*runs))
            print("SUMMARY", count, *key, round(ms,3), round(p95,3),
                  round(rss/1048576,2), round(peak/1048576,2), flush=True)
finally:
    for container in [name+"-client", name]:
        subprocess.run(["docker", "rm", "-f", container], check=False)
    docker("network", "rm", name)
