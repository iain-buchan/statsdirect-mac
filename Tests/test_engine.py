"""Exercise the full headless engine through the native application bridge."""
from pathlib import Path
import json, math, sys, hashlib, subprocess
base=Path(__file__).resolve().parents[1]
manifest=json.loads((base/'FullEngine/upstream-manifest.json').read_text())
for name, expected in manifest['sha256'].items():
    assert hashlib.sha256((base/'FullEngine/Upstream'/name).read_bytes()).hexdigest()==expected,name
print(f"PASS: {len(manifest['sha256'])} complete engine source and asset files match upstream hashes")
# The files that the Mac carries unchanged from Windows, and the fingerprint by which the app knows its own Example workbook: a
# change of engine that leaves one of them behind is caught here, not in the app.
windows=base/'FullEngine/Upstream/StatsDirectUI'
same={'Examples/test.xlsx':windows/'Assets/Data/test.xlsx','Brand/statsdirect.png':windows/'Assets/Brand/statsdirect.png'}
same.update({f'Propensity/{name}':windows/'Propensity'/name for name in ('index.html','app.js','engine.js','style.css')})
same.update({f'R/{name}':windows/'Assets/R'/name for name in ('analysis-recipes.json','README.md','data-files.R')})
same.update({f'R/recipes/{recipe.name}':recipe for recipe in (windows/'Assets/R/recipes').glob('*.R')})
assert len(same)>180,len(same)
for name,original in same.items():
    assert (base/'Content'/name).read_bytes()==original.read_bytes(),f'Content/{name} is not the file of the pinned engine'
example=(base/'Content/Examples/test.xlsx').read_bytes();digest=hashlib.sha256(example).hexdigest()
known=(base/'Sources/DistributedExample.swift').read_text()
assert f'length = {len(example):_}\n' in known and f'"{digest}"' in known,'Sources/DistributedExample.swift names another Example workbook'
assert digest in (base/'Content/Examples/README.md').read_text(),'Content/Examples/README.md names another Example workbook'
print(f"PASS: {len(same)} shared files are those of the pinned engine, and the app knows its Example workbook")
path=Path(sys.argv[1]) if len(sys.argv)>1 else base/'FullEngine/publish/StatsDirectEngine.dylib'
last_html=''
fixture=json.loads((base/'Content/paired-example.json').read_text())
a,b=fixture['before'],fixture['after']
def calc(a,b,confidence=.95,labels=None):
    assert len(a)==len(b)
    global last_html
    data=' '.join(map(str,[len(a),confidence]+a+b))
    result=subprocess.run([str(base/'Tests/bridge-driver'),str(path.resolve())]+(labels or []),input=data,text=True,capture_output=True,check=True)
    values,last_html=result.stdout.split('\n',1)
    fields=values.split()
    return int(fields[0]),list(map(float,fields[1:]))

def close(x,y): assert math.isclose(x,y,rel_tol=1e-11,abs_tol=1e-12),(x,y)
code,r=calc(a,b);assert code==0
for expected in ['<h1>Paired t test</h1>','Mean of differences = 56.111111','95% CI = 29.842662 to 82.37956','Two sided P = 0.0012','98.98%']:
    assert expected in last_html,(expected,last_html)
assert 'Chart not drawn' not in last_html
(base/'Tests/paired-engine-report.html').write_text(last_html)
print('PASS: the original operation and HTML renderer produce the paired report')
for i,name in enumerate(['n','mean','sd','sem','from','to','df','t','tail_1','tail_2']): close(r[i],float(fixture['expected'][name]))
assert f'{100*r[10]:.2f}%' in fixture['expected']['pwr']
print('PASS: live paired-test output matches all 10 numeric operation-fixture values and formatted power')
code,reverse=calc(b,a);assert code==0
for i in [1,7]:close(reverse[i],-r[i])
close(reverse[4],-r[5]);close(reverse[5],-r[4]);close(reverse[9],r[9])
print('PASS: swapping pairs reverses effect/CI/t and preserves two-sided P')
code,scaled=calc([x*2 for x in a],[x*2 for x in b]);assert code==0
for i in [1,2,3,4,5]:close(scaled[i],r[i]*2)
close(scaled[7],r[7]);close(scaled[9],r[9])
print('PASS: changing measurement units scales effect/CI and preserves t/P')
code,missing=calc(a+[math.nan,100],b+[100,math.nan]);assert code==0
for x,y in zip(missing,r):close(x,y)
print('PASS: incomplete pairs are excluded pairwise')
assert calc([1,1],[0,0])[0]==3
assert calc([1,2],[1,2])[0]==3
assert calc([1,math.nan],[0,1])[0]==2
assert calc(a,b,1)[0]==1
print('PASS: constant differences, insufficient pairs and invalid confidence fail explicitly')
code,edited=calc([a[0]+20]+a[1:],b);assert code==0;assert edited[1]!=r[1] and edited[9]!=r[9]
print('PASS: edited data produces a new calculation')
print(json.dumps(dict(zip(['n','mean','sd','sem','lower','upper','df','t','p_one','p_two','power'],r)),indent=2))

code,named=calc(a,b,labels=['Variable C','Variable D']);assert code==0
for x,y in zip(named,r):close(x,y)
assert 'differences between Variable C and Variable D' in last_html and 'PEFR Before' not in last_html
print('PASS: selected grid column names reach the engine report without changing numbers')
