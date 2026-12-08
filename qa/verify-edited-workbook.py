"""Real application workbook writer -> OpenPyXL inspection -> LibreOffice recalculation."""
import argparse
from hashlib import sha256
from pathlib import Path
import subprocess
import zipfile
from openpyxl import Workbook, load_workbook
from openpyxl.chart import BarChart, Reference
from openpyxl.comments import Comment
from openpyxl.formatting.rule import CellIsRule
from openpyxl.worksheet.table import Table, TableStyleInfo
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.styles import Font, PatternFill
from openpyxl.worksheet.datavalidation import DataValidation

parser = argparse.ArgumentParser()
parser.add_argument("--out", type=Path, required=True)
parser.add_argument("--editor", type=Path, required=True)
parser.add_argument("--soffice", default="soffice")
args = parser.parse_args()
root = args.out.resolve()
root.mkdir(parents=True, exist_ok=True)
assert not list(root.iterdir()), "Use an empty QA output directory"
source, edited = (root / name for name in ("fixture.xlsx", "edited.xlsx"))
calc = root / "calc"
calc.mkdir()
b = Workbook()
s = b.active
s.title = "数据"
for row in (("样本", "测量"), ("0007", 12), ("0015", 95), ("总和", "=SUM(B2:B3)+1")):
    s.append(row)
s["B4"].font = Font(bold=True)
s["B4"].fill = PatternFill("solid", fgColor="00FFF2CC")
s.freeze_panes = "B2"
validation = DataValidation(type="whole", operator="between", formula1="0", formula2="100")
s.add_data_validation(validation)
validation.add("B2:B3")
chart = BarChart()
chart.add_data(Reference(s, min_col=2, min_row=1, max_row=3), titles_from_data=True)
s.add_chart(chart, "E2")
p = b.create_sheet("隐藏对照")
p["A1"] = "保留"
p.sheet_state = "hidden"
s["A2"].comment = Comment("编号按文本保留前导零", "验收样例")
s.conditional_formatting.add("B2:B3", CellIsRule(operator="greaterThan", formula=["50"], fill=PatternFill("solid", fgColor="00FFAACC")))
s.print_area = "A1:B4"
table = Table(displayName="AssayRows", ref="A1:B3")
table.tableStyleInfo = TableStyleInfo(name="TableStyleMedium2", showRowStripes=True)
s.add_table(table)
definition = DefinedName("SampleIds", attr_text="'数据'!$A$2:$A$3")
if hasattr(b.defined_names, "add"):
    b.defined_names.add(definition)
else:
    b.defined_names.append(definition)
p = b.create_sheet("引用")
p["A1"] = "=COUNTA(SampleIds)"
b.save(source)
original_hash = sha256(source.read_bytes()).digest()
subprocess.run([str(args.editor.resolve()), "--edit-fixture-xlsx", str(source), str(edited)], check=True, timeout=60)
assert sha256(source.read_bytes()).digest() == original_hash, "Original changed"
with zipfile.ZipFile(source) as before, zipfile.ZipFile(edited) as after:
    assert after.testzip() is None
    assert set(before.namelist()) == set(after.namelist())
    changed = {name for name in before.namelist() if before.read(name) != after.read(name)}
    assert changed == {"xl/workbook.xml", "xl/worksheets/sheet1.xml"}, changed
stream = load_workbook(edited, read_only=True)
try:
    live = stream["数据"]
    assert (live.max_row, live.max_column) == (4, 3), live.calculate_dimension()
    assert live["C2"].value == "记录：原件保持不变"
finally:
    stream.close()
print("PASS independent streaming XLSX reader sees the new third column through the correct worksheet dimension", flush=True)
book = load_workbook(edited)
s = book["数据"]
assert (s["A2"].value, s["A3"].value, s["B2"].value, s["B4"].value, s["C2"].value) == (
    "0007", "0008", 18, "=SUM(B2:B3)", "记录：原件保持不变")
assert s["B4"].font.bold and s["B4"].fill.fgColor.rgb.endswith("FFF2CC")
assert s.freeze_panes == "B2" and str(s.data_validations.dataValidation[0].sqref) == "B2:B3"
assert len(s._charts) == 1 and book["隐藏对照"].sheet_state == "hidden" and book["隐藏对照"]["A1"].value == "保留"
assert s["A2"].comment.text == "编号按文本保留前导零" and "$A$1:$B$4" in str(s.print_area)
assert list(s.tables) == ["AssayRows"] and s.tables["AssayRows"].ref == "A1:B3"
rule = next(iter(s.conditional_formatting))
assert str(rule.sqref) == "B2:B3" and s.conditional_formatting[rule][0].formula == ["50"]
assert book.defined_names["SampleIds"].attr_text == "'数据'!$A$2:$A$3"
assert book["引用"]["A1"].value == "=COUNTA(SampleIds)"
print("PASS actual edited workbook retains named ranges, Excel table, comment, print area, cross-sheet reference and conditional formatting", flush=True)
print("PASS XLSX writer: source SHA-256 unchanged; only expected ZIP members changed; style, chart, pane, validation and hidden sheet intact", flush=True)
process = subprocess.run([
    args.soffice, "-env:UserInstallation=" + (root / "profile").as_uri(), "--headless",
    "--convert-to", "xlsx:Calc MS Excel 2007 XML", "--outdir", str(calc), str(edited),
], capture_output=True, text=True, check=True, timeout=60)
roundtrip = calc / edited.name
assert roundtrip.is_file(), (process.stdout, process.stderr)
calculated = load_workbook(roundtrip, data_only=True)
assert calculated["数据"]["B4"].value == 113
assert calculated["引用"]["A1"].value == 2
assert load_workbook(roundtrip)["数据"]["A3"].value == "0008"
print("PASS LibreOffice reopened actual edited XLSX, recalculated 113 and named-range count 2, and preserved text ID 0008; not WPS/Excel verification")
