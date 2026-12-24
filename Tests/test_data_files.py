from r_runtime import rscript as find_rscript
from save_volumes import exclusive_move,small_image
"""Real native file IO -> actual grid model -> native save -> base-R/CSV reader."""
import csv,io,json,os,subprocess,sys,tempfile,time
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
driver=Path(sys.argv[1]).resolve();node=Path(sys.argv[2]).resolve()
r=find_rscript();script=ROOT/'Content/R/data-files.R'
def run(*args,ok=True):
 p=subprocess.run([str(a) for a in args],capture_output=True,text=True)
 if ok: assert p.returncode==0,p.stderr
 return p
with tempfile.TemporaryDirectory(prefix='statsdirect-data-tests-') as folder:
 d=Path(folder);source='id,note,value\r\n0012,"café, ""quoted""",0\r\n0045,"two\nlines",-0.125\r\n,,\r\n'
 for name,data in [('utf8',source.encode()),('bom',b'\xef\xbb\xbf'+source.encode()),('utf16le',b'\xff\xfe'+source.encode('utf-16-le')),('utf16be',b'\xfe\xff'+source.encode('utf-16-be')),('windows',source.encode('cp1252'))]:
  (d/'in.csv').write_bytes(data)
  run(driver,'read-csv',d/'in.csv',d/'decoded.txt')
  run(node,ROOT/'Tests/data-file-model.mjs','csv',d/'decoded.txt',d/'grid.csv')
  run(driver,'write-csv',d/'grid.csv',d/'saved.csv')
  with (d/'saved.csv').open(encoding='utf-8-sig',newline='') as f:actual=list(csv.reader(f))
  assert actual==list(csv.reader(io.StringIO(source,newline=''))),(name,actual)
 print('PASS: CSV native read/grid/write for UTF-8, BOM, both UTF-16 byte orders and Windows-1252')
 # Reliability audit A9 (19 Dec 2026): a CSV or TSV save that StatsDirect could not open again (over 50 MiB with the UTF-8
 # byte-order mark) is refused and leaves the destination as it was; a save of exactly 50 MiB is written and reopens.
 limit=50*1024*1024
 (d/'edge.txt').write_text('x'*(limit-3),encoding='utf-8')
 run(driver,'write-csv',d/'edge.txt',d/'edge.csv')
 assert (d/'edge.csv').stat().st_size==limit
 run(driver,'read-csv',d/'edge.csv',d/'edge-back.txt')
 assert (d/'edge-back.txt').read_text(encoding='utf-8-sig')=='x'*(limit-3)
 (d/'over.txt').write_text('x'*(limit-2),encoding='utf-8')
 (d/'kept.csv').write_bytes(b'previous')
 p=run(driver,'write-csv',d/'over.txt',d/'kept.csv',ok=False)
 assert p.returncode!=0 and 'would be larger than 50 MB, the most StatsDirect can open again' in p.stderr,(p.returncode,p.stderr)
 assert (d/'kept.csv').read_bytes()==b'previous'
 for name in ['edge.txt','edge.csv','edge-back.txt','over.txt']: (d/name).unlink()
 print('PASS: a CSV save over the 50 MB read limit is refused and leaves the file as it was; one at the limit saves and reopens')
 fixture=d/'fixture.R'
 fixture.write_text('''
args <- commandArgs(TRUE);setwd(args[1])
patients <- data.frame(id=c("0012","0045","0078"), age=c(21L,NA_integer_,45L), score=c(1.2345678901234567,NaN,Inf), note=c("comma, quote \\\" and café", "two\\nlines", ""), group=ordered(c("control","treated",NA),levels=c("control","treated","unused")), flag=c(TRUE,FALSE,NA), date=as.Date(c("2026-09-01",NA,"2026-09-03")), time=as.POSIXct(c("2026-09-01 12:30:00.123456",NA,"2026-09-03 13:00:00"),tz="Europe/London"), missing_text=c("",NA,"NA"), stringsAsFactors=FALSE)
patients$open_end <- as.Date(c(1, Inf, -Inf), origin="1970-01-01"); patients$stamp_end <- as.POSIXct(c(0, Inf, 86400.5), origin="1970-01-01", tz="UTC")
patients$nan_date <- as.Date(c(NaN, NA, 3.5), origin="1970-01-01"); patients$nan_time <- as.POSIXct(c(NaN, NA, 100.123456789), origin="1970-01-01", tz="Europe/London")
patients$combo <- c("\\n\u0301x", "%\u0301", "\u0600%25"); patients$bom <- c("\ufefffirst", "x", "\ufeffz")
patients$naf <- addNA(factor(c("a", NA, "b"))); names(patients)[names(patients) == "note"] <- "no\rte"
sub_frame <- data.frame(x=1:4)[c(4,2),,drop=FALSE]; char_rows <- data.frame(x=1:2); row.names(char_rows) <- c("1","2")
matcol <- data.frame(a=1:3); matcol$m <- matrix(1:6, 3, 2)
row.names(patients)<-c("p1","p2","p3")
edits <- data.frame(age=c(21L,NA_integer_,45L), group=ordered(c("control","treated",NA),levels=c("control","treated","unused")), note=c("a","b",NA), stringsAsFactors=FALSE)
levels_na <- data.frame(f=structure(c(1L,3L,2L,NA), levels=c("alpha","beta",NA), class="factor"), o=structure(c(1L,2L,3L,NA), levels=c("mild",NA,"severe"), class=c("ordered","factor")))
stamps <- data.frame(t=as.POSIXct(c(1e-7, 2e-7, 5, 1734567890.1234567, 5e-324, -3.5e-320), origin="1970-01-01", tz="UTC"))
observations<-matrix(1:6,3,2,dimnames=list(c("a","b","c"),c("before","after")))
ignored<-function()1
empty<-data.frame(x=integer(),y=character())
all_missing<-data.frame(x=c(NA_real_,NA_real_),s=c("",NA_character_))
save(patients,observations,empty,all_missing,ignored,sub_frame,char_rows,matcol,edits,levels_na,stamps,file="source.RData")
saveRDS(patients,"source.rds")
''')
 run(r,'--vanilla',fixture,d)
 snapshots=d/'snapshots'
 run(driver,'read-r',d/'source.RData',script,d/'book.json',snapshots)
 book=json.loads((d/'book.json').read_text());assert len(book['sheets'])==9 and len(book['warnings'])==2 and any('matcol' in w for w in book['warnings']),book['warnings']
 assert all(s['cells']==[] and Path(s['snapshot']).is_file() for s in book['sheets']) and book['sheets'][0]['rRowNames']==['p1','p2','p3'] and book['sheets'][0]['rColumns'][4]['levels']==['control','treated','unused']
 # A visible-only export from a multi-table R workspace. Keep explicit row
 # identities, dates, raw timestamps, ordered levels and missing markers.
 for i,sheet in enumerate(book['sheets']): sheet['hidden']=i!=0
 book['sheets'][0]['hiddenSpans']=[dict(first=2,last=2,columns=False), dict(first=1,last=1,columns=True)]
 (d/'visible.json').write_text(json.dumps(book))
 run(node,ROOT/'Tests/data-file-model.mjs','r',d/'visible.json',d/'visible.sdcol',d/'visible-tables.json')
 run(driver,'write-r',d/'visible.sdcol',d/'visible-tables.json',d/'visible.RData','rdata',script)
 run(driver,'write-r',d/'visible.sdcol',d/'visible-tables.json',d/'visible.rds','rds',script)
 run(r,'--vanilla','-e','''
work<-commandArgs(TRUE)[1];setwd(work)
original<-new.env();load("source.RData",original)
result<-new.env();objects<-load("visible.RData",result)
expected<-original$patients[c(1L,3L),-2L,drop=FALSE]
stopifnot(identical(objects,"patients"),identical(expected,result$patients),
          identical(expected,readRDS("visible.rds")))
''',d)
 print('PASS: visible RData and RDS copies match base R after hiding eight sheets, one row and one column')
 for mode,target in [('r','copy'),('r-edit','edited')]:
  run(node,ROOT/'Tests/data-file-model.mjs',mode,d/'book.json',d/'tables.sdcol',d/'tables.json')
  run(driver,'write-r',d/'tables.sdcol',d/'tables.json',d/(target+'.RData'),'rdata',script)
 run(driver,'read-r',d/'source.rds',script,d/'single.json',snapshots)
 run(node,ROOT/'Tests/data-file-model.mjs','r',d/'single.json',d/'one.sdcol',d/'one.json')
 run(driver,'write-r',d/'one.sdcol',d/'one.json',d/'copy.rds','rds',script)
 # Reliability audit R4 (Windows' native retest): the tables saved over the files they came from, as well as to separate copies.
 (d/'replaced.RData').write_bytes((d/'source.RData').read_bytes());(d/'replaced.rds').write_bytes((d/'source.rds').read_bytes())
 run(driver,'write-r',d/'tables.sdcol',d/'tables.json',d/'replaced.RData','rdata',script)
 run(driver,'write-r',d/'one.sdcol',d/'one.json',d/'replaced.rds','rds',script)
 verify=d/'verify.R';verify.write_text('''
a<-commandArgs(TRUE);setwd(a[1]);original<-new.env();load("source.RData",original)
copy<-new.env();load("copy.RData",copy)
stopifnot(identical(original$patients,copy$patients),identical(original$observations,copy$observations))
stopifnot(identical(readRDS("source.rds"),readRDS("copy.rds")),identical(original$empty,copy$empty),identical(original$all_missing,copy$all_missing))
stopifnot(identical(original$sub_frame,copy$sub_frame),identical(original$char_rows,copy$char_rows),is.integer(attr(copy$sub_frame,"row.names")))
# R reads 2e-7 back one unit out in the last place from decimal text, 17 digits or shortest; raw values go as hexadecimal,
# which R reads exactly. 1734567890.1234567 keeps its digits beyond the displayed microseconds.
stopifnot(identical(original$edits,copy$edits),identical(original$levels_na,copy$levels_na),identical(original$stamps,copy$stamps))
stopifnot(identical(as.integer(copy$levels_na$f),c(1L,3L,2L,NA)),identical(levels(copy$levels_na$o),c("mild",NA,"severe")),is.na(copy$levels_na$f[4]))
edited<-new.env();load("edited.RData",edited)
stopifnot(edited$edits$age[1]==22L,as.character(edited$edits$group[1])=="new group",is.ordered(edited$edits$group),identical(levels(edited$edits$group),c("control","treated","unused","new group")))
stopifnot(identical(edited$edits$note,original$edits$note),identical(edited$patients,original$patients),identical(edited$levels_na,original$levels_na))
replaced<-new.env();load("replaced.RData",replaced)
stopifnot(identical(replaced$levels_na,original$levels_na),identical(as.integer(replaced$levels_na$f),c(1L,3L,2L,NA)),identical(as.integer(replaced$levels_na$o),c(1L,2L,3L,NA)))
stopifnot(identical(levels(replaced$levels_na$o),c("mild",NA,"severe")),identical(replaced$edits,edited$edits),identical(replaced$stamps,original$stamps),identical(readRDS("replaced.rds"),readRDS("source.rds")))
''');run(r,'--vanilla',verify,d)
 print('PASS: RData and RDS round trips, to separate copies and over the original files, preserve base-R table/matrix types, factors (including an NA level), logicals, dates and timestamps (including open-ended Inf, distinct NA/NaN, fractional dates and sub-microsecond timestamps), integer and character row names, NA, NaN, Inf, byte-order marks, combining marks beside escapes and a carriage return in a column name')
 print('PASS: grid edits update an integer column and ordered factor without altering untouched values')
 run(node,ROOT/'Tests/data-file-model.mjs','r-guard',d/'book.json',d/'guard.json')
 guard=json.loads((d/'guard.json').read_text())
 assert [guard[n+' unchanged'] for n in ('patients','levels_na','stamps','edits')]==[3,4,6,3],guard
 assert guard['patients'].startswith('This R table has explicit row names.') and "a factor's NA level" in guard['levels_na'],guard
 assert 'timestamps that look identical' in guard['stamps'] and guard['edits']==3,guard
 print("PASS: reliability audit R3 and R4: a factor's NA level keeps its place and its members stay apart from missing values (codes 1,3,2,NA; levels mild, NA, severe); a table with explicit row names, NA-level members or look-alike timestamps is saved only unchanged, as on Windows")
 before=(d/'copy.RData').read_bytes()
 run(node,ROOT/'Tests/data-file-model.mjs','r-invalid',d/'book.json',d/'bad.sdcol',d/'bad.json')
 bad=run(driver,'write-r',d/'bad.sdcol',d/'bad.json',d/'copy.RData','rdata',script,ok=False);assert bad.returncode!=0 and 'Invalid integer value in edits / age, row 1' in bad.stderr,bad.stderr
 assert (d/'copy.RData').read_bytes()==before
 run(node,ROOT/'Tests/data-file-model.mjs','r-nul',d/'book.json',d/'nul.sdcol',d/'nul.json')
 nul=run(driver,'write-r',d/'nul.sdcol',d/'nul.json',d/'copy.RData','rdata',script,ok=False);assert nul.returncode!=0 and 'NUL' in nul.stderr,nul.stderr
 assert (d/'copy.RData').read_bytes()==before
 (d/'bad.rds').write_text('corrupt input')
 assert run(driver,'read-r',d/'bad.rds',script,d/'bad-read.json',snapshots,ok=False).returncode!=0
 assert not [f for f in snapshots.iterdir() if 'bad' in f.name]
 print('PASS: invalid R column edits leave an existing destination unchanged; corrupt input fails explicitly')
 # Reliability audit R5 (19 Dec 2026): saving over an R data file keeps its restrictions (owner-only stays owner-only, group-read
 # stays group-read) whatever the umask; a new file has the usual mode; the private staging folder is gone afterwards.
 old=os.umask(0o022)
 try:
  for name,mode in [('private.rds',0o600),('group.rds',0o640),('wide.rds',0o644)]:
   (d/name).write_bytes(b'previous');os.chmod(d/name,mode)
   run(driver,'write-r',d/'one.sdcol',d/'one.json',d/name,'rds',script)
   assert (d/name).read_bytes()!=b'previous' and os.stat(d/name).st_mode&0o7777==mode,(name,oct(os.stat(d/name).st_mode))
  run(driver,'write-r',d/'one.sdcol',d/'one.json',d/'new.rds','rds',script)
  assert os.stat(d/'new.rds').st_mode&0o7777==0o644,oct(os.stat(d/'new.rds').st_mode)
  assert not [q for q in d.iterdir() if q.name.startswith('.statsdirect-')]
 finally: os.umask(old)
 print('PASS: saving over an R data file keeps its restrictions (0600 and 0640 kept with umask 022); a new file has the usual mode; no staging folder is left')
 # R5 access-control lists (19 Dec 2026), for R data and CSV files: an explicit and an inherited read denial on the old file stay;
 # a file without a list gains no grant its folder passes on; a new file gets exactly what a file made in its folder inherits;
 # the group is kept. When the group cannot be kept, or the old file's list denies deleting it, nothing is replaced; a new file
 # in a folder that does not allow adding files leaves nothing; no staged copy is left behind in any case.
 def acl(path):
  return [line.split(':',1)[1].strip() for line in subprocess.check_output(['ls','-led',str(path)],text=True).splitlines()[1:]]
 def add_acl(path,entry): subprocess.run(['chmod','+a',entry,str(path)],check=True)
 deny,inherited_deny='user:nobody deny read','user:nobody inherited deny read'
 (d/'acl.csv.txt').write_text('a,b\n1,2\n')
 commands={'rds':lambda target:[driver,'write-r',d/'one.sdcol',d/'one.json',target,'rds',script],
           'RData':lambda target:[driver,'write-r',d/'one.sdcol',d/'one.json',target,'rdata',script],
           'csv':lambda target:[driver,'write-csv',d/'acl.csv.txt',target]}
 writers={suffix:(lambda command:lambda target,ok=True:run(*command(target),ok=ok))(command) for suffix,command in commands.items()}
 # The list the staged file has at the moment it is moved into place, recorded by Tests/acl-at-move.c (Codex, 12:08 UTC): an entry
 # denying reading and deletion together must already deny reading then; only the deletion waits until the file is in place.
 recorder=d/'acl-at-move.dylib'
 subprocess.run(['clang','-dynamiclib','-o',str(recorder),str(Path(__file__).resolve().parent/'acl-at-move.c')],check=True)
 def archs(path): return subprocess.run(['lipo','-archs',str(path)],capture_output=True,text=True).stdout.strip()
 # The recorder stays in the process the test starts: R, which the driver starts for R data files, and the system programs R's
 # launcher runs neither load it nor see its log (pull request 77, run 50510028962: on GitHub's runners those programs are arm64e,
 # refused the arm64 recorder handed down to them, and R did not start). Tests/acl-at-move-probe.c checks this on any Mac.
 probe=d/'acl-at-move-probe'
 subprocess.run(['clang','-o',str(probe),str(Path(__file__).resolve().parent/'acl-at-move-probe.c')],check=True)
 seen=subprocess.run([str(probe)],capture_output=True,text=True,env=dict(os.environ,DYLD_INSERT_LIBRARIES=str(recorder),STATSDIRECT_ACL_AT_MOVE=str(d/'probe-moves.txt')))
 assert seen.returncode==0 and seen.stdout=='|\n',('the recorder reached a child process',seen.returncode,seen.stdout,seen.stderr)
 def at_move(command):
  log=d/'moves.txt';log.unlink(missing_ok=True)
  p=subprocess.run([str(a) for a in command],capture_output=True,text=True,env=dict(os.environ,DYLD_INSERT_LIBRARIES=str(recorder),STATSDIRECT_ACL_AT_MOVE=str(log)))
  assert p.returncode==0,f'exit {p.returncode}, driver {archs(command[0])}, recorder {archs(recorder)}: {p.stderr}'
  moves=[block.splitlines() for block in log.read_text().split('--\n') if '/.statsdirect-' in block.split('\n',1)[0]]
  assert len(moves)==1,moves
  return [' '.join(line.split(':')[i] for i in (2,4,5)) for line in moves[0][1:] if not line.startswith('!#acl')]
 folders={name:d/f'acl-{name}' for name in ('shielded','granting','mixed','undeletable','closed')}
 for path in folders.values(): path.mkdir()
 add_acl(folders['shielded'],'user:nobody deny read,file_inherit');add_acl(folders['granting'],'group:everyone allow read,file_inherit')
 for entry in ('user:nobody deny read,file_inherit','group:everyone deny delete,file_inherit,directory_inherit','user:daemon allow read,directory_inherit',
               'user:_www deny write,file_inherit,only_inherit','user:_www allow read,file_inherit,limit_inherit'):
  add_acl(folders['mixed'],entry)
 (folders['mixed']/'direct').write_bytes(b'');kernel=acl(folders['mixed']/'direct');assert len(kernel)==4,kernel
 add_acl(folders['undeletable'],'group:everyone deny delete,file_inherit')
 add_acl(folders['closed'],'group:everyone deny delete,file_inherit');add_acl(folders['closed'],'user:%s deny add_file'%subprocess.check_output(['id','-un'],text=True).strip())
 old=os.umask(0o022)
 try:
  combined=d/'acl-combined';combined.mkdir()
  add_acl(combined,'user:nobody deny read,delete,file_inherit');add_acl(combined,'group:everyone deny delete,file_inherit')
  (combined/'direct').write_bytes(b'');combined_kernel=acl(combined/'direct')
  for suffix,command in commands.items():
   replaced=d/f'acl-combined.{suffix}';replaced.write_bytes(b'previous');os.chmod(replaced,0o644);add_acl(replaced,'user:nobody deny read,delete')
   assert at_move(command(replaced))==['nobody deny read'] and acl(replaced)==['user:nobody deny read,delete'],(suffix,acl(replaced))
   fresh=combined/f'new.{suffix}'
   assert at_move(command(fresh))==['nobody deny,inherited read'] and acl(fresh)==combined_kernel,(suffix,acl(fresh),combined_kernel)
  print(f'PASS: reliability audit R5: an entry denying reading and deletion together already denies reading when an R data or CSV file is moved into place, replaced or new; the deletion denial, which would stop the move, follows (driver {archs(driver)}, recorder {archs(recorder)}, which stays in the driver: its children, R among them, do not receive it)')
  for suffix,write in writers.items():
   explicit=d/f'acl-explicit.{suffix}';explicit.write_bytes(b'previous');os.chmod(explicit,0o644);add_acl(explicit,deny)
   inherited=folders['shielded']/f'inherited.{suffix}';inherited.write_bytes(b'previous');os.chmod(inherited,0o644)
   plain=folders['granting']/f'plain.{suffix}';plain.write_bytes(b'previous');subprocess.run(['chmod','-N',str(plain)],check=True);os.chmod(plain,0o600)
   for target,expected,mode in ((explicit,[deny],0o644),(inherited,[inherited_deny],0o644),(plain,[],0o600)):
    write(target)
    assert target.read_bytes()!=b'previous' and acl(target)==expected and os.stat(target).st_mode&0o777==mode,(suffix,target.name,acl(target),oct(os.stat(target).st_mode))
   fresh=folders['mixed']/f'new.{suffix}';write(fresh);assert acl(fresh)==kernel,(suffix,acl(fresh),kernel)
   grouped=d/f'acl-grouped.{suffix}';grouped.write_bytes(b'previous');os.chmod(grouped,0o640);os.chown(grouped,-1,12)
   write(grouped);assert os.stat(grouped).st_gid==12 and os.stat(grouped).st_mode&0o777==0o640,(suffix,os.stat(grouped))
   held=folders['undeletable']/f'held.{suffix}';held.write_bytes(b'previous');before=acl(held)
   p=write(held,ok=False);assert p.returncode!=0 and 'do not allow' in p.stderr,(suffix,p.stderr)
   assert held.read_bytes()==b'previous' and acl(held)==before,(suffix,acl(held))
   p=write(folders['closed']/f'new.{suffix}',ok=False);assert p.returncode!=0 and not list(folders['closed'].iterdir()),(suffix,p.stderr,list(folders['closed'].iterdir()))
  if 'wheel' not in subprocess.check_output(['id','-Gn'],text=True).split():
   with tempfile.TemporaryDirectory(prefix='statsdirect-r5-',dir='/private/tmp') as other:
    wheel=Path(other)   # made in /private/tmp, so files made in it take the group wheel, which this user is not in
    helds={suffix:wheel/f'held.{suffix}' for suffix in writers}
    for held in helds.values():
     held.write_bytes(b'previous');os.chmod(held,0o640);assert os.stat(held).st_gid==0
    os.chown(wheel,-1,os.getgid())   # files made in the folder now take the user's own group
    for suffix,held in helds.items():
     p=writers[suffix](held,ok=False);assert p.returncode!=0 and 'access settings' in p.stderr,(suffix,p.stderr)
     assert held.read_bytes()==b'previous' and os.stat(held).st_gid==0 and os.stat(held).st_mode&0o777==0o640,(suffix,os.stat(held))
    assert not [q for q in wheel.iterdir() if q.name.startswith('.statsdirect-')]
  leftovers=[q for path in (d,*folders.values()) for q in path.iterdir() if q.name.startswith('.statsdirect-')]
  assert not leftovers,leftovers
 finally:
  os.umask(old);subprocess.run(['chmod','-R','-N',str(d)],check=False)   # so that the folder can be removed
 print('PASS: reliability audit R5: R data and CSV saves keep explicit and inherited read denials, add no grant to a file without a list, give a new file what its folder passes on, keep the group, and replace nothing (leaving no staged copy) when the group or a deletion denial cannot be honoured or the folder refuses new files')
 # A USB stick or memory card (exFAT or FAT) may have no exclusive move (none on macOS 27; the hosted runner's FAT has one): a new
 # R data or CSV file is still saved there, and an existing
 # one replaced (pull request 77's review: the R5 replacement refused both there, as the move it used is not supported).
 # Two saves of one new name at once (pull request 77's second review). STATSDIRECT_SAVE_PAUSE stops the first save at a point
 # (Sources/FileReplacement.swift, testPause): 'accepted' just after its name is accepted, before the file is produced;
 # 'placing' just before the move; 'created' (a drive without an exclusive move) once the new file is created, before its bytes.
 # The second save runs to the end there; the first then goes on, and must be refused and leave the second one's file.
 def paused(point,source,target):
  pause=Path(tempfile.mkdtemp(dir=d))
  for other in {'accepted','placing','created'}-{point}: (pause/f'{other}.go').touch()
  p=subprocess.Popen([str(driver),'write-csv',str(source),str(target)],stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,env=dict(os.environ,STATSDIRECT_SAVE_PAUSE=str(pause)))
  for _ in range(3000):
   if p.poll() is not None or (point and (pause/point).exists()): break
   time.sleep(0.02)
  return p,pause
 def stopped(p,pause,point,where):
  # The save stopped at the point; if it did not, how it ended, in full.
  if (pause/point).exists(): return
  if p.poll() is None: p.kill()
  out,err=p.communicate(timeout=120)
  raise AssertionError((str(where),point,'the save did not stop there',p.returncode,out,err,sorted(q.name for q in pause.iterdir())))
 def path_taken(folder):
  # A new file saved there with every point passed at once: 'placing' is reached either way, 'created' only by an exclusive
  # create (Tests/save_volumes.py).
  save,pause=paused(None,d/'race-a.txt',folder/'path.csv');err=save.communicate(timeout=120)[1]
  assert save.returncode==0 and 'writerA' in (folder/'path.csv').read_text(),(str(folder),save.returncode,err)
  (folder/'path.csv').unlink();marks={q.name for q in pause.iterdir()}
  assert 'placing' in marks,(str(folder),sorted(marks))
  return 'created' in marks
 (d/'race-a.txt').write_text('a,b\nwriterA,x\n');(d/'race-b.txt').write_text('a,b\nwriterB,x\n')
 def races(folder,points):
  target=folder/'race.csv'
  for point in points:
   first,pause=paused(point,d/'race-a.txt',target)
   stopped(first,pause,point,folder)
   run(driver,'write-csv',d/'race-b.txt',target)
   (pause/f'{point}.go').touch();err=first.communicate(timeout=120)[1]
   expected='replaced or removed the file while it was being saved' if point=='created' else 'appeared while it was being saved'
   assert first.returncode and expected in err and 'writerB' in target.read_text() and 'writerA' not in target.read_text(),(folder,point,first.returncode,err,target.read_text())
   assert not [p.name for p in folder.iterdir() if p.name.startswith('.statsdirect-')],(folder,point,sorted(p.name for p in folder.iterdir()))
   target.unlink()
 (d/'local-race').mkdir()
 assert exclusive_move(d/'local-race') and not path_taken(d/'local-race'),"this Mac's own disk did not move a new file into place exclusively"
 races(d/'local-race',('accepted','placing'))
 # Windows 5.4.8's Save As rule (Sources/FileReplacement.swift, ChosenName): a file the user agreed to replace is replaced only
 # while it is the version that was there as its name was chosen. The save stops just after that look ('accepted'); meanwhile
 # another program writes new contents, changes only the time, changes a large file's time, or removes the file.
 def chosen(case):
  target=d/'local-race'/f'chosen-{case}.csv'
  if case=='large': target.write_bytes(b'x'*(9<<20))
  else: target.write_text('a,b\nfirst,x\n')
  first,pause=paused('accepted',d/'race-a.txt',target)
  stopped(first,pause,'accepted',d)
  later=time.time()+60
  if case=='contents': target.write_text('a,b\nchanged,x\n')
  elif case in ('time','large'): os.utime(target,(later,later))
  elif case=='removed': target.unlink()
  (pause/'accepted.go').touch();err=first.communicate(timeout=120)[1]
  kept=target.read_bytes() if target.exists() else b''
  target.unlink(missing_ok=True)
  return first.returncode,err,kept
 code,err,kept=chosen('same')
 assert code==0 and b'writerA' in kept,('same',code,err,kept[:60])
 code,err,kept=chosen('contents')
 assert code and 'because that file changed while it was being saved. The changed file is kept.' in err and kept==b'a,b\nchanged,x\n',('contents',code,err,kept[:60])
 code,err,kept=chosen('time')
 assert code==0 and b'writerA' in kept,('time',code,err,kept[:60])
 code,err,kept=chosen('large')
 assert code and 'changed while it was being saved' in err and len(kept)==9<<20,('large',code,err,len(kept))
 code,err,kept=chosen('removed')
 assert code==0 and b'writerA' in kept,('removed',code,err,kept[:60])
 assert not [p.name for p in (d/'local-race').iterdir() if p.name.startswith('.statsdirect-')],sorted(p.name for p in (d/'local-race').iterdir())
 print('PASS: Windows 5.4.8 Save As rule (CSV): a file changed while it is saved over is kept, by its contents or, over 8 MB, its size and time; one whose time alone changed is replaced, and one removed meanwhile is added')
 # Windows 5.4.8 (e96e8ed0): on a shared drive that lets you change files but not who may open them, a save goes on where nothing
 # needs copying, and a file with rules of its own, or a mode its new version cannot be given, is left as it is with the message
 # to use Save As. This Mac cannot make such a drive without a server, so STATSDIRECT_TEST_FIXED_PERMISSIONS refuses every change
 # of a mode or list, as the drive would (Sources/FileReplacement.swift, fixedPermissions).
 share=d/'fixed-share';share.mkdir();add_acl(share,'user:nobody deny read,file_inherit,directory_inherit')
 def fixed(target,ok=True):
  p=subprocess.run([str(driver),'write-csv',str(d/'fixed.txt'),str(target)],capture_output=True,text=True,env=dict(os.environ,STATSDIRECT_TEST_FIXED_PERMISSIONS='1'))
  if ok: assert p.returncode==0,p.stderr
  return p
 (d/'fixed.txt').write_text('a,b\nnew,1\n')
 fixed(share/'added.csv')
 assert (share/'added.csv').read_text(encoding='utf-8-sig').startswith('a,b') and acl(share/'added.csv')==[inherited_deny],acl(share/'added.csv')
 (share/'inherited.csv').write_text('old\n');assert acl(share/'inherited.csv')==[inherited_deny],acl(share/'inherited.csv')
 fixed(share/'inherited.csv')
 assert (share/'inherited.csv').read_text(encoding='utf-8-sig').startswith('a,b') and acl(share/'inherited.csv')==[inherited_deny],acl(share/'inherited.csv')
 (share/'own.csv').write_text('old\n');add_acl(share/'own.csv',deny);before=acl(share/'own.csv')
 p=fixed(share/'own.csv',ok=False)
 assert p.returncode and "because the drive does not let you give the new version that file's own permissions. The file is unchanged. Use Save As" in p.stderr and (share/'own.csv').read_text()=='old\n' and acl(share/'own.csv')==before,(p.stderr,acl(share/'own.csv'))
 (share/'private.csv').write_text('old\n');os.chmod(share/'private.csv',0o600)
 p=fixed(share/'private.csv',ok=False)
 assert p.returncode and "that file's own permissions" in p.stderr and (share/'private.csv').read_text()=='old\n' and (share/'private.csv').stat().st_mode&0o777==0o600,p.stderr
 assert not [x.name for x in share.iterdir() if x.name.startswith('.statsdirect-')],sorted(x.name for x in share.iterdir())
 print("PASS: Windows 5.4.8 shared drives (CSV): where the drive does not let you change permissions, a new file and a file with only its folder's rules are saved with the folder's, and a file with rules or a mode of its own is left as it is, with the message to use Save As")
 # Two saves that both accepted the same file could both be put in place, losing one (Codex, 19 December 2026): a save over a
 # file holds its folder's lock from the check to the final access list, and waits up to five seconds for another. The lock is
 # the folder itself, or, on a drive that cannot lock a folder (an SMB share answers EISDIR), a file on this Mac named for it;
 # STATSDIRECT_TEST_NO_FOLDER_LOCKS makes every folder such a folder. Held here, either keeps a save over a file waiting and then
 # refused with nothing replaced, while a save to a free name goes on; released, the save goes on.
 import fcntl
 held_in=d/'held';held_in.mkdir();(d/'lock.txt').write_text('a,b\nnew,1\n')
 info=os.stat(held_in);lock_file=f'/private/tmp/StatsDirect-folder-{os.geteuid()}-{info.st_dev}-{info.st_ino}.lock'
 for kind in ('folder','file'):
  env=dict(os.environ,**({'STATSDIRECT_TEST_NO_FOLDER_LOCKS':'1'} if kind=='file' else {}))
  def save(target):return subprocess.run([str(driver),'write-csv',str(d/'lock.txt'),str(target)],capture_output=True,text=True,env=env)
  target=held_in/f'{kind}.csv';target.write_text('old\n')
  held=os.open(held_in,os.O_RDONLY) if kind=='folder' else os.open(lock_file,os.O_RDWR|os.O_CREAT|os.O_NOFOLLOW,0o600)
  fcntl.flock(held,fcntl.LOCK_EX)
  try:
   started=time.time();p=save(target)
   assert p.returncode and 'Another save in the same folder has not finished, so nothing was replaced.' in p.stderr and target.read_text()=='old\n' and time.time()-started>=4.5,(kind,p.stderr)
   p=save(held_in/f'{kind}-new.csv');assert p.returncode==0 and (held_in/f'{kind}-new.csv').exists(),(kind,p.stderr)
  finally:fcntl.flock(held,fcntl.LOCK_UN);os.close(held)
  p=save(target);assert p.returncode==0 and target.read_text(encoding='utf-8-sig').startswith('a,b'),(kind,p.stderr)
 if os.path.exists(lock_file):os.unlink(lock_file)
 print('PASS: two saves over one file: a save holds its folder\'s lock, or on a drive that cannot lock a folder (SMB) a file on this Mac named for it, waits for another save and then leaves the file as it is; a new name needs no lock')
 paths={}
 for fs in ('ExFAT','MS-DOS'):
  image,mount=d/f'stick-{fs}.dmg',d/f'stick-{fs}';mount.mkdir()
  run('hdiutil','create','-quiet','-size','20m','-fs',fs,'-volname','SDSTICK','-o',image)
  run('hdiutil','attach','-quiet','-nobrowse','-mountpoint',mount,image)
  try:
   small_image(mount);moves=exclusive_move(mount)
   for marker,other in (('first','second'),('second','first')):
    (d/'stick.csv.txt').write_text(f'a,b\n{marker},x\n')
    run(driver,'write-csv',d/'stick.csv.txt',mount/'stick.csv')
    text=(mount/'stick.csv').read_text();assert marker in text and other not in text,(fs,marker,text)
    run(driver,'write-r',d/'one.sdcol',d/'one.json',mount/'stick.rds','rds',script)
    assert (mount/'stick.rds').stat().st_size>0 and not [p.name for p in mount.iterdir() if p.name.startswith('.statsdirect-')],(fs,sorted(p.name for p in mount.iterdir()))
   # Which way a new file is placed there, as the drive itself says (Tests/save_volumes.py): the save must take that way.
   created=path_taken(mount);assert created!=moves,(fs,moves,created)
   paths[fs]='exclusive create' if created else 'exclusive move'
   races(mount,('accepted','placing','created') if created else ('accepted','placing'))
   if created:
    # A write that fails part-way, here because the drive is full, removes the incomplete file the save created ('created'
    # was reached), and the save says why it failed.
    small_image(mount);space=os.statvfs(mount);(mount/'filler').write_bytes(bytes(space.f_bavail*space.f_frsize-1536*1024))
    (d/'big.txt').write_text('a,b\n'+'x,1\n'*262144)
    full,pause=paused(None,d/'big.txt',mount/'full.csv');err=full.communicate(timeout=120)[1]
    assert full.returncode and 'no space left on device' in err and (pause/'created').exists() and not (mount/'full.csv').exists(),(fs,full.returncode,err,sorted(p.name for p in mount.iterdir()))
    assert not [p.name for p in mount.iterdir() if p.name.startswith('.statsdirect-')],(fs,sorted(p.name for p in mount.iterdir()))
    (mount/'filler').unlink()
  finally:
   if run('hdiutil','detach','-quiet',mount,ok=False).returncode: run('hdiutil','detach','-force','-quiet',mount,ok=False)
 # The exclusive create is tested on at least one drive: on macOS 27 both need it; on the hosted runner's macOS, exFAT does.
 assert 'exclusive create' in paths.values(),('neither drive needed the exclusive create, so it was not tested here',paths)
 print('Drives here: '+', '.join(f'{fs} {how}' for fs,how in paths.items()))
 print('PASS: pull request 77 checks: each drive is asked whether it moves a file exclusively (Tests/save_volumes.py), and a new CSV takes that way: this Mac\'s disk moves it exclusively, and the exclusive create, where a drive needs it, is tested on at least one drive')
 print('PASS: pull request 77 review: R data and CSV files are saved to an exFAT or FAT drive (a USB stick or memory card), as new files and over existing ones; no staging folder is left')
 print('PASS: pull request 77 second review: a CSV name that was free when the save was accepted is only ever added: a file saved there meanwhile (after the name was accepted, just before the move, or, on a drive without an exclusive move, while the new file is written) is kept and the later save refused, on this Mac\'s disk and on exFAT and FAT drives; a save that fails part-way on such a drive removes the incomplete file it created')
 # Numbers formatted natively for R match what the grid shows (JavaScript's String(number)).
 samples=['0','1','-1','100','0.1','0.5','1.5','123456.5','1e21','1e+21','1e-7','1e-6','0.000001','123456789012345680000','1234567890123456789012','5e-324','1.7976931348623157e308','-0.0','2.5e-5','1e16','12345678.9','0.30000000000000004','-1.25e-8','1e100','1.0000000000000002']
 (d/'numbers.txt').write_text('\n'.join(samples))
 run(driver,'format-numbers',d/'numbers.txt',d/'formatted.txt')
 expected=subprocess.check_output([str(node),'-e',"process.stdout.write(require('fs').readFileSync(process.argv[1],'utf8').split('\\n').map(Number).map(String).join('\\n'))",str(d/'numbers.txt')],text=True)
 assert (d/'formatted.txt').read_text()==expected,((d/'formatted.txt').read_text(),expected)
 print('PASS: native number formatting matches JavaScript for integers, fractions, exponents, extremes and negative zero')
 if os.environ.get('STATSDIRECT_SCALE')=='1':
  big=d/'big.R';big.write_text('''
args <- commandArgs(TRUE);setwd(args[1]);set.seed(1);n <- 1048575L
frame <- data.frame(id=seq_len(n), value=rnorm(n), group=factor(sample(c("a","b","c"), n, TRUE)), when=as.Date("2020-01-01")+seq_len(n) %% 3000, stringsAsFactors=FALSE)
frame$value[c(10L, 20L)] <- NA; frame$label <- ifelse(seq_len(n) %% 1000L == 0L, NA_character_, paste0("row ", seq_len(n)))
saveRDS(frame, "big.rds")
''');run(r,'--vanilla',big,d)
  t=time.time();run(driver,'read-r',d/'big.rds',script,d/'big.json',snapshots);read_time=time.time()-t
  bigbook=json.loads((d/'big.json').read_text());assert bigbook['sheets'][0]['rows']==1048576 and bigbook['sheets'][0]['columns']==5
  t=time.time();run(node,ROOT/'Tests/data-file-model.mjs','r',d/'big.json',d/'big.sdcol',d/'big-tables.json');model_time=time.time()-t
  t=time.time();run(driver,'write-r',d/'big.sdcol',d/'big-tables.json',d/'big-copy.rds','rds',script);write_time=time.time()-t
  check=d/'check.R';check.write_text('a<-commandArgs(TRUE);setwd(a[1]);stopifnot(identical(readRDS("big.rds"),readRDS("big-copy.rds")))');run(r,'--vanilla',check,d)
  print(f'PASS: a 1,048,575-row x 5-column data frame round-trips identically through R, the grid model and R (read {read_time:.1f}s, model {model_time:.1f}s, write {write_time:.1f}s)')
