"""Run with Windows x64 CPython 3.12.x and pypdf 6.21.4 already installed.
The target must be new. Only whitelisted files go into the runtime.
"""
from pathlib import Path
from importlib import metadata
import hashlib
import shutil
import struct
import sys
import zipfile

here = Path(__file__).resolve().parent
dest = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else here.parent / 'build' / 'portable'
out = dest / 'runtime'
if out.exists() or out.is_symlink() or (dest / 'AsterPlot-Demo.dxf').exists():
    raise SystemExit('Use a portable folder without a runtime or demo.')
if sys.platform != 'win32' or struct.calcsize('P') != 8 or sys.version_info[:2] != (3,12):
    raise SystemExit('Require Windows x64 CPython 3.12.x')
home = Path(sys.base_prefix)
lib = home / 'Lib'
dist = metadata.distribution('pypdf')
if dist.version != '6.21.4':
    raise SystemExit('Install pypdf==6.21.4 in the active Python environment.')
site = Path(dist.locate_file(''))
pdf = site / 'pypdf'
license_file = next((Path(dist.locate_file(f)) for f in (dist.files or ())
                     if '.dist-info/' in f.as_posix() and f.name.upper() in ('LICENSE','LICENSE.TXT')),None)
if not license_file or not license_file.is_file() or not (home/'LICENSE.txt').is_file():
    raise SystemExit('Missing license files for Python or pypdf.')
sources = """
__future__ _collections_abc _pydecimal _weakrefset _strptime abc ast base64 bisect codecs
contextlib contextvars copy copyreg dataclasses datetime decimal dis enum fnmatch
functools genericpath hashlib heapq hmac inspect io ipaddress keyword linecache locale
ntpath numbers opcode operator os pathlib posixpath random reprlib secrets shutil signal
stat string stringprep struct subprocess tempfile textwrap threading token tokenize
traceback types typing uuid warnings weakref zipimport
importlib/__init__ importlib/_abc importlib/_bootstrap importlib/_bootstrap_external
importlib/machinery importlib/util logging/__init__ urllib/__init__ urllib/parse
xml/__init__ xml/dom/NodeFilter xml/dom/__init__ xml/dom/domreg xml/dom/expatbuilder
xml/dom/minicompat xml/dom/minidom xml/dom/xmlbuilder xml/parsers/__init__ xml/parsers/expat
""".split()
items = {s+'.py': lib / (s+'.py') for s in sources}
for d in ('encodings', 'collections', 'json', 're'):
    for f in (lib / d).glob('*.py'):
        items[f.relative_to(lib).as_posix()] = f
for f in pdf.rglob('*.py'):
    items[f.relative_to(site).as_posix()] = f
dest.mkdir(parents=True,exist_ok=True)
out.mkdir()
(out/'DLLs').mkdir()
(out/'licenses').mkdir()
for name in ('python.exe','python312.dll','DLLs/pyexpat.pyd','DLLs/unicodedata.pyd'):
    shutil.copyfile(home / name, out / name)
shutil.copyfile(home / 'LICENSE.txt',out / 'licenses/CPython.txt')
shutil.copyfile(license_file,out / 'licenses/pypdf.txt')
for lic in ['Expat.txt','Unicode.txt','zlib.txt']:
    shutil.copyfile(here/'notices'/lic,out/'licenses'/lic)
(out/'python312._pth').write_text('python312.zip\nDLLs\n', encoding='ascii')
with zipfile.ZipFile(out/'python312.zip','x',zipfile.ZIP_DEFLATED,compresslevel=9) as z:
    for name,path in sorted(items.items()):
        z.writestr(zipfile.ZipInfo(name),path.read_bytes(),compress_type=zipfile.ZIP_DEFLATED,compresslevel=9)
(out/'NOTICE.txt').write_text(f"""AsterPlot | Offline PDF merge runtime for Windows x64

CPython {sys.version.split()[0]} (Python Software Foundation and contributors)
https://www.python.org/  |  licenses/CPython.txt
This is a reduced distribution. The Windows interpreter, its core DLL
and two extension modules are unchanged. Selected standard library
sources and the pypdf package are stored unchanged in python312.zip.
The search path is isolated using python312._pth. Other modules,
tools, documentation, optional dependencies and environment-specific
data are omitted. Microsoft Visual C++ runtime DLLs are not bundled.
Observe the additional conditions for the Windows binary build in
licenses/CPython.txt. Use only on Microsoft Windows.

pypdf 6.21.4 (Mathieu Fenniak and contributors)
https://pypdf.readthedocs.io/  |  BSD-3-Clause  |  licenses/pypdf.txt

Components of Python include the Expat XML parser, Unicode data and zlib.
See licenses/Expat.txt, licenses/Unicode.txt and licenses/zlib.txt.

仅供本工具离线合并 PDF。整份 runtime 目录及其许可证文件请一并保留。
需要 64 位 Windows 环境及系统提供的 Visual C++ 运行库。
本精简包只保留合并功能需要的 Python 模块。未修改解释器及所选源码。
""",encoding='utf-8-sig')
with (out / 'NOTICE.txt').open('a', encoding='utf-8') as notice:
    notice.write('\nAsterPlot\n\n' + (here.parent / 'LICENSE').read_text(encoding='utf-8'))
with zipfile.ZipFile(out/'python312.zip') as z:
    assert z.testzip() is None and all(s.endswith('.py') for s in z.namelist())
demo = here.parent / 'examples' / 'AsterPlot-Demo.dxf'
with (dest / demo.name).open('xb') as target:
    target.write(demo.read_bytes())
print(len(items),'source files, bytes',sum(x.stat().st_size for x in out.rglob('*') if x.is_file()))
for path in sorted(out.rglob('*')):
    if path.is_file():
        print(hashlib.sha256(path.read_bytes()).hexdigest(),path.relative_to(out))
