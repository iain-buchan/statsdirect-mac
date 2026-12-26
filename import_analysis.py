"""Import the Windows Data, Analysis and Graphics trees and resolve offline help.

python3 import_analysis.py FullEngine/Upstream
The help links are those of the Help that the application carries (Content/Help), so adopt a Help publication first.
"""
from pathlib import Path
import xml.etree.ElementTree as ET, json, shutil, hashlib, sys
base=Path(__file__).resolve().parent
source=Path(sys.argv[1]); menu=source/'StatsDirectUI/Assets/menu.xml'
ns={'m':'http://www.statsdirect.com/schemas/Menu.xsd','s':'http://www.statsdirect.com/schemas/Operation.xsd'}
ids={int(e.get('ResolvedId')):'Help/'+e.get('Link') for e in ET.parse(base/'Content/Help/Data/Alias.xml').getroot().iter('Map')}
ops={}
def convert(node):
    label=node.get('label','').replace('&',''); result={'label':label}
    if label == '-': return {'separator':True}
    if op:=node.get('operation'):
        root=ET.parse(base/'FullEngine/Upstream/StatsDirectUI/Assets/Operations'/f'{op}.xml').getroot()
        help=root.find('s:help',ns); path=ids.get(int(help.get('chm-id','0')),'') if help is not None else ''
        if path and not (base/'Content'/path).is_file():path=''
        title=root.findtext('s:friendly-name',default=op,namespaces=ns)
        ops[op]={'id':op,'title':title,'help':path,'instant':any(x.text==op for x in root.findall('s:suggested-operations/s:suggested-operation',ns))}
        result['operation']=op
    if command:=node.get('command'):   # a window of the application rather than an operation, such as the calculator
        result['command']=command
        if tip:=node.get('tooltip'):result['tooltip']=tip
        help=node.find('m:help',ns); path=ids.get(int(help.get('chm-id','0')),'') if help is not None else ''
        if path:result['help']=path
    children=node.find('m:sub-items',ns)
    if children is not None:result['children']=[convert(x) for x in children]
    return result
menus=[convert(x) for x in ET.parse(menu).findall('m:sub-items/m:menu-item',ns)]
result={'menu':next(x for x in menus if x['label']=='Analysis'),'menus':menus,'operations':ops,'sourceSHA256':hashlib.sha256(menu.read_bytes()).hexdigest()}
(base/'Content/analysis-menu.json').write_text(json.dumps(result,indent=2)+'\n')
shutil.copy2(menu,base/'Content/windows-menu.xml')
# The page of Propensity Scores and Regression is Windows' own, byte for byte (Tests/Propensity/test_shared.py). The app puts its
# four files into one page as Windows does (Sources/PropensityGuide.swift).
(base/'Content/Propensity').mkdir(exist_ok=True)
for name in ('index.html','style.css','engine.js','app.js'):
    shutil.copyfile(source/'StatsDirectUI/Propensity'/name,base/'Content/Propensity'/name)
print(len(ops),'menu operations;',sum(bool(x['help']) for x in ops.values()),'offline help links')
