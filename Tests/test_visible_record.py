"""Real host and recipe checks for the 1-based visible acquisition map."""
from test_menu import ROOT, Session
import json, os, subprocess

def paired(rows, count, slices=False):
    data = {'source':'Study.xlsx / Data', 'preserveRows':True,
            'columns':[{'title':name,'values':[str(i*factor + i%3) for i in range(count)]}
                       for name,factor in [('before',3),('after',1)]],
            'worksheet':{'sheet':0,'sheetName':'Data','workbook':'Study.xlsx','hasTitle':True}}
    last = rows[-1] if rows else count+1
    if slices:
        data['slices']=[dict(column=i,firstRow=1,lastRow=last,hasTitle=True,visibleRows=rows) for i in (0,1)]
    else:
        data['range']=dict(firstRow=2,lastRow=last,columns=[0,1])
        if rows: data['range']['visibleRows']=rows
    if slices=='overlap':
        data['slices'][1]['column']=0
        data['slices'][0]=dict(column=0,firstRow=1,lastRow=count+1,hasTitle=True)
    answer = session.run('TPaired',dict(data=data,gamma=95,doAgreement=False))
    record = json.loads(answer['record'])
    frames = [dict(name='data',columns=data['columns'])]
    driver.stdin.write(json.dumps(dict(record=record,frames=frames))+'\n')
    driver.stdin.flush()
    result = json.loads(driver.stdout.readline())
    assert result.get('hasRecipe') and not result.get('dataUnavailable'),str(result)[:200]
    pointers=next(item for item in record['inputs'] if item['name']=='data')['columns']
    return pointers, record.get('data'), result['text']

session=Session()
driver=subprocess.Popen([str(ROOT/'Tests/engine-driver'),os.environ.get('STATSDIRECT_TEST_ENGINE',str(ROOT/'FullEngine/publish/StatsDirectEngine.dylib')),'statsdirect_r_script'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True)
try:
    for count in (5,2600):
        rows=[2,4,5]+list(range(7,count+4))
        ref,held,recipe=paired(None,count)
        for slices in [False,True]:
            cols,retained,script=paired(rows,count,slices)
            assert [c.get('visibleRows') for c in cols]==[rows,rows],str(cols)[:300]
            assert [c['hash'] for c in cols]==[c['hash'] for c in ref]
            assert held==retained and bool(held)==(count==5)
            assert all(c['rows']==[1,rows[-1]] and not c.get('contiguousSource') for c in cols)
            assert 'Visible worksheet rows' in script and '2, 4–5, 7–' in script
            code=lambda text:[line.partition('   # ')[0] for line in text.splitlines() if line.strip() and not line.strip().startswith('#')]
            assert code(recipe)==code(script),[(a[:120],b[:120]) for a,b in zip(code(recipe),code(script)) if a!=b][:5]
            print('PASS',count,'slices' if slices else 'block','same hash, data and executable R, explicit source rows')
        mixed,_,_=paired(rows,count,'overlap')
        assert 'visibleRows' not in mixed[0] and mixed[1].get('visibleRows')==rows, str(mixed)[:500]
        print('PASS overlapping column with different bounds and visibility',count)
finally:
    session.finish()
    driver.stdin.close()
    driver.wait()
