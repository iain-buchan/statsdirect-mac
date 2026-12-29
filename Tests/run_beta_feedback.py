"""Native macOS integration checks. Add --live to test the signed-in ChatGPT account with bundled example data."""
from pathlib import Path
import argparse,os,subprocess,plistlib,uuid,shutil,sys
root=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--app',type=Path,default=root/'StatsDirect.app',help='Use resources and engine from this app, including an extracted release ZIP')
parser.add_argument('--live',action='store_true')
parser.add_argument('--stay-open',action='store_true')
parser.add_argument('--privacy-only',action='store_true',help='Run only the native tutor-sharing and policy checks')
parser.add_argument('--groups-only',action='store_true',help='Run only the native group-selection checks')
parser.add_argument('--excel-only',action='store_true',help='Run only native Excel import and password checks')
parser.add_argument('--forms-only',action='store_true',help='Run only native prepared-score and embedded-form checks')
parser.add_argument('--write-back-only',action='store_true',help='Run only the checks of results written into a worksheet')
args=parser.parse_args()
subprocess.run(['bash',str(root/'Scripts/test-form-descriptors.sh')],cwd=root,check=True)
source_app=args.app.resolve()
source_info=plistlib.loads((source_app/'Contents/Info.plist').read_bytes())
assert (source_app/'Contents/MacOS'/source_info['CFBundleExecutable']).is_file(), source_app
out=root/'.build/feedback-native';out.mkdir(exist_ok=True)
# A formatted file-backed source exercises insertion preflight through the real native host.
import openpyxl
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.worksheet.table import Table
from openpyxl.worksheet.formula import ArrayFormula
fixture=openpyxl.Workbook(); sheet=fixture.active; sheet.title='Data'
sheet.append(['dose','double']); sheet.append([2,'=A2*2']); sheet.merge_cells('E3:F3'); sheet['E3']='keep'
sheet.add_table(Table(displayName='Doses',ref='A1:B2'))
sheet['I3']=ArrayFormula(ref='I3:J3',text='=A2:B2*2')
sheet.column_dimensions['A'].width=27; sheet['A2'].number_format='0.00'
fixture.defined_names.add(DefinedName('Dose',attr_text='Data!$A$2'))
fixture.save(out/'column-insert.xlsx')
subprocess.run([os.environ.get('NODE') or shutil.which('node') or 'node','Learn/bundle.mjs','Tests/feedback-renderer.mjs','.build/feedback-renderer.js'],cwd=root,check=True)
(out/'Viewer.swift').write_text((root/'Sources/main.swift').read_text().split('MainActor.assumeIsolated {')[0])
helpers=[]
for name in ['learning-workspace','provider-learning','report-export','group-identifier','write-back','excel-import','form-contract','form-controls']:
 p=out/(name+'.swift');p.write_text((root/('Tests/'+name+'-driver.swift')).read_text().replace('@main struct','struct'));helpers.append(str(p))
# ReportExportTests is split across these extensions. Include all of them so
# adding a report check cannot leave the combined integration driver incomplete.
helpers.extend(str(p) for p in sorted((root/'Tests').glob('report-*-checks.swift')))
bundle=out/('bundle-'+uuid.uuid4().hex);bundle.mkdir()
app=bundle/'StatsDirect Feedback Check.app'
executable=out/'FeedbackCheck'
flags=subprocess.check_output(['bash',str(root/'Scripts/native-build-flags.sh'),'--swift'],text=True).splitlines()
cmd=['swiftc',*flags,'-emit-executable','-module-name','StatsDirectFeedback','-emit-module-path',str(out/'StatsDirectFeedback.swiftmodule'),'-parse-as-library','-target','arm64-apple-macosx14.0','-module-cache-path',str(root/'.build/swift-cache')]+[str(x) for x in (root/'Sources').glob('*.swift') if x.name!='main.swift']+[str(out/'Viewer.swift'),str(root/'Tests/beta-feedback-driver.swift')]+helpers+['-o',str(executable),'-framework','Cocoa','-framework','WebKit','-framework','PDFKit','-framework','Security']
subprocess.run(cmd,cwd=root,check=True)
# Match the real app and the individual native test hosts: a self-contained,
# signed bundle, not a linker-signed executable with unbound Info.plist and
# Resources/Frameworks symlinked into another application. Never alter --app.
subprocess.run(['/bin/cp','-cR',str(source_app),str(app)],check=True)
info=dict(source_info);info['CFBundleIdentifier']='com.statsdirect.feedback.'+uuid.uuid4().hex
info['CFBundleName']=info['CFBundleDisplayName']='StatsDirect Feedback Check'
(app/'Contents/Info.plist').write_bytes(plistlib.dumps(info))
driver=app/'Contents/MacOS'/info['CFBundleExecutable']
shutil.copy2(executable,driver)
assert not (app/'Contents/Resources').is_symlink() and not (app/'Contents/Frameworks').is_symlink()
subprocess.run(['codesign','--force','--sign','-',str(app)],check=True)
subprocess.run(['codesign','--verify','--deep','--strict',str(app)],check=True)
subprocess.run(['codesign','--display','--verbose=2',str(app)],check=True)
print('Testing app resources and engine:',source_app,flush=True)
# R works in a stand-in for the user's home folder, where StatsDirect's R works, so that the test never writes there.
r_work=root/'.build'/'R working folder'; r_work.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(root/'Tests'))
from r_runtime import test_r_folder, test_r_library
test_r_library(); r_folder=test_r_folder()
try:
    subprocess.run([str(driver),str(root/'.build/beta-feedback-exports'),'-NSApplicationCrashOnExceptions','YES']+(['--live'] if args.live else [])+(['--groups-only'] if args.groups_only else [])+(['--privacy-only'] if args.privacy_only else [])+(['--excel-only'] if args.excel_only else [])+(['--forms-only'] if args.forms_only else [])+(['--write-back-only'] if args.write_back_only else [])+(['--stay-open'] if args.stay_open else []),cwd=root,check=True,
                   env={**os.environ,'STATSDIRECT_R_WORKING_FOLDER':os.environ.get('STATSDIRECT_R_WORKING_FOLDER') or str(r_work),
                        # and keeps its run folders, session folders and packages in the tests' own R folder (reliability audit T1)
                        'STATSDIRECT_R_FOLDER':str(r_folder)})
finally:
    subprocess.run(['bash',str(root/'Scripts/forget-test-app.sh'),str(bundle)])
    shutil.rmtree(bundle, ignore_errors=True)   # the copied app and driver are not kept; logs and exports stay in .build
