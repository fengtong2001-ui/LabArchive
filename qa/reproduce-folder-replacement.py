"""Known failing release gate for ImageJ; never run on real experiment folders."""
from pathlib import Path
import sys,tempfile,subprocess,csv
jar,macro=map(lambda p:Path(p).resolve(),sys.argv[1:])
source=Path(__file__).resolve().with_name('CloudImageJ.java')
with tempfile.TemporaryDirectory(prefix="lab-archive-directory-replacement-") as td:
 d=Path(td)/'实验丙';d.mkdir()
 f=d/'图.pgm';f.write_text('P2\n2 2\n255\n95 95 95 95\n')
 r=subprocess.run(['java','-Djava.awt.headless=true','-cp',str(jar),str(source),str(macro),'REPLACED_PARENT','-',str(f)],capture_output=True,text=True,timeout=25)
 after=list(d.glob('*.csv'));old=list(d.with_name('原目录已移走').glob('*.csv'))
 if len(after)==1 and not old:
  with after[0].open() as st: mean=next(csv.DictReader(st))['Mean']
  assert mean=='95' and '5 5 5 5' in f.read_text() and 'Saved:' in r.stdout
  print('REPRODUCED: old image mean=95; replacement file pixels=5; CSV was incorrectly written into replacement directory.')
  print('Native manual archive has a separate directory identity gate; this concerns the ImageJ macro only.')
 else:
  print(r.stdout,r.stderr)
  raise RuntimeError("Expected failure signature was not reproduced")
