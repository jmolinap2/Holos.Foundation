#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
holos="${HOLOS_REPO:-$root/../HolosCoreOps}"
output="${1:?Indique el directorio de salida}"
mkdir -p "$output"
output="$(cd "$output" && pwd)"
mountroot="$root"
mountout="$output"
mountholos="$holos"
if [ -n "${MSYSTEM:-}" ]; then
  export MSYS_NO_PATHCONV=1
  mountroot="$(cygpath -m "$root")"
  mountout="$(cygpath -m "$output")"
  mountholos="$(cygpath -m "$holos")"
fi
database="holos-report-compare-$$"
rust_image="${HOLOS_RUST_IMAGE:-rust:1.94-slim}"
dotnet_image="${HOLOS_WORKER_IMAGE:-holoscoreops-postgresql-worker}"
cleanup() { docker stop "$database" >/dev/null 2>&1 || true; }
trap cleanup EXIT
docker run -d --rm --name "$database" -e POSTGRES_PASSWORD=holoslab postgres:15-alpine >/dev/null
for attempt in $(seq 1 60); do
  if docker exec "$database" pg_isready -U postgres >/dev/null 2>&1; then break; fi
  if [ "$attempt" -eq 60 ]; then echo "PostgreSQL no inició" >&2; exit 1; fi
  sleep 1
done
docker run --rm --network "container:$database" \
  -e HOLOS_REPORT_TEST_DATABASE=postgresql://postgres:holoslab@localhost/postgres \
  -v "$mountroot/src/Holos.Reports.PostgreSql:/work" -w /work "$rust_image" \
  cargo test --locked --test postgres_parity -- --ignored
docker run --rm -v "$mountroot/src/Holos.Reports.PostgreSql:/work" -w /work "$rust_image" \
  cargo build --locked --release --example benchmark
dotnet build "$mountroot/benchmarks/worker-resources/pgcompare" -c Release -p:HolosCoreOpsPath="$mountholos"
run_csharp() {
  docker run --rm --network "container:$database" \
    -e DOTNET_TieredCompilation=0 \
    -e 'HOLOS_REPORT_TEST_DATABASE=Host=localhost;Username=postgres;Password=holoslab;Database=postgres' \
    -v "$mountroot/benchmarks/worker-resources/pgcompare/bin/Release/net11.0:/bench:ro" \
    -v "$mountout:/out" --entrypoint dotnet "$dotnet_image" /bench/pgcompare.dll
}
run_rust() {
  docker run --rm --network "container:$database" \
    -e HOLOS_REPORT_TEST_DATABASE=postgresql://postgres:holoslab@localhost/postgres \
    -v "$mountroot/src/Holos.Reports.PostgreSql:/work" -w /work \
    --entrypoint /work/target/release/examples/benchmark "$rust_image"
}
for round in 1 2 3 4 5 6; do
  if [ $((round % 2)) -eq 1 ]; then
    run_csharp >"$output/csharp-$round.log" 2>&1
    run_rust >"$output/rust-$round.log" 2>&1
  else
    run_rust >"$output/rust-$round.log" 2>&1
    run_csharp >"$output/csharp-$round.log" 2>&1
  fi
  cmp "$output/holos-csharp-report.csv" "$root/src/Holos.Reports.PostgreSql/target/holos-rust-report.csv"
done
echo "CSV idénticos en las seis tandas. Muestras en $output."
