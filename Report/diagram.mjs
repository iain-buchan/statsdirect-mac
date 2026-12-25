// A picture that the Graphical Model Designer put into a report carries its own
// diagram, as a diagram file holds it, so that the designer can open it again.
// The host writes it as ASCII JSON, with the characters that a sanitizer acts on
// (such as < > & and an opening bracket) as escapes, and checks it as it checks a
// diagram file before use. It is the data of one attribute of the picture's root
// element: nothing here shows it or runs it. It stays with the picture in the
// report's own HTML, its notebook and a copy within StatsDirect. Word, PDF, saved
// charts and the clipboard of other programs carry the picture alone.
export const diagramAttribute='data-statsdirect-diagram';
export function diagramOf(picture) {
  if(picture?.localName!=='svg'||picture.parentElement?.closest('svg'))return null;
  const value=picture.getAttribute(diagramAttribute);
  if(!value||value.length>4*1024*1024)return null;
  try{return JSON.parse(value)?.format==='StatsDirect-DAG'?value:null;}catch{return null;}
}
