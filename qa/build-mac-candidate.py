"""Build a separate local macOS candidate. No installer or OS settings changes."""
import argparse
from pathlib import Path
import platform
import plistlib
import re
import shutil
import subprocess
import tempfile
import zipfile

ROOT=Path(__file__).resolve().parents[1]
MAC=ROOT/"mac"
DEPS={
    "Empty.xlsx": "xl/workbook.xml",
    "Empty.docx": "word/document.xml",
    "Empty.pptx": "ppt/presentation.xml",
}

def info():
    return {
        "CFBundleDevelopmentRegion":"zh-Hans",
        "CFBundleDisplayName":"实验档案",
        "CFBundleExecutable":"LabArchive",
        "CFBundleIdentifier":"local.labarchive.zh.folders.v1",
        "CFBundleIconFile":"AppIcon.icns",
        "CFBundleLocalizations":["zh-Hans"],
        "CFBundleName":"实验档案",
        "CFBundlePackageType":"APPL",
        "CFBundleShortVersionString":"1.0.3",
        "CFBundleVersion":"108",
        "LSMinimumSystemVersion":"13.0",
        "NSHighResolutionCapable":True,
    }

def check_layout():
    sources=sorted(MAC.glob("*.swift"))
    mains=[f for f in sources if re.search(r"@main\s+struct",f.read_text(encoding="utf-8"))]
    if [f.name for f in mains]!=["ArchiveApp.swift"] or not (MAC/"ImageJReceipt.swift").is_file():
        raise ValueError("Mac application source or entry point is incomplete")
    res=MAC/"Resources"
    for icon in ["AppIcon.png","AppIcon.icns"]:
        if not (res/icon).is_file() or not (res/icon).stat().st_size:
            raise ValueError(f"Missing application icon resource: {icon}")
    for name in ["ImageJ-保存本图测量结果","LabArchive-ImageJ-Start","LabArchive-ImageJ-Shortcut"]:
        if not (res/(name+".ijm")).read_bytes():
            raise ValueError(f"Empty ImageJ macro: {name}")
    for name,part in DEPS.items():
        with zipfile.ZipFile(res/"OfficeTemplates"/name) as template:
            if part not in template.namelist() or template.testzip() is not None:
                raise ValueError(f"Invalid template: {name}")
    plist=plistlib.loads(plistlib.dumps(info()))
    if plist["CFBundleIdentifier"]=="local.labarchive.zh.folders" or plist["LSMinimumSystemVersion"]!="13.0":
        raise ValueError("Candidate bundle metadata must remain separate")
    notes=(res/"ReleaseNotes.md").read_text(encoding="utf-8")
    if not re.search(rf"^# {re.escape(plist['CFBundleShortVersionString'])}\s*$",notes,re.M):
        raise ValueError(f"ReleaseNotes.md has no update notes for version {plist['CFBundleShortVersionString']}")
    print(f"PASS build inputs: {len(sources)} Swift sources, one app entry point, app icon, 3 Office templates, 3 ImageJ macros and separate plist")
    return sources,res,plist

def build(output, sources, res, plist):
    if platform.system()!="Darwin":
        raise SystemExit("Native macOS build requires macOS and Xcode Command Line Tools; no .app was created.")
    arch=platform.machine()
    if arch not in {"arm64","x86_64"}:
        raise SystemExit("Unsupported Mac architecture")
    if output.suffix!=".app" or not output.name.strip() or output.exists() or output.is_symlink():
        raise SystemExit("Provide a new .app path; existing applications will not be replaced.")
    parent=output.parent.resolve(strict=True)
    with tempfile.TemporaryDirectory(prefix=".labarchive-build-",dir=parent) as temp:
        app=Path(temp)/output.name
        contents=app/"Contents"
        (contents/"MacOS").mkdir(parents=True)
        shutil.copytree(res,contents/"Resources")
        (contents/"Info.plist").write_bytes(plistlib.dumps(plist))
        sdk=subprocess.check_output(["xcrun","--sdk","macosx","--show-sdk-path"],text=True).strip()
        binary=contents/"MacOS"/plist["CFBundleExecutable"]
        subprocess.run(["xcrun","--sdk","macosx","swiftc","-swift-version","5","-parse-as-library",
                        "-O","-sdk",sdk,"-target",f"{arch}-apple-macosx13.0",
                        *map(str,sources),"-o",str(binary)],check=True)
        subprocess.run(["/usr/bin/codesign","--force","--sign","-",str(app)],check=True)
        subprocess.run(["/usr/bin/codesign","--verify","--strict",str(app)],check=True)
        # A no-clobber publish into the containing folder; never move into an existing .app.
        subprocess.run(["/bin/mv","-n",str(app),str(parent)],check=True)
        if app.exists():
            raise SystemExit("An application appeared at the chosen destination. It was not replaced.")
        print("Built and locally signed candidate at",parent/output.name)

if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    group=parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--check-layout",action="store_true")
    group.add_argument("--output",type=Path)
    args=parser.parse_args()
    sources,res,plist=check_layout()
    if args.output is not None:
        build(args.output,sources,res,plist)
