from pathlib import Path
import csv,subprocess,sys,tempfile
jar=Path(sys.argv[1]).resolve()
root=Path(__file__).resolve().parent.parent
macro=next((root/'mac/Resources').glob('ImageJ-*.ijm'))
hotkey=(root/'mac/Resources/LabArchive-ImageJ-Shortcut.ijm').read_text()
assert hotkey.split('\n',1)[1].rsplit('}',1)[0]==macro.read_text()
with tempfile.TemporaryDirectory(prefix='lab-measurement-spool-') as t:
 p=Path(t)
 a=p/'实验 甲'; b=p/'实验 乙'
 box=p/'私有暂存'
 for d in [a,b,box]:d.mkdir()
 for d,pix in [(a,95),(b,5)]:
  (d/'同名.pgm').write_text('P2\n2 2\n255\n'+' '.join([str(pix)]*4)+'\n')
 cmd=['java','-Djava.awt.headless=true','-cp',str(jar),str(root/'qa/CloudImageJ.java'),str(macro),'FULL','同名-1.pgm',str(a/'同名.pgm'),str(b/'同名.pgm')]
 bad=subprocess.run(cmd+['-'],capture_output=True,text=True,timeout=25)
 assert bad.returncode!=0 and 'Start this image from Lab Archive' in bad.stdout
 wrong=cmd.copy()
 wrong[wrong.index('FULL')]='WRONG_IMAGE'
 no=subprocess.run(wrong+[str(box)],capture_output=True,text=True,timeout=25)
 assert no.returncode!=0 and 'not the image originally opened' in no.stdout
 redirected=cmd.copy()
 redirected[redirected.index('FULL')]='REDIRECTED_FILE'
 held=subprocess.run(redirected+[str(box)],capture_output=True,text=True,timeout=25)
 assert held.returncode!=0 and 'different saved file' in held.stdout,held.stdout+held.stderr
 print('PASS actual ImageJ refuses a same-window image moved to a different path with the same filename')
 assert not list(box.glob('*.csv'))
 for i in range(2):
  ok=subprocess.run(cmd+[str(box)],capture_output=True,text=True,timeout=25)
  assert ok.returncode==0 and 'Queued:' in ok.stdout and 'RESULTS_UNCHANGED=2.5' in ok.stdout,ok.stdout+ok.stderr
 queue=list(box.glob('measurement-*.csv'))
 assert len(queue)==2 and not list(box.glob('*.part')) and not list(a.glob('*.csv')) and not list(b.glob('*.csv'))
 for v in queue:
  with v.open() as f: row=next(csv.DictReader(f))
  assert row['Mean']=='95' and row['Image']=='同名.pgm'
 print('PASS: original ImageJ only writes complete, unique CSV to bound spool; unbound and wrong-window cases fail closed')

 calibrated=cmd.copy()
 calibrated[calibrated.index('FULL')]='CALIBRATED_ROI'
 measured=subprocess.run(calibrated+[str(box)],capture_output=True,text=True,timeout=25)
 assert measured.returncode==0,measured.stdout+measured.stderr
 new=set(box.glob('measurement-*.csv'))-set(queue)
 assert len(new)==1
 with next(iter(new)).open(encoding='utf-8') as f: roi=next(csv.DictReader(f))
 assert roi['Scope']=='area-roi' and float(roi['Area'])==1.5 and roi['LengthUnit'] in ('um','µm') and float(roi['Mean'])==95,roi
 line=cmd.copy()
 line[line.index('FULL')]='LINE'
 before=set(box.iterdir())
 rejected=subprocess.run(line+[str(box)],capture_output=True,text=True,timeout=25)
 assert rejected.returncode!=0 and 'Select an area ROI' in rejected.stdout,rejected.stdout+rejected.stderr
 assert set(box.iterdir())==before
 print('PASS: real ImageJ calibrated 1-pixel area is 1.5 square micrometres; a line is refused without output')

 hyperstack=cmd.copy()
 hyperstack[hyperstack.index('FULL')]='HYPERSTACK'
 measured=subprocess.run(hyperstack+[str(box)],capture_output=True,text=True,timeout=25)
 assert measured.returncode==0 and 'RESULTS_UNCHANGED=2.5' in measured.stdout,measured.stdout+measured.stderr
 new=set(box.iterdir())-before
 assert len(new)==1 and next(iter(new)).suffix=='.csv'
 with next(iter(new)).open(encoding='utf-8') as f: slab=next(csv.DictReader(f))
 assert (slab['Scope'],int(slab['Channel']),int(slab['Slice']),int(slab['Frame']))==('whole-plane',2,1,2),slab
 assert [float(slab[k]) for k in ('Area','Mean','Min','Max','StdDev')]==[4,60,60,60,0],slab
 print('PASS: real ImageJ 2x2x2 hyperstack selected C=2 Z=1 T=2; plane mean 60, no leakage from other 7 planes')
