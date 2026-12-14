"""Check metadata and actual executable bytes, without extracting files on the host."""
import hashlib
from pathlib import Path
import subprocess
import tarfile
import io

folder = Path("artifacts/linux-preview2")
sums = (folder/"SHA256SUMS.txt").read_text().splitlines()
assert len(sums) == 6
for line in sums:
    expected, name = line.split("  ")
    package = folder/name
    with package.open('rb') as source:
        assert hashlib.file_digest(source,"sha256").hexdigest() == expected
    arch = "arm64" if "arm64" in name else "x64"
    root = Path("artifacts/purge-linux-"+arch)
    original = (root/"Purge.Linux").read_bytes()
    assert original[:4] == b"\x7fELF"
    assert int.from_bytes(original[18:20],"little") == (183 if arch=="arm64" else 62)
    if name.endswith(".tar.gz"):
        with tarfile.open(package) as t:
            app = t.getmember("purge-linux/Purge.Linux")
            assert app.mode == 0o755 and t.extractfile(app).read() == original
    else:
        def extract(member):
            return subprocess.check_output(["tar","-xOf",str(package),member])
        if name.endswith(".deb"):
            with tarfile.open(fileobj=io.BytesIO(extract("control.tar.gz"))) as tar:
                meta = tar.extractfile(next(x for x in tar if x.name.lstrip("./")=="control")).read().decode()
                assert "Architecture: "+("arm64" if arch=="arm64" else "amd64") in meta
            with tarfile.open(fileobj=io.BytesIO(extract("data.tar.gz"))) as tar:
                members = {x.name.lstrip("./"):x for x in tar}
                app = members["opt/purge-linux/Purge.Linux"]
                assert app.mode & 0o777 == 0o755 and tar.extractfile(app).read() == original
                desktop = tar.extractfile(members["usr/share/applications/purge-linux.desktop"]).read()
        else:
            listing = subprocess.check_output(["tar","-tvf",str(package)]).decode(errors="replace")
            assert any(x.startswith("-rwxr-xr-x") and x.endswith("/opt/purge-linux/Purge.Linux") for x in listing.splitlines())
            assert extract("./opt/purge-linux/Purge.Linux") == original
            desktop = extract("./usr/share/applications/purge-linux.desktop")
        assert b"Exec=/opt/purge-linux/Purge.Linux" in desktop
    print("PASS", name)
