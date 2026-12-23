"""Measure the mapper CLI with one process per map vs. one per consumer project."""
from collections import defaultdict
from pathlib import Path
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory
from time import perf_counter

root = Path(__file__).resolve().parents[2]
modules = Path(sys.argv[1]) if len(sys.argv) > 1 else root.parent / "HolosCoreOps/aspnet-core/src/Modules"
groups = defaultdict(list)
for path in sorted(modules.resolve().rglob("*.holosmap.yml")):
    project = next(p for p in path.parents if any(p.glob("*.csproj")))
    groups[project].append(path)
if not groups:
    raise SystemExit(f"No maps found in {modules}")

with TemporaryDirectory(prefix="holos batch ") as temp:
    work = Path(temp)
    tool = work / "mapper.exe"
    subprocess.run(["rustc", "--edition=2021", "-O", root / "src/Holos.Foundation.Mapping/build/mapper.rs",
                    "-o", tool], check=True)
    samples = {"single": [], "batch": []}
    print(sum(map(len, groups.values())), "maps in", len(groups), "projects")
    for r in range(7):
        for mode in list(samples)[::1 if r % 2 == 0 else -1]:
            for output in (work / mode).rglob("*.cs"):
                output.unlink()
            start = perf_counter()
            for i, paths in enumerate(groups.values()):
                pairs = [(p, work / mode / str(i) / (p.name + ".cs")) for p in paths]
                if mode == "single":
                    for src, dest in pairs:
                        subprocess.run([tool, src, dest], check=True)
                else:
                    manifest = work / f"{i}.rsp"
                    manifest.write_text("".join(f"{src}|{dest}\n" for src, dest in pairs), encoding="utf8")
                    subprocess.run([tool, "--batch", manifest], check=True)
            if r:
                samples[mode].append(round((perf_counter() - start) * 1000, 2))
        for i, paths in enumerate(groups.values()):
            for p in paths:
                name = Path(str(i)) / (p.name + ".cs")
                if (work / "single" / name).read_bytes() != (work / "batch" / name).read_bytes():
                    raise ValueError(f"Different C# for {p}")
    for mode, values in samples.items():
        print(mode, values, "median ms", median(values))
