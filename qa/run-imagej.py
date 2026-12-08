"""Run actual ImageJ macros against isolated data; guard against false zero exits."""
from pathlib import Path
import argparse,csv,hashlib,json,subprocess,tempfile
import contextlib
p=argparse.ArgumentParser()
p.add_argument('--jar',type=Path,required=True)
p.add_argument('--baseline',type=Path,required=True)
p.add_argument('--patched',type=Path,required=True)
p.add_argument('--out',type=Path,required=True)
a=p.parse_args()
a.out.mkdir(parents=True,exist_ok=True)
assert not list(a.out.iterdir()), "use an empty output directory"
root=a.out.resolve()
classes=Path(__file__).with_name('CloudImageJ.java').resolve()
A=root/'WFS1'/'WB'/'实验 甲';B=root/'GCNT3'/'qPCR'/'实验 乙'
name='同名,图.pgm'
for d,v in [(A,[12,20,28,36]),(B,[95,95,95,95])]:
 d.mkdir(parents=True)
 (d/name).write_text('P2\n2 2\n255\n'+' '.join(map(str,v))+'\n')
 protected=d/'既有结果.csv';protected.write_text('Mean\n2.5\n')
def h(p):return hashlib.sha256(p.read_bytes()).hexdigest()
sources={d/name:h(d/name) for d in [A,B]}
results={d/'既有结果.csv':h(d/'既有结果.csv') for d in [A,B]}
checks=[]
def req(cond, why):
 if not cond:raise AssertionError(why)
def run(label,macro,d,mode,title,expected=None, f=None):
 src=f or d/name
 before={x:h(x) for x in root.rglob('*.csv')}
 other=(A if d==B else B)/name
 cmd=['java','-Djava.awt.headless=true','-Dfile.encoding=UTF-8','-cp',str(a.jar.resolve()),str(classes),str(macro.resolve()),mode,title,str(src),str(other)]
 rr=subprocess.run(cmd,capture_output=True,text=True,timeout=25)
 (root/(label+'.txt')).write_text(f'Exit={rr.returncode}\n'+rr.stdout+rr.stderr)
 after={x:h(x) for x in root.rglob('*.csv')}
 req(all(after.get(x)==v for x,v in before.items()),label+': existing result changed')
 req('RESULTS_UNCHANGED=2.5' in rr.stdout, label+': old Results not retained')
 added=list(after.keys()-before.keys())
 if expected is None:
  req(not added and 'Saved:' not in rr.stdout and 'Macro canceled' in rr.stderr,label+': expected a deliberate macro refusal')
  status='expected-refusal'
 else:
  req(rr.returncode==0 and 'Saved:' in rr.stdout and len(added)==1 and added[0].parent==d,label+': no/incorrect result path')
  with added[0].open(newline='',encoding='utf-8') as m: rows=list(csv.DictReader(m))
  req(len(rows)==1,label+': unexpected rows')
  row=rows[0]
  req(row['Image']==src.name and row['Scope']==expected[0] and float(row['Area'])==expected[1] and float(row['Mean'])==expected[2],label+': '+str(row))
  status='pass'
 checks.append(dict(case=label,status=status,output=[str(x.relative_to(root)) for x in added]))
# The legacy macro rejects a valid saved image when a second window supplies a new title.
run('01-baseline-title-renamed',a.baseline,B,'FULL','同名,图-1.pgm')
run('02-patch-title-renamed',a.patched,B,'FULL','同名,图-1.pgm',('whole-plane',4,95))
run('03-patch-ROI-A',a.patched,A,'ROI','-',('area-roi',1,12))
run('04-patch-ROI-repeat-A',a.patched,A,'ROI','-',('area-roi',1,12))
run('05-patch-full-A',a.patched,A,'FULL','-',('whole-plane',4,24))
run('06-patch-line-rejected',a.patched,A,'LINE','-')
missing=B/'待移除.pgm'
missing.write_bytes((B/name).read_bytes())
run('07-patch-missing-source-rejected',a.patched,B,'MISSING','-',f=missing)
req(all(h(f)==v for f,v in {**sources,**results}.items()),'original input/output changed')
(root/'results.json').write_text(json.dumps(checks,ensure_ascii=False,indent=2)+'\n')
print((root/'results.json').read_text(),end='')
