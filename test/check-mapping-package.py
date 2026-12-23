"""Exercise the actual NuGet in an isolated consumer on either build host."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile

feed = Path(sys.argv[1]).resolve()
version = sys.argv[2]
with zipfile.ZipFile(feed / f"Holos.Mapping.{version}.nupkg") as package:
    assert package.read("tools/linux-x64/mapper").startswith(b"\x7fELF")
    assert package.read("tools/win-x64/mapper.exe").startswith(b"MZ")
    assert not any(name.endswith(".rs") for name in package.namelist())

with tempfile.TemporaryDirectory(prefix="mapping consumer ") as folder:
    root = Path(folder)
    env = os.environ.copy()
    env["NUGET_PACKAGES"] = str(root / "packages")
    env["PATH"] = os.pathsep.join(p for p in env["PATH"].split(os.pathsep)
                                  if not shutil.which("rustc.exe" if os.name == "nt" else "rustc", path=p))
    assert not shutil.which("rustc.exe" if os.name == "nt" else "rustc", path=env["PATH"])

    def dotnet(*args, invalid=False):
        result = subprocess.run(["dotnet", *args], cwd=root, env=env,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        print(result.stdout)
        if invalid:
            assert result.returncode and "HOLOS001" in result.stdout
        else:
            result.check_returncode()

    (root / "Consumer.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
      <ItemGroup><PackageReference Include="Holos.Mapping" Version="{version}" /></ItemGroup>
    </Project>""")
    (root / "Program.cs").write_text("""
    var target = Demo.MapTest.Map(new Demo.Item { Id = 42 });
    if (target.Id != 42 || Demo.Other.Map(target).Id != 42) throw new System.Exception();
    namespace Demo { public class Item { public int Id { get; set; } public int Value { get; set; } } }
    """)
    source = root / "Test.holosmap.yml"
    other = root / "Más mapas" / "Other.holosmap"
    other.parent.mkdir()
    other.write_text("Demo.Other Demo.Item -> Demo.Item\nId\n")
    source.write_text("mapper: Demo.MapTest\nfrom: Demo.Item\nto: Demo.Item\nmembers:\n  - Id\n")
    from xml.sax.saxutils import quoteattr
    (root / "NuGet.Config").write_text(
        "<configuration><packageSources><clear/>"
        f"<add key=\"local\" value={quoteattr(str(feed))}/>"
        "<add key=\"nuget\" value=\"https://api.nuget.org/v3/index.json\"/>"
        "</packageSources></configuration>"
    )
    dotnet("restore", "--configfile", str(root / "NuGet.Config"))
    dotnet("run", "--no-restore")
    output = next((root / "obj").rglob("Test.holosmap.g.cs"))
    sibling = next((root / "obj").rglob("Other.g.cs"))
    manifest = output.parent / "maps.rsp"
    assert len(manifest.read_text(encoding="utf-8-sig").splitlines()) == 2
    unchanged = sibling.stat().st_mtime_ns
    before = output.stat().st_mtime_ns
    dotnet("build", "--no-restore")
    assert output.stat().st_mtime_ns == before
    source.write_text(source.read_text() + "  - Value\n")
    dotnet("build", "--no-restore")
    assert "source.Value" in output.read_text()
    assert sibling.stat().st_mtime_ns == unchanged
    assert len(manifest.read_text(encoding="utf-8-sig").splitlines()) == 1
    output.unlink()
    dotnet("build", "--no-restore")
    assert output.exists() and sibling.stat().st_mtime_ns == unchanged
    source.write_text("invalid: true\n")
    dotnet("build", "--no-restore", invalid=True)
