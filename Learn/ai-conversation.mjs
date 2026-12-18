// Mac AI dock: reuse Learning's sanitized rich output.
import {richText,bindRichText} from './Upstream/Learning/rich-text.mjs';
// The paired card's plot is Windows' own module (Learning/paired-difference-plot.mjs at v5.3.49), copied whole.
import {pairedDifferencePlot} from './paired-difference-plot.mjs';
const messages=document.getElementById('messages');
// The reading place and the selected text across a re-render of the whole conversation. These four functions are the
// Learning package's conversation-view.mjs as it stood at learning-v2.1.0, kept here as the dock's own. From
// learning-v2.1.1 that module also follows the box it restores, by Learning's own rule of 80 pixels, and here that
// moved a reader who had scrolled back 5 pixels. The dock follows by Windows' dock rule, below, and Windows' dock page
// does not use that module either.
// Selection endpoints are stored one by one: a Range alone loses a backwards selection. Message ids survive re-renders.
function endpoint(container,node,offset){
 const element=node?.nodeType===1?node:node?.parentElement;
 const body=element?.closest('.message-body'),message=body?.closest('[data-message-id]');
 if(!body||!message||!container.contains(message))return null;
 const range=container.ownerDocument.createRange();
 range.selectNodeContents(body);range.setEnd(node,offset);
 // The end of one node and the start of the next have the same text offset, but WebKit can copy an extra paragraph
 // break for the former. Keep which side of the boundary was selected.
 const end=node.nodeType===3?node.length:node.childNodes.length;
 return {id:message.dataset.messageId,offset:range.toString().length,backward:offset===end};
}
function resolve(container,point){
 if(!point)return null;
 const message=Array.from(container.querySelectorAll('[data-message-id]')).find(x=>x.dataset.messageId===point.id);
 const body=message?.querySelector('.message-body');if(!body)return null;
 const walker=container.ownerDocument.createTreeWalker(body,4); // SHOW_TEXT; offsets are DOM UTF-16 offsets.
 let remaining=point.offset,last=null,node;
 while((node=walker.nextNode())){
  if(remaining<node.length||(remaining===node.length&&point.backward))return [node,remaining];
  remaining-=node.length;last=node;
 }
 return last?[last,last.length]:[body,0];
}
// `follow` is set by render, by the dock's rule.
function conversationReading(container){
 const selection=container.ownerDocument.defaultView.getSelection();
 return {top:container.scrollTop,left:container.scrollLeft,follow:false,
  anchor:endpoint(container,selection?.anchorNode,selection?.anchorOffset),
  focus:endpoint(container,selection?.focusNode,selection?.focusOffset)};
}
function restoreConversationReading(container,reading){
 if(reading){
  const anchor=resolve(container,reading.anchor),focus=resolve(container,reading.focus);
  if(anchor&&focus)container.ownerDocument.defaultView.getSelection().setBaseAndExtent(...anchor,...focus);
  container.scrollLeft=reading.left;
  container.scrollTop=reading.follow?container.scrollHeight:reading.top;
 }else container.scrollTop=container.scrollHeight; // First display, another conversation or a new question.
}
let generation=null;
let lastUserID=null;
let lastFollowedTop=null;
// The end of the conversation, as on Windows (Learning/conversation.mjs): within 4 CSS pixels of it.
const atEnd=()=>messages.scrollTop+messages.clientHeight>=messages.scrollHeight-4;
// While the view follows a reply, the browser's own scroll anchoring is off, as on Windows. A change of width wraps the
// lines again; anchoring would then move the view by itself, and that would be taken for the reader scrolling back.
// A reader who did scroll back has anchoring again, which keeps their lines in view through the same change.
function follows(top){
 lastFollowedTop=top;
 messages.style.overflowAnchor=top===null?'':'none';
}
function heardScroll(){
 if(atEnd()){
  // Back at the end. Selected text still holds the view, as it does in render.
  const selection=messages.ownerDocument.defaultView.getSelection();
  if(lastFollowedTop!==null||!selection||selection.isCollapsed)follows(messages.scrollTop);
 }else if(lastFollowedTop!==null&&Math.abs(messages.scrollTop-lastFollowedTop)>=1)follows(null);
}
// WebKit can finish scrolling or laying out the native pane after render returns.
messages.addEventListener('scroll',heardScroll);
new ResizeObserver(heardScroll).observe(messages);
const post=value=>window.webkit?.messageHandlers.statsDirectAI.postMessage(value);
// Copy answers: the host copies its own text for the block shown, or says that it could not match it.
const copyInHost=value=>{const handler=window.webkit?.messageHandlers.statsDirectAICopy;return handler?handler.postMessage(value).then(copied=>copied===true,()=>false):false;};
// A button that rich-text.mjs's renderer put in a code block's bar, above the block's code.
const codeBlockButton=element=>element.matches('.code-block>.code-actions>button')&&!!element.parentElement.parentElement.querySelector(':scope>pre>code');
function groupRCode(body, row, state, expanded) {
 const buttons=Array.from(body.querySelectorAll('.code-block>.code-actions>button[data-code=r]'));
 if(!buttons.length)return;
 const blocks=buttons.map(button=>button.closest('.code-block'));
 const disclosure=document.createElement('details'),summary=document.createElement('summary');
 disclosure.dataset.rBlock=row.id;
 disclosure.open=expanded.has(row.id);
 summary.textContent='Suggested R code';
 disclosure.append(summary);
 let matches=true;
 for(const [index,button] of buttons.entries()){
  matches=matches&&Array.isArray(row.rBlockTexts)&&blocks[index].querySelector(':scope>pre>code').textContent===row.rBlockTexts[index];
  if(buttons.length>1){
   const name='R block '+(index+1),label=button.parentElement.querySelector('span');
   if(label)label.textContent=name;
   blocks[index].setAttribute('role','group');
   blocks[index].setAttribute('aria-label',name);
  }
  if(state.runRInSession){
   button.textContent=buttons.length===1?'Run in this R session':'Run this block';
   button.disabled=!!row.pending||!row.canRun||!matches;
  }
  if(row.unavailableRInputs)button.remove();
  disclosure.append(blocks[index]);
 }
 if(state.scriptRCode&&blocks.length>1){
  const actions=document.createElement('div');
  actions.className='reply-code-actions';
  const allMatch=matches&&blocks.length===row.rBlockTexts?.length&&!row.pending&&!state.busy;
  for(const [action,title] of [['copyAllR','Copy all R code'],state.runRInSession?['runAllR','Run all blocks']:['openAllR','Open all in R']]){
   const button=document.createElement('button');
   button.type='button';
   button.dataset.replyCode=action;
   button.textContent=title;
   button.disabled=!allMatch||(action==='runAllR'&&!row.canRun);
   button.addEventListener('click',async()=>{
    const shown=Array.from(disclosure.querySelectorAll(':scope>.code-block>pre>code'),code=>code.textContent);
    const payload={action,generation:state.generation,messageID:row.id,blocks:shown};
    if(action==='copyAllR'){
     if(await copyInHost(payload)){button.textContent='Copied';setTimeout(()=>button.textContent=title,1500);}
    }else post(payload);
   });
   actions.append(button);
  }
  disclosure.append(actions);
 }
 // Host-generated row coverage stays visible even while code and Data used are folded.
 if(row.subsetNotice){
  const note=document.createElement('p');
  note.className='worksheet-subset';
  const label=document.createElement('strong');
  label.textContent=row.subsetNotice;
  note.append(label);
  body.append(note);
 }
 body.append(disclosure);
}
// AI Assist's local receipt under a reply: the ranges its bounded reads used. It is built
// from text only (workbook and sheet names come from files) and stays outside the reply body, so the reading position
// and the R block numbering are unaffected. The provider never receives it.
function receipt(row,opened){
 if(row.role!=='assistant')return null;
 if(Array.isArray(row.dataUsed)&&row.dataUsed.length){
  const details=document.createElement('details'),summary=document.createElement('summary'),list=document.createElement('ul');
  details.className='data-used';details.dataset.receipt=row.id;details.open=opened.has(row.id);
  summary.textContent='Data used';
  for(const line of row.dataUsed){const item=document.createElement('li');item.textContent=String(line);list.append(item);}
  details.append(summary,list);return details;
 }
 return null;
}
// The record kept under "Continue to analysis" (Windows conversation.mjs, 5.3.43): the method chosen, the selection it
// used and, after a sample card, the counts and the reason for the choice. It is built from text only and is no part of
// the reply's text, so it is never sent with a later question.
function decision(row){
 const choice=row.worksheetDecision;
 if(row.role!=='assistant'||!choice||typeof choice.method!=='string'||typeof choice.selection!=='string')return null;
 const record=document.createElement('div'),method=document.createElement('strong'),selection=document.createElement('div');
 record.className='worksheet-decision';
 method.textContent=choice.method;
 selection.textContent='Selection at Continue · '+choice.selection;
 record.append(method,selection);
 if(typeof choice.reason==='string'&&choice.reason){
  const reason=document.createElement('p');
  reason.textContent=choice.reason;
  record.append(reason);
 }
 return record;
}
let startersShown=false;
let actionsShown=false;
function worksheetStarters(generation){
 const group=document.createElement('div');
 group.className='worksheet-starters';
 group.setAttribute('role','group');
 group.setAttribute('aria-label','Getting started with a workbook');
 for(const [starter,label,help] of [['openExample','Open example workbook','Opens the bundled example workbook in a new tab.'],['workbookHelp','Workbook help','Opens the Help topic about workbooks.']]){
  const button=document.createElement('button');
  button.type='button';
  button.dataset.worksheetStarter=starter;
  button.textContent=label;
  button.title=help;
  button.addEventListener('click',()=>post({action:'worksheetStarter',generation,starter}));
  group.append(button);
 }
 return group;
}
function worksheetActions(cards,generation){
 const fragment=document.createDocumentFragment();
 for(const card of cards){
  const group=document.createElement('section');
  group.className='worksheet-action';
  group.dataset.worksheetAction=card.id;
  group.dataset.token=card.token;
  group.setAttribute('role','group');
  group.setAttribute('aria-label',card.label);
  for(const item of card.items){
   if(item.kind==='button'){
    const button=document.createElement('button');
    button.type='button';
    button.id=item.id;
    button.dataset.worksheetAction=item.id;
    button.textContent=item.text;
    if(item.help){
     button.title=item.help;
     button.setAttribute('aria-description',item.help);
    }
    button.disabled=item.enabled!==true;
    // The paired card's plot button says whether its plot is shown (Windows conversation.mjs, aria-expanded).
    if(typeof item.expanded==='boolean')button.setAttribute('aria-expanded',String(item.expanded));
    button.addEventListener('click',()=>post({action:'worksheetAction',generation,token:card.token,id:item.id}));
    group.append(button);
   }else if(item.kind==='text'){
    const line=document.createElement('p');
    line.className='worksheet-action-text';
    line.id=item.id;
    line.textContent=item.text;
    if(['heading','secondary','status'].includes(item.emphasis))line.dataset.emphasis=item.emphasis;
    group.append(line);
   }else if(item.kind==='plot'&&item.plot){
    // The paired differences, drawn where Windows draws them: under the card's results and above its choices.
    const figure=pairedDifferencePlot(item.plot);
    figure.id=item.id;
    group.append(figure);
   }
  }
  fragment.append(group);
 }
 return fragment;
}
function focusWorksheetAction(cardID,itemID){
 const buttons=[...messages.querySelectorAll('button[data-worksheet-action]:enabled')];
 const target=buttons.find(button=>button.dataset.worksheetAction===itemID
   &&button.closest('section[data-worksheet-action]').dataset.worksheetAction===cardID)
   ??buttons.find(button=>button.closest('section[data-worksheet-action]').dataset.worksheetAction===cardID)
   ??buttons[0];
 if(!target)return false;
 target.focus({preventScroll:true});
 return true;
}
function render(state){
 const newConversation=state.generation!==generation;
 const focused=!newConversation
  ?messages.ownerDocument.activeElement?.closest('button[data-worksheet-action]'):null;
 const focusedCard=focused?.closest('section[data-worksheet-action]')?.dataset.worksheetAction;
 const active=messages.ownerDocument.activeElement;
 const focusedCode=!newConversation&&active?.closest('details[data-r-block]');
 const codeFocusIndex=focusedCode?Array.from(focusedCode.querySelectorAll('summary,button')).indexOf(active):-1;
 // A newly sent question resets the reading position; streaming then follows while at the foot.
 const latestUser=state.messages.findLast(row=>row.role==='user')?.id??null;
 const reading=state.generation===generation&&latestUser===lastUserID?conversationReading(messages):null;
 const selection=messages.ownerDocument.defaultView.getSelection();
 const hasSelection=selection&&!selection.isCollapsed;
 // Windows' rule (Learning/conversation.mjs): the view follows a growing reply only from the end, or from where it was
 // last left following, which a status change can put further from the end without the reader having scrolled back.
 // A scroll back of 5 pixels or more keeps its place. The shared reading still keeps the place and the selected text;
 // its wider margin of 80 pixels is Learning's and is not used here.
 if(reading)reading.follow=!hasSelection&&(atEnd()||(lastFollowedTop!==null&&Math.abs(reading.top-lastFollowedTop)<1));
 lastUserID=latestUser;
 const expanded=state.generation===generation&&state.collapseR
  ?new Set(Array.from(messages.querySelectorAll('details[data-r-block][open]'),block=>block.dataset.rBlock))
  :new Set();
 const opened=state.generation===generation
  ?new Set(Array.from(messages.querySelectorAll('article>details[data-receipt][open]'),block=>block.dataset.receipt))
  :new Set();
 generation=state.generation;
 const fragment=document.createDocumentFragment();
 if(!state.messages.length){const p=document.createElement('p');p.className='intro';p.textContent=state.introduction;fragment.append(p);}
 for(const row of state.messages){
  const article=document.createElement('article');article.className='message '+row.role;article.dataset.messageId=row.id;
  const label=document.createElement('div');label.className='message-label';label.textContent=row.role==='user'?'You':'StatsDirect AI'+(row.model&&!row.local?' · '+row.model:'');article.append(label);
  if(row.context){const scope=document.createElement('p');scope.className='scope';scope.textContent=row.context;article.append(scope);}
  const body=document.createElement('div');body.className='message-body';
  if(row.role==='assistant'){
   body.innerHTML=richText(row.text);
   // Copy, Open in R and Run are rich-text.mjs's buttons on a code block. Raw HTML that marked passes through in a reply's
   // text can carry their attribute; that is no block, and no host's reading counts it, so it does not act as one here.
   for(const element of body.querySelectorAll('[data-code]'))if(!codeBlockButton(element))element.removeAttribute('data-code');
  }else {body.classList.add('user-text');body.textContent=row.text;}
  article.append(body);
  const used=receipt(row,opened);if(used)article.append(used);
  const chosen=decision(row);if(chosen)article.append(chosen);
  fragment.append(article);
  const approvedGeneration=state.generation;
  if(row.role==='assistant'&&state.collapseR)groupRCode(body,row,state,expanded);
  // Both buttons send the block's text as shown, and Open in R and Run the code of the R blocks before it; the host uses
  // only its own reading of the saved reply (code-blocks.mjs).
  bindRichText(body,{copy:code=>copyInHost({generation:approvedGeneration,messageID:row.id,code}),
   openR:(code,info)=>post({action:state.runRInSession?'runR':'openR',generation:approvedGeneration,messageID:info.messageID,blockIndex:info.blockIndex,before:info.before,code})});
  if(row.pending)body.querySelectorAll('[data-code]').forEach(button=>button.disabled=true);
 }
 fragment.append(worksheetActions(state.worksheetActions??[],state.generation));
 if(state.worksheetStarters)fragment.append(worksheetStarters(state.generation));
 messages.replaceChildren(fragment);
 restoreConversationReading(messages,reading);
 // Where the view was left when it followed, read back from the page: the place a later status change is measured from.
 const followedTop=(!reading||reading.follow)?messages.scrollTop:null;
 // Focusing a card button can collapse the reader's selected reply text in WebKit.
 if(focusedCard!==undefined&&!hasSelection)focusWorksheetAction(focusedCard,focused.dataset.worksheetAction);
 if(codeFocusIndex>=0&&!hasSelection){
  const disclosure=Array.from(messages.querySelectorAll('details[data-r-block]')).find(item=>item.dataset.rBlock===focusedCode.dataset.rBlock);
  disclosure?.querySelectorAll('summary,button')[codeFocusIndex]?.focus({preventScroll:true});
 }
 // Show the workbook starters on arrival and when the host explicitly reopens them.
 if(state.worksheetStarters&&(!startersShown||state.revealWorksheetActions)){
  messages.querySelector('.worksheet-starters')?.scrollIntoView({block:'nearest'});
 }else if(state.worksheetActions?.length&&(state.revealWorksheetActions
   ||(!state.messages.length&&(newConversation||!actionsShown)))){
  messages.querySelector('.worksheet-action')?.scrollIntoView({block:'nearest'});
 }
 startersShown=!!state.worksheetStarters;
 actionsShown=!!state.worksheetActions?.length;
 follows(followedTop);
}
window.StatsDirectAIConversation={render,worksheetStarters,worksheetActions,focusWorksheetAction,decision};
post({action:'ready'});
