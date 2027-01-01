// What may be typed as a formula. The engine's own reader has the last word when the workbook is saved
// (FormulaEngine/StatsDirect.Formulas/FormulaEntry.cs); this is the same reading on the page, so that a formula that
// cannot be entered is refused as it is typed, with the reason. Excel calls a whole workbook damaged for one formula
// that it does not take, so whatever passes here has to pass there.
import table from './formula-functions.json' with {type:'json'};

// Of each function (EntryTests.PageTable): the fewest and the most arguments, the mark a file puts before it, whether it may hand a
// reference on, the arguments that have to be references, and what Excel goes by when it stores or shows a formula (below).
const LEAST=0, MOST=1, MARK=2, HANDS=3, REFERENCES=4, PLACES=5;
const marks=['','_xlfn.','_xlfn._xlws.'];
// LET and LAMBDA give names and are read apart.
const named={LET:[2,255], LAMBDA:[1,254]};
// Whether a file holds a worksheet's name without quotation marks before the ! (StructureText.BeforeMark): not one that could
// be read as a cell (Q1, RC, R1C1), as TRUE or FALSE, or as the mark of a function (_xlfn.Data).
export const plainSheetName=name=>/^[A-Za-z]\w*$/.test(name) && !/^(?:[A-Za-z]{1,3}\d+|(?:R\d*)?(?:C\d*)?|TRUE|FALSE)$/i.test(name);
export const formulaFunctions = Object.freeze(Object.keys(table));
export const formulaSuggestions = Object.freeze([...formulaFunctions, ...Object.keys(named)].sort());

const ODD=1<<30, EVEN=1<<29, REST=1<<28, FROM_FIFTH=1<<27;
const said=(places,i)=>i<27 && (places & 1<<i)!==0 || (places & FROM_FIFTH)!==0 && i>3 || (places & ODD)!==0 && i%2===1 ||
  (places & EVEN)!==0 && i%2===0 || (places & REST)!==0 && i>0;
// The places of a function that may be handed on (FunctionPlaces.Takes).
const handsOn={IF:i=>i>0, CHOOSE:i=>i>0, IFS:i=>i%2===1, SWITCH:(i,count)=>i>1 && (i%2===0 || i===count-1)};
// How many arguments go together, after the first ones: a range and what is looked for in it.
const pairs={COUNTIFS:0, IFS:0, SUMIFS:1, AVERAGEIFS:1, MAXIFS:1, MINIFS:1};
const cellFacts=/^(address|col|color|contents|format|parentheses|prefix|protect|row|type|width)$/i;
const errors=/#(?:NULL!|DIV\/0!|VALUE!|REF!|NAME\?|NUM!|N\/A)/iy;
const maxRows=1048576, maxCols=16384, mostBytes=16000, mostLevels=65;
const ordinals=['first','second','third','fourth','fifth','sixth'];

// How Excel stores what is typed. It goes by the text alone: the formula becomes one that may fill cells as soon as one place finds
// more than it takes, and is an ordinary one otherwise, whatever it gives. The rule was found by asking Excel for Windows and is written down
// in FormulaEngine/Tests/excel-places.txt. A part is one of these kinds: one value; a range; a list; worked, several or a spill, as some functions
// give; open, as a name for a calculation is and what a LAMBDA gives; or maybe, which is one but for INDEX. Of each function the table
// has the kind that it gives and two letters for each argument: what is too much there, and in which surroundings its content stands.
const kindGiven={1:'one', l:'list', m:'several', w:'worked', r:'range', o:'open'};
const PLAIN=0, FULL=1, ONCE=2, CALLED=3;
const several=/^(?:range|list|worked|several|spill|open)$/, notRange=/^(?:list|worked|several|open)$/, lists=/^(?:list|worked)$/, cellsOrOpen=/^(?:range|worked|open)$/;
// By letter: in the plain surroundings, and inside a place for arrays.
const tooMuch={V:[several,several], X:[notRange,lists], C:[notRange], W:[cellsOrOpen,cellsOrOpen], L:[lists,lists], P:[several], H:[several,cellsOrOpen], N:[]};
const isTooMuch=(letter,around,kind)=>!!tooMuch[letter][around===PLAIN || around===ONCE && (letter==='P' || letter==='H') ? 0 : 1]?.test(kind);
const contentOf=(around,letter)=>letter==='a' ? FULL : letter==='p' || around!==FULL ? PLAIN : letter==='s' ? FULL : ONCE;
const inTurn=/^(?:AVERAGEIFS|COUNTIFS|IFS|MAXIFS|MINIFS|SORTBY|SUMIFS)$/;
// The two letters of an argument. (Of SWITCH the last one alone is a result; it is known when all have been read.)
function lettersOf(key,places,i,count=Infinity) {
  const known=(places.length-1)/2;
  if(!known) return 'Ns';
  if(key==='SWITCH' && i>0) i=i%2===1 && i<count-1 ? 1 : 2;
  while(i>=known) i=inTurn.test(key) ? i-2 : known-1;
  return places.slice(1+2*i,3+2*i);
}
const isMany=kind=>kind!=='one' && kind!=='maybe';
// In the file of an ordinary formula Excel itself leaves out an @ before these functions, and keeps it before all others. Where such a call is the whole
// calculation of a LAMBDA, =1+LAMBDA(x,@ROW(x))(A1), Excel closes when it opens the file that it has saved. Such a formula is stored as an array
// formula here, in which each @ stays: that is safe, gives the same and reads the same (measured by typing 1,101 formulas into Excel for Windows).
const unmarked=/^(?:ROW|COLUMN|CELL|FORMULATEXT|ISFORMULA|FILTERXML|IFERROR|IFNA)$/;
// Several numbers or texts, and the several ranges that OFFSET and INDIRECT make of them. Excel for Mac 16.118 closes on =IRR(OFFSET(A1:A9,{0,1},0)) as an
// array formula, and as an ordinary one inside SUM. Each says yes where it is sure: not of a parameter whose LAMBDA is not called here. (Of a name for a
// calculation the engine says whether it is several.) An @ before a list does not help: an ordinary formula goes into the file without it. Before a
// range it is one cell in both.
const listed=part=>part.named ? !!part.named.parts?.some(listed) : part.kind!=='range' && part.kind!=='spill' && severalValues(part);
const severalValues=({by,args=[],named,kind,size})=>{
  if(named) return !!named.parts?.some(severalValues);
  switch(by) {
    case undefined: return kind==='list' || kind==='spill' || kind==='range' && !(size && !size.rows && !size.columns);
    case 'lambda': case 'OFFSET': case 'XLOOKUP': return false;
    case '@': return args.some(listed);
    case 'op': case 'IF': case 'CHOOSE': case 'IFERROR': case 'IFNA': return args.some(severalValues);
    case 'ROW': case 'COLUMN': case 'ISFORMULA': case 'FORMULATEXT': return args.some(severalValues);
    case 'INDEX': return args.slice(1).some(severalValues);
    case 'let': return severalValues(args.at(-1));
    case 'call': return args[0]?.by==='lambda' && severalValues(args[0].args[0]);
    default: {
      const places=table[by][PLACES];
      return /^[lmw]/.test(places) || args.some((arg,i)=>isTooMuch(lettersOf(by,places,i,args.length)[0],PLAIN,'list') && severalValues(arg));
    }
  }
};
const severalRanges=({by,args=[],named,ranges})=>{
  if(ranges) return true;
  if(named) return !!named.parts?.some(severalRanges);
  switch(by) {
    case 'OFFSET': return args.slice(1).some(severalValues) || severalRanges(args[0]);
    case 'INDIRECT': case 'given': return args.some(severalValues);
    case '@': case 'IF': case 'CHOOSE': case 'IFS': case 'SWITCH': return args.some(severalRanges);
    case 'let': return severalRanges(args.at(-1));
    case 'call': return args[0]?.by==='lambda' && severalRanges(args[0].args[0]);
    default: return false;
  }
};
// What a call gives, in these words.
function kindOfCall(key,gives,parts,maybe) {
  if(gives!=='x') return gives==='1' && maybe ? 'maybe' : kindGiven[gives];
  const [first='one',second='one',third='one',fourth='one']=parts.map(part=>part.kind);
  switch(key) {
    case 'IF': case 'CHOOSE': {
      const others=parts.slice(1).map(part=>part.kind).filter(isMany);
      return first!=='one' ? 'open' : !others.length ? 'one' : others.every(kind=>kind==='range' || kind==='spill') ? 'range' : 'open';
    }
    case 'IFERROR': case 'IFNA': return isMany(first) || isMany(second) ? 'worked' : 'one';
    case 'ROW': case 'COLUMN': case 'ISFORMULA': case 'FORMULATEXT': return isMany(first) ? 'worked' : 'one';
    case 'VLOOKUP': case 'HLOOKUP': return isMany(third) ? 'worked' : 'one';
    case 'HYPERLINK': return isMany(second) ? 'worked' : 'one';
    case 'INDEX': {
      const sure=parts.slice(1,3).every(part=>part.whole);
      const cells=first==='range' || first==='spill';
      return first==='one' || sure && (parts.length>2 || cells) ? 'one' : first==='range' ? 'range' : 'open';
    }
    case 'OFFSET':
      return (parts.length===3 ? first==='one' : parts.length===4 ? first==='one' && parts[3].single : parts[3].single && parts[4].single) ? 'one' : 'range';
    case 'XLOOKUP': {
      // (Excel takes a name for a calculation for the range that it begins with.)
      const [looked,given]=parts.slice(1,3).map(({leads,size})=>leads ?? size), isLine=size=>!!size && size.rows!==size.columns;
      if(notRange.test(third) && !parts[2].leads || notRange.test(fourth)) return 'several';
      if(fourth!=='one') return 'spill';
      return third==='one' || isLine(looked) && isLine(given) ? 'one' : 'spill';
    }
    default: return 'one';
  }
}

// How Excel shows an ordinary formula that a file holds: with an @ before each part that may give several values where the formula takes one of
// them. It still goes by the rule of its old files. A part is a reference, a value or an array, and its place leaves it as it is, takes one
// value or takes arrays; or it does as was done with the function itself, always or once. Each place is told by the same two letters, and the
// rule was compared with what Excel for Windows shows for some 30,000 formulas (excel-at.txt and excel-shown*.txt there).
const AS_IS=0, ONE_VALUE=1, ARRAYS=2, AS_FUNCTION=3, FUNCTION_ONCE=4, BY_FUNCTION=5;
// What a place does with the part in it, whether it takes the value of a reference, and what it does with one otherwise.
function doneBy(key,[letter,content]) {
  switch(letter) {
    case 'N': {
      const gives=table[key][PLACES][0];
      return content==='a' ? [ARRAYS, key==='SUMPRODUCT', ofArrays.test(key) ? ARRAYS : gives==='1' ? FUNCTION_ONCE : gives==='r' ? AS_FUNCTION : AS_IS] :
        [key==='OFFSET' ? AS_FUNCTION : content==='p' ? AS_IS : FUNCTION_ONCE, false];
    }
    case 'V': return [content==='p' ? ONE_VALUE : AS_FUNCTION, true];
    case 'W': return [content==='o' ? FUNCTION_ONCE : AS_IS, true];
    case 'H': return [AS_IS, true];
    case 'P': return /^[HV]LOOKUP$/.test(key) ? [BY_FUNCTION, true] : [AS_IS, false, /^(?:FORMULATEXT|ISFORMULA)$/.test(key) ? FUNCTION_ONCE : AS_IS];
    case 'X': return [AS_FUNCTION, false];
    case 'L': return [ONE_VALUE, false];
    default: return [FUNCTION_ONCE, false];
  }
}
// The functions that take arrays also of a reference that works through a list. The others with such a place do as was done with them, or leave it.
const ofArrays=new RegExp('^(?:ARRAYTOTEXT|CHI(?:SQ\\.)?TEST|CORREL|COVAR(?:IANCE\\.[PS])?|EXPAND|F\\.?TEST|FORECAST(?:\\.LINEAR)?|INTERCEPT|MDETERM|MINVERSE|MMULT|'+
  'MODE(?:\\.(?:MULT|SNGL))?|PEARSON|PROB|RSQ|SLOPE|SORT|STEYX|SUMPRODUCT|SUMX(?:MY|2MY|2PY)2|T\\.?TEST|UNIQUE|WRAP(?:COLS|ROWS)|(?:GROUP|PIVOT|SORT)BY)$');
const REFERENCE=0, VALUE=1, ARRAY=2, EITHER=3;
// (IFS, SWITCH, XLOOKUP, TAKE, DROP and REDUCE: a reference where a place takes one, and an array elsewhere.)
const givesReference=/^(?:IF|CHOOSE|INDEX|OFFSET)$/;
function handedAs({by,kind,written}) {
  if(!by) return written ? ARRAY : REFERENCE;
  if(!Object.hasOwn(table,by)) return /^(?:let|call)$/.test(by) ? REFERENCE : VALUE;
  const gives=table[by][PLACES][0];
  return gives==='l' ? ARRAY : gives==='m' || by==='XLOOKUP' ? EITHER : gives==='r' || gives==='o' || givesReference.test(by) ? REFERENCE : VALUE;
}
function signsOf(formula) {
  const signs=[], known=new Map();
  let clear=true;
  // outer: of the function round it, what its own place does, what was done with it, whether it is a reference, and whether an @ stands right before it.
  function shown(part,[place,values,ofReference=place],outer) {
    const {by,args=[]}=part, given=handedAs(part), reference=given===REFERENCE || given===EITHER, refers=!values && reference, does=refers ? ofReference : place;
    const done=does===AS_FUNCTION ? outer.does===AS_FUNCTION ? outer.done : outer.does===FUNCTION_ONCE ? outer.refers ? outer.done : AS_IS : outer.refers && outer.done!==ARRAYS ? ONE_VALUE : outer.done :
      does===FUNCTION_ONCE ? refers || outer.done===ARRAYS && outer.does!==FUNCTION_ONCE ? outer.done : AS_IS :
      does===BY_FUNCTION ? outer.done===ARRAYS || outer.marked ? ARRAYS : ONE_VALUE : does;
    // (The third place of a lookup takes one value of the whole that stands there.)
    const ofLookup=does===BY_FUNCTION;
    if(by==='op') {
      // A long sum is a chain of operators, each the first part of the next. It is followed from its far end, and so no deeper than its other parts go.
      const within=[ofLookup ? AS_IS : does,true], chain=[part];
      while(chain.at(-1).args[0].by==='op') chain.push(chain.at(-1).args[0]);
      let found=shown(chain.at(-1).args[0],within,outer);
      for(const {args:[,...others],whole} of chain.reverse()) {
        const kinds=[found,...others.map(other=>shown(other,within,outer))].map(({kind})=>kind);
        found={kind:kinds.some(isMany) ? 'list' : kinds.includes('maybe') ? 'maybe' : 'one', whole:whole && found.whole};
      }
      return ofLookup && done===ONE_VALUE && found.kind!=='one' ? signBefore(part) : found;
    }
    const marked=!!outer.sign && Object.hasOwn(table,by ?? ''), own=ofLookup ? {does:AS_IS, done:AS_IS, refers:reference, marked} : {does, done, refers, marked};
    let {kind,whole,size,single,leads}=part, chosen=false;
    if(by==='@') args.forEach(arg=>shown(arg,[AS_IS,false],{...own, sign:!part.brackets && arg.by!=='op'}));
    else if(by==='call' || by==='lambda') args.forEach(arg=>shown(arg,[AS_IS,false],own));
    else if(by==='let') {
      const parts=args.map((arg,i)=>{
        const found=shown(arg,[AS_IS,false],own), as={kind:found.kind==='maybe' ? 'open' : kindOfPart(found), whole:found.whole, chosen:found.chosen};
        if(part.names[i]) known.set(part.names[i],as);
        return as;
      });
      ({kind,whole,chosen}=parts.at(-1));
      // (An @ before a LET that gives such a choice says more than Excel shows by itself. What it shows then was not asked.)
      if(chosen && !refers && done!==ARRAYS) clear=false;
    } else if(by) {
      const places=table[by][PLACES], letters=args.map((_,i)=>lettersOf(by,places,i,args.length));
      const parts=args.map((arg,i)=>shown(arg,doneBy(by,letters[i]),own)), first=parts[0];
      kind=kindOfCall(by,places[0],parts.map(found=>found.kind==='maybe' ? {...found, kind:'list'} : found),false);
      if(kind==='one' && places[0]==='1' && parts.some((found,i)=>letters[i][0]!=='N' && (found.kind==='maybe' || isTooMuch(letters[i][0],PLAIN,found.kind)))) kind='maybe';
      if(kind==='one' && /^(?:OFFSET|XLOOKUP)$/.test(by) && parts.some((found,i)=>letters[i][0]==='V' && found.kind!=='one')) kind='open';
      whole=by==='MATCH' && kind==='one';
      // A lookup that may look for several values takes one value in its third place all the same.
      if(/^[HV]LOOKUP$/.test(by) && first.kind==='maybe' && done!==ARRAYS && !marked && !parts[2].signed) signBefore(args[2]);
      // (Not asked: these are not shown for editing.)
      if(/^[HV]LOOKUP$/.test(by) && parts[3]?.kind==='maybe' && done!==ARRAYS || by==='XLOOKUP' && [1,2].some(i=>args[i].named?.kind==='open')) clear=false;
      // Where one of several references is chosen by a list, the test takes one value too.
      chosen=/^(?:IF|CHOOSE)$/.test(by) && first.kind!=='one' && parts.some((found,i)=>i>0 && isMany(found.kind) && handedAs(args[i])===REFERENCE);
      if(chosen && !refers && done!==ARRAYS) signBefore(args[0]);
    } else if(known.has(part.named)) ({kind,whole,chosen}=known.get(part.named));
    if(!marked && !refers && (ofLookup ? done===ONE_VALUE ? kind!=='one' : kind==='worked' :
      isMany(kind) && (done===ONE_VALUE || done===AS_IS && given!==ARRAY && given!==EITHER))) return signBefore(part);
    return {kind,whole,size,single,leads,chosen};
  }
  // (What an operator makes of two parts gets brackets for the sign where it has none.)
  function signBefore({at,from,to}) {
    if(at!==undefined) signs.push([at,'@']);
    else if(from!==undefined) signs.push([from,'@('],[to,')']);
    else clear=false;
    return {kind:'one', signed:true};
  }
  // (Calls of calls of calls, in their thousands, go deeper than the page can follow. Such a formula is not shown for editing.)
  try { shown(formula,[ONE_VALUE,true],{does:ONE_VALUE, done:ONE_VALUE, refers:false}); }
  catch(error) { if(error instanceof RangeError) clear=false; else throw error; }
  return clear ? signs : undefined;
}

// A part of a formula. kind: as above; refers: Excel takes it for a reference; call: it may be a function; whole: it is a whole number from 1
// on as it is typed, MATCH, or a name for either; single: it is the number 1 itself; size: whether a range has several rows and several columns;
// written: a list that is written out; at: where an @ before it stands; from and to: where it begins, and where an operator's part ends; by: what
// made it, a function or one of the words op, @, call, let and lambda; args: the parts it was made of; named: the name of LET or LAMBDA that it is.
const value={kind:'one'}, array={kind:'list', written:true};
const cell={kind:'one', refers:true, cell:true, size:{rows:false, columns:false}};
// (A name of LET, and what LET gives, is one value or a range as its part is, and otherwise open.)
const kindOfPart=({kind})=>kind==='range' ? kind : isMany(kind) ? 'open' : 'one';

/** Capitals as the engine and the file's reader compare names: letter by letter, and no letter beyond ASCII as one of ASCII (a long s is no s). */
export const capitals=text=>/^[\0-\x7f]*$/.test(text) ? text.toUpperCase() : Array.from(text,ch=>{
  const capital=ch.toUpperCase();
  if(capital.length!==ch.length) return ch.toLowerCase();
  return (capital<'\x80')===(ch<'\x80') ? capital : ch;
}).join('');
/** What the engine said of the workbook's names, as a function of a name and the worksheet it is used on: a worksheet's own name goes before one of the workbook. */
export function namesOf(list) {
  if(!list?.length) return;
  const known=new Map(list.map(entry=>[capitals(entry.sheet ?? '')+'\0'+capitals(entry.name),entry]));
  return (name,sheet)=>known.get(capitals(sheet)+'\0'+capitals(name)) ?? known.get('\0'+capitals(name));
}

function columnNumber(letters) {
  let n=0;
  for(const letter of letters.toUpperCase()) n=n*26+letter.charCodeAt(0)-64;
  return n;
}
const area={kind:'range', refers:true};
const sizes={cell:{rows:false, columns:false}, column:{rows:true, columns:false}, row:{rows:false, columns:true}, area:{rows:true, columns:true}};
// A name of the workbook as the engine describes it (FormulaEntry.WriteNames).
const describe=({call,one,cells,whole,leads,ranges,ratesOf})=>({...cells ? {...area, size:sizes[cells]} : {kind:one ? 'one' : 'open', refers:true}, call, whole, leads:sizes[leads], ranges, ratesOf});

function numberAllowed(written) {
  const [digits,power='0']=written.split(/[Ee]/), figures=digits.replace('.','').replace(/^0+|0+$/g,''), number=Number(written);
  if(figures.length>15) throw new Error('Use at most 15 significant digits in each numeric constant to preserve Excel precision.');
  if(figures ? number<=2.2250738585072014e-308 || number>9.99999999999999e307 : Math.abs(Number(power))>308)
    throw new Error('Use a numeric constant within the worksheet number range.');
  return number;
}

// How many bytes the formula takes in Excel's memory, or a few more (Size in the engine).
function bytes(body) {
  let sum=0;
  for(const [part,number,call] of body.matchAll(/"(?:[^"]|"")*"|'(?:[^']|'')*'|#[A-Z/0]+[!?]?|(\d+(?:\.\d*)?(?:[Ee][+-]?\d+)?|\.\d+(?:[Ee][+-]?\d+)?)|[$\p{L}_\\][$\p{L}\p{Nd}_.\\?]*( *\()?|\S/gu))
    sum+=number!==undefined ? /^\d+$/.test(number) && Number(number)<=65535 ? 3 : 9 : part[0]==='"' ? 4+2*part.length :
      part[0]==="'" ? 7 : call!==undefined ? 17 : /^[$\p{L}_\\]/u.test(part) ? 7 : part.length>2 && part[0]==='#' ? 2 : 1;
  return sum;
}

/**
 * Reads a formula. sheets: the names of the workbook's worksheets, or undefined to take any. names: what the workbook
 * says of a name, (name, sheet or undefined) => description or undefined. Gives the text without = and the spaces round
 * it, whether it may fill more cells than its own (a dynamic array formula), and the formula as a part; or throws the
 * reason why it cannot be entered.
 */
function read(text,sheets,names,older,onReference) {
  if(typeof text!=='string' || !text.startsWith('=')) throw new Error('Begin a formula with =.');
  if(text.length>8192) throw new Error('Shorten the formula to 8,192 characters including =.');
  if(/[\p{Cc}\p{Cf}\p{Cs}\p{Zl}\p{Zp}\uFFFD]/u.test(text)) throw new Error('Remove line breaks and invisible control characters.');
  const body=text.slice(1).replace(/^ +| +$/g,'');
  if(!body) throw new Error('Enter a formula after =.');
  // (The engine reads a name by UTF-16 units, in which a rare letter is two halves and none a letter.)
  if(/[\u{10000}-\u{10ffff}]/u.test(body.replace(/"(?:[^"]|"")*"|'(?:[^']|'')*'/g,''))) throw new Error('Put text and symbols in quotation marks.');
  const start=text.indexOf(body[0],1);
  let pos=0, level=0, around=PLAIN, fills=false, closes=false, length=body.length, sheetIndex;
  const locals=[], rates=[];

  const fail=reason=>{throw new Error(reason+' Check character '+(start+pos+1)+'.');};
  function take(pattern) {
    while(body[pos]===' ') pos++;
    pattern.lastIndex=pos;
    const found=pattern.exec(body);
    if(found) pos=pattern.lastIndex;
    return found;
  }
  const next=sign=>{while(body[pos]===' ') pos++; return body[pos]===sign;};
  function mark(prefix) {
    length+=prefix.length;
    if(length>8191) throw new Error('Shorten the formula so its Excel function names fit in 8,192 characters.');
  }
  function sheetNamed(name) {
    if(onReference && /[\[\]:]/.test(name)) throw new Error('Copy formulas that refer to one worksheet at a time in this workbook.');
    if(!sheets) return name;
    if(!sheetIndex) {
      sheetIndex=new Map();
      for(const sheet of sheets) sheetIndex.set(capitals(sheet),sheet);
    }
    const found=sheetIndex.get(capitals(name));
    if(found===undefined) throw new Error('Check the worksheet name. Refer only to a sheet in this workbook.');
    return found;
  }
  const local=name=>locals.findLast(entry=>entry.key===capitals(name));

  function comparison() {
    let left=concat();
    while(take(/<>|<=|>=|[=<>]/y)) left=operation(left.from,left,concat());
    return left;
  }
  function concat() {
    let left=additive();
    while(take(/&/y)) left=operation(left.from,left,additive());
    return left;
  }
  function additive() {
    let left=multiplicative();
    while(take(/[+-]/y)) left=operation(left.from,left,multiplicative());
    return left;
  }
  function multiplicative() {
    let left=power();
    while(take(/[*/]/y)) left=operation(left.from,left,power());
    return left;
  }
  function power() {
    let left=signed();
    while(take(/\^/y)) left=operation(left.from,left,signed());
    return left;
  }
  function operation(from,...parts) {
    if(parts.some(part=>isMany(part.kind))) fills=true;
    let to=pos;
    while(body[to-1]===' ') to--;
    return {kind:parts.some(part=>part.kind==='maybe') ? 'maybe' : 'one', by:'op', args:parts, from, to};
  }
  function signed() {
    if(++level>mostLevels) throw new Error('Simplify the formula or split it across several cells: 64 levels of calls and parentheses at most.');
    let part;
    const sign=take(/[+-]/y), from=sign ? pos-1 : pos;
    if(sign) {
      part=signed();
      part={...operation(from,part), at:from, whole:sign[0]==='+' && part.whole};
    } else {
      if(take(/@/y)) {
        const outer=around, brackets=next('(');
        around=/[\p{L}_\\][\p{L}\p{Nd}_.\\?]* *\(/uy.exec(body.slice(pos)) ? CALLED : PLAIN;
        part={...cell, by:'@', args:[/[+-]/.test(body[pos]) ? signed() : called()], brackets};
        around=outer;
        mark('_xlfn.SINGLE()');
      } else part=called();
      while(take(/%/y)) part=operation(from,part);
    }
    level--;
    return {...part, from};
  }
  function called() {
    const brackets=next('('), at=pos;
    let part=primary();
    while(next('(') && (brackets || part.closed)) {
      if(!part.call) fail('Only LAMBDA, or a name that stands for one, can be called.');
      pos++;
      part=callOf(part);
    }
    if(part.cell && !brackets && body[pos]==='#') {
      spillSign();
      part={kind:'spill', refers:true};
    }
    return part.at===undefined ? {...part, at} : part;
  }
  // The # of a reference to a spilled range, for which a file has a function; a lost one can have it too.
  function spillSign() {
    pos++;
    mark('_xlfn.ANCHORARRAY()');
  }
  function lostReference() {
    const spill=body[pos]==='#';
    if(spill) spillSign();
    return {kind:spill ? 'spill' : 'one', refers:true};
  }
  // What a function that was made in the formula, or a name of one, gives: anything, another function too.
  function callOf(made) {
    const within=around;
    around=PLAIN;
    const {parts}=givenArguments();
    around=within;
    if(made) handOver(made,parts);
    return {kind:'open', refers:true, call:true, closed:true, by:'call', args:made ? [made,...parts] : parts};
  }
  // What a function that was made in the formula is called with stands for its parameters. Of a name's function the engine says whether an IRR in it takes
  // several ranges where it is given several values.
  function handOver(made,parts) {
    if(made.by==='let') handOver(made.args.at(-1),parts);
    else if(made.named) made.named.parts?.forEach(part=>handOver(part,parts));
    else if(made.ratesOf) rates.push({by:'given', args:parts});
    else made.given?.forEach((entry,i)=>{ if(parts[i]) (entry.parts??=[]).push(parts[i]); });
  }
  // What stands between a call's brackets, after the opening one: an empty place is an argument left out.
  // (maybe: a place for arrays holds what is too much outside one.)
  function givenArguments(key,def) {
    const parts=[], within=around, places=def?.[PLACES], given={parts, maybe:false};
    if(take(/\)/y)) return given;
    do {
      if(parts.length===255) throw new Error('Use at most 255 arguments in one function.');
      if(def) around=contentOf(within,lettersOf(key,places,parts.length)[1]);
      parts.push(next(',') || next(')') ? value : comparison());
    } while(take(/,/y));
    if(!take(/\)/y)) fail('Separate arguments with commas and close the parentheses with ).');
    around=within;
    if(def) parts.forEach((part,i)=>{
      const letter=lettersOf(key,places,i,parts.length)[0];
      if(isTooMuch(letter,around,part.kind)) fills=true;
      else if(letter!=='N' && (part.kind==='maybe' || isTooMuch(letter,PLAIN,part.kind))) given.maybe=true;
    });
    return given;
  }

  function primary() {
    if(take(/\(/y)) {
      const part=comparison();
      if(!take(/\)/y)) fail('Close the parentheses with ).');
      return part.single || part.local ? {...part, single:false, local:undefined} : part;
    }
    if(take(/\{/y)) return arrayConstant();
    const literal=take(/"((?:[^"]|"")*)"/y);
    if(literal) return {...value, text:quoted(literal[1])};
    const lost=take(errors);
    if(lost) {
      if(lost[0].toUpperCase()!=='#REF!') return value;
      // Of a reference to a worksheet that was deleted the cells still stand right after it, or a second #REF! (#REF!A5, as Excel writes it).
      if(body[pos]!==' ') {
        const deleted=reference();
        if(deleted && onReference) throw new Error('Correct the reference to the deleted worksheet before copying the formula.');
        if(!deleted) take(/#REF!/iy);
      }
      return lostReference();
    }
    const rows=take(/\$?0*([1-9]\d{0,6}):\$?0*([1-9]\d{0,6})(?![\p{L}\p{Nd}_.\\?])/uy);
    if(rows) return wholeRows(rows);
    const number=take(/(?:\d+(?:\.\d*)?|\.\d+)(?:[Ee][+-]?\d+)?/y);
    if(number) {
      const n=numberAllowed(number[0]);
      return {...value, number:n, whole:n>=1 && n<=maxRows && Number.isInteger(n), single:n===1};
    }
    const sheet=take(/(?:'((?:[^']|'')+)'|([\p{L}_\\][\p{L}\p{Nd}_.\\?]*))!/uy);
    if(sheet) {
      const name=sheetNamed(sheet[1]?.replaceAll("''","'") ?? sheet[2]);
      if(sheet[2] && !plainSheetName(sheet[2])) mark("''");
      if(body[pos]===' ') fail('Put the cell reference immediately after !.');
      const part=reference() ?? (take(/#REF!/iy) && lostReference());
      if(part) return part;
      const word=take(/[\p{L}_\\][\p{L}\p{Nd}_.\\?]*/uy);
      const known=word && !/^[(:!]/.test(body.slice(pos).trimStart()) && names?.(word[0],name);
      if(!known) fail('Put a cell, a range or a name of that worksheet after !.');
      return named(known);
    }
    return reference() ?? word();
  }
  const named=known=>{
    const part=describe(known);
    if(known.rates) rates.push({ranges:true});
    return part;
  };
  const quoted=text=>{
    const plain=text.replaceAll('""','"');
    if(plain.length>255) throw new Error('Limit each quoted text value to 255 characters.');
    return plain;
  };
  const wholeRows=rows=>{
    const [,first,last]=rows;
    if(Number(first)>maxRows || Number(last)>maxRows) throw new Error('Use a cell from A1 to XFD1048576.');
    onReference?.(rows.index,rows[0]);
    return {...area, size:{rows:Number(first)!==Number(last), columns:true}};
  };

  // A cell, a range, whole columns or whole rows.
  function reference() {
    const at=take(/(\$?)([A-Za-z]{1,3})(\$?)0*([1-9]\d{0,6})(?![\p{L}\p{Nd}_.\\?(!])/uy);
    if(at) {
      const col=columnNumber(at[2]), row=Number(at[4]);
      if(col>maxCols || row>maxRows) throw new Error('Use a cell from A1 to XFD1048576.');
      if(body[pos]!==':') {
        onReference?.(at.index,at[0]);
        return cell;
      }
      pos++;
      const to=body[pos]===' ' ? null : take(/(\$?)([A-Za-z]{1,3})(\$?)0*([1-9]\d{0,6})(?![\p{L}\p{Nd}_.\\?(!])/uy);
      if(!to) fail('Write a range from one cell to another, such as A1:B5.');
      const lastCol=columnNumber(to[2]), lastRow=Number(to[4]);
      if(lastCol>maxCols || lastRow>maxRows) throw new Error('Use a cell from A1 to XFD1048576.');
      onReference?.(at.index,body.slice(at.index,pos));
      return {...area, size:{rows:row!==lastRow, columns:col!==lastCol}};
    }
    const rows=take(/\$?0*([1-9]\d{0,6}):\$?0*([1-9]\d{0,6})(?![\p{L}\p{Nd}_.\\?])/uy);
    if(rows) return wholeRows(rows);
    const columns=take(/\$?([A-Za-z]{1,3}):\$?([A-Za-z]{1,3})(?![\p{L}\p{Nd}_.\\?(!])/uy);
    if(columns) {
      const first=columnNumber(columns[1]), last=columnNumber(columns[2]);
      if(first>maxCols || last>maxCols) fail('Use whole columns from A to XFD, such as B:B.');
      if(local(columns[1]) || local(columns[2])) fail('Write the range with cells: '+columns[0]+' may be columns or your names.');
      onReference?.(columns.index,columns[0]);
      return {...area, size:{rows:true, columns:first!==last}};
    }
  }

  // {1,2;3,4}: commas between the columns, semicolons between the rows.
  function arrayConstant() {
    let columns=-1, inRow=0;
    for(;;) {
      // (Excel takes spaces everywhere here but after a sign.)
      const sign=take(/[+-](?! )/y), number=take(/(?:\d+(?:\.\d*)?|\.\d+)(?:[Ee][+-]?\d+)?/y);
      if(number) numberAllowed(number[0]);
      else {
        const literal=!sign && take(/"((?:[^"]|"")*)"/y);
        if(literal) quoted(literal[1]);
        else if(sign || !take(errors) && !take(/(?:[Tt][Rr][Uu][Ee]|[Ff][Aa][Ll][Ss][Ee])(?![\p{L}\p{Nd}_.\\?])/uy))
          fail('Put only numbers, quoted text, TRUE, FALSE or error values between { and }.');
      }
      inRow++;
      if(take(/,/y)) continue;
      if(columns<0) columns=inRow;
      else if(columns!==inRow) fail('Give every row between { and } the same number of values.');
      inRow=0;
      if(take(/;/y)) continue;
      if(!take(/\}/y)) fail('Close the values with }.');
      return array;
    }
  }

  function word() {
    const found=take(/[\p{L}_\\][\p{L}\p{Nd}_.\\?]*/uy);
    if(!found) fail('Use a number, quoted text, a cell, a name or a function.');
    const name=found[0], key=capitals(name);
    if(key.startsWith('_XL')) throw new Error('Type a function by its own name, without _xl.');
    if(next('(')) {
      pos++;
      return call(name,key);
    }
    if(body[pos]===':') fail('Write a range from one cell to another, such as A1:B5.');
    if(key==='TRUE' || key==='FALSE') return value;
    const own=local(name);
    if(own) {
      mark('_xlpm.');
      return {kind:own.kind ?? 'open', refers:true, call:own.call!==false, whole:own.whole, local:own, named:own};
    }
    const known=names?.(name);
    if(known) return named(known);
    // A function's name without brackets hands the function over: BYROW(A1:C3,SUM).
    if(Object.hasOwn(table,key)) {
      mark('_xleta.');
      return {kind:'one', call:true};
    }
    throw new Error('This workbook has no name '+name.slice(0,40)+'. Put text in quotation marks, and brackets after a function.');
  }

  function call(name,key) {
    if(key==='LET') return letNames();
    if(key==='LAMBDA') return lambda();
    const def=Object.hasOwn(table,key) ? table[key] : undefined;
    if(!def) {
      const own=local(name), known=own ? undefined : names?.(name);
      if(own ? own.call===false : !known?.call) throw new Error(own || known ? name.slice(0,40)+' is not a function.' :
        'StatsDirect does not calculate '+name.slice(0,40).toUpperCase()+'. Check the spelling or use another function.');
      if(own) mark('_xlpm.');
      const result=callOf();
      handOver(own ? {named:own} : known,result.args);
      return result;
    }
    mark(marks[def[MARK]]);
    const {parts,maybe}=givenArguments(key,def);
    if(key==='IRR') rates.push(...parts);
    const least=def[LEAST], most=def[MOST];
    if(parts.length<least || parts.length>most)
      throw new Error(key+' needs '+(least===most ? least : least+' to '+most)+(most===1 ? ' argument.' : ' arguments.'));
    if(Object.hasOwn(pairs,key) && (parts.length-pairs[key])%2) throw new Error(key==='IFS' ? 'Give each test in IFS a value.' : 'Give each criteria range in '+key+' a criterion.');
    parts.forEach((part,i)=>{
      if(said(def[REFERENCES],i) && !part.refers) throw new Error(key+' needs cells or a range as its '+(ordinals[i] ?? (i+1)+'th')+' argument, not a value.');
    });
    if(key==='CELL' && !cellFacts.test(parts[0].text ?? '')) throw new Error('Choose a local cell property such as "col" or "row".');
    if(key==='HYPERLINK' && !/^#\$?[A-Za-z]{1,3}\$?[1-9]\d{0,6}$/.test(parts[0].text ?? ''))
      throw new Error('Use a link within this worksheet, such as "#A1", in HYPERLINK.');
    if(key==='SORTBY' && parts.length!==2 && parts.length%2===0) throw new Error('Give each range in SORTBY an order: 1 or -1.');
    if(key==='AGGREGATE' && parts.length!==4 && parts[0].number>=14) throw new Error('Give AGGREGATE a range and one number for functions 14 to 19.');
    // A row or a column is several values, and so may be what REDUCE and SCAN begin with. MAP and MAKEARRAY give one at a time.
    if(key==='BYROW' || key==='BYCOL') {
      const [{kind,size}]=parts;
      handOver(parts.at(-1),[kind==='one' || size?.[key==='BYROW' ? 'columns' : 'rows']===false ? value : {kind:'list'}]);
    } else if(key==='REDUCE' || key==='SCAN') handOver(parts.at(-1),[parts[0]]);
    const gives=def[PLACES][0];
    // (CELL and FILTERXML by themselves.)
    if(gives==='w' && (around===PLAIN || around===ONCE)) fills=true;
    return {kind:kindOfCall(key,gives,parts,maybe), by:key, args:parts, refers:!!def[HANDS], closed:true, whole:key==='MATCH',
      call:key==='REDUCE' || Object.hasOwn(handsOn,key) && parts.some((part,i)=>part.call && handsOn[key](i,parts.length))};
  }
  // The name that LET or LAMBDA declares here: a word with a comma after it, that reads neither as a cell nor as a logical value.
  function declared() {
    while(body[pos]===' ') pos++;
    const pattern=/([\p{L}_\\][\p{L}\p{Nd}_.\\?]*) *,/uy;
    pattern.lastIndex=pos;
    const found=pattern.exec(body);
    if(!found || /^(?:TRUE|FALSE)$/i.test(found[1]) || isCell(found[1])) return;
    if(/^_xl/i.test(found[1])) throw new Error('Type a name without _xl.');
    pos=pattern.lastIndex;
    mark('_xlpm.');
    return {name:found[1], key:capitals(found[1])};
  }
  const isCell=name=>{
    const [,letters,digits]=/^([A-Za-z]{1,3})0*([1-9]\d{0,6})$/.exec(name) ?? [];
    return letters!==undefined && columnNumber(letters)<=maxCols && Number(digits)<=maxRows;
  };
  function letNames() {
    mark('_xlfn.');
    const within=around, seen=locals.length, args=[];
    for(;;) {
      const entry=declared();
      around=PLAIN;
      if(!entry) {
        if(locals.length===seen) fail('Begin LET with a name, a comma and its value. A name cannot look like a cell.');
        if(next(')')) fail('End LET with its calculation.');
        const result=comparison(), whole=!!result.whole && locals.indexOf(result.local)>=seen, names=locals.slice(seen);
        around=within;
        locals.length=seen;
        if(!take(/\)/y)) fail('Separate arguments with commas and close LET with ).');
        return {kind:kindOfPart(result), refers:true, call:result.call, closed:true, whole, by:'let', args:[...args,result], names};
      }
      if(locals.slice(seen).some(other=>other.key===entry.key)) fail('LET gives the name '+entry.name.slice(0,40)+' twice.');
      const part=next(',') || next(')') ? value : comparison();
      entry.call=!!part.call;
      entry.kind=kindOfPart(part);
      entry.whole=part.whole;
      entry.parts=[part];
      args.push(part);
      locals.push(entry);
      if(!take(/,/y)) fail('End LET with its calculation.');
    }
  }
  function lambda() {
    mark('_xlfn.');
    const within=around, seen=locals.length, given=[];
    for(let entry; (entry=declared());) {
      if(entry.name.includes('.') || given.some(other=>other.key===entry.key)) fail('Give each parameter of LAMBDA a name of its own, without a dot.');
      given.push(entry);
    }
    if(given.length>253) throw new Error('Use at most 253 parameters in LAMBDA.');
    if(next(')') || next(',')) fail('End LAMBDA with its calculation. A parameter cannot look like a cell.');
    locals.push(...given);
    around=PLAIN;
    const sign=next('@'), args=[comparison()], [made]=args;
    around=within;
    locals.length=seen;
    if(!take(/\)/y)) fail('Separate arguments with commas and close LAMBDA with ).');
    if(sign && made.by==='@' && unmarked.test(made.args[0].by)) closes=true;
    return {kind:'one', call:true, closed:true, by:'lambda', args, given};
  }

  const result=comparison();
  if(isMany(result.kind)) fills=true;
  while(body[pos]===' ') pos++;
  if(pos<body.length) fail(/^[A-Za-z$'"\d({]/.test(body.slice(pos).trimStart()) ? 'Put an operator or a comma between the two parts.' :
    /\d$/.test(body.slice(0,pos)) && /^,\d/.test(body.slice(pos)) ? 'Write decimals with a point, such as 1.5.' : 'Check the operator or reference.');
  // (One that a file brought can be looked at, changed and cleared, and stays as it is when it is entered as it is.)
  if(!older && rates.some(severalRanges)) throw new Error('IRR takes one range of payments, not several. Give each range an IRR of its own.');
  if(bytes(body)>mostBytes) throw new Error('Split the formula across several cells: Excel cannot hold one this long.');
  return {body, dynamic:fills || closes, formula:result};
}

/**
 * A formula as it is typed: its text without =, and whether it goes into the file as a formula that may fill cells. Excel
 * decides that by the text alone, and so does this: the same formula may give another answer in the other form.
 * @ before a range takes the cell in the formula's own row or column, as in Excel.
 */
export function parseNewEntry(text,sheets,names) {
  const {body,dynamic}=read(text,sheets,names);
  return {body,dynamic};
}

// One-based like columnNumber. The store uses the entry reader, so the reader cannot import the store.
function columnLetters(n) {
  let letters='';
  for(;n>0;n=Math.floor((n-1)/26)) letters=String.fromCharCode(65+(n-1)%26)+letters;
  return letters;
}

/**
 * Read the editable formula once for a fill. Both the input and the result omit the leading =.
 * Deltas are always from the original cell. Check each result with parseNewEntry at its destination
 * before writing any cells: the new references can change the size of a range or clash with a name.
 */
export function formulaTranslator(body,sheets,names) {
  if(typeof body!=='string') throw new Error('Choose a formula that can be edited.');
  const moves=[];
  // Only split references identified by the entry reader. A1 in a sheet name, LOG10 in a call
  // and E10 in a number have no coordinates to move. Each end of a range has its own $ signs.
  const source=read('='+body,sheets,names,false,(start,ref)=>{
    for(const part of ref.matchAll(/\$?(?:[A-Za-z]+|\d+)/g)) {
      const token=part[0];
      if(token[0]==='$') continue;
      const at=start+part.index, row=/^\d/.test(token);
      moves.push({at,end:at+token.length,row,n:row ? Number(token) : columnNumber(token)});
    }
  }).body;
  return (deltaRow,deltaCol)=>{
    if(!Number.isSafeInteger(deltaRow) || !Number.isSafeInteger(deltaCol)) throw new Error('Choose a destination cell on the worksheet.');
    let out='', from=0;
    for(const {at,end,row,n} of moves) {
      const delta=row ? deltaRow : deltaCol;
      if(!delta) continue;
      const next=n+delta;
      if(next<1 || next>(row ? maxRows : maxCols))
        throw new Error('Copying the formula would move a reference outside A1 to XFD1048576.');
      out+=source.slice(from,at)+(row ? next : columnLetters(next));
      from=end;
    }
    const translated=out+source.slice(from);
    if(translated.length>8191) throw new Error('Copying the formula would exceed 8,192 characters including =.');
    return translated;
  };
}

// A horizontal move writes capitals and can carry one corner past the other.
// Compare only the references the entry reader found. In particular, "a1" and
// "A1" in quotes may identify two different observations.
export function sameCopiedFormula(body,previous,sheets,names) {
  if(body===previous) return true;
  // read gives offsets after trimming outside spaces. Never compare those offsets
  // against untrimmed input, or ignore a space supplied as an edit.
  if(!body || !previous || /^ | $/.test(body) || /^ | $/.test(previous)) return false;
  const padding=/(?:^|[^0-9])0\d/;
  if(!padding.test(body) && !padding.test(previous)) {
    if(body.length!==previous.length) return false;
    if(!body.includes(':') && body.toUpperCase()!==previous.toUpperCase()) return false;
  }
  const edges=part=>part.match(/\$?(?:[A-Z]+|\d+)/g);
  const position=edge=>{
    const label=edge.replace('$','');
    return /^\d/.test(label) ? Number(label) : columnNumber(label);
  };
  function key(text) {
    let out='', from=0;
    read('='+text,sheets,names,false,(at,ref)=>{
      out+=text.slice(from,at);
      from=at+ref.length;
      const [first,last]=ref.toUpperCase().replace(/\d+/g,n=>String(Number(n))).split(':');
      if(!last) { out+=first; return; }
      // As in ReferenceReader, order rows and columns separately, each with its own $.
      const a=edges(first), b=edges(last);
      for(let i=0;i<a.length;i++) if(position(a[i])>position(b[i])) [a[i],b[i]]=[b[i],a[i]];
      out+=a.join('')+':'+b.join('');
    });
    return out+text.slice(from);
  }
  try { return key(body)===key(previous); }
  catch { return false; } // Ordinary entry checks still decide whether the replacement is allowed.
}

/**
 * A file's formula as it is shown: without the marks a file puts before newer functions and before the names of LET and
 * LAMBDA, and with @ and # in place of the functions that stand for them. Text, and the name of a worksheet, stay.
 */
export function visibleFormula(body) {
  if(!/_xl/i.test(body)) return body;
  // Of each bracket that is open: what closes it, where it began, and whether a sign stands in it outside other brackets.
  const open=[], out=[];
  for(const [part] of body.matchAll(/"(?:[^"]|"")*"|'(?:[^']|'')*'|\[[^\]]*\]|(?<![\p{L}\p{Nd}_.\\?])[\p{L}_\\][\p{L}\p{Nd}_.\\?]*!|_xlfn\.(?:SINGLE|ANCHORARRAY)\(|(?<![\p{L}\p{Nd}_.\\?])_xl(?:fn\.(?:_xlws\.)?|pm\.|eta\.)|(?<![\p{L}\p{Nd}_.\\?])_xlop\.[\p{L}\p{Nd}_\\?]+|(?:\d+(?:\.\d*)?|\.\d+)(?:E[+-]?\d+)?|[\p{L}\p{Nd}_.\\?]+|[^]/giu)) {
    if(part.endsWith('!')) out.push(part);
    else if(/^_xlfn\.(?:SINGLE|ANCHORARRAY)\($/i.test(part)) {
      const single=/SINGLE/i.test(part);
      open.push({end:single ? '' : '#', at:out.length, single, signs:false});
      out.push(single ? '@' : '');
    } else if(/^_xlop\./i.test(part)) out.push('['+part.slice(6)+']');
    else if(/^_xl(?:fn|pm|eta)\./i.test(part)) continue;
    else if(part==='(') { open.push({end:')'}); out.push(part); }
    else if(part===')' && open.length) {
      const last=open.pop();
      if(last.signs) { out[last.at]='@('; out.push(')'); }
      else out.push(last.end);
    } else {
      if(open.length && open.at(-1).single && /^[-+*\/^&=<>%]$/.test(part)) open.at(-1).signs=true;
      out.push(part);
    }
  }
  return out.join('');
}

/**
 * What may be edited of a formula that a file holds, as it is shown; null for one that cannot be entered here. A formula
 * that was entered in the older way is shown with @ where it takes one of several values, as Excel shows it.
 */
export function editableFormula(body,sheets,names) {
  const entry=editable(body,sheets,names), signs=entry && signsOf(entry.formula);
  return signs ? withSigns(entry.body,signs) : null;
}
function withSigns(body,signs) {
  const parts=[];
  let from=0;
  // (Of two signs at one place the one round the other comes first. It was found last.)
  for(const [at,sign] of signs.reverse().sort(([a],[b])=>a-b)) { parts.push(body.slice(from,at),sign); from=at; }
  return parts.join('')+body.slice(from);
}
/**
 * An ordinary formula as it goes into the file: without each @ that Excel shows there by itself, and so as it was where a file's formula was
 * edited. Excel writes it so too, since its versions before 2021 do not know what stands for an @ in a file. An @ that says more than that stays.
 */
export function savedFormula(body,sheets,names) {
  if(!body.includes('@')) return body;
  const signs=new Set(), parts=[];
  let length=0;
  for(const [part] of body.matchAll(/"(?:[^"]|"")*"|'(?:[^']|'')*'|[^]/g)) {
    if(part==='@') signs.add(length);
    else { parts.push(part); length+=part.length; }
  }
  const bare=parts.join(''), entry=editable(bare,sheets,names);
  for(const [at,sign] of entry && signsOf(entry.formula) || []) if(sign!=='@' || !signs.delete(at)) return body;
  const saved=withSigns(bare,[...signs].map(at=>[at,'@']));
  return editableFormula(saved,sheets,names)===body ? saved : body;
}
export function editableDynamic(body,sheets,names) {
  return editable(body,sheets,names)?.body ?? null;
}
function editable(body,sheets,names) {
  if(typeof body!=='string' || body.length>8191) return;
  try { return read('='+visibleFormula(body),sheets,names,true); }
  catch {}
}

const fillsCells=/^(?:LINEST|LOGEST|GROWTH|TREND|MINVERSE|MMULT|MUNIT|MODE\.MULT|TRANSPOSE|FREQUENCY|RANDARRAY|SORTBY|[VH]STACK|TO(?:COL|ROW)|WRAP(?:ROWS|COLS)|TAKE|DROP|CHOOSE(?:ROWS|COLS)|EXPAND|TEXTSPLIT|SCAN|MAKEARRAY)$/;
const hints={
  SEQUENCE:'Rows, columns, start, step. Leave room for the results.',
  FILTER:'Range, matching rows or columns, optional value if empty.',
  SORT:'Range, index, order (1 or −1), optional sort by column.',
  UNIQUE:'Range, optional by column and exactly once flags.',
  XLOOKUP:'Value, range to search, range to return, optional value if not found.',
  XMATCH:'Value and range to search.',
  IFS:'A test and its value, then the next test and its value.',
  SWITCH:'An expression, then each value with its result, and an optional default.',
  TEXTJOIN:'Text between, TRUE to leave out empty cells, then cells or ranges.',
  MAXIFS:'Range of values, then each criteria range with its criterion.',
  MINIFS:'Range of values, then each criteria range with its criterion.',
  LET:'A name and its value, more of them if needed, then the calculation.',
  LAMBDA:'Parameters, then the calculation. Follow it with values in brackets.',
  MAP:'One or more ranges, then a LAMBDA with a parameter for each.',
  REDUCE:'Start value, range, then a LAMBDA of the total and the next value.',
  BYROW:'Range, then SUM or a LAMBDA of one row.',
  BYCOL:'Range, then SUM or a LAMBDA of one column.',
  HYPERLINK:'Use a link within this sheet, such as "#A1".',
  CELL:'Try "col" or "row" with a cell reference.',
  ENCODEURL:'Excel for Mac displays #NAME?.',
  FILTERXML:'Excel for Mac displays #NAME?. Use plain inline XML only.',
};
// The help under the formula bar goes by the same table as the check.
export function formulaHelp(draft) {
  const name=/^= *@? *([A-Z][A-Z0-9.]*) *\(/i.exec(draft)?.[1].toUpperCase();
  const limits=name && (Object.hasOwn(table,name) ? table[name] : Object.hasOwn(named,name) ? named[name] : undefined);
  if(!limits) return '';
  const [least,most]=limits;
  const hint=hints[name] ?? (fillsCells.test(name) ? 'The result spills into adjacent empty cells. Refer to it with A1#.' :
    /^(?:RAND|RANDBETWEEN|NOW|TODAY)$/.test(name) ? 'Changes on recalculation. For viewing only: an analysis cannot use it.' :
    most>0 ? 'Click or drag cells to insert a reference.' : 'Press Return to apply.');
  return name+' · '+(least===most ? least : least+'–'+most)+' argument'+(most===1 && least===1 ? '' : 's')+' · '+hint;
}
