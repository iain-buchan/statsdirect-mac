"""Graphics > Options: the choices Windows offers there, charts that follow them, and the saved form a later session takes."""
import re
from test_menu import Session, columns, ROOT
FIRST={'useColour':True,'boxAxes':False,'titleFont':'Arial;1;22pt','labelFont':'Arial;0;15pt','markers':'|'.join(
 f'{shape};{colour};1;{line};0;6' for shape,colour,line in ((1,'64,105,156',0),(2,'158,65,62',1),(3,'127,154,72',2),(4,'105,81,133',3),(5,'60,141,163',0),
  (6,'204,123,56',1),(7,'79,129,189',2),(8,'192,80,77',3),(1,'155,187,89',0),(2,'128,100,162',1)))}
LINES={'n':2,'Y1new':columns([2,4,3,5]),'X1new':columns([1,2,3,4]),'Y2new':columns([5,3,4,2]),'X2new':columns([1,2,3,4])}
passed=0
def check(what,good,detail=''):
 global passed
 assert good,(what,detail)
 passed+=1
def form(s,saved=None):
 id,state=s.start('GraphicsOptions',saved)
 assert state['prompt']['kind']=='fields' and state['prompt']['name']=='graphicsOptions',state
 return id,state
def values(state):return {f['name']:f['defaultValue'] for f in state['prompt']['fields']}
def answer(s,id,state,value):
 result=s.request(action='answer',id=id,token=state['token'],value=value);assert not result.get('error'),result
 return s.wait(id)
def options(s,saved=None):
 """What the engine holds, in the saved form: the form saved as it opens."""
 id,state=form(s,saved);result=answer(s,id,state,values(state));assert result['state']=='complete',result
 s.close(id);return result['graphicsOptions']
def chart(s,saved=None,operation='ScatterPlot'):
 result=s.run(operation,{'n':1,'Ynew':columns([2,4,3,5]),'Xnew':columns([1,2,3,4])},{'graphics':saved} if saved is not None else None)
 assert result['state']=='complete' and '<svg' in result['html'],result.get('error')
 return re.sub(r'(id|clip-path)="[^"]*"','',result['html'][result['html'].index('<svg'):result['html'].index('</svg>')])
s=Session()
try:
 id,state=form(s);fields=state['prompt']['fields'];first=values(state)
 check('the two choices of Windows, in its words',[(f['label'],f['kind'],f['defaultValue']) for f in fields[:2]]==[('Do not use colour in graphs','boolean',False),('Box in all axes (top and right hand lines)','boolean',False)],fields[:2])
 check('two fonts and ten series, each in a section of its own',list(dict.fromkeys(f['group'] for f in fields[2:]))==['Title font','Axis label font',*(f'Series {i}' for i in range(1,11))])
 check('a font has a family, a style and a size',[(f['name'],f['defaultValue']) for f in fields if f['group']=='Title font']==[('titleFamily','Arial'),('titleStyle','1'),('titleSize',22)],fields[2:5])
 check('a series has a marker style, a colour, a line style and a thickness',[(f['label'],f['kind'],f['defaultValue'],len(f['options'] or [])) for f in fields if f['group']=='Series 2']==
  [('Marker style','select','2',8),('Marker colour','colour','#9e413e',0),('Line style','select','1',5),('Line thickness','select','1',4)])
 fonts=[o['value'] for o in fields[2]['options']];check('only installed fonts are offered','Arial' in fonts and 'Georgia' in fonts and fonts==sorted(fonts,key=str.lower),fonts)
 for change,said in (({'colour3':'red'},'Choose the marker colour of series 4.'),({'colour0':'#12345'},'Choose the marker colour of series 1.'),({'shape9':'9'},'Choose the marker style of series 10.'),
   ({'line0':'5'},'Choose the line style of series 1.'),({'width1':'0'},'Choose the line thickness of series 2.'),({'titleFamily':"x';}"},'Choose a listed font for the title.'),
   ({'labelSize':200},'Enter a font size from 4 to 96 points for the axis labels.'),({'titleSize':''},'Enter a finite number, using a decimal point if needed.'),({'noColour':'no'},'Choose every graphics option.')):
  state=answer(s,id,state,{**first,**change});check('refused: '+said,state['state']=='input' and state['prompt']['error']==said,state.get('prompt',{}).get('error'))
 s.close(id)
 check('a refused or cancelled form changes nothing',options(s)==FIRST,options(s))
 plain=chart(s);check('a first chart is in Arial and in the colour of series 1',"font-family:'Arial'" in plain and '#40699C' in plain and 'Georgia' not in plain,plain[:900])
 changed={**first,'boxAxes':True,'titleFamily':'Georgia','titleStyle':'3','titleSize':18,'labelFamily':'Verdana','labelStyle':'0','labelSize':'12.5','shape0':'3','colour0':'#c81e64','line0':'1','width0':'2'}
 id,state=form(s);state=answer(s,id,state,changed);saved=state['graphicsOptions'];s.close(id)
 check('the saved form is that of Windows',saved=={'useColour':True,'boxAxes':True,'titleFont':'Georgia;3;18pt','labelFont':'Verdana;0;12.5pt','markers':'3;200,30,100;2;1;0;6|'+FIRST['markers'].split('|',1)[1]},saved)
 drawn=chart(s)
 check('new charts follow the options',"font-family:'Verdana'" in drawn and "font-family:'Arial'" not in drawn and '#C81E64' in drawn and '#40699C' not in drawn,drawn[:900])
 check('boxed axes, another marker and other fonts change the drawing',drawn!=plain)
finally:s.finish()
second=Session()
try:
 check('a later session draws the same chart from the saved options',chart(second,saved)==drawn)
 check('a run that brings no options leaves them as they are',chart(second)==drawn)
 id,state=form(second,{'graphics':saved});check('its form opens with them',values(state)=={**changed,'labelSize':12.5},values(state));second.close(id)
 grey=chart(second,{**saved,'useColour':False});check('without colour the series is black','#C81E64' not in grey and '#000000' in grey,grey[:900])
 check('the first options come back',options(second,{'graphics':FIRST})==FIRST and chart(second)==plain)
finally:second.finish()
third=Session()
try:
 for name,bad in (('markers','1;2|x'),('markers',7),('titleFont','Georgia'),('titleFont','Georgia;0;9999pt'),('labelFont',None),('labelFont',';;'),('boxAxes','yes'),('useColour',[])):
  expected={**saved,name:FIRST[name]}
  check(f'a damaged saved {name} gives way to its default and costs nothing else',options(third,{'graphics':{**saved,name:bad}})==expected,(bad,options(third,{'graphics':{**saved,name:bad}})))
 for bad in ('none',5,[],None):check('options of another kind are left out',chart(third,None if bad is None else bad) is not None)
finally:third.finish()
print(f'PASS: Graphics options ({passed} checks)')
