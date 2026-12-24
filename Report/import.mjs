import DOMPurify from 'dompurify';
import {marked} from 'marked';
import {borderProperties} from './presentation.mjs';
import {validateMetafile} from './metafile.mjs';
import {convertMetafileToSvg} from 'emf-converter';
import {chartFontMap,restoreChartFontFallbacks,fitChartText} from './fonts.mjs';
import {normalizeLegacyLayout} from './legacy-layout.mjs';
import {pictureAlignment,setPictureAlignment} from './chart-size.mjs';
import {isolateSvgStyles,namespaceSvgIDs} from './svg-isolation.mjs';
import {diagramAttribute,diagramOf} from './diagram.mjs';

const properties = new Set(['font-family','font-size','font-style','font-weight','text-decoration','text-decoration-line','text-align','vertical-align','color','background-color','white-space','line-height','margin-left','margin-right','margin-top','margin-bottom','padding','padding-left','padding-right','padding-top','padding-bottom','border','border-top','border-bottom','border-left','border-right','border-collapse','border-spacing','width','height','max-width','list-style-type','fill','stroke','stroke-width','stroke-linecap','stroke-linejoin','stroke-dasharray','stroke-dashoffset','stroke-miterlimit','opacity','fill-opacity','stroke-opacity','fill-rule','clip-rule','clip-path','mask','filter','marker-start','marker-mid','marker-end','text-anchor','dominant-baseline','stop-color','stop-opacity',...borderProperties]);
function safeStyle(style) {
  const result = document.createElement('span').style;
  for (const name of style) {
    const value = style.getPropertyValue(name);
    const check=value.replace(/url\(\s*["']?#[^\s"'()<>]+["']?\s*\)/gi,'');
    if (properties.has(name) && !/url\s*\(|image-set\s*\(|expression|javascript|@|[<>]/i.test(check)) result.setProperty(name,value);
  }
  return result.cssText;
}
const rasterURL = value => /^data:image\/(png|jpeg|gif|webp);base64,[a-z\d+/=\s]+$/i.test(value);
const svgReferences = /^(fill|stroke|filter|clip-path|mask|marker-(start|mid|end))$/;
DOMPurify.addHook('afterSanitizeAttributes', (node, _data, config) => {
  if (!node.attributes) return;
  for (const attr of [...node.attributes]) {
    if (/^(href|xlink:href)$/i.test(attr.name)) {
      const allowed = node.localName === 'use' ? attr.value.startsWith('#') : node.localName === 'a' ? /^(https?:|mailto:|#)/i.test(attr.value) : attr.value.startsWith('#') || rasterURL(attr.value);
      if (!allowed) node.removeAttribute(attr.name);
    }
    if (attr.name === 'src' && !rasterURL(attr.value) && !(config.STATSDIRECT_ATTACHMENTS && attr.value.startsWith('attachment:'))) node.removeAttribute(attr.name);
    if (attr.name === diagramAttribute && !diagramOf(node)) node.removeAttribute(attr.name);
    // An SVG presentation attribute (fill, stroke, filter, clip-path, mask, marker-*) may name only the document's own definitions.
    if (attr.name !== 'style') {
      const value = attr.value.replace(/url\(\s*["']?#[^\s"'()<>]+["']?\s*\)/gi,'');
      if (/url\s*\(/i.test(value) || (svgReferences.test(attr.name)
        && /\\|(?:image(?:-set)?|cross-fade)\s*\(/i.test(value))) node.removeAttribute(attr.name);
    }
  }
  node.removeAttribute('srcset'); node.removeAttribute('name');
  if (node.style) { const css=safeStyle(node.style); if(css)node.setAttribute('style',css);else node.removeAttribute('style'); } else node.removeAttribute('style');
});
function purify(html, attachments=false) {
  return DOMPurify.sanitize(html,{STATSDIRECT_ATTACHMENTS:attachments,ADD_URI_SAFE_ATTR:attachments?['src']:[],WHOLE_DOCUMENT:true,ADD_ATTR:[diagramAttribute],ADD_TAGS:['use'],FORBID_TAGS:['script','iframe','object','embed','form','input','button','textarea','select','link','base','meta','foreignObject','animate','animateColor','animateMotion','animateTransform','set','video','audio','source','track'],FORBID_ATTR:['contenteditable','tabindex','autofocus','poster','background','cite','download'],ALLOW_DATA_ATTR:false,RETURN_DOM:true});
}

// Export adds a portable method link. It is host chrome when reopened,
// not editable result text. Remove it before import flattens classes;
// otherwise a later export cannot recognize it and appends another.
function generatedHelpParagraph(node,helpPath,helpRoot){
  if(!helpPath?.startsWith('Help/')||node.localName!=='p'||node.closest('svg')||node.children.length!==1)return false;
  const link=node.firstElementChild;
  if(link.localName!=='a'||link.children.length||node.textContent.replace(/\s+/g,' ').trim()!=='Method and worked example →')return false;
  if([...node.childNodes].some(n=>n!==link&&(n.nodeType!==Node.TEXT_NODE||n.textContent.trim())))return false;
  const path=helpPath.slice(5),raw=link.getAttribute('href')||'';
  try{
    const url=new URL(raw.startsWith('Help/')?raw.slice(5):raw,helpRoot);
    const bundled=new URL(path,helpRoot);
    if(url.href===bundled.href)return true;
    const publicURL=new URL(path,'https://www.statsdirect.com/help/');
    return ['http:','https:'].includes(url.protocol)&&['statsdirect.com','www.statsdirect.com'].includes(url.hostname)&&
      !url.port&&!url.username&&!url.password&&url.pathname===publicURL.pathname&&url.search===publicURL.search&&url.hash===publicURL.hash;
  }catch{return false;}
}
function atResultTail(node,root){
  for(let current=node;current!==root;current=current.parentElement){
    if(!current||!current.parentElement)return false;
    for(let next=current.nextSibling;next;next=next.nextSibling)
      if(next.nodeType!==Node.TEXT_NODE||next.textContent.trim())return false;
    const parent=current.parentElement;
    if(parent!==root&&!['DIV','SECTION','ARTICLE'].includes(parent.tagName))return false;
  }
  return true;
}
export function removeGeneratedHelp(root,helpPath,helpRoot){
  for(const p of root.querySelectorAll('p.report-links'))if(generatedHelpParagraph(p,helpPath,helpRoot))p.remove();
  // Older imports stripped the footer's class. Repair only matching
  // standalone links at the result's tail, including nested wrappers.
  for(const p of [...root.querySelectorAll('p')].reverse())
    if(!p.classList.length&&generatedHelpParagraph(p,helpPath,helpRoot)&&atResultTail(p,root))p.remove();
}

// Render current notebook cells, then use the same import boundary as HTML
// reports. Attachments are local to a cell; no workbook or image URL is opened.
export async function notebook({entries,helpRoot}) {
  if(!Array.isArray(entries)||entries.length>1000)throw Error('Invalid notebook report sections.');
  const output=[],warnings=[];let characters=0;
  const content=value=>typeof value==='string'?value:Array.isArray(value)&&value.every(v=>typeof v==='string')?value.join(''):(()=>{throw Error('Invalid notebook text.');})();
  const escape=value=>value.replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;');
  // An SVG attachment as the export and the IDEs write it, the base64 of its text, or as an R kernel's output is, the text itself.
  const svgText=value=>{const text=content(value);if(/^\s*</.test(text))return text;try{const binary=atob(text.replace(/\s/g,''));return new TextDecoder('utf-8',{fatal:true}).decode(Uint8Array.from(binary,c=>c.charCodeAt(0)));}catch{throw Error('A notebook SVG attachment is invalid.');}};
  for(const entry of entries){
    const fragments=[];
    for(const cell of entry.cells){
      const source=content(cell.source),attachments=cell.attachments??{};
      const rendered=cell.cellType==='raw'?`<pre>${escape(source)}</pre>`:cell.cellType==='html'?source:marked.parse(source);
      const safe=purify(rendered,true);
      // Nested report pictures use an HTML preview: their vector is recovered only when the CURRENT visible PNG matches that
      // cell's attachment, looked up through one map per cell rather than a scan of the attachments per picture.
      const byPng=new Map();for(const b of Object.values(attachments))if(b&&typeof b==='object'&&b['image/svg+xml']&&b['image/png'])byPng.set('data:image/png;base64,'+content(b['image/png']).replace(/\s/g,''),b);
      for(const img of safe.querySelectorAll('img')){
        const src=img.getAttribute('src')??'';let bundle;
        if(src.startsWith('attachment:')){
          let name=src.slice('attachment:'.length);try{name=decodeURIComponent(name);}catch{}
          if(!Object.hasOwn(attachments,name))throw Error('A notebook image attachment is missing.');
          bundle=attachments[name];
        }else if(src.startsWith('data:image/png;base64,')){
          bundle=byPng.get(src);
        }
        if(!bundle)continue;
        if(bundle['image/svg+xml']){
          const svg=purify(svgText(bundle['image/svg+xml'])).querySelector('svg');
          if(!svg)throw Error('A notebook SVG attachment is invalid.');
          for(const name of ['width','height','alt'])if(img.hasAttribute(name))svg.setAttribute(name==='alt'?'aria-label':name,img.getAttribute(name));
          if(img.style.cssText)svg.style.cssText=img.style.cssText;
          img.replaceWith(svg);
        }else{
          const mime=['image/png','image/jpeg','image/gif','image/webp'].find(type=>bundle[type]);
          if(!mime)throw Error('A notebook image attachment has no supported picture.');
          const raster='data:'+mime+';base64,'+content(bundle[mime]).replace(/\s/g,'');
          if(!rasterURL(raster))throw Error('A notebook image attachment is invalid.');
          const preview=new Image();preview.src=raster;
          await preview.decode().catch(()=>{throw Error('A notebook image attachment could not be read.');});
          img.src=raster;
        }
      }
      fragments.push(safe.querySelector('body').innerHTML);
    }
    let html=fragments.join('\n');
    // Notebooks written by Mac versions before 1.2.12 have the link under each analysis, once more for each time they were
    // opened and exported again.
    if(entry.helpPath&&html.includes('Method and worked example')){
      const page=new DOMParser().parseFromString(html,'text/html').body;removeGeneratedHelp(page,entry.helpPath,helpRoot);html=page.innerHTML;
    }
    characters+=html.length;
    if(characters>30_000_000)throw Error('The notebook report exceeds the 30 MB report limit.');
    const converted=JSON.parse(await convert({html}));warnings.push(...converted.warnings);
    output.push({...entry,html:converted.html,cells:undefined});
  }
  return JSON.stringify({entries:output,warnings:[...new Set(warnings)]});
}
export async function convert({html,pictures=[],legacy=false,tableRows=[]}) {
  if(html.length>30_000_000)throw new Error('This report is too large to open (30 MB limit).');
  // AppKit HTML also occurs in reports saved by earlier hosts, which did not
  // supply the explicit legacy flag or physical RTF row definitions.
  legacy ||= /<meta\b[^>]*\bcontent=["']Cocoa HTML Writer["'][^>]*>/i.test(html);
  const safe=purify(html), warnings=[];
  safe.querySelectorAll('.report-controls,.report-r-link,.code-actions').forEach(n=>n.remove());
  isolateSvgStyles(safe,safeStyle);
  // Parse styles without fetching @imports. Apply only presentation properties in an
  // isolated, network-blocked document, then inline them so they cannot style the app.
  const styles=[];
  for(const source of safe.querySelectorAll('style')) {
    const sheet=new CSSStyleSheet();
    try {sheet.replaceSync(source.textContent);for(const rule of sheet.cssRules)if(rule.type===CSSRule.STYLE_RULE){const css=safeStyle(rule.style);if(css)styles.push(`${rule.selectorText}{${css}}`);}} catch {}
    source.remove();
  }
  const style=document.createElement('style');style.textContent=styles.join('\n');document.head.append(style);
  const container=document.createElement('div');container.append(...safe.querySelector('body').childNodes);document.body.append(container);
  const legacyRoots=legacy?[container]:[...container.querySelectorAll('.legacy-report,.report-body')].filter(el=>el.classList.contains('legacy-report')||(!el.querySelector('.legacy-report,.engine-report')&&el.querySelector('svg[aria-label^="Imported EMF"],svg[aria-label^="Imported WMF"]')));
  const normalizedRoots=new Set(legacyRoots.filter(el=>el.classList.contains('legacy-report')));
  for(const el of container.querySelectorAll('*')) {
    const alignment=el.localName==='img'||el.localName==='svg'&&!el.parentElement.closest('svg')?pictureAlignment(el):null;
    if(!el.closest('svg')) {
      const computed=getComputedStyle(el), inline=document.createElement('span').style;
      for(const name of properties) {
        const value=computed.getPropertyValue(name);
        if(value && !['width','height','max-width'].includes(name))inline.setProperty(name,value);
      }
      // Keep an explicitly resized picture independent of the importer's
      // temporary viewport. Other document widths still adapt to the report.
      if(el.localName==='img')for(const name of ['width','height','max-width'])if(el.style.getPropertyValue(name))inline.setProperty(name,el.style.getPropertyValue(name));
      el.setAttribute('style',safeStyle(inline));
    }
    // Keep responsive auto margins instead of freezing the import viewport's
    // pixel offsets. SVG elements skip the ordinary text-style flattening above.
    if(alignment)setPictureAlignment(el,alignment);
  }
  // Ancestor classes/IDs still participate in descendant selectors while styles
  // are resolved. Remove them only once every element's presentation is inlined.
  for(const el of container.querySelectorAll('*'))if(!el.closest('svg')) {el.removeAttribute('id');el.removeAttribute('class');}
  for(const root of legacyRoots) {if(normalizedRoots.has(root))root.classList.add('legacy-report');else normalizeLegacyLayout(root,legacy?tableRows:[]);}
  for(const img of container.querySelectorAll('img'))if(!img.getAttribute('src')) {
    img.replaceWith(document.createTextNode('[Image unavailable: external images are not loaded from imported reports.]'));
    warnings.push('An external or unsupported image was omitted.');
  }
  for(let i=0;i<pictures.length;i++) {
    const p=pictures[i];let image;
    try {
      if(['wmf','emf'].includes(p.format)) {
        const data=Uint8Array.from(atob(p.data),c=>c.charCodeAt(0));
        validateMetafile(data,p.format);
        const svg=await convertMetafileToSvg(data.buffer,{idPrefix:`legacy-${i}-`,fontFamilyMap:chartFontMap,maxWidth:4096,maxHeight:4096,maxCanvasDimension:4096,maxRecords:200000});
        if(!svg)throw new Error('Unrecognised metafile');
        image=purify(svg).querySelector('svg');
        if(!image || !image.querySelector('path,text,rect,circle,ellipse,line,polyline,polygon,image,use'))throw new Error('Empty chart');
        image.setAttribute('role','img');image.setAttribute('aria-label',`Imported ${p.format.toUpperCase()} chart ${i+1}`);
      } else if(['png','jpeg'].includes(p.format)) {
        image=document.createElement('img');image.src=`data:image/${p.format};base64,${p.data}`;image.alt=`Imported picture ${i+1}`;
        await image.decode();
      } else throw new Error('Unsupported picture format');
      if(p.width>0)image.setAttribute('width',String(p.width));if(p.height>0)image.setAttribute('height',String(p.height));
      image.style.maxWidth='100%';
    } catch {
      image=document.createElement('span');image.textContent=`[Picture ${i+1} could not be converted from ${p.format.toUpperCase()}. Check this chart in the original Windows report.]`;
      warnings.push(`Picture ${i+1} could not be converted.`);
    }
    const walker=document.createTreeWalker(container,NodeFilter.SHOW_TEXT);let text,found=false;
    while((text=walker.nextNode()))if(text.data.includes(p.marker)) {
      const parts=text.data.split(p.marker),fragment=document.createDocumentFragment();
      parts.forEach((part,j)=>{if(j)fragment.append(image.cloneNode(true));fragment.append(document.createTextNode(part));});text.replaceWith(fragment);found=true;break;
    }
    if(!found){container.append(image);warnings.push(`Picture ${i+1} was placed at the end because its original position could not be recovered.`);}
  }
  // Run the final markup through the same sanitizer after conversion as well.
  // Also repair previously saved HTML reports that contain bare Windows faces.
  restoreChartFontFallbacks(container);
  await document.fonts.ready;
  for(const svg of container.querySelectorAll('svg'))if(!svg.parentElement.closest('svg'))fitChartText(svg);
  namespaceSvgIDs(container);
  let result=purify(container.innerHTML).querySelector('body').innerHTML;
  if(legacy)result=`<section class="legacy-report">${result}</section>`;
  container.remove();style.remove();
  return JSON.stringify({html:result,warnings:[...new Set(warnings)],metafiles:pictures.filter(p=>['wmf','emf'].includes(p.format)).length});
}
