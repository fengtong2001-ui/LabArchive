"""Check specific v90/v91 data typing from real Swift output through independent LibreOffice."""
from argparse import ArgumentParser
from hashlib import sha256
from math import isclose
from pathlib import Path
import subprocess
from openpyxl import Workbook, load_workbook

cli=ArgumentParser()
cli.add_argument("--editor",type=Path,required=True)
cli.add_argument("--out",type=Path,required=True)
cli.add_argument("--soffice",default="soffice")
args=cli.parse_args()
root=args.out.resolve()
root.mkdir()
source=root/"input.xlsx"
edited=root/"actual-edited.xlsx"
expected={"A2":"0007","A3":"1234567890123456","A4":"1e-999"}
book=Workbook();book.active.title="数据";book.active["A1"]="合成数据"
book.save(source)
digest=sha256(source.read_bytes()).digest()
subprocess.run([str(args.editor.resolve()),"--numeric-fixture-xlsx",str(source),str(edited)],check=True,timeout=60)
assert sha256(source.read_bytes()).digest()==digest
sheet=load_workbook(edited)["数据"]
assert all(sheet[k].value==v and sheet[k].data_type=="s" for k,v in expected.items())
assert all(sheet[k].data_type=="n" for k in ("B2","B3"))
calculated=root/"recalculated";calculated.mkdir()
run=subprocess.run([args.soffice,"-env:UserInstallation="+(root/"profile").as_uri(),"--headless",
    "--convert-to","xlsx:Calc MS Excel 2007 XML","--outdir",str(calculated),str(edited)],
    check=True,capture_output=True,text=True,timeout=60)
out=calculated/edited.name
assert out.is_file(),(run.stdout,run.stderr)
sheet=load_workbook(out,data_only=True)["数据"]
assert sheet["B4"].value==2
assert isclose(sheet["B5"].value,0.123456789012345+123456.789012345,rel_tol=1e-13)
assert all(sheet[k].value==v and sheet[k].data_type=="s" for k,v in expected.items())
print("PASS actual Swift numeric XLSX in LibreOffice: COUNT=2, precise SUM, padded/long IDs and tiny nonzero input remain text")
