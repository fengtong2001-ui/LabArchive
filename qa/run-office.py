"""Independent real OOXML engine roundtrip; this is not a WPS result."""
import argparse,hashlib,subprocess,zipfile
from pathlib import Path
from docx import Document
from pptx import Presentation
from openpyxl import Workbook,load_workbook
from openpyxl.chart import BarChart,Reference
from openpyxl.styles import Font,PatternFill
p=argparse.ArgumentParser()
p.add_argument('--out',type=Path,required=True)
p.add_argument('--soffice',default='soffice')
a=p.parse_args()
root=a.out.resolve()
root.mkdir(parents=True,exist_ok=True)
assert not list(root.iterdir()), "use an empty output directory"
fixtures=root/'input'; fixtures.mkdir()
outputs=root/'output'; outputs.mkdir()
x=fixtures/'实验表.xlsx';d=fixtures/'实验记录.docx';q=fixtures/'组会演示.pptx'
b=Workbook(); s=b.active; s.title='数据'
for row in [('样本','测量'),('0007',12),('0015',95),('总和','=SUM(B2:B3)')]:s.append(row)
s['B4'].font=Font(bold=True);s['B4'].fill=PatternFill('solid',fgColor='FFF2CC')
chart=BarChart();chart.add_data(Reference(s,min_col=2,min_row=1,max_row=3),titles_from_data=True);s.add_chart(chart,'D2')
b.save(x)
doc=Document();doc.add_heading('独立验收记录',0);doc.add_paragraph().add_run('实验甲，样本 0007').bold=True
t=doc.add_table(rows=1,cols=2);t.cell(0,0).text='采样';t.cell(0,1).text='完成';doc.save(d)
slides=Presentation()
for text in ('第一张：原始数据','第二张：分析结果'):
 slide=slides.slides.add_slide(slides.slide_layouts[5]);slide.shapes.title.text=text
slides.save(q)
same={f:hashlib.sha256(f.read_bytes()).digest() for f in (x,d,q)}
for f,typ in [(x,'xlsx:Calc MS Excel 2007 XML'),(d,'docx:Office Open XML Text'),(q,'pptx:Impress MS PowerPoint 2007 XML')]:
 c=[a.soffice,'-env:UserInstallation='+(root/'profile').as_uri(),'--headless','--convert-to',typ,'--outdir',str(outputs),str(f)]
 r=subprocess.run(c,capture_output=True,text=True,timeout=55,check=True)
 print(r.stdout.strip(),r.stderr.strip())
 out=outputs/f.name
 assert out.is_file() and zipfile.is_zipfile(out) and zipfile.ZipFile(out).testzip() is None
 assert hashlib.sha256(f.read_bytes()).digest()==same[f]
s=load_workbook(outputs/x.name).active
assert s['B4'].value=='=SUM(B2:B3)' and s['B4'].font.bold and s['A2'].value=='0007' and s['A3'].value=='0015' and len(s._charts)==1
assert load_workbook(outputs/x.name,data_only=True).active['B4'].value==107
assert s['B4'].fill.fgColor.rgb.endswith('FFF2CC')
doc=Document(outputs/d.name)
assert doc.paragraphs[1].runs[0].bold and '0007' in doc.paragraphs[1].text and doc.tables[0].cell(0,1).text=='完成'
slides=Presentation(outputs/q.name)
assert [s.shapes.title.text for s in slides.slides]==['第一张：原始数据','第二张：分析结果']
print('PASS 3/3: XLSX formula/cached 107/chart/format/text IDs, DOCX bold/table, PPTX 2 titles; source SHA-256 unchanged')
