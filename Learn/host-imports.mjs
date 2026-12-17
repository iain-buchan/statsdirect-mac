// The shared Learning package (Learn/Upstream/Learning, from statisticalhelp) has two imports that each host supplies:
// the lessons the page bundles ('../Content/Learn/lessons.json') and bank.mjs, the provenance shim. This esbuild plugin
// points both at the Mac's files whenever a module inside the package imports them; the Windows build remaps the same two.
import {fileURLToPath} from 'node:url';
import {readFile} from 'node:fs/promises';
const shared=fileURLToPath(new URL('./Upstream/Learning/',import.meta.url));
export const hostImports={name:'statsdirect-learning-host',setup(b){
  // Match the Windows host until the next shared release makes the prose
  // provider-neutral. The upstream checkout and its pinned hashes stay intact.
  b.onLoad({filter:/\/(course-ui|connection|app)\.mjs$/},async ({path})=>{
    if(!path.startsWith(shared))return;
    const source=await readFile(path,'utf8');
    return {contents:source
      .replace('send relevant extracts to OpenAI with your question','send relevant extracts to your selected AI provider with your question')
      .replace('to sign in with ChatGPT, analyses, R sessions and email drafts.','to connect to your AI provider, run analyses and R sessions, and draft emails.')
      .replace('to sign in through your browser. No API key is needed.','to connect to your AI provider.')
      .replace("signedOut:()=>'Choose an AI provider and sign in. Your draft is kept.'",
               "signedOut:(_,settings)=>settings.provider?.id==='claude'?'Set up your Claude API key in AI Options. Your draft is kept.':settings.provider?.id==='microsoftcopilot'?'Sign in with your Microsoft 365 work or school account. Your draft is kept.':settings.providerManaged?'Sign in to use AI. Your draft is kept.':'Choose an AI provider and sign in. Your draft is kept.'")
      .replace("setup:p=>`StatsDirect needs to install", "setup:p=>p==='Claude'?'Set up your Claude API key in AI Options. Your draft is kept.':`StatsDirect needs to install")
      .replace("restoring:p=>`Checking your saved", "restoring:p=>p==='Claude'?'Checking your saved Claude API key. Your draft is kept.':`Checking your saved")
      .replace("offline:p=>`StatsDirect could not reach", "offline:p=>p==='Claude'?'StatsDirect could not reach Claude to check your API key. Your draft is kept. Choose Retry.':`StatsDirect could not reach")
      .replace('const name=accountName(settings);return name?', "if(settings.provider?.id==='claude')return start+' using the saved API key.';const name=accountName(settings);return name?")
      .replace('table.signedOut)(providerName(settings))','table.signedOut)(providerName(settings),settings)')};
  });
  b.onResolve({filter:/^\.\.\/Content\/Learn\/lessons\.json$/},args=>args.importer.startsWith(shared)?{path:fileURLToPath(new URL('../Content/Learn/lessons.json',import.meta.url))}:undefined);
  b.onResolve({filter:/^\.\/bank\.mjs$/},args=>args.importer.startsWith(shared)?{path:fileURLToPath(new URL('./bank.mjs',import.meta.url))}:undefined);
}};
