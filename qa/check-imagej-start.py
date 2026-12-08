from pathlib import Path
import csv, subprocess, sys, tempfile
root=Path(__file__).resolve().parent.parent
jar=Path(sys.argv[1]).resolve()
resource=root/'mac/Resources'
start=resource/'LabArchive-ImageJ-Start.ijm'
shortcut=resource/'LabArchive-ImageJ-Shortcut.ijm'
measure=next(resource.glob('ImageJ-*.ijm'))
def launch(actual,expected,spool):
    return subprocess.run(['java','-Djava.awt.headless=true','-cp',str(jar),str(root/'qa/CloudImageJStart.java'),
        str(start),str(shortcut),str(actual),str(expected),str(spool),str(measure)],
        capture_output=True,text=True,timeout=25)
with tempfile.TemporaryDirectory() as temp:
    p=Path(temp); session=p/'私有队列';session.mkdir(mode=0o700)
    src=p/'合成图片 甲.pgm'
    src.write_text('P2\n2 2\n255\n3 5 9 11\n')
    out=launch(src,src,session)
    assert out.returncode==0,out.stdout+out.stderr
    files=list(session.glob('*.csv'))
    assert len(files)==1
    with files[0].open(encoding='utf-8') as f: row=next(csv.DictReader(f))
    assert row["Image"]==src.name and [float(row[k]) for k in ('Area','Mean','Min','Max')]==[4,7,3,11],row
    print("PASS original ImageJ reads image and runs starter property bindings into real measurement macro; GUI open and shortcut registration are stubbed")

    other=p/'另一个实验';other.mkdir()
    misleading=other/src.name
    misleading.write_text('P2\n2 2\n255\n99 99 99 99\n')
    refused=launch(misleading,src,session)
    assert refused.returncode!=0 and 'Opened image does not match' in refused.stdout,refused.stdout+refused.stderr
    assert list(session.glob('*.csv'))==files
    print("PASS original ImageJ starter refuses the wrong loaded source with the same basename before setting properties")

    absent=p/'没有配置的暂存'
    failed=launch(src,src,absent)
    assert failed.returncode!=0 and 'Measurement inbox is unavailable' in failed.stdout,failed.stdout+failed.stderr
    assert not absent.exists()
    print("PASS missing inbox fails during startup rather than enabling an unusable measuring shortcut")
