"""Build the edition 1.0 reading copy on macOS with Python 3 and ReportLab 4.
Run python3 docs/workstation/export_pdf.py <new-file.pdf>. No network required.
"""
from pathlib import Path
from reportlab.pdfgen.canvas import Canvas
from reportlab.pdfbase import pdfmetrics as fm
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.lib.colors import HexColor
from reportlab.lib.pagesizes import A4
from functools import lru_cache
import re
import sys

BASE = Path(__file__).resolve().parent
for name, weight in [('Body', 'Light'), ('Strong', 'Medium')]:
    fm.registerFont(TTFont(name, '/System/Library/Fonts/STHeiti ' + weight + '.ttc',
                           subfontIndex=1))
title = '实验档案科研工作站项目规划书'
raw = (BASE / 'PLAN.md').read_text(encoding='utf-8')
sections = re.split(r'(?m)^## ', raw)[1:]
titles = [s.splitlines()[0][3:].strip() for s in sections]
assert len(sections) == 34 and [int(s[:2]) for s in sections] == list(range(1, 35))
output = Path(sys.argv[1])
if output.exists() or output.suffix != '.pdf':
    raise SystemExit("Supply a new PDF output path.")
c = Canvas(str(output), pagesize=A4, pageCompression=1)
c.setTitle(title)
c.setAuthor('实验档案')
c.setCreator('Lab Archive')
c.setSubject('混合架构与 A–K 开发、交接、验收计划')
W,H = A4
L = 42
D = W-2*L
ink = '#142D38'
teal = '#006E68'
slate = '#4D6571'
green = '#9FE5C7'
subtle = '#E8F4EF'
line = '#CBDCD9'
white = '#FFFFFF'
c.showOutline()
draw = True
bounds = []
bad = set()


@lru_cache(None)
def width(s, sz, font):
    return fm.stringWidth(s, font, sz)


def label(x,y,s,size=11,font="Body",color=ink,align="left"):
    if not draw:
        return
    for a in s:
        if ord(a) not in fm.getFont(font).face.charWidths:
            bad.add(a)
    w = width(s,size,font)
    if align == 'right':
        x -= w
    if x < -0.1 or x + w > W+.1:
        bounds.append((c.getPageNumber(), s, x+w))
    c.setFont(font,size)
    c.setFillColor(HexColor(color))
    c.drawString(x,H-y,s)


def bar(x,y,w,h,fill):
    if draw:
        c.setFillColor(HexColor(fill))
        c.rect(x,H-y-h,w,h,stroke=0,fill=1)


def link(page,x,y,w,h):
    c.linkRect('', 's'+str(page), (x,H-y-h,x+w,H-y),relative=0,thickness=0)


def lines(s,limit,size,font='Body'):
    result = []
    line_text = ''
    for word in re.findall(r'[a-zA-Z0-9_.#%+-]+|.',s):
        if width(word,size,font)>limit:
            chunks = list(word)
        else:
            chunks = [word]
        for chunk in chunks:
            if line_text and width(line_text+chunk,size,font)>limit:
                carry = ''
                if chunk[0] in '。！），、；：、”》」」,.!?%' or line_text[-1] in '（“《「':
                    carry = line_text[-1]
                    line_text = line_text[:-1]
                result.append(line_text.rstrip())
                line_text = carry
            if chunk.strip() or line_text:
                line_text += chunk
    if line_text:
        result.append(line_text.rstrip())
    return result


def footer(n):
    bar(L,791,D,0.65,line)
    label(L,811,'实验档案    /    科研工作站    　规划版 1.0',8.8,'Body',slate)
    label(W-L,811,f'{n:02d}    /    36',9.2,'Strong',teal,'right')


def cover():
    c.bookmarkPage("cover")
    c.addOutlineEntry("封面","cover")
    bar(0,0,W,H,ink)
    bar(0,0,10,H,'#16AC8D')
    label(L,60,'LAB ARCHIVE     /     WORKSTATION',11,'Strong',green)
    label(W-L,60,'2026.12.14',11,'Body',white,'right')
    bar(L,80,D,0.7,'#477074')
    label(L,165,'实验档案',42,'Strong',white)
    label(L,226,'科研工作站项目规划书',32,'Strong',white)
    label(L,274,'混合架构、编辑体验、研发规范与验收计划',15,'Body',green)
    bar(L,351,D,.75,'#477074')
    label(L,390,'首个验收场景',12,'Strong',green)
    label(L,431,'修改一个单元格，验证一条完整的数据链',19,'Strong',white)
    for j,(phase,a,b) in enumerate([('01    数据表','B4   3 → 6','改变原始输入'),('02    统计分析','P   0.28786','按相同参数重算'),('03    论文','图表与字段','同版刷新，可追溯')]):
        x=L+j*176
        bar(x,477,151,2,'#3C9889')
        label(x,505,phase,11,'Strong',green)
        label(x,546,a,17,'Strong',white)
        label(x,577,b,11,'Body','#C2D9D9')
    label(L,638,'合成样例与预期值见第 04 节，当前阶段尚未接通。',10,'Body','#B9D3D3')
    bar(L,729,D,.7,'#477074')
    label(L,765,'11 组模块      /      32 张工程任务卡      /      104 条起始用例',12,'Strong',white)
    label(L,797,'版本 1.0    　立项基线与开发交接',10,'Body',green)
    c.showPage()


def toc():
    c.bookmarkPage('contents')
    c.addOutlineEntry('目录与阅读路径','contents')
    label(L,47,'LAB ARCHIVE    /    01',9,'Strong',teal)
    label(L,96,'目录与阅读路径',25,'Strong')
    label(L,128,'点击目录可跳转。阅读章节时，点击右上角可返回本页。',10.6,'Body',slate)
    groups=[('决策与工程规范',0,14,L),('专业编辑器',14,25,L+265),('质量与交接及附图',25,34,L+265)]
    for name,start,end,x in groups:
        y=172 if start!=25 else 172+12*27.8
        label(x,y,name,13,'Strong',teal)
        y+=10
        bar(x,y,242,1.1,teal)
        for idx in range(start,end):
            y+=27.8
            label(x,y,f'{idx+1:02d}',9.5,'Strong',teal)
            caption=titles[idx].replace('\u3000','  ')
            label(x+25,y,caption, min(10.5,184/max(width(caption,10.5,'Body'),1)*10.5),'Body')
            label(x+241,y,f'{idx+3:02d}',9.4,'Body',slate,'right')
            link(idx+1,x,y-17,242,23)
    bar(L,619,236,130,subtle)
    label(L+13,645,'第一次接手',12,'Strong',teal)
    for i,t in enumerate(['01   当前阶段与第一张任务卡','06   模块边界与依赖方向','29   交接协议与进度校验','30   源码基线的执行步骤']):
        label(L+13,668+21*i,t,10.3)
        link(int(t[:2]),L+11,654+21*i,211,19)
    footer(2)
    c.showPage()


def parse(src):
    rows = src.strip().splitlines()[1:]
    result=[]
    while rows:
        s=rows.pop(0)
        if not s.strip():
            continue
        if s.startswith('|'):
            items=[s]
            while rows and rows[0].startswith('|'):
                items.append(rows.pop(0))
            table = [[a.strip() for a in r.strip('|').split('|')] for r in [items[0]]+items[2:]]
            assert all(len(r)==len(table[0]) for r in table)
            result.append(('table',table))
        elif s.startswith('~~~'):
            group=[]
            while rows and not rows[0].startswith('~~~'):
                group.append(rows.pop(0))
            rows.pop(0)
            result.append(('code',group))
        elif s.startswith('### '):
            result.append(('head',s[4:]))
        elif s.startswith('> '):
            result.append(('lead',s[2:]))
        else:
            result.append(('p',s))
    return result


def table(y,rows,size,idx,scale):
    cols=len(rows[0])
    ratios={2:[.28,.72],3:[.23,.435,.335],4:[.155,.17,.323,.352]}[cols]
    if cols==3:
        ratios={1:[.095,.475,.43],4:[.218,.374,.408],8:[.265,.34,.395],13:[.21,.625,.165],
                26:[.11,.395,.495],27:[.141,.429,.43],30:[.34,.215,.445],
                32:[.13,.41,.46]}.get(idx,ratios)
    if cols==2 and idx in (2,):
        ratios=[.55,.45]
    for j,row in enumerate(rows):
        x=L
        fs=size if j else size*.97
        lead=fs*1.4
        pad=6.3*scale
        h=0
        cells=[]
        for k,(ratio,cell) in enumerate(zip(ratios,row)):
            ww=D*ratio
            urls=re.findall(r'\[([^\]]+)\]\(([^)]+)\)',cell)
            txt=re.sub(r'\[([^\]]+)\]\([^)]+\)',r'\1',cell)
            font='Strong' if not j or not k else 'Body'
            ls=lines(txt,ww-14,fs,font)
            h=max(h,lead*len(ls)+2*pad)
            cells.append((ww,ls,font,urls))
        bar(L,y,D,h,ink if not j else ('#EFF5F4' if j%2 else '#FAFCFC'))
        for k,(ww,ls,font,urls) in enumerate(cells):
            for z,t in enumerate(ls):
                color=white if not j else (teal if (not k or urls) else ink)
                label(x+7,y+pad+fs+z*lead,t,fs,font,color)
                if draw and urls:
                    for tag,url in urls:
                        offset=t.find(tag)
                        if offset>=0:
                            left=x+7+width(t[:offset],fs,font)
                            bottom=H-(y+pad+fs+z*lead+2)
                            c.linkURL(url,(left,bottom,left+width(tag,fs,font),bottom+fs+2),thickness=0)
            x+=ww
        y+=h
        bar(L,y-.45,D,.45,line)
    return y+10*scale


def diagram(idx, y):
    if not draw:
        return y + 300
    def box(x,z,w,h,fill):
        bar(L+x,y+z,w,h,fill)

    def text(x,z,s,sz=9,font="Body",color=ink,align='left'):
        label(L+x,y+z,s,sz,font,color,align)

    def centered(x,z,s,sz=9,ft='Body',col=ink):
        text(x-width(s,sz,ft)/2,z,s,sz,ft,col)

    def arrow(x,z):
        box(x-.6,z,1.2,10,teal)
        c.setFillColor(HexColor(teal))
        a=c.beginPath()
        a.moveTo(L+x-3,H-y-z-8)
        a.lineTo(L+x,H-y-z-13)
        a.lineTo(L+x+3,H-y-z-8)
        a.close()
        c.drawPath(a,stroke=0,fill=1)

    box(0,0,D,288,'#DFE9EA')
    if idx==33:
        blue='#215992'
        box(0,0,D,24,ink)
        text(10,16,'实验档案     /     示例项目 S1',10,'Strong',white)
        text(498,16,'项目草稿      未写回原件',8.6,'Body',green,'right')
        box(1,24,D-2,23,'#F2F6F7')
        text(10,39,'文件       编辑       插入       公式       数据       分析       视图',9,'Strong')
        text(498,39,'分屏       追溯       保存当前',9,'Strong',teal,'right')
        box(1,48,79,218,'#F5F9FA')
        text(9,66,'项目文件',9.5,'Strong')
        for j,t in enumerate(['G1.xlsx','    Raw','分析 01','    结果','    均值图','报告.docx']):
            if j==1:
                box(3,95,75,19,'#DDEDFD')
            text(9,87+j*20,t,8.8,'Strong' if j==1 else 'Body',blue if j==1 else ink)
        box(82,48,176,218,white)
        box(82,48,176,22,blue)
        text(90,63,'G1.xlsx    /    Raw',9.5,'Strong',white)
        text(91,86,'B4       fx        6',9.3,'Strong',blue)
        for j,vals in enumerate([['','A','B','C'],['1','样本','组 B','组 C'],['2','01','1','4'],['3','02','2','5'],['4','03','6','6']]):
            for k,v in enumerate(vals):
                x=[87,109,161,207][k]
                ww=[21,51,45,44][k]
                hot=j==4 and k==2
                fill=blue if hot else ('#E9EFF4' if not j or not k else '#F7F9FC')
                box(x,96+j*22,ww,21,fill)
                centered(x+ww/2,110+j*22,v,9,'Strong' if hot else 'Body',white if hot else ink)
        text(91,226,'Raw',9.8,'Strong',blue)
        box(89,231,25,1.8,blue)
        text(91,253,'B4  已从 3 改为 6',9.3,'Strong',teal)
        for z,h,t in [(48,103,'分析 01    /    两组均值'),(153,113,'报告.docx    /    结果段')]:
            box(260,z,149,h,white)
            box(260,z,149,21,'#EAF3F3')
            text(267,z+14,t,9.2,'Strong',ink)
        for j,(k,n) in enumerate([('B',3),('C',5)]):
            text(270,89+22*j,k,9,'Strong')
            box(284,80+22*j,n*19,10,teal if not j else blue)
            text(288+n*19,89+22*j,str(n),9.3,'Strong')
        text(269,138,'df = 4     P = 0.28786',9.5,'Strong',teal)
        text(269,191,'两组的平均值为 3 和 5。',9.3)
        box(267,200,134,20,subtle)
        text(271,214,'动态    P = 0.28786',9.2,'Strong',teal)
        text(271,238,'冻结    P = 0.02131',9.2,'Body',slate)
        box(411,48,D-412,218,'#F5F9FA')
        for j,t in enumerate(['选区来源','Raw!B4','输入版本 r8','受影响项','分析 01','均值图','报告字段','上次确认','版本 r7']):
            text(418,65+j*21,t,8.6,'Strong' if j in (0,3,7) else 'Body',teal if j in (0,3,7) else ink)
        text(9,280,'当前焦点    表格 B4',8.6,'Strong',blue)
        text(499,280,'动态结果已刷新      /      冻结项未变',8.3,'Strong',teal,'right')
    else:
        box(0,0,D,288,'#EFF5F5')
        for j,(t,u) in enumerate([('表格编辑器','选择与录入'),('分析编辑器','参数与结果'),('文档及演示','引用与排版')]):
            x=12+j*165
            box(x,12,156,42,white)
            centered(x+78,30,t,10.7,'Strong')
            centered(x+78,45,u,8.7,'Body',slate)
            arrow(x+78,54)
        box(12,68,486,36,ink)
        centered(255,83,'公开契约    /    命令、对象引用、变更事件、结构化结果',10.3,'Strong',white)
        centered(255,97,'版本检查、能力协商和错误语义',8.2,'Body',green)
        arrow(255,104)
        box(12,118,486,47,teal)
        centered(255,137,'项目核心    /    会话与版本、引用关系、重算与提交',11,'Strong',white)
        centered(255,154,'每次修改只有一个数据写入方，所有结果带输入版本',9,'Body',white)
        for j,(t,u,v) in enumerate([('文件与格式端口','办公适配器','解析和保真导出'),('计算端口','统计与图像进程','只读输入与结果'),('持久化端口','项目库与文件服务','日志、备份和恢复')]):
            x=12+j*165
            arrow(x+78,165)
            box(x,179,156,26,'#CFE6E1')
            centered(x+78,196,t,9.7,'Strong',teal)
            arrow(x+78,205)
            box(x,219,156,43,white)
            centered(x+78,236,u,10,'Strong')
            centered(x+78,252,v,8.6,'Body',slate)
        centered(255,279,'桌面宿主负责注册与替换实现，项目核心不导入具体 SDK。',9,'Body',slate)
    return y+300


def layout(blocks,idx,scale):
    y=111
    for kind,val in blocks:
        if kind=='p' and val.startswith('!['):
            y=diagram(idx,y)
        elif kind=='head':
            y+=17*scale
            label(L,y,val,13.1*scale,'Strong',teal)
            y+=10*scale
        elif kind=='table':
            y=table(y,val,10.2*scale,idx,scale)
        elif kind=='code':
            fs=min([9*scale]+[(D-24)/width(t,1,'Body') for t in val])
            bar(L,y,D,(len(val)+1)*15*scale,ink)
            for i,t in enumerate(val):
                label(L+11,y+(i+1.2)*15*scale,t,fs,'Body',white)
            y+=(len(val)+1)*15*scale+10
        else:
            note=kind=='lead'
            sz=(11.55 if note else 11.2)*scale
            sp=sz*(1.52 if note else 1.54)
            pad=11*scale if note else 0
            ft='Strong' if note else 'Body'
            ls=lines(val,D-2*pad-2,sz,ft)
            if note:
                bar(L,y,D,sp*len(ls)+2*pad,subtle)
                bar(L,y,2.8,sp*len(ls)+2*pad,teal)
            for i,t in enumerate(ls):
                label(L+pad,y+pad+sz+i*sp,t,sz,ft)
            y+=sp*len(ls)+2*pad+9*scale
    return y


cover()
toc()
for idx,section in enumerate(sections,1):
    c.bookmarkPage('s'+str(idx))
    c.addOutlineEntry(section.splitlines()[0], 's'+str(idx))
    group=next(g for n,g in [(4,'项目目标与基线'),(12,'架构与工程规范'),(14,'开发计划'),
                             (25,'专业编辑器'),(32,'质量与交接'),(34,'工作台与模块示意')] if idx<=n)
    label(L,41,'实验档案    /    '+group,9.4,'Strong',teal)
    label(W-L,41,'返回目录    /    1.0',9,'Body',slate,'right')
    c.linkRect('','contents',(W-L-94,H-46,W-L,H-24),relative=0,thickness=0)
    bar(L,53,D,.8,line)
    label(L,90,f'{idx:02d}',19,'Strong',teal)
    label(L+39,90,titles[idx-1],21.3,'Strong')
    blocks=parse(section.replace(chr(96)*3,'~~~'))
    draw=False
    for ss in range(106,76,-1):
        height=layout(blocks,idx,ss/100)
        if height<=783:
            break
    assert height<=783, (idx,height)
    draw=True
    height=layout(blocks,idx,ss/100)
    print(idx,ss,round(height))
    footer(idx+2)
    c.showPage()
c.save()
print("Missing glyphs",bad,"Bounds",bounds)
