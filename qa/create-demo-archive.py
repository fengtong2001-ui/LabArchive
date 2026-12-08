"""Generate two synthetic, same-name experiments for a manual or automated review."""
import argparse
import json
from pathlib import Path
import shutil
import struct
import zlib

ROOT=Path(__file__).resolve().parents[1]
TEMPLATES=ROOT/"mac/Resources/OfficeTemplates"
CASES=(("项目甲","2026-12-07 第一次",12),("项目乙","2026-12-07 第二次",95))

def grayscale_png(pixel):
    def chunk(kind,data):
        return struct.pack(">I",len(data))+kind+data+struct.pack(">I",zlib.crc32(kind+data))
    header=struct.pack(">IIBBBBB",2,2,8,0,0,0,0)
    rows=bytes([0,pixel,pixel,0,pixel,pixel])
    return b"\x89PNG\r\n\x1a\n"+chunk(b"IHDR",header)+chunk(b"IDAT",zlib.compress(rows))+chunk(b"IEND",b"")

def create(path):
    path.mkdir(parents=False,exist_ok=False)
    manifest=[]
    for project,experiment,mean in CASES:
        group=path/project/"图像测量"/experiment
        group.mkdir(parents=True)
        (group/"同名.png").write_bytes(grayscale_png(mean))
        (group/"结果草表.csv").write_bytes(f'﻿"样本,编号";预期均值\r\n"0007";{mean}\r\n'.encode("utf-8"))
        for template, filename in [("Empty.xlsx","统计表.xlsx"),("Empty.docx","实验记录.docx"),("Empty.pptx","组会汇报.pptx")]:
            shutil.copyfile(TEMPLATES/template,group/filename)
        manifest.append({"experiment":str(group.relative_to(path)),"mean":mean,"area":4,"same_name":"同名.png"})
    # Keep expectations outside the archive so the folder list reflects files a user might have.
    print(json.dumps(manifest,ensure_ascii=False,indent=2))

if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination",type=Path,help="a new folder for synthetic data")
    create(parser.parse_args().destination)
