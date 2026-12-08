"""Measure tiny synthetic PNG/TIFF samples with the production ImageJ macro."""
from pathlib import Path
import csv, struct, subprocess, sys, tempfile, zlib
root=Path(__file__).resolve().parent.parent
jar=Path(sys.argv[1]).resolve()
macro=next((root/'mac/Resources').glob('ImageJ-*.ijm'))
def png(out,pixels):
    def chunk(kind,data):
        return struct.pack('>I',len(data))+kind+data+struct.pack('>I',zlib.crc32(kind+data))
    ihdr=struct.pack('>IIBBBBB',2,2,8,0,0,0,0)
    data=bytes([0,*pixels[:2],0,*pixels[2:]])
    out.write_bytes(bytes.fromhex("89504e470d0a1a0a")+chunk(b'IHDR',ihdr)+chunk(b'IDAT',zlib.compress(data))+chunk(b'IEND',b''))
def tiff(out,pixels,floating=False):
    body=struct.pack('<4'+('f' if floating else 'H'),*pixels)
    fields=[(256,3,2),(257,3,2),(258,3,32 if floating else 16),(259,3,1),(262,3,1),
            (273,4,8+2+11*12+4),(277,3,1),(278,4,2),(279,4,len(body)),(284,3,1),(339,3,3 if floating else 1)]
    ifd=struct.pack('<H',len(fields))+b''.join(struct.pack('<HHII',k,t,1,v) for k,t,v in fields)+struct.pack('<I',0)
    out.write_bytes(b'II'+struct.pack('<HI',42,8)+ifd+body)
def invoke(src,spool):
    args=['java','-Djava.awt.headless=true','-cp',str(jar),str(root/'qa/CloudImageJ.java'),str(macro),
          'FULL','窗口名字与磁盘不同',str(src),str(src),str(spool)]
    return subprocess.run(args,capture_output=True,text=True,timeout=25)
def measure(src,spool):
    previous=set(spool.iterdir())
    done=invoke(src,spool)
    assert done.returncode==0 and "RESULTS_UNCHANGED=2.5" in done.stdout,done.stdout+done.stderr
    outputs=set(spool.iterdir())-previous
    assert len(outputs)==1 and next(iter(outputs)).suffix=='.csv',outputs
    with next(iter(outputs)).open(encoding='utf-8') as f: rows=list(csv.DictReader(f))
    assert len(rows)==1 and rows[0]['Image']==src.name,rows
    return [float(rows[0][k]) for k in ('Area','Mean','Min','Max')]
with tempfile.TemporaryDirectory() as t:
    base=Path(t);spool=base/'私有暂存';spool.mkdir(mode=0o700)
    src=base/'样本,第"2"张.png'
    png(src,[7,31,63,103])
    assert measure(src,spool)==[4,51,7,103]
    print("PASS original ImageJ preserves comma, quote, Unicode and exact saved name of nonuniform PNG")

    src=base/'16位合成图.tif'
    tiff(src,[0,256,1024,65535])
    assert measure(src,spool)==[4,16703.75,0,65535]
    print("PASS original ImageJ reads unsigned 16-bit TIFF without truncation or scaling")

    src=base/'全空观测.tif'
    tiff(src,[float('nan')]*4,floating=True)
    previous=set(spool.iterdir())
    done=invoke(src,spool)
    assert done.returncode!=0 and 'No finite statistics' in done.stdout,done.stdout+done.stderr
    assert set(spool.iterdir())==previous and "RESULTS_UNCHANGED=2.5" in done.stdout
    print("PASS real ImageJ rejects the entire all-NaN 32-bit TIFF before writing CSV or partial")
