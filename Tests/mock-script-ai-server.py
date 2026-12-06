#!/usr/bin/python3
"""Local script-assistant transport fixture; no credentials or external calls."""
import json, os, sys, time
from pathlib import Path
home=Path(os.environ['CODEX_HOME'])
assert home.name=='chatgpt-mock'
assert 'OPENAI_API_KEY' not in os.environ
signed=False
threads={}
pending={}
sequence=0
# Pin the shared agreement plot and separate Bayesian interval wording used by the worksheet, report and script prompts.
AGREEMENT_PLOT_RULES=(
 "Use the agreement confidence level shown in the StatsDirect report or set for this analysis.",
 "Compute the ordinary limits as mean(d) ± qnorm((1 + agreement_level)/2) × sd(d), where d contains the same complete paired differences in the same subtraction order and agreement_level is a proportion.",
 "If you cannot determine the confidence level, read it from the report with statsdirect_read_report_results when that tool is available, and ask for it only if the report does not show it.",
 ("When a paired Bayesian R script also prints ordinary limits of agreement, assign bayesian_level and agreement_level "
  "on separate lines as independent numeric proportions, even when both are equal. Use bayesian_level for credible and "
  "posterior predictive intervals and their labels. Use agreement_level for the ordinary limits of agreement, their label "
  "and the Bland–Altman plot title. On a follow-up that changes the Bayesian interval level, keep agreement_level at the "
  "report's original displayed agreement level unless the user explicitly asks to change the limits of agreement. Rebuild "
  "any earlier script that used one level for both. For example, a 90% Bayesian interval after a 95% agreement report uses "
  "bayesian_level <- 0.90 and agreement_level <- 0.95. Check that the explanation, printed interval labels and plot title "
  "match the code before replying."),
 "Title the plot “Mean difference and [level]% limits of agreement” and omit the in-plot legend.",
 "Set the vertical axis to show all finite paired differences, the mean difference and both limits of agreement.",
 "In base R, pass ylim = range(c(d, mean(d), loa), finite = TRUE) to plot(), where loa contains the two limits.",
)
def send(value): print(json.dumps(value),flush=True)
def notify(method,params): send({'method':method,'params':params})
def finish(thread,text):
 notify('item/agentMessage/delta',{'threadId':thread,'turnId':'turn','itemId':'answer','delta':text})
 notify('item/completed',{'threadId':thread,'turnId':'turn','item':{'id':'answer','type':'agentMessage','text':text}})
 notify('turn/completed',{'threadId':thread,'turn':{'id':'turn','status':'completed'}})
for line in sys.stdin:
 request=json.loads(line)
 with (home/'requests.jsonl').open('a') as f: f.write(json.dumps(request)+'\n')
 method=request.get('method');params=request.get('params',{})
 if method=='initialized':continue
 if method is None:
  thread=pending.pop(request['id']); assert request['result']['success'],request
  data=json.loads(request['result']['contentItems'][0]['text'])
  assert data['rowCount']==3 and [c['values'] for c in data['columns']]==[['10','20','30'],['8','17','25']],data
  finish(thread,'I read the three approved worksheet rows. Suggested code:\n```r\nmean(c(10, 20, 30))\n```\nReview and run this code yourself.');continue
 result={}
 if method=='initialize':pass
 elif method=='account/read':result={'account':{'type':'chatgpt','email':'fixture@example.invalid','planType':'plus'} if signed else None}
 elif method=='account/login/start':
  signed=True;result={'type':'chatgpt','loginId':'login','authUrl':'https://auth.openai.com/authorize?state=fixture'}
 elif method=='account/logout':signed=False
 elif method=='thread/start':
  assert params['sandbox']=='read-only' and params['ephemeral'] and params['environments']==[]
  assert params['serviceName']=='statsdirect-script-assistant' and 'R and statistical analysis assistant' in params['baseInstructions']
  # The guidance follows the result's own agreement level and the user's requested scope.
  instructions=' '.join(params['baseInstructions'].split())
  for phrase in ('When you offer an alternative method or answer, include the R code for it in the same reply.',
                 'R code for an alternative to a paired analysis must also draw the Bland–Altman plot',
                 'Do not replace the plot or the limits with a sentence.',
                 'If agreement is relevant to the request and you cannot tell whether the original analysis included it, ask whether to include it.',
                 'Use the agreement confidence level shown in the StatsDirect report or set for this analysis.',
                 'Compute the ordinary limits as mean(d) ± qnorm((1 + agreement_level)/2) × sd(d)',
                 'Title the plot “Mean difference and [level]% limits of agreement” and omit the in-plot legend.',
                 'Set the vertical axis to show all finite paired differences, the mean difference and both limits of agreement. In base R, pass ylim = range(c(d, mean(d), loa), finite = TRUE) to plot(), where loa contains the two limits.',
                 *AGREEMENT_PLOT_RULES):
   assert phrase in instructions, phrase
  # Windows' sentences for the paired Bayesian level (tests/Learning/WorksheetAnalysis.cs BayesianIntervalRules, ScriptMatchRule
  # and DefinedPosteriorRules, 5.3.32: pull request 93 at b07435c5), and where Script AI finds the original level. No result it
  # is sent carries pairedMeanConfidencePercent, and its text does not name it. Script AI works from a script and its output,
  # so it claims a match with the original result, never with a report.
  for phrase in ("Use the interval level the user explicitly requests.",
                 "use the confidence level of the mean difference from a permitted read of that result in this turn or from details the user supplied",
                 "If that result's level is unknown, ask which level to use instead of assuming 95%.",
                 "For a new paired Bayesian analysis with no existing result to match, say in the reply that 95% is used, and use it, if the user gives no level.",
                 "the equal-tailed credible interval for the mean has the same limits as the two-sided paired t confidence interval at the same level using the same complete pairs and subtraction order",
                 "Otherwise state the equivalence conditionally.",
                 "State the level of each interval. Quote figures only from a current permitted read, shared output or details the user supplied. Do not work out new figures yourself, such as an interval at a level the report does not show or a posterior probability; say that the R code prints them.",
                 "Claim a match to the original result only when these conditions and its interval level are established from its shared output or script, a current permitted read or details the user supplied. Otherwise state the equivalence conditionally.",
                 "With n >= 2 and sd(d) > 0, under the stated normal model for paired differences with the reference prior p(mu, sigma) proportional to 1/sigma, the equal-tailed credible interval for the mean has the same limits",
                 "If there are fewer than two complete pairs or the differences are constant, explain that this reference-prior posterior is undefined.",
                 "A t.test call without conf.level uses R's default level of 0.95.",
                 "Do not infer its level from the agreement limits, a predictive interval, an earlier reply or current analysis settings.",
                 "Use the original analysis's level for the ordinary limits of agreement unless the user asks to change those limits.") + ("Identify the original paired t level from its shared output, or from the shared script's conf.level if the relevant call and its level are clear.",):
   assert phrase in instructions, phrase
  assert 'pairedMeanConfidencePercent' not in instructions
  assert 'Claim a match to the report' not in instructions
  names=[t['name'] for t in params['dynamicTools']];assert not set(names)&{'statsdirect_run_analysis','statsdirect_open_analysis'}
  sequence+=1;thread='script-'+str(sequence);threads[thread]=params;result={'thread':{'id':thread},'model':'script-fixture'}
 elif method=='turn/start':
  assert params['sandboxPolicy']=={'type':'readOnly','networkAccess':False}
  thread=params['threadId'];payload=json.loads(params['input'][0]['text'].split('\n',1)[1]);context=json.loads(payload['referenceContext'])
  assert all(set(m)=={'role','text'} for m in payload['conversation']), 'Local export metadata was sent to AI'
  question=payload['conversation'][-1]['text'];result={'turn':{'id':'turn'}}
  # The program's own lines for the question (Sources/ChatGPTTutor.swift AIQuestionNotes) are in its first line, never in the JSON.
  first=params['input'][0]['text'].split('\n',1)[0]
  assert 'For this question:' not in params['input'][0]['text'].split('\n',1)[1]
  # No report is shared in this suite, so no result's level line is sent.
  assert 'For this result:' not in params['input'][0]['text'], first
  shared_script=context.get('currentScript',{}).get('script','')+'\n'+context.get('currentScript',{}).get('output','')
  # A shared script with no paired analysis and no agreement in it gets no line about agreement; a shared workbook gets its line.
  if not any(w in shared_script.lower() for w in ('paired','agreement','altman')):assert 'the analysis in the script' not in first, first
  assert ('the workbook is shared, and its current selection can be read' in first)==any(d['kind']=='grid' for d in context['documents']), first
  if not context['documents']:assert 'For this question:' not in first, first
  send({'id':request['id'],'result':result})
  if question=='PEFR_CONTEXT':
   assert 'before <- c(312' in context['currentScript']['script']
   code=Path(__file__).with_name('ai-pefr.R').read_text()
   finish(thread,'```r\nd <- before - after\n```\nThen analyse:\n```r\n'+code+'\n```');continue
  if question=='PEFR_FOLLOWUP':
   assert context['documents']==[] and 'currentScript' not in context
   finish(thread,'```r\nstopifnot(length(d)==9)\nmean(d)\n```');continue
  if question=='LIVE_R_ACTIONS':
   finish(thread,"First block:\n```r\nlive_first <- 1L\ncat(paste0('LIVE_BLOCK_', 'ONE\\n'))\n```"
    "\nSecond block:\n```r\nstopifnot(!exists('console_ai_must_not_execute', inherits=FALSE))\n"
    "live_keep <- live_keep + 7L\ncat(paste0('LIVE_BLOCK_', 'TWO:', live_keep, ':', exists('live_first', inherits=FALSE), '\\n'))\n```");continue
  if question=='PARTIAL_LIVE_ACTION':
   notify('item/agentMessage/delta',{'threadId':thread,'turnId':'turn','itemId':'answer',
    'delta':"Still replying.\n```r\ncat(paste0('INCOMPLETE_', 'RAN\\n'))\n```"});continue
  if question=='CANCEL_TEST':continue
  if question=='STREAM_TEST':
   assert context['documents']==[] and 'currentScript' not in context
   answer='Earlier reading and copying should stay stable.\n'+''.join(f'Paragraph {i}: Paired measurements, 95% confidence intervals, and Unicode α 🧪.\n' for i in range(180))+'```r\nmean(c(1, 2, 3))\n```\n'
   for step in range(5):
    chunk=(answer if step==0 else '')+f'STREAM_STEP_{step}\n'
    if step>0:answer+=chunk
    else:answer+=f'STREAM_STEP_{step}\n'
    notify('item/agentMessage/delta',{'threadId':thread,'turnId':'turn','itemId':'answer','delta':chunk})
    gate=home/f'stream-step-{step}'
    deadline=time.monotonic()+25
    while not gate.exists():
     assert time.monotonic()<deadline, f'Stream step {step} was not acknowledged'
     time.sleep(.01)
   notify('item/completed',{'threadId':thread,'turnId':'turn','item':{'id':'answer','type':'agentMessage','text':answer}})
   notify('turn/completed',{'threadId':thread,'turn':{'id':'turn','status':'completed'}})
   continue
  if question=='NO_SHARING':
   assert context['documents']==[] and 'currentScript' not in context
   assert 'PRIVATE_SCRIPT' not in json.dumps(payload) and 'PRIVATE_WORKBOOK' not in json.dumps(payload)
   finish(thread,'General R guidance without reading any open documents.');continue
  if question=='DATA_TEST':
   assert context['currentScript']['script']=='PRIVATE_SCRIPT <- c(1, 2, 3)'
   workbook=next(d for d in context['documents'] if d['kind']=='grid');assert workbook['title']=='PRIVATE_WORKBOOK'
   assert first.count('For this question:')==1, first
   pending['read-'+thread]=thread
   send({'id':'read-'+thread,'method':'item/tool/call','params':{'threadId':thread,'turnId':'turn','callId':'cells','tool':'statsdirect_read_data','arguments':{'documentId':workbook['documentId'],'columns':[0,1],'firstRow':2,'lastRow':4}}});continue
  finish(thread,'A scoped R assistance reply.');continue
 elif method in ['turn/interrupt','thread/unsubscribe','account/login/cancel']:pass
 else:raise AssertionError(method)
 send({'id':request['id'],'result':result})
