"""Exercise Data and Graphics menu forms through the actual engine bridge."""
import json
from test_menu import Session, columns, ROOT
s=Session();results=[]
cases={
 'FillSeries':{'rows':5,'startval':1,'formula':'X+1','title':'Sequence'},
 'SearchAndReplace':{'search-type':'text','search-rule':'equal','search-expression':'old','action':'replace-value','replace-expression':'new','data':columns(['old','older','keep'])},
 'SearchAndReplaceAdvanced':{'search-type':'text','search-rule':'equal','search-expression':'old','action':'replace-value','replace-expression':'new','data':columns(['old','older','keep'])},
 'ClearMissing':{'data':columns([1,'*',3,4]),'missing-text':''},
 'TextCode':{'data':columns(['red','blue','red','green'])},
 'Dates':{'data':columns(['2026-01-02','2026-01-11']),'indate':'2026-01-01','interval':'d'},
 'GroupCategorise':{'data':columns([1,2,3,4,5,6])},
 'GroupExtract':{'data':columns([1,2,3,4,5,6]),'identifiers':columns([1,1,1,2,2,2]),'Extract matching rows':{'expression':'X1=2'}},
 'TransformLog':{'data':columns([-1,0,1,2,3,4]),'c':2},
 'TransformLog10':{'data':columns([1,10,100,1000])},
 'TransformLogit':{'data':columns([.1,.2,.4,.6,.8,.9])},
 'TransformProbit':{'data':columns([.1,.2,.4,.6,.8,.9])},
 'TransformAngular':{'data':columns([.1,.2,.4,.6,.8,.9])},
 'TransformCumulate':{'data':columns([1,2,3,4])},
 'TransformECDF':{'data':columns([3,1,4,2])},
 'TransformZSD':{'data':columns([1,2,3,4])},
 'LadderPowers':{'data':columns([1,2,3,4])},
 'ApplyFunction':{'data':columns([1,2,3,4]),'expression':'X*2','new_column_name':'Doubled'},
 'PairDifferences':{'y':columns([5,8,11]),'x':columns([1,2,3])},
 'PairMeans':{'y':columns([5,8,11,1,2,3])},
 'PairSlopes':{'y':columns([3,6,8,11,13]),'x':columns([1,2,3,4,5])},
 'Normal':{'data':columns([3,1,4,2,5])},
 'Standardize':{'data':columns([3,1,4,2,5])},
 'Rank':{'data':columns([3,1,4,2,5])},
 'UnivariateSummaryToWorksheetOnly':{'data':columns([1,2,3,4,5,6,7,8])},
 'ConvertUnits':{'data':columns([0,100]),'conversion':'(X*1.8)+32|Degrees (F)'},
 'ConvertUnitsScreen':{'data':columns([0,100]),'conversion':'(X*1.8)+32|Degrees (F)'},
 'SortInPlace':{'data':columns([3,1,4,2],[30,10,40,20])},
 'Sort':{'data':columns([3,1,4,2])},
 'ToggleFilters':{'data':columns([3,1,4,2],[30,10,40,20]),'Filter worksheet rows':{'column':1,'match':'1'}},
 'Rotate':{'data':columns([1,2,3],[4,5,6])},
 'Combine':{'data':columns([1,2,3],[4,5,6])},
 'GroupSplit':{'gids':columns(['A','A','B','B']),'data':columns([1,2,3,4])},
 'DummyVariables':{'data':columns(['A','B','A','C','B','C'])},
 'Tabulate':{'rows':columns(['A','A','B','B']),'columns':columns(['X','Y','X','Y'])},
 'Detabulate':{'data':columns([1,2],[3,4])},
 'ExpandFrequencies':{'categories':columns(['A','B']),'counts':columns([2,3])},
 'ContractFrequencies':{'categories':columns(['A','B','A','B','B'])},
 'BarPlot':{'values':columns([3,5,2]),'labels':columns(['A','B','C'])},
 'BarPlotFrequency':{'rawValues':columns(['A','B','A','C','B'])},
 'BoxWhiskerPlot':{'data':columns([1,2,3,4,7],[2,3,5,7,8])},
 'BoxWhiskerPlotText':{'data':columns([1,2,3,4,7],[2,3,5,7,8])},
 'ControlPlot':{'Y':columns([10,11,9,12,11,10]),'X':columns([1,2,3,4,5,6])},
 'ErrorPlot':{'group-count':1,'ydatNew':columns([2,4,3]),'xdatNew':columns([1,2,3]),'ydatuNew':columns([3,5,4]),'ydatlNew':columns([1,3,2])},
 'CochranePlot':{'odds':columns([.8,1.2,1.1]),'lci':columns([.5,.9,.8]),'uci':columns([1.2,1.5,1.4]),'gn':columns([100,120,150]),'pg':columns([0,0,0]),'title':columns(['A','B','C'])},
 'HistogramPlot':{'data':columns([1,2,2,3,4,5,6,7,8,9,10])},
 'HistogramPlotText':{'data':columns([1,2,2,3,4,5,6,7,8,9,10])},
 'LadderPlot':{'data':columns([1,2,3,4],[2,4,4,6])},
 'LinePlot':{'n':1,'Ynew':columns([2,4,3,5]),'Xnew':columns([1,2,3,4])},
 'NormalPlot':{'X':columns([1,2,3,4,5,6,7,8,10])},
 'PyramidPlot':{'male':columns([10,20,15]),'female':columns([12,22,17]),'labels':columns(['Young','Middle','Older'])},
 'ROCPlot':{'series-count':1,'P1':columns([2,4,6,8,10]),'A1':columns([1,2,3,5,7])},
 'ScatterPlot':{'n':1,'Ynew':columns([2,4,3,5]),'Xnew':columns([1,2,3,4])},
 'ScatterPlotText':{'Y':columns([2,4,3,5]),'X':columns([1,2,3,4])},
 'SpreadPlot':{'data':columns([1,2,3,5,6],[2,3,4,6,8])},
 'SurvivalPlot':{'group-count':1,'xdatNew':columns([1,2,3,4]),'cdatNew':columns([0,0,0,0]),'ydatNew':columns([.9,.8,.7,.6]),'ydatlNew':columns([.8,.7,.6,.5]),'ydatuNew':columns([1,.9,.8,.7])},
 'GraphicsOptions':{},
}
catalog=json.loads((ROOT/'Content/analysis-menu.json').read_text())
for op in catalog['operations']:
 if op.startswith('Rnd'):cases[op]={'cols':2,'rows':6,'seed':31415,'df':5,'dfn':5,'dfd':8,'a':2,'b':3,'p':.4,'xm':2,'sd':1,'n':5,'nn':5,'l':0,'s':1,'mu':0,'sigma':1}
for name,answers in cases.items():
 try:
  result=s.run(name,answers)
  assert 'Error rendering' not in result['html'] and 'Chart not drawn' not in result['html'],result['html'][:1000]
  assert result['html'] or result['frames'] or name=='GraphicsOptions'
  if name in ['BarPlot','ScatterPlot','HistogramPlot','BoxWhiskerPlot','NormalPlot','LinePlot']:assert '<svg' in result['html']
  expected={'FillSeries':['1','2','3','4','5'],'Dates':['1','10'],'TextCode':['1','2','1','3'],'GroupCategorise':['1','1','2','3','3','4'],'GroupExtract':['4','5','6'],'ConvertUnits':['32','212'],'ConvertUnitsScreen':['32','212'],'SortInPlace':['1','2','3','4'],'ToggleFilters':['1'],'SearchAndReplace':['new','older','keep'],'SearchAndReplaceAdvanced':['new','older','keep']}
  if name in expected:
   actual=[c['text'] for c in result['frames'][0]['cells'] if c['col']==0 and c['row']>0]
   assert actual==expected[name],(name,actual,expected[name])
  results.append({'operation':name,'result':'pass','frames':result['frames']});print('PASS',name,flush=True)
 except Exception as e:
  results.append({'operation':name,'error':str(e)});print('FAIL',name,str(e)[:700],flush=True)
# Convert Units: each conversion of the list, worked out by the engine, against the definitions of its two units in the International System
# (the international foot and pound, the two gallons, the litre, standard gravity, mercury at 0 °C and water at 4 °C). The list has three to
# seven figures. As the checks of Windows 5.4.19 (tests/DataSelection/UnitConversionChecks.cs): one factor stood under the wrong unit and four
# were up to 1.6% too low.
foot,pound,gravity,litre=.3048,.45359237,9.80665,.001
inch=foot/12;gallon,british=231*inch**3,4.54609*litre;mercury,water=13595.1*gravity,999.97*gravity;btu=1054.68
UNITS={'Atmospheres':101325,'CM of Mercury (0°C)':mercury/100,'Inches of Mercury (32°F)':mercury*inch,'Feet of Water (39.2°F)':water*foot,
 'Pounds/sq ft':pound*gravity/foot**2,'Pounds/sq in':pound*gravity/inch**2,
 'Barrels, oil':42*gallon,'Barrels (API)':42*gallon,'Meter³':1,'Cubic Meters':1,'Gallons (US)':gallon,'Gallons (British)':british,'Litres':litre,
 'Quarts (US)':gallon/4,'Quarts (British)':british/4,'Ounces (US)':gallon/128,'Ounces (British)':british/160,'Ounces (Fluid-US)':gallon/128,
 'Ounces (Fluid-British)':british/160,'Millilitres':litre/1000,'Cubic Centimetres':1e-6,'Cubic Inches':inch**3,'Cubic Feet':foot**3,'Cubic Yards (US)':27*foot**3,
 'BTU (15.56°C)':btu,'Joule':1,'Calories (mean)':4.19002,'BTU/Minute':1055.05585262/60,'Horsepower':550*foot*pound*gravity,'Cheval-Vapeur':75*gravity,'Watts':1,'Kilowatts':1000,
 'Centimetres':.01,'Millimetres':.001,'Inches':inch,'Feet':foot,'Meters':1,'Yards':3*foot,'Rods':16.5*foot,'Miles':5280*foot,'Miles (nautical)':1852,'Kilometres':1000,
 'Feet/minute':foot/60,'Meters/second':1,'Kilometres/hour':1/3.6,
 'Grams':.001,'Kilograms':1,'Ounces':pound/16,'Pounds':pound,'Tons (long)':2240*pound,'Tons (short)':2000*pound,'Tons (metric)':1000}
SPELLED={'Gallon (US)':'Gallons (US)','Gallons(US)':'Gallons (US)','Gallons(British)':'Gallons (British)','Cubic Ft':'Cubic Feet','Cubic Cm':'Cubic Centimetres',
 'Cubic centimetres':'Cubic Centimetres','Cubic inches':'Cubic Inches'}
def conversions(operation):
 """The list as the form of this operation offers it: the value of each choice and its words."""
 id,state=s.start(operation)
 s.request(action='answer',id=id,token=state['token'],value=columns([1]));state=s.wait(id);prompt=state['prompt'];s.close(id)
 assert prompt['name']=='conversion',prompt
 return [(o['value'],o['label']) for o in prompt['options']]
try:
 listed=conversions('ConvertUnits');wrong=[]
 assert listed==conversions('ConvertUnitsScreen'),'the worksheet command and the calculator offer different conversions'
 assert len(listed)==68==len({label for _,label in listed}),(len(listed),'each conversion is offered once')
 for value,label in listed:
  source,target=label.split(' to ')
  cells=s.run('ConvertUnits',{'data':columns([0,100,1000000]),'conversion':value})['frames'][0]['cells']
  title,*got=[c['text'] for c in sorted(cells,key=lambda c:c['row'])];got=[float(v) for v in got]
  if title!='Column 1 {'+target+'}':wrong.append((label,'the result is headed',title))
  if source.startswith('Degrees'):
   wanted=[(v-32)/1.8 if source=='Degrees (F)' else v*1.8+32 for v in (0,100,1000000)]
   if any(abs(a-b)>1e-9*max(1,abs(b)) for a,b in zip(got,wanted)):wrong.append((label,got,wanted))
  else:
   exact=UNITS[SPELLED.get(source,source)]/UNITS[SPELLED.get(target,target)]
   if got[0]!=0 or abs(got[2]/1e6/exact-1)>=1e-5 or abs(got[1]/100/exact-1)>=1e-5:wrong.append((label,got[2]/1e6,'where the definitions give',exact))
 assert not wrong,wrong
 results.append({'operation':'ConvertUnits, every conversion','result':'pass','frames':[]});print('PASS 68 conversions of units agree with the definitions of their units',flush=True)
except Exception as e:
 results.append({'operation':'ConvertUnits, every conversion','error':str(e)});print('FAIL ConvertUnits, every conversion',str(e)[:700],flush=True)
s.finish()
(ROOT/'FullEngine/publish/data-graphics-test-results.json').write_text(json.dumps(results,indent=2)+'\n')
assert all('error' not in r for r in results)
