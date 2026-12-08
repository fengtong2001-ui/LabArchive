"""Extract the app's portable logic for QA; do not modify the source release."""
from pathlib import Path
import re,sys
src,out=map(Path,sys.argv[1:])
out.mkdir(parents=True,exist_ok=True)
def grab(base,start=None,stop=None,changes=()):
 s=(src/(base+'.swift')).read_text()
 if start:s=s[s.index(start):]
 if stop:s=s[:s.index(stop)]
 for a,b in changes:
  assert s.count(a)==1,(base,a)
  s=s.replace(a,b)
 s=re.sub(r'^import (AppKit|SwiftUI|Darwin|UniformTypeIdentifiers|Quartz|PDFKit|ImageIO)\n','',s,flags=re.M)
 (out/(base+'.swift')).write_text('import Foundation\nimport FoundationXML\nimport CoreFoundation\nimport Glibc\n'+s)
for f in ['FolderArchive','WorkbookEdit','XLSXFormulaStorage','ArchiveFormula','SheetStyle','SelfTest','OfficePreviewCopy']:grab(f)
p=(src/'Preview.swift').read_text()
# LabPalette needs AppKit dynamic colors; keep only the portable constants before QuickPane.
grab('Preview','let imageFormats','struct QuickPane', [(p[p.index('enum LabPalette {'):p.index('struct Folder:')],'')])
grab('ArchiveDocumentEdit',stop='struct ArchiveInlineEditor')
grab('CreateItems',stop='struct ArchiveCreateSheet')
grab('SheetGrid',stop='enum GridCommand')
grab('FormulaPointing',stop='struct FormulaBarField')
for f,stop in [('NativeRoundTrip','struct NativeRoundTripSheet'),('SpecialistFormats','struct AssayPane')]:
 s=(src/(f+'.swift')).read_text()
 x=s[s.index('    var url:URL?'):]; e=x.index('\n    }')+len('\n    }')
 grab(f,stop=stop,changes=[(x[:e],'    var url:URL? { nil } // Core QA excludes NSWorkspace app routing.')])
grab('OriginalSave',changes=[('modSeconds=raw.st_mtimespec.tv_sec;modNanos=raw.st_mtimespec.tv_nsec','modSeconds=raw.st_mtim.tv_sec;modNanos=raw.st_mtim.tv_nsec'),('changeSeconds=raw.st_ctimespec.tv_sec;changeNanos=raw.st_ctimespec.tv_nsec','changeSeconds=raw.st_ctim.tv_sec;changeNanos=raw.st_ctim.tv_nsec')])
grab("WorkbookEdit",changes=[('node.attribute(forName:name)?.stringValue','node.attribute(forName:name)?.stringValue ?? node.attributes?.first{$0.name == name}?.stringValue')])
grab('ExperimentDestination',stop='enum ImageJHandoff')
