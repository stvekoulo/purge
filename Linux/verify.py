"""Check metadata and actual executable bytes, without extracting files on the host."""
import hashlib
import io
from pathlib import Path
import subprocess
import sys
import tarfile
import xml.etree.ElementTree as ET

import appimage


def read_version() -> str:
    tree = ET.parse(Path("Linux/Purge.Linux.csproj"))
    node = tree.find(".//Version")
    assert node is not None and node.text, "Missing <Version> in Linux/Purge.Linux.csproj"
    return node.text.strip()


version = sys.argv[1] if len(sys.argv) > 1 else read_version()
folder = Path(sys.argv[2]) if len(sys.argv) > 2 else Path(f"artifacts/linux-{version}")
sums = (folder / "SHA256SUMS.txt").read_text(encoding="ascii").splitlines()
assert len(sums) == 8, f"Expected 8 entries in SHA256SUMS.txt, got {len(sums)}"

for line in sums:
    expected, name = line.split("  ")
    assert f"Purge-{version}-linux-" in name, f"Unexpected version in {name}"
    package = folder / name
    with package.open("rb") as source:
        assert hashlib.file_digest(source, "sha256").hexdigest() == expected, name
    arch = "arm64" if "arm64" in name else "x64"
    root = Path("artifacts/purge-linux-" + arch)
    original = (root / "Purge.Linux").read_bytes()
    assert original[:4] == b"\x7fELF"
    assert int.from_bytes(original[18:20], "little") == (183 if arch == "arm64" else 62)

    if name.endswith(".AppImage"):
        appimage.check(package, arch, version, original)
    elif name.endswith(".tar.gz"):
        with tarfile.open(package) as t:
            app = t.getmember("purge-linux/Purge.Linux")
            assert app.mode == 0o755 and t.extractfile(app).read() == original
    else:
        def extract(member: str) -> bytes:
            return subprocess.check_output(["tar", "-xOf", str(package), member])

        if name.endswith(".deb"):
            with tarfile.open(fileobj=io.BytesIO(extract("control.tar.gz"))) as tar:
                meta = tar.extractfile(next(x for x in tar if x.name.lstrip("./") == "control")).read().decode()
                assert "Architecture: " + ("arm64" if arch == "arm64" else "amd64") in meta
                deb_version = version.replace("-", "~", 1)
                assert f"Version: {deb_version}" in meta or f"Version: {version}" in meta
            with tarfile.open(fileobj=io.BytesIO(extract("data.tar.gz"))) as tar:
                members = {x.name.lstrip("./"): x for x in tar}
                app = members["opt/purge-linux/Purge.Linux"]
                assert app.mode & 0o777 == 0o755 and tar.extractfile(app).read() == original
                desktop = tar.extractfile(members["usr/share/applications/purge-linux.desktop"]).read()
        else:
            listing = subprocess.check_output(["tar", "-tvf", str(package)]).decode(errors="replace")
            assert any(x.startswith("-rwxr-xr-x") and x.endswith("/opt/purge-linux/Purge.Linux") for x in listing.splitlines())
            assert extract("./opt/purge-linux/Purge.Linux") == original
            desktop = extract("./usr/share/applications/purge-linux.desktop")
        assert b"\nExec=/opt/purge-linux/Purge.Linux\n" in desktop and b"\r" not in desktop, "launcher line endings"
    print("PASS", name)
