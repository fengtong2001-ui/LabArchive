"""Guard the UI wiring the Linux core cannot execute; no macOS UI assertion."""
from pathlib import Path
s=(Path(__file__).resolve().parent.parent/'mac/ArchiveApp.swift').read_text()
load=s.split('    func load(',1)[1].split('    @MainActor func measurementUpdate',1)[0]
before,after=load.split('case .success(let indexed):',1)
assert 'if clear' not in before and 'recentMeasurements=[]' in after.split('case .failure',1)[0]
assert 'guard scanID==ticket else{return}' in before
go=s.split('    func go(',1)[1].split('    func refresh(',1)[0]
assert 'guard !loading,snapshot?.sections[folder] != nil' in go
inline=s.split('ArchiveInlineEditor(entry:',1)[1].split('originalSaved:',1)[0]
assert 'load(target.root,keep:current,select:url,clear:false)' in inline
native=s.split('NativeRoundTripSheet(session:',1)[1].split('.sheet(item:$creation)',1)[0]
assert 'guard !loading,root==session.root' in native and 'load(session.root,keep:current,' in native
print('PASS internal and original-editor saves retain the work view and do not reopen an old archive (source check only)')
