"""Package self-contained Linux publish directories. Run from the repository root."""
import hashlib
import json
from pathlib import Path
import shutil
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
out = Path(sys.argv[2]) if len(sys.argv) > 2 else Path(f"artifacts/linux-{version}")
out.mkdir(exist_ok=True, parents=True)
nfpm = shutil.which("nfpm") or "artifacts/nfpm/nfpm.exe"
assert Path(nfpm).is_file() or shutil.which(nfpm), f"nFPM not found: {nfpm}"

packages = []
for arch, cpu, machine in [("x64", "amd64", 62), ("arm64", "arm64", 183)]:
    root = Path("artifacts/purge-linux-" + arch)
    base = out / f"Purge-{version}-linux-{arch}"
    entries, files = [], []
    for name in [
        "Purge.Linux",
        "Purge.Linux.dll",
        "libSkiaSharp.so",
        "libHarfBuzzSharp.so",
        "libcoreclr.so",
        "Avalonia.X11.dll",
        "LICENSE",
        "Onest-OFL.txt",
    ]:
        assert (root / name).is_file(), f"Missing {root / name}"

    with tarfile.open(str(base) + ".tar.gz", "w:gz", compresslevel=4) as archive:
        for src in sorted(root.rglob("*")):
            if not src.is_file() or src.suffix == ".pdb":
                continue
            name = src.relative_to(root).as_posix()
            if src.suffix == ".so" or name == "Purge.Linux":
                with src.open("rb") as stream:
                    header = stream.read(20)
                assert header[:4] == b"\x7fELF" and int.from_bytes(header[18:20], "little") == machine, name
            mode = 0o755 if name in ["Purge.Linux", "createdump"] else 0o644
            entries.append(dict(src=src.as_posix(), dst="/opt/purge-linux/" + name, file_info=dict(mode=mode)))
            files.append((src, name, mode))
            info = archive.gettarinfo(str(src), "purge-linux/" + name)
            info.mode = mode
            with src.open("rb") as stream:
                archive.addfile(info, stream)
    packages.append(Path(str(base) + ".tar.gz"))
    target = Path(str(base) + ".AppImage")
    appimage.build(target, arch, version, files)
    packages.append(target)

    entries.extend([
        dict(src="Assets/AppIcon.png", dst="/usr/share/pixmaps/purge-linux.png", file_info=dict(mode=420)),
        dict(src="Linux/purge-linux.desktop", dst="/usr/share/applications/purge-linux.desktop", file_info=dict(mode=420)),
    ])
    for fmt in ["deb", "rpm"]:
        dependencies = (
            ["libx11-6", "libice6", "libsm6", "libfontconfig1", "libglib2.0-bin", "libstdc++6", "libxrandr2", "libxi6", "libxext6", "libxcursor1",
             "libicu78 | libicu77 | libicu76 | libicu74 | libicu72 | libicu70 | libicu67 | libicu66"]
            if fmt == "deb"
            else ["libX11", "libICE", "libSM", "fontconfig", "glib2", "libstdc++", "libXrandr", "libXi", "libXext", "libXcursor", "libicu"]
        )
        spec = dict(
            name="purge-linux",
            arch=cpu,
            platform="linux",
            version=version,
            maintainer="Steven Koulo <stvekoulo@users.noreply.github.com>",
            description="Purge desktop storage inspector for Linux (preview)",
            homepage="https://github.com/stvekoulo/purge",
            license="MIT",
            depends=dependencies,
            contents=entries,
            rpm=dict(compression="gzip"),
            deb=dict(compression="gzip"),
        )
        config = Path("artifacts") / f"nfpm-{cpu}.yaml"
        config.write_text(json.dumps(spec), encoding="utf8")
        target = Path(str(base) + "." + fmt)
        subprocess.run([nfpm, "package", "-f", str(config), "-p", fmt, "-t", str(target)], check=True)
        packages.append(target)

with (out / "SHA256SUMS.txt").open("w", encoding="ascii", newline="\n") as sums:
    for target in packages:
        with target.open("rb") as f:
            print(hashlib.file_digest(f, "sha256").hexdigest(), target.name, sep="  ", file=sums)

print(f"Packaged {len(packages)} Linux archives for {version} in {out}")
