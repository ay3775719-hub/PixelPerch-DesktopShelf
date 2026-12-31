"""Build the portable ZIP from two already built x64 executables. Never collect runtime data."""
import hashlib
import sys
import zipfile
from pathlib import Path

repo = Path(__file__).resolve().parent
if len(sys.argv) != 4:
    sys.exit('Usage: python package.py DesktopShelf.exe pixelperch.exe output.zip')
shelf, dock, out = map(Path, sys.argv[1:])
files = {
    '检查更新.exe': shelf.with_name('检查更新.exe'),
    '版本.txt': repo / 'portable/版本.txt',
    'DesktopShelf/DesktopShelf.exe': shelf,
    'DesktopShelf/分类.txt': repo / 'portable/分类.txt',
    'PixelPerch-check/portable/PixelPerch/pixelperch.exe': dock,
    'PixelPerch-check/portable/PixelPerch/data/config.toml': repo / 'portable/config.toml',
    '桌面模式切换.cmd': repo / 'portable/桌面模式切换.cmd',
    '恢复原桌面.cmd': repo / 'portable/恢复原桌面.cmd',
    '先读我.txt': repo / 'portable/先读我.txt',
    'LICENSE-PixelPerch.txt': repo / 'LICENSE-PixelPerch.txt',
}
with zipfile.ZipFile(out, 'x', compression=zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for name, path in files.items():
        z.write(path, 'PixelPerch-DesktopShelf/' + name)
digest = hashlib.sha256(out.read_bytes()).hexdigest()
out.with_suffix('.zip.sha256').write_text(digest+'  '+out.name+'\n', encoding='ascii')
print(out.name, out.stat().st_size, digest)
