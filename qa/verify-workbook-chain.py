"""Check real app writes of workbook packages containing a calcChain member."""
import argparse
from hashlib import sha256
from pathlib import Path
import subprocess
from xml.etree import ElementTree as ET
import zipfile

from openpyxl import Workbook, load_workbook

parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("--out",type=Path,required=True)
parser.add_argument("--editor",type=Path,required=True)
args=parser.parse_args()
out=args.out
out.mkdir(exist_ok=True)
assert not list(out.iterdir()),"Use an empty output directory."
plain, source, result=(out/name for name in ("plain.xlsx","chain.xlsx","modified.xlsx"))
book=Workbook()
sheet=book.active
sheet.title="数据"
for row in (("样本","测量"),("0007",12),("0015",95),("总和","=SUM(B2:B3)+1")):
    sheet.append(row)
book.save(plain)
content_types="[Content_Types].xml"
relationships="xl/_rels/workbook.xml.rels"
part="xl/calcChain.xml"
T="http://schemas.openxmlformats.org/package/2006/content-types"
R="http://schemas.openxmlformats.org/package/2006/relationships"
S="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
with zipfile.ZipFile(plain) as old,zipfile.ZipFile(source,"w",zipfile.ZIP_DEFLATED) as new:
    for name in old.namelist():
        data=old.read(name)
        if name==content_types:
            node=ET.fromstring(data)
            ET.SubElement(node,"{"+T+"}Override",{
                "PartName":"/"+part,
                "ContentType":"application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml"})
            data=ET.tostring(node,encoding="utf-8")
        if name==relationships:
            node=ET.fromstring(data)
            ET.SubElement(node,"{"+R+"}Relationship",{
                "Id":"rId540","Target":"calcChain.xml",
                "Type":"http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain"})
            data=ET.tostring(node,encoding="utf-8")
        new.writestr(name,data)
    new.writestr(part,f'<calcChain xmlns="{S}"><c r="B4" i="1"/></calcChain>')
digest=sha256(source.read_bytes()).digest()
subprocess.run([str(args.editor.resolve()),"--edit-fixture-xlsx",str(source.resolve()),str(result.resolve())],check=True,timeout=60)
with zipfile.ZipFile(source) as old,zipfile.ZipFile(result) as new:
    assert new.testzip() is None
    assert part in old.namelist() and part not in new.namelist()
    assert not any(x.attrib.get("PartName")=="/"+part for x in ET.fromstring(new.read(content_types)))
    assert not any(x.attrib.get("Type","").endswith("/calcChain") for x in ET.fromstring(new.read(relationships)))
    calc=ET.fromstring(new.read("xl/workbook.xml")).find("{"+S+"}calcPr")
    assert calc is not None and calc.attrib.get("fullCalcOnLoad")=="1"
assert sha256(source.read_bytes()).digest()==digest
edited=load_workbook(result)["数据"]
assert edited["B2"].value==18 and edited["B4"].value=="=SUM(B2:B3)"
print("PASS workbook with literal [Content_Types].xml and calcChain opens and saves; the old chain and both references are removed, edits reopen independently")

styled=out/"formatted.xlsx"
subprocess.run([str(args.editor.resolve()),"--style-fixture-xlsx",str(source.resolve()),str(styled.resolve())],check=True,timeout=60)
with zipfile.ZipFile(source) as old,zipfile.ZipFile(styled) as new:
    assert new.testzip() is None and set(old.namelist())==set(new.namelist())
    changed={name for name in old.namelist() if old.read(name)!=new.read(name)}
    assert changed=={"xl/worksheets/sheet1.xml","xl/styles.xml"},changed
check=load_workbook(styled)["数据"]
assert check["A1"].font.bold and check["B4"].value=="=SUM(B2:B3)+1"
assert sha256(source.read_bytes()).digest()==digest
print("PASS formatting-only save preserves calc settings, dependency chain, formula and other original ZIP members")
