"""Build and read AppImages without Linux: official runtime + squashfs image.

An AppImage is the type 2 runtime (a static ELF) followed by a squashfs of the
application. Both tools are downloaded once, then checked against these hashes.
"""
import hashlib
import io
from pathlib import Path
import shutil
import subprocess
import urllib.request
import zipfile

TOOLS = Path("artifacts/appimage")
RUNTIME_URL = "https://github.com/AppImage/type2-runtime/releases/download/20251108/"
RUNTIMES = {
    "x64": ("runtime-x86_64", "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d"),
    "arm64": ("runtime-aarch64", "00cbdfcf917cc6c0ff6d3347d59e0ca1f7f45a6df1a428a0d6d8a78664d87444"),
}
SQUASHFS = "squashfs-tools-ng-1.3.2-mingw64"
SQUASHFS_URL = "https://infraroot.at/pub/squashfs/windows/"
SQUASHFS_SHA = "891b1ed46dd856d05e429b01de2c7d86175a4c22478b5a6770f94b9c2100d0f6"


def fetch(url: str, name: str, sha256: str) -> bytes:
    path = TOOLS / name
    if not path.is_file():
        TOOLS.mkdir(parents=True, exist_ok=True)
        with urllib.request.urlopen(url + name, timeout=60) as response:
            path.write_bytes(response.read())
    data = path.read_bytes()
    assert hashlib.sha256(data).hexdigest() == sha256, f"Unexpected content in {path}: delete it and retry"
    return data


def tool(name: str) -> str:
    """gensquashfs / rdsquashfs from PATH (Linux), or the author's Windows build."""
    if found := shutil.which(name):
        return found
    exe = TOOLS / SQUASHFS / "bin" / f"{name}.exe"
    if not exe.is_file():
        data = fetch(SQUASHFS_URL, SQUASHFS + ".zip", SQUASHFS_SHA)
        zipfile.ZipFile(io.BytesIO(data)).extractall(TOOLS)
    return str(exe)


def build(target: Path, arch: str, version: str, files: list[tuple[Path, str, int]]) -> None:
    """files: (source relative to the repository, path relative to the application folder, mode)."""
    work = TOOLS / f"build-{arch}"
    work.mkdir(parents=True, exist_ok=True)
    desktop = Path("Linux/purge-linux.desktop").read_text(encoding="utf8")
    assert "Exec=/opt/purge-linux/Purge.Linux\n" in desktop
    desktop = desktop.replace("Exec=/opt/purge-linux/Purge.Linux\n", "Exec=Purge.Linux\n")
    (work / "purge-linux.desktop").write_text(
        desktop.rstrip("\n") + f"\nX-AppImage-Version={version}\n", encoding="utf8", newline="\n")

    def entry(source: Path, inside: str, mode: int) -> str:
        # gensquashfs reads the source as the rest of the line: no quotes around it.
        return f'file "{inside}" {mode:04o} 0 0 {source.as_posix()}'

    lines = [
        # .NET resolves the link, so the application finds its libraries in usr/bin.
        "slink /AppRun 0777 0 0 usr/bin/Purge.Linux",
        "slink /.DirIcon 0777 0 0 purge-linux.png",
        entry(work / "purge-linux.desktop", "/purge-linux.desktop", 0o644),
        entry(Path("Assets/AppIcon.png"), "/purge-linux.png", 0o644),
        *(entry(source, "/usr/bin/" + name, mode) for source, name, mode in files),
    ]
    (work / "files.txt").write_text("\n".join(lines) + "\n", encoding="utf8", newline="\n")
    image = work / "app.squashfs"
    subprocess.run([tool("gensquashfs"), "-q", "-f", "-c", "zstd", "-D", ".", "-F", str(work / "files.txt"), str(image)], check=True)
    name, sha256 = RUNTIMES[arch]
    target.write_bytes(fetch(RUNTIME_URL, name, sha256) + image.read_bytes())
    image.unlink()


def check(target: Path, arch: str, version: str, original: bytes) -> None:
    name, sha256 = RUNTIMES[arch]
    runtime = fetch(RUNTIME_URL, name, sha256)
    data = target.read_bytes()
    assert data.startswith(runtime) and runtime[8:11] == b"AI\x02", "AppImage runtime"
    # The runtime looks for the image right after its own section headers.
    sections = int.from_bytes(runtime[40:48], "little") + int.from_bytes(runtime[58:60], "little") * int.from_bytes(runtime[60:62], "little")
    assert sections == len(runtime) and data[len(runtime):][:4] == b"hsqs", "squashfs offset"
    image = TOOLS / f"check-{arch}.squashfs"
    image.write_bytes(data[len(runtime):])
    try:
        def read(*args: str) -> bytes:
            return subprocess.check_output([tool("rdsquashfs"), *args, str(image)])

        listing = read("-d").decode().splitlines()
        modes = {line.split()[1].strip('"').lstrip("/"): line.split() for line in listing if line.strip()}
        assert int(modes["usr/bin/Purge.Linux"][2], 8) & 0o777 == 0o755, "executable mode"
        assert modes["AppRun"][0] == "slink" and modes["AppRun"][-1] == "usr/bin/Purge.Linux", "AppRun"
        assert read("-c", "usr/bin/Purge.Linux") == original, "executable bytes"
        desktop = read("-c", "purge-linux.desktop").decode()
        assert "\nExec=Purge.Linux\n" in desktop and f"\nX-AppImage-Version={version}\n" in desktop, "desktop entry"
        assert read("-c", "purge-linux.png") == Path("Assets/AppIcon.png").read_bytes(), "icon"
    finally:
        image.unlink()
