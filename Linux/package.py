"""Package self-contained publish directories. Run from the repository root."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tarfile

out = Path('artifacts/linux-preview2')
out.mkdir(exist_ok=True, parents=True)
nfpm = shutil.which('nfpm') or 'artifacts/nfpm/nfpm.exe'
version = '0.1.0-preview.2'
packages = []
for arch, cpu, machine in [('x64','amd64',62), ('arm64','arm64',183)]:
    root = Path('artifacts/purge-linux-' + arch)
    base = out / f'Purge-{version}-linux-{arch}'
    entries = []
    for name in ['Purge.Linux','Purge.Linux.dll','libSkiaSharp.so','libHarfBuzzSharp.so',
                 'libcoreclr.so','Avalonia.X11.dll','LICENSE','Onest-OFL.txt']:
        assert (root/name).is_file(), name
    with tarfile.open(str(base)+'.tar.gz', 'w:gz', compresslevel=4) as archive:
        for src in sorted(root.rglob('*')):
            if not src.is_file() or src.suffix == '.pdb':
                continue
            name = src.relative_to(root).as_posix()
            if src.suffix == '.so' or name == 'Purge.Linux':
                with src.open('rb') as stream:
                    header = stream.read(20)
                assert header[:4] == b'\x7fELF' and int.from_bytes(header[18:20],'little') == machine, name
            mode = 0o755 if name in ['Purge.Linux','createdump'] else 0o644
            entries.append(dict(src=src.as_posix(), dst='/opt/purge-linux/'+name,file_info=dict(mode=mode)))
            info = archive.gettarinfo(str(src), 'purge-linux/'+name)
            info.mode = mode
            with src.open('rb') as stream:
                archive.addfile(info,stream)
    packages.append(Path(str(base)+'.tar.gz'))
    entries.extend([
        dict(src='Assets/AppIcon.png',dst='/usr/share/pixmaps/purge-linux.png',file_info=dict(mode=420)),
        dict(src='Linux/purge-linux.desktop',dst='/usr/share/applications/purge-linux.desktop',file_info=dict(mode=420))
    ])
    for fmt in ['deb','rpm']:
        dependencies = (['libx11-6','libice6','libsm6','libfontconfig1','libglib2.0-bin','libstdc++6','libxrandr2','libxi6','libxext6','libxcursor1']
            if fmt=='deb' else ['libX11','libICE','libSM','fontconfig','glib2','libstdc++','libXrandr','libXi','libXext','libXcursor','libicu'])
        spec = dict(name='purge-linux',arch=cpu,platform='linux',version=version,
            maintainer='Steven Koulo <stvekoulo@users.noreply.github.com>',
            description='Purge desktop storage inspector for Linux (preview)',
            homepage='https://github.com/stvekoulo/purge',license='MIT',depends=dependencies,
            contents=entries, rpm=dict(compression='gzip'),deb=dict(compression='gzip'))
        config = Path('artifacts')/f'nfpm-{cpu}.yaml'
        config.write_text(json.dumps(spec),encoding='utf8')
        target = Path(str(base)+'.'+fmt)
        subprocess.run([nfpm,'package','-f',str(config),'-p',fmt,'-t',str(target)],check=True)
        packages.append(target)
with (out/'SHA256SUMS.txt').open('w',encoding='ascii', newline='\n') as sums:
    for target in packages:
        with target.open('rb') as f:
            print(hashlib.file_digest(f,'sha256').hexdigest(),target.name,sep='  ',file=sums)
