import { fileURLToPath } from 'node:url';
import {execFileSync} from 'node:child_process';
execFileSync(process.env.PYTHON || 'python3', [fileURLToPath(new URL('../Scripts/import-authored-tutor.py', import.meta.url)), '--verify'], {stdio:'inherit'});
// The package is checked before it is built, and the bundle once it is made (it must carry the package's host contract).
execFileSync(process.env.PYTHON || 'python3', [fileURLToPath(new URL('./import_upstream.py', import.meta.url)), '--verify', '--before-build'], {stdio:'inherit'});
import {build} from '../Grid/node_modules/esbuild/lib/main.js';
// The shared Learning code is the pinned package in Learn/Upstream/Learning (statisticalhelp); host-imports.mjs remaps its two host imports.
import {hostImports} from './host-imports.mjs';
const shared=fileURLToPath(new URL('./Upstream/Learning/',import.meta.url));
const repo=fileURLToPath(new URL('../',import.meta.url));
await build({entryPoints:[shared+'app.mjs'],bundle:true,format:'iife',target:'safari17',absWorkingDir:repo,outfile:fileURLToPath(new URL('../Content/Learn/app.js',import.meta.url)),plugins:[hostImports]});
const {cp,readFile,writeFile,mkdir}=await import('node:fs/promises');
await mkdir(new URL('../Content/Learn/katex/',import.meta.url),{recursive:true});
for(const file of ['katex.min.css','fonts'])await cp(new URL('./node_modules/katex/dist/'+file,import.meta.url),new URL('../Content/Learn/katex/'+file,import.meta.url),{recursive:true});
const licenses=[];
for(const [name,folder] of [['dompurify','./node_modules/dompurify/'],['katex','./node_modules/katex/'],['highlight.js','./node_modules/highlight.js/'],['marked','./node_modules/marked/']]){
 const pkg=JSON.parse(await readFile(new URL(`${folder}package.json`,import.meta.url),'utf8'));
 const {readdir}=await import('node:fs/promises');
 const root=new URL(folder,import.meta.url);
 for(const file of await readdir(root))if(/^licen[cs]e/i.test(file))licenses.push(`${name} ${pkg.version}\n`+await readFile(new URL(file,root),'utf8'));
}
await writeFile(new URL('../Content/Learn/THIRD-PARTY-LICENSES.txt',import.meta.url),licenses.join('\n\n'));

await build({entryPoints:[fileURLToPath(new URL("./ai-conversation.mjs",import.meta.url))],bundle:true,format:"iife",target:"safari17",absWorkingDir:repo,outfile:fileURLToPath(new URL("../Content/AI/conversation.js",import.meta.url))});
execFileSync(process.env.PYTHON || 'python3', [fileURLToPath(new URL('./import_upstream.py', import.meta.url)), '--verify'], {stdio:'inherit'});
