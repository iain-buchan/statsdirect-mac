#!/usr/bin/python3
"""Report-assistant fixture: synthetic local protocol only, no account or network."""
import json, os, sys
from pathlib import Path
home=Path(os.environ['CODEX_HOME'])
assert home.name=='chatgpt-mock' and 'OPENAI_API_KEY' not in os.environ
signed=False
threads={}
pending={}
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
def finish(thread,text):
 send({'method':'item/agentMessage/delta','params':{'threadId':thread,'turnId':'turn','itemId':'answer','delta':text}})
 send({'method':'turn/completed','params':{'threadId':thread,'turn':{'id':'turn','status':'completed'}}})
def tool(thread,name,args):
 ident=name+'-'+thread;pending[ident]=(thread,name)
 send({'id':ident,'method':'item/tool/call','params':{'threadId':thread,'turnId':'turn','callId':ident,'tool':name,'arguments':args}})
for line in sys.stdin:
 request=json.loads(line)
 with (home/'requests.jsonl').open('a') as f:f.write(json.dumps(request)+'\n')
 method=request.get('method');params=request.get('params',{})
 if method=='initialized':continue
 if method is None:
  thread,name=pending.pop(request['id']);assert request['result']['success'],request
  data=json.loads(request['result']['contentItems'][0]['text'])
  if name=='statsdirect_read_document':
   assert data==threads[thread]['report']
   tool(thread,'statsdirect_method_help',{'operation':'TPaired'})
  else:
   assert data['operation']=='TPaired' and 'paired' in data['text'].lower()
   finish(thread,'The mean paired difference is about 56.1. Interpret its confidence interval separately from the limits of agreement. Pairing comes from the study design. What difference would matter in practice?\n\n**Interpretation**\n\n| Estimate | Meaning |\n| --- | --- |\n| 56.1 | Mean difference |\n\nMean notation: $\\bar{x}$\n\nExample to review:\n```r\nx <- c(1, 2, 3)\nmean(x)\n```')
  continue
 result={}
 if method=='initialize':pass
 elif method=='account/read':result={'account':{'type':'chatgpt','email':'fixture@example.invalid','planType':'plus'} if signed else None}
 elif method=='account/login/start':signed=True;result={'loginId':'fixture','authUrl':'https://auth.openai.com/authorize?state=fixture'}
 elif method=='thread/start':
  assert params['serviceName']=='statsdirect-report-assistant'
  instructions=' '.join(params['baseInstructions'].split())
  for phrase in ('report interpretation and statistical methods assistant',
                 'When you offer an alternative method, or an answer that differs from the reported result, include the R code for it in the same reply.',
                 'agreement), the R code must also draw the Bland–Altman plot',
                 'Do not replace the plot or the limits with a sentence.',
                 'Set the vertical axis to show all finite paired differences, the mean difference and both limits of agreement. In base R, pass ylim = range(c(d, mean(d), loa), finite = TRUE) to plot(), where loa contains the two limits.',
                 'If agreement is relevant to the request and you cannot tell whether the original analysis included it, ask whether to include it.',
                 *AGREEMENT_PLOT_RULES):
   assert phrase in instructions, phrase
  # Windows' sentences for the paired Bayesian level (tests/Learning/WorksheetAnalysis.cs BayesianIntervalRules, ReportMatchRule
  # and DefinedPosteriorRules, 5.3.32: pull request 93 at b07435c5), and its definition of the field a shared report's focused
  # result may carry.
  for phrase in ("Use the interval level the user explicitly requests.",
                 "use the confidence level of the mean difference from a permitted read of that result in this turn or from details the user supplied",
                 "If that result's level is unknown, ask which level to use instead of assuming 95%.",
                 "For a new paired Bayesian analysis with no existing result to match, say in the reply that 95% is used, and use it, if the user gives no level.",
                 "the equal-tailed credible interval for the mean has the same limits as the two-sided paired t confidence interval at the same level using the same complete pairs and subtraction order",
                 "Otherwise state the equivalence conditionally.",
                 "State the level of each interval. Quote figures only from a current permitted read, shared output or details the user supplied. Do not work out new figures yourself, such as an interval at a level the report does not show or a posterior probability; say that the R code prints them.",
                 "Claim a match to the report only when these conditions and its interval level are established from a current permitted read or details the user supplied. Otherwise state the equivalence conditionally.",
                 "With n >= 2 and sd(d) > 0, under the stated normal model for paired differences with the reference prior p(mu, sigma) proportional to 1/sigma, the equal-tailed credible interval for the mean has the same limits",
                 "If there are fewer than two complete pairs or the differences are constant, explain that this reference-prior posterior is undefined.",
                 "Do not infer its level from the agreement limits, a predictive interval, an earlier reply or current analysis settings.",
                 "Use the original analysis's level for the ordinary limits of agreement unless the user asks to change those limits.",
                 "In shared report results, pairedMeanConfidencePercent is the displayed confidence level of that result's mean difference, as a percentage.",
                 "pairedAgreementConfidencePercent is the displayed level of that result's ordinary limits of agreement, as a percentage.",
                 "agreementRCodeNote is StatsDirect's guidance for R code that prints those limits. It does not request R code."):
   assert phrase in instructions, phrase
  assert params['sandbox']=='read-only' and params['environments']==[] and params['ephemeral']
  assert not {t['name'] for t in params['dynamicTools']}&{'statsdirect_run_analysis','statsdirect_open_analysis'}
  thread='report-'+str(len(threads));threads[thread]={};result={'thread':{'id':thread},'model':'report-fixture'}
 elif method=='turn/start':
  assert params['sandboxPolicy']=={'type':'readOnly','networkAccess':False}
  thread=params['threadId'];payload=json.loads(params['input'][0]['text'].split('\n',1)[1]);context=json.loads(payload['referenceContext'])
  assert all(set(row)=={'role','text'} for row in payload['conversation'])
  assert not any(s in json.dumps(payload) for s in ['HIDDEN_RECORD_SECRET','UNSHARED_SCRIPT','UNSHARED_WORKBOOK','UNRELATED_REPORT'])
  question=payload['conversation'][-1]['text']
  # The program's own lines for the question (Sources/ChatGPTTutor.swift AIQuestionNotes) are in its first line, never in the JSON.
  first=params['input'][0]['text'].split('\n',1)[0]
  assert 'For this question:' not in params['input'][0]['text'].split('\n',1)[1]
  send({'id':request['id'],'result':{'turn':{'id':'turn'}}})
  if question=='NO_SHARING':
   assert context['documents']==[] and 'currentReport' not in context
   assert 'pairedMeanConfidencePercent' not in json.dumps(payload)
   assert 'For this question:' not in first, first
   assert 'PRIVATE_REPORT' not in json.dumps(payload)
   finish(thread,'A confidence interval describes uncertainty in an estimate; share the report to discuss its particular results.');continue
  if question=='REPORT_TEST':
   report=context['currentReport'];threads[thread]['report']=report
   assert report['kind']=='report' and report['snapshot'] and report['title']=='PRIVATE_REPORT'
   assert report['focusedResult']['operation']=='TPaired' and '56.111' in report['text']
   assert report['focusedResult']['pairedMeanConfidencePercent']==95, report['focusedResult']
   # The focused result is the paired t test: the line says whether its displayed text gives limits of agreement, and which
   # way the paired difference runs.
   included = ("For this question: the analysis in the report included agreement (its results give limits of "
               "agreement). This line does not ask for R code or for an alternative: the user's message decides that. "
               "If you give R code for an alternative to it, the same script must also draw the Bland–Altman plot of "
               "each within-pair difference against the mean of its pair, with lines for the mean difference and the "
               "ordinary limits of agreement, and print those limits. Do not replace the plot or the limits with a "
               "sentence. Use the agreement confidence level shown in the StatsDirect report or set for this analysis. "
               "Compute the ordinary limits as mean(d) ± qnorm((1 + agreement_level)/2) × sd(d), where d contains the same "
               "complete paired differences in the same subtraction order and agreement_level is a proportion. If you "
               "cannot determine the confidence level, read it from the report with statsdirect_read_report_results when "
               "that tool is available, and ask for it only if the report does not show it. Title the plot “Mean "
               "difference and [level]% limits of agreement” and omit the in-plot legend. "
               "Set the vertical axis to show all finite paired differences, the mean difference and both limits of agreement. "
               "In base R, pass ylim = range(c(d, mean(d), loa), finite = TRUE) to plot(), where loa contains the two limits.")
   omitted='For this question: the analysis in the report did not include agreement. Leave the Bland–Altman plot and the limits of agreement out of any R code unless the user asks for them.'
   direction="For this question: StatsDirect's paired difference is the first-named measurement minus the second-named (“differences between A and B” means A minus B). Here the mean of the differences is above zero: the first-named measurement is higher on average than the second-named. A change described from the first-named to the second-named is therefore a decrease, not an increase."
   gives='limits of agreement' in report['focusedResult']['text'].lower()
   assert first.count(included)==(1 if gives else 0) and first.count(omitted)==(0 if gives else 1) and first.count(direction)==1, first
   assert gives, 'the fixture ran the paired t test with its agreement analysis'
   # The displayed level of its limits of agreement follows, as on Windows (QuestionLines.ForSnapshot and ForResult): the
   # focused result's own note, word for word, before any data line.
   level=('For this result: the displayed ordinary limits of agreement are at 95%. If you provide R code that prints those '
          'limits, set agreement_level <- 0.95 unless the user asks to change the limits of agreement. This note does not ask for R code.')
   assert report['focusedResult']['pairedAgreementConfidencePercent']==95 and report['focusedResult']['agreementRCodeNote']==level, report['focusedResult']
   # Before it, the displayed level of the mean's interval, as on Windows 5.3.36 (QuestionLines.ForResult, e8ab4490).
   mean=('For this result: the displayed confidence interval for the mean difference is at 95%. If you provide R code for a '
         'Bayesian alternative to this result, set bayesian_level <- 0.95 unless the user asks for another level. This note does not ask for R code.')
   assert first.count(level)==1 and first.count(mean)==1 and first.count('For this result:')==2, first
   assert first.index(direction)<first.index(mean)<first.index(level), first
   assert 'the workbook is shared' not in first or first.index(level)<first.index('For this question: the workbook is shared'), first
   assert 'the user has allowed StatsDirect to read the report in front' not in first, 'only the worksheet AI Assist asks for a report to be allowed: '+first
   assert ('the workbook is shared, and its current selection can be read' in first)==any(d['kind']=='grid' for d in context['documents']), first
   assert report['chartCount']>0 and report['chartImagesIncluded'] is False
   assert len(context['documents'])==1 and context['documents'][0]['kind']=='report'
   tool(thread,'statsdirect_read_document',{'documentId':report['documentId']});continue
  if question=='CANCEL_TEST':continue
  finish(thread,'A conceptual follow-up based on our conversation.');continue
 elif method in ['thread/unsubscribe','turn/interrupt','account/login/cancel']:pass
 else:raise AssertionError(method)
 send({'id':request['id'],'result':result})
