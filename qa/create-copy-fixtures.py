"""Make synthetic Office files for the read-only copy acceptance demo."""
import sys,re,zipfile
from pathlib import Path
from tempfile import TemporaryDirectory
from PIL import Image,ImageDraw
from pptx import Presentation
from pptx.util import Inches
from docx import Document
from openpyxl import Workbook
from openpyxl.drawing.image import Image as SheetImage
d=Path(sys.argv[1]);d.mkdir(parents=True,exist_ok=True)
with TemporaryDirectory() as t:
    png=Path(t)/'image.png'
    im=Image.new("RGB",(380,180),'#d4f2e8');draw=ImageDraw.Draw(im)
    for i,h in enumerate([35,112,72]):
        draw.rectangle((50+i*100,145-h,110+i*100,145),fill='#276986')
    im.save(png)
    deck=Presentation()
    s=deck.slides.add_slide(deck.slide_layouts[6])
    s.shapes.add_textbox(Inches(1), Inches(1), Inches(6), Inches(1)).text="第甲页"
    s=deck.slides.add_slide(deck.slide_layouts[6])
    s.shapes.add_textbox(Inches(1), Inches(1), Inches(6), Inches(1)).text="第乙页｜批次 0007\n第二段"
    s.shapes.add_picture(str(png), Inches(1), Inches(3), Inches(5))
    t=Path(t)
    deck.save(t/'input.pptx')
    with zipfile.ZipFile(t/'input.pptx') as z,zipfile.ZipFile(d/'复制预览.pptx','w',zipfile.ZIP_DEFLATED) as out:
        for name in z.namelist():
            data=z.read(name)
            if name=='ppt/presentation.xml':
                parts=re.findall(rb'<p:sldId [^>]+/>',data)
                assert len(parts)==2
                data=data.replace(parts[0]+parts[1],parts[1]+parts[0])
            if name=='ppt/slides/slide2.xml':
                part=re.search(rb"<p:pic>.*?</p:pic>",data,re.S).group()
                external=re.sub(rb'(<p:cNvPr id=")\d+',rb'\g<1>99',part).replace(b'r:embed="rId2"',b'r:link="rId99"')
                assert b'r:link="rId99"' in external
                data=data.replace(b'</p:spTree>',external+b'</p:spTree>')
            if name=='ppt/slides/_rels/slide2.xml.rels':
                data=data.replace(b'</Relationships>',b'<Relationship Id="rId99" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="https://invalid.example/ignore.png" TargetMode="External"/></Relationships>')
            out.writestr(name,data)
    book=Workbook();s=book.active;s.title="样例"
    for row in [("编号","数值","公式"),("0007","=18+95","=A1"),(None,"带\t分隔符","尾")]:s.append(row)
    s.add_image(SheetImage(png),'E2')
    book.save(t/'input.xlsx')
    with zipfile.ZipFile(t/'input.xlsx') as z,zipfile.ZipFile(d/'复制预览.xlsx','w',zipfile.ZIP_DEFLATED) as out:
        for name in z.namelist():
            data=z.read(name)
            if name=='xl/worksheets/sheet1.xml':
                assert b'<f>18+95</f><v></v>' in data
                data=data.replace(b'<f>18+95</f><v></v>',b'<f>18+95</f><v>113</v>')
            out.writestr(name,data)
    word=Document();word.add_paragraph("可选文字");word.add_paragraph("第二段")
    word.add_picture(str(png));word.save(d/'复制预览.docx')
