"""Run with unmodified CPython 3.12, no third-party packages needed."""
from pathlib import Path
import subprocess, tempfile, os, shutil

import sys
here = Path(sys.argv[1]).resolve() if len(sys.argv)>1 else Path(__file__).resolve().parents[1]/'build'/'portable'
probe = r"""
import base64, json, logging, os, sys, tempfile, zlib
from pathlib import Path
from pypdf import __version__, PdfWriter, PdfReader
from pypdf.generic import DecodedStreamObject, NameObject
from xml.dom.minidom import parseString
base = Path(sys.executable).parent
assert sys.path == [str(base/'python312.zip'), str(base/'DLLs')], sys.path
assert sys.flags.no_site and sys.flags.isolated and sys.flags.ignore_environment
assert __version__ == '6.21.4' and 'site' not in sys.modules
assert parseString(b'<test>ok</test>').documentElement.firstChild.data == 'ok'
assert base64.b64decode(base64.b64encode('测试'.encode())).decode() == '测试'
assert '图纸'.encode('gbk').decode('gbk') == '图纸'
sizes = [(420,297),(297,420),(841,594),(1190,841)]
names = ['总图 01','② 竖图','A1 平面','A0 详图']
sources,streams=[],[]
for i,(width,height) in enumerate(sizes):
    doc=PdfWriter()
    page=doc.add_blank_page(width=width,height=height)
    cmd=f'q {i+1} w 0 0 m {width} {height} l S Q'.encode('ascii')
    streams.append(cmd)
    stream=DecodedStreamObject()
    stream.set_data(cmd)
    page[NameObject('/Contents')]=doc._add_object(stream.flate_encode())
    target=Path(names[i]+'.pdf')
    with target.open('xb') as f:
        doc.write(f)
    doc.close()
    sources.append(target)
out=PdfWriter()
for i,source in enumerate(sources):
    incoming=PdfReader(source)
    out.append(incoming,import_outline=False)
    out.add_outline_item(names[i],i)
    incoming.close()
with tempfile.NamedTemporaryFile(dir='.',delete=False) as f:
    out.write(f)
out.close()
file=Path('合并 图册（最终）.pdf')
os.rename(f.name,file)
verify=PdfReader(file)
assert [(int(p.mediabox.width),int(p.mediabox.height)) for p in verify.pages]==sizes
assert [p.get_contents().get_data() for p in verify.pages]==streams
assert [item.title for item in verify.outline]==names
assert [verify.get_destination_page_number(item) for item in verify.outline]==list(range(4))
verify.close()
for mod in tuple(sys.modules.values()):
    if getattr(mod,'__file__',None) not in (None,'<stdin>'):
        assert Path(mod.__file__).is_relative_to(base), mod.__file__
print('OK isolated x64 interpreter, Chinese paths, 4 SVG-free vector pages, paper sizes, streams and bookmarks')
"""
with tempfile.TemporaryDirectory(dir=here,prefix='绿色 合并测试 ') as test:
    test=Path(test)
    rt=shutil.copytree(here/'runtime',test/'运行 组件')
    (test/'pypdf.py').write_text('raise RuntimeError("Not isolated!")',encoding='ascii')
    env=dict(os.environ,PYTHONPATH=str(test),PYTHONHOME=str(test),PATH=str(Path(os.environ['SYSTEMROOT'])/'System32'))
    subprocess.run([rt/'python.exe','-I','-B','-X','utf8','-'],cwd=test,check=True,env=env,
                   input=probe.encode('utf8'),timeout=60)
    assert not list(rt.rglob('*.pyc'))
