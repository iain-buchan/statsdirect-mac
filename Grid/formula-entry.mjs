// What may be typed as a formula. The engine's own reader has the last word when the workbook is saved
// (FormulaEngine/StatsDirect.Formulas/FormulaEntry.cs); this is the same reading on the page, so that a formula that
// cannot be entered is refused as it is typed, with the reason. Excel calls a whole workbook damaged for one formula
// that it does not take, so whatever passes here has to pass there.
import table from './formula-functions.json' with {type:'json'};

// Of each function (FunctionTable.PageTable): the fewest and the most arguments, the mark a file puts before it, how an
// ordinary formula reads what stands in its brackets, the arguments that are one value, what makes its result one
// value, and the arguments that have to be references.
const LEAST=0, MOST=1, MARK=2, READS=3, ONES=4, GIVES=5, REFERENCES=6;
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
// The functions that may give back a range, and the arguments that may be the one they give (Shape.OneRange).
const givesRange={OFFSET:1, INDIRECT:0, INDEX:1, TAKE:1, DROP:1, TRIMRANGE:1, XLOOKUP:2|4|8, IF:2|4, IFS:ODD, CHOOSE:REST,
  IFERROR:3, IFNA:3, SWITCH:0, REDUCE:0};
// These give back one of their arguments as it stands, a range too. Of a range from the first two an ordinary formula reads the
// one cell that @ takes; one from IFS it works through.
const choices=/^(?:IF|CHOOSE|IFS)$/, handsCells=/^(?:IF|CHOOSE)$/;
// Where one value stands and Excel still expects several: what these give, and these once more when it does of one of their arguments.
const expectsMore=/^(?:IFS|SWITCH|CELL)$/, handsMoreOn=/^(?:IF|CHOOSE|IFS|SWITCH|IFERROR|IFNA)$/;
// The places of a function that may be handed on (FunctionPlaces.Takes).
const handsOn={IF:i=>i>0, CHOOSE:i=>i>0, IFS:i=>i%2===1, SWITCH:(i,count)=>i>1 && (i%2===0 || i===count-1)};
// How many arguments go together, after the first ones: a range and what is looked for in it.
const pairs={COUNTIFS:0, IFS:0, SUMIFS:1, AVERAGEIFS:1, MAXIFS:1, MINIFS:1};
// These take one of several values here in an ordinary formula, wherever they stand.
const firstOnly={AGGREGATE:3, FILTER:2, MATCH:2, XLOOKUP:3, REGEXEXTRACT:0};
const cellFacts=/^(address|col|color|contents|format|parentheses|prefix|protect|row|type|width)$/i;
const errors=/#(?:NULL!|DIV\/0!|VALUE!|REF!|NAME\?|NUM!|N\/A)/iy;
const maxRows=1048576, maxCols=16384, mostBytes=16000, mostLevels=65;
const ordinals=['first','second','third','fourth','fifth','sixth'];

// Where in a formula something stands, for one that is entered in the older way (Zone in the engine): inside
// SUMPRODUCT and its kin whole ranges are worked with; elsewhere a place for one value reads one cell of a range.
const ARRAYS=0, SHALLOW=1, VALUE=2, UNKNOWN=5;
function inside(reads,outer) {
  switch(reads[0]) {
    case 'A': return ARRAYS;
    case 'R': return VALUE;
    case 'S': return outer===SHALLOW ? VALUE : outer;
    case 'W': return outer===ARRAYS ? SHALLOW : outer===UNKNOWN ? outer : VALUE;
    default: return UNKNOWN;
  }
}
const insideOne=(reads,outer)=>reads.includes('r') ? VALUE : reads[0]==='U' && outer===SHALLOW ? ARRAYS : inside('S',outer);

// What is known of a part of a formula. one: it is certain to be one value; made: an array that was written out or
// made of one, which every kind of formula works through; ranges: it is certain to be no list of ranges; refers: Excel
// takes it for a reference; cells: it is one value or a range of cells, never an array; call: it may be a function;
// more: it is one value, but Excel expects that it could be several; lost: a reference that reads #REF!.
const value={one:true, ranges:true}, missing={...value, missing:true};
const array={made:true, ranges:true};
const cell={one:true, ranges:true, refers:true, cell:true};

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
// A name of the workbook as the engine describes it (FormulaEntry.WriteNames).
const area={ranges:true, refers:true, area:true, cells:true};
const nameKinds={column:{...area, column:true}, row:{...area, row:true}, area, formula:{refers:true, formula:true}};
const describe=name=>name.call ? {refers:true, call:true} : name.one ? {one:true, ranges:true, refers:true, more:name.worked, worked:name.worked} : nameKinds[name.cells ?? 'formula'];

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
 * it, and whether it may fill more cells than its own (a dynamic array formula); or throws the reason why it cannot be
 * entered. older: the text is of a formula that a file holds in the older way, and signs are the places where Excel shows
 * it with @, or undefined where @ would not say what the formula does.
 */
function read(text,sheets,names,older) {
  if(typeof text!=='string' || !text.startsWith('=')) throw new Error('Begin a formula with =.');
  if(text.length>8192) throw new Error('Shorten the formula to 8,192 characters including =.');
  if(/[\p{Cc}\p{Cf}\p{Cs}\p{Zl}\p{Zp}\uFFFD]/u.test(text)) throw new Error('Remove line breaks and invisible control characters.');
  const body=text.slice(1).replace(/^ +| +$/g,'');
  if(!body) throw new Error('Enter a formula after =.');
  // (The engine reads a name by UTF-16 units, in which a rare letter is two halves and none a letter.)
  if(/[\u{10000}-\u{10ffff}]/u.test(body.replace(/"(?:[^"]|"")*"|'(?:[^']|'')*'/g,''))) throw new Error('Put text and symbols in quotation marks.');
  const start=text.indexOf(body[0],1);
  let pos=0, level=0, zone=VALUE, dynamic=false, length=body.length, sheetIndex;
  const locals=[], signs=[];
  // A formula that works with functions goes into the file as one that may fill cells, whatever it gives: with ROW, COLUMN or IFNA
  // inside a LAMBDA, one entered in the older way makes Excel for Windows close when it calculates the file.
  const withFunction=part=>{ if(!older) dynamic=true; return part; };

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

  // In an ordinary formula a place for one value reads one cell of a range, and of some arrays the first value. A
  // formula that would lose something that way is entered as one that may fill cells.
  // (A list goes through a function of single values, and through a criterion, the same way in both. IF, the searches in
  // a table and what gives a range or an array take the first of its values in an ordinary formula, wherever they stand.)
  // What is one value though Excel expects more is the same in both ways, and is entered and shown as Excel does it.
  function wantsOne(part,def) {
    if(part.one) return part.more && zone===VALUE ? oneOf(part) : part;
    return (def && (def[GIVES]===null || def[READS][0]==='R') || zone>SHALLOW && !part.made) ? oneOf(part) : part;
  }
  // One of a range of cells, by the formula's own row or column: what @ says.
  function oneOf(part) {
    if(older && (part.cells || part.more) && zone===VALUE) signs.push(part.at);
    else dynamic=true;
    return {...cell, call:part.call};
  }
  // What an operator or a function of single values makes of its parts.
  function madeOf(parts) {
    return parts.every(part=>part.one) ? value : parts.every(part=>part.one || part.made) ? array : {ranges:true};
  }

  function comparison() {
    let left=concat();
    while(take(/<>|<=|>=|[=<>]/y)) left=operation(left,concat());
    return left;
  }
  function concat() {
    let left=additive();
    while(take(/&/y)) left=operation(left,additive());
    return left;
  }
  function additive() {
    let left=multiplicative();
    while(take(/[+-]/y)) left=operation(left,multiplicative());
    return left;
  }
  function multiplicative() {
    let left=power();
    while(take(/[*/]/y)) left=operation(left,power());
    return left;
  }
  function power() {
    let left=signed();
    while(take(/\^/y)) left=operation(left,signed());
    return left;
  }
  function operation(left,right) {
    return madeOf([wantsOne(left),wantsOne(right)]);
  }
  function signed() {
    if(++level>mostLevels) throw new Error('Simplify the formula or split it across several cells: 64 levels of calls and parentheses at most.');
    let part;
    if(take(/[+-]/y)) {
      part=madeOf([wantsOne(signed())]);
    } else {
      if(take(/@/y)) {
        // (@ before an array takes its first value, which an ordinary formula is certain to do only at its top, and there
        // not of IF and CHOOSE with a list of tests: see LeaveOut in the engine's Parser.cs.)
        const first=pos===1;
        part=called();
        if(!part.one && !part.cells && (!(first && pos===body.length) || part.chooses)) dynamic=true;
        mark('_xlfn.SINGLE()');
        part=cell;
      } else part=called();
      while(take(/%/y)) part=madeOf([wantsOne(part)]);
    }
    level--;
    return part;
  }
  function called() {
    const brackets=next('('), at=pos;
    let part=primary();
    if(older && (part.at===undefined || brackets && !part.cells && !part.more)) part={...part, at};
    while(next('(') && (brackets || part.closed)) {
      if(!part.call) fail('Only LAMBDA, or a name that stands for one, can be called.');
      pos++;
      part=callOf();
    }
    if(part.cell && !brackets && body[pos]==='#') {
      spillSign();
      part={ranges:true, refers:true};
    }
    return part;
  }
  // The # of a reference to a spilled range, for which a file has a function; a lost one can have it too.
  function spillSign() {
    pos++;
    mark('_xlfn.ANCHORARRAY()');
  }
  function lostReference() {
    if(body[pos]==='#') spillSign();
    return {...value, refers:true, lost:true};
  }
  // What a function that was made in the formula, or a name of one, gives: anything, another function too.
  function callOf() {
    const outer=zone;
    zone=VALUE;
    givenArguments();
    zone=outer;
    return {refers:true, call:true, closed:true};
  }
  // What stands between a call's brackets, after the opening one: an empty place is an argument left out.
  function givenArguments(def,outer,key) {
    const args=[];
    if(take(/\)/y)) return args;
    do {
      const i=args.length;
      if(i===255) throw new Error('Use at most 255 arguments in one function.');
      const one=def && (def[ONES]===-1 || i<31 && (def[ONES]>>i & 1)!==0);
      if(def) zone=one ? insideOne(def[READS],outer) : inside(def[READS],outer);
      const part=next(',') || next(')') ? missing : comparison();
      if(one) args.push(part.one && handsMoreOn.test(key) ? part : wantsOne(part,def));
      else {
        // IF and its kin hand a range on as it is. Of any other place where a list is not expected little is known.
        if(typeof def?.[GIVES]==='number' && !said(def[GIVES],i) && !part.one && !(choices.test(key) && part.cells)) {
          if(older) dynamic=true;
          else wantsOne(part,def);
        }
        args.push(part);
      }
    } while(take(/,/y));
    if(!take(/\)/y)) fail('Separate arguments with commas and close the parentheses with ).');
    return args;
  }

  function primary() {
    if(take(/\(/y)) {
      const part=comparison();
      if(!take(/\)/y)) fail('Close the parentheses with ).');
      return part;
    }
    if(take(/\{/y)) return arrayConstant();
    const literal=take(/"((?:[^"]|"")*)"/y);
    if(literal) return {...value, text:quoted(literal[1])};
    const lost=take(errors);
    if(lost) {
      if(lost[0].toUpperCase()!=='#REF!') return value;
      // Of a reference to a worksheet that was deleted the cells still stand right after it, or a second #REF! (#REF!A5, as Excel writes it).
      if(body[pos]!==' ') reference() ?? take(/#REF!/iy);
      return lostReference();
    }
    const rows=take(/\$?0*([1-9]\d{0,6}):\$?0*([1-9]\d{0,6})(?![\p{L}\p{Nd}_.\\?])/uy);
    if(rows) return wholeRows(rows);
    const number=take(/(?:\d+(?:\.\d*)?|\.\d+)(?:[Ee][+-]?\d+)?/y);
    if(number) {
      const n=numberAllowed(number[0]);
      return {...value, place:n>=1 && Number.isInteger(n), number:n};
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
      return nameOf(known);
    }
    return reference() ?? word();
  }
  // The formula of a name is worked out as an array formula even where an ordinary one uses it.
  function nameOf(known) {
    const part=describe(known);
    if(part.formula) dynamic=true;
    return part;
  }
  const quoted=text=>{
    const plain=text.replaceAll('""','"');
    if(plain.length>255) throw new Error('Limit each quoted text value to 255 characters.');
    return plain;
  };
  const wholeRows=([,first,last])=>{
    if(Number(first)>maxRows || Number(last)>maxRows) throw new Error('Use a cell from A1 to XFD1048576.');
    return {...area, row:Number(first)===Number(last)};
  };

  // A cell, a range, whole columns or whole rows.
  function reference() {
    const at=take(/(\$?)([A-Za-z]{1,3})(\$?)0*([1-9]\d{0,6})(?![\p{L}\p{Nd}_.\\?(!])/uy);
    if(at) {
      const col=columnNumber(at[2]), row=Number(at[4]);
      if(col>maxCols || row>maxRows) throw new Error('Use a cell from A1 to XFD1048576.');
      if(body[pos]!==':') return cell;
      pos++;
      const to=body[pos]===' ' ? null : take(/(\$?)([A-Za-z]{1,3})(\$?)0*([1-9]\d{0,6})(?![\p{L}\p{Nd}_.\\?(!])/uy);
      if(!to) fail('Write a range from one cell to another, such as A1:B5.');
      const lastCol=columnNumber(to[2]), lastRow=Number(to[4]);
      if(lastCol>maxCols || lastRow>maxRows) throw new Error('Use a cell from A1 to XFD1048576.');
      return {...area, column:col===lastCol && at[1]===to[1], row:row===lastRow && at[3]===to[3]};
    }
    const rows=take(/\$?0*([1-9]\d{0,6}):\$?0*([1-9]\d{0,6})(?![\p{L}\p{Nd}_.\\?])/uy);
    if(rows) return wholeRows(rows);
    const columns=take(/\$?([A-Za-z]{1,3}):\$?([A-Za-z]{1,3})(?![\p{L}\p{Nd}_.\\?(!])/uy);
    if(columns) {
      const first=columnNumber(columns[1]), last=columnNumber(columns[2]);
      if(first>maxCols || last>maxCols) fail('Use whole columns from A to XFD, such as B:B.');
      if(local(columns[1]) || local(columns[2])) fail('Write the range with cells: '+columns[0]+' may be columns or your names.');
      return {...area, column:first===last};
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
      return {refers:true, call:own.call!==false, one:own.one, ranges:own.one, more:own.more};
    }
    const known=names?.(name);
    if(known) return known.call ? withFunction(nameOf(known)) : nameOf(known);
    // A function's name without brackets hands the function over: BYROW(A1:C3,SUM).
    if(Object.hasOwn(table,key)) {
      mark('_xleta.');
      return withFunction({call:true});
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
      return withFunction(callOf());
    }
    mark(marks[def[MARK]]);
    const outer=zone, args=givenArguments(def,outer,key);
    zone=outer;
    const least=def[LEAST], most=def[MOST];
    if(args.length<least || args.length>most)
      throw new Error(key+' needs '+(least===most ? least : least+' to '+most)+(most===1 ? ' argument.' : ' arguments.'));
    if(Object.hasOwn(pairs,key) && (args.length-pairs[key])%2) throw new Error(key==='IFS' ? 'Give each test in IFS a value.' : 'Give each criteria range in '+key+' a criterion.');
    args.forEach((part,i)=>{
      const wanted=said(def[REFERENCES],i);
      if(wanted && !part.refers) throw new Error(key+' needs cells or a range as its '+(ordinals[i] ?? (i+1)+'th')+' argument, not a value.');
      // Where cells are wanted, a name that stands for a calculation (IFERROR(1/0,A5)) gives them in an older formula alone.
      if(part.worked && (wanted || key==='AGGREGATE' && i>2)) dynamic=true;
    });
    if(key==='CELL' && !cellFacts.test(args[0].text ?? '')) throw new Error('Choose a local cell property such as "col" or "row".');
    if(key==='HYPERLINK' && !/^#\$?[A-Za-z]{1,3}\$?[1-9]\d{0,6}$/.test(args[0].text ?? ''))
      throw new Error('Use a link within this worksheet, such as "#A1", in HYPERLINK.');
    if(key==='SORTBY' && args.length!==2 && args.length%2===0) throw new Error('Give each range in SORTBY an order: 1 or -1.');
    if(key==='AGGREGATE' && args.length!==4 && args[0].number>=14) throw new Error('Give AGGREGATE a range and one number for functions 14 to 19.');
    if(Object.hasOwn(firstOnly,key) && args[firstOnly[key]] && !args[firstOnly[key]].one && !(key==='AGGREGATE' && args[0].number<14)) dynamic=true;
    if(zone>ARRAYS && (key==='ROW' || key==='COLUMN') && args[0] && !args[0].cell && !args[0].lost) dynamic=true;
    return {...gives(key,def,args), closed:true, refers:def[READS].includes('h')};
  }
  // Whether the function's result is certain to be one value (Shape.OneValue).
  function gives(key,def,args) {
    const ranges=!Object.hasOwn(givesRange,key) || args.every((part,i)=>said(givesRange[key],i) ? part.ranges : part.one);
    const place=part=>part.place;
    const passes=key==='REDUCE' || Object.hasOwn(handsOn,key) && args.some((part,i)=>part.call && handsOn[key](i,args.length)) ? {call:true} : undefined;
    let one;
    switch(key) {
      case 'ROW': case 'COLUMN': one=args.length===0 || args[0].cell || args[0].lost; break;
      case 'TEXTJOIN': one=args[1].one; break;
      case 'OFFSET': one=(args.length===3 && args[0].cell || args[0].lost) && args.slice(1).every(part=>part.one); break;
      case 'INDEX': one=args[0].lost ? args.every(part=>part.one) : args.length>2 ? args.slice(1).every(place) : args.length===2 && args[0].area && (args[0].column || args[0].row) && args[1].place; break;
      case 'XLOOKUP': {
        const [,looked,returned]=args;
        one=args.every((part,i)=>i===1 || i===2 || part.one) && (looked.lost || returned.lost || looked.area && returned.area &&
          (looked.column && looked.row ? returned.column && returned.row : looked.column && returned.column || looked.row && returned.row));
        break;
      }
      default: {
        const kind=def[GIVES];
        if(kind==='t') one=true;
        else if(kind==='r') one=args.every(part=>part.ranges);
        else if(kind!==null) {
          if(!args.every((part,i)=>said(kind,i) ? part.ranges : part.one || part.made)) break;
          one=args.every((part,i)=>said(kind,i) || part.one);
          if(!one && !passes && def[READS][0]!=='R') return {made:true, ranges};
        }
      }
    }
    const cells=!one && (handsCells.test(key) ? args[0].one && args.every(part=>part.one || part.cells) :
      /^(?:OFFSET|INDIRECT|INDEX)$/.test(key) && (args[0].one || args[0].cells) && args.slice(1).every(part=>part.one));
    const more=!!one && (expectsMore.test(key) || handsMoreOn.test(key) && args.some(part=>part.more));
    return {one:!!one, ranges, cells, more, ...passes, place:one && key==='MATCH',
      chooses:!one && !cells && (handsCells.test(key) || /^(?:IFS|SWITCH)$/.test(key) && args.some(part=>part.chooses))};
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
    const outer=zone, seen=locals.length;
    for(;;) {
      const entry=declared();
      zone=VALUE;
      if(!entry) {
        if(locals.length===seen) fail('Begin LET with a name, a comma and its value. A name cannot look like a cell.');
        if(next(')')) fail('End LET with its calculation.');
        const result=comparison();
        zone=outer;
        locals.length=seen;
        if(!take(/\)/y)) fail('Separate arguments with commas and close LET with ).');
        return {refers:true, call:result.call, one:result.one, ranges:result.one, more:result.more, closed:true};
      }
      if(locals.slice(seen).some(other=>other.key===entry.key)) fail('LET gives the name '+entry.name.slice(0,40)+' twice.');
      const part=next(',') || next(')') ? missing : comparison();
      zone=outer;
      entry.call=!!part.call;
      entry.one=part.one;
      entry.more=part.more;
      locals.push(entry);
      if(!take(/,/y)) fail('End LET with its calculation.');
    }
  }
  function lambda() {
    mark('_xlfn.');
    const outer=zone, seen=locals.length, given=[];
    for(let entry; (entry=declared());) {
      if(entry.name.includes('.') || given.some(other=>other.key===entry.key)) fail('Give each parameter of LAMBDA a name of its own, without a dot.');
      given.push(entry);
    }
    if(given.length>253) throw new Error('Use at most 253 parameters in LAMBDA.');
    if(next(')') || next(',')) fail('End LAMBDA with its calculation. A parameter cannot look like a cell.');
    locals.push(...given);
    zone=VALUE;
    comparison();
    zone=outer;
    locals.length=seen;
    if(!take(/\)/y)) fail('Separate arguments with commas and close LAMBDA with ).');
    return withFunction({call:true, closed:true});
  }

  const result=comparison();
  // (At its top an ordinary formula shows the first value of an array, or the cell of a range that @ would take.)
  if(!result.one || result.more) {
    if(older && result.at!==undefined) signs.push(result.at);
    else dynamic=true;
  }
  while(body[pos]===' ') pos++;
  if(pos<body.length) fail(/^[A-Za-z$'"\d({]/.test(body.slice(pos).trimStart()) ? 'Put an operator or a comma between the two parts.' :
    /\d$/.test(body.slice(0,pos)) && /^,\d/.test(body.slice(pos)) ? 'Write decimals with a point, such as 1.5.' : 'Check the operator or reference.');
  if(bytes(body)>mostBytes) throw new Error('Split the formula across several cells: Excel cannot hold one this long.');
  return {body, dynamic, signs:older && !dynamic ? signs : undefined};
}

/**
 * A formula as it is typed: its text without =, and whether it goes into the file as a formula that may fill cells. One
 * that is certain to give one value, and is worked out alike in both ways, is written in the older way, as Excel writes
 * it; but for those of which Excel expects several (IFS, SWITCH, CELL and a name that stands for a calculation), which it
 * would show with an @ that nobody typed. @ before a range takes the cell in the formula's own row or column, as in Excel.
 */
export function parseNewEntry(text,sheets,names) {
  const {body,dynamic}=read(text,sheets,names);
  return {body,dynamic};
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
 * that was entered in the older way is shown with @ where it takes one cell of a range, as Excel shows it.
 */
export function editableFormula(body,sheets,names) {
  const entry=editable(body,sheets,names,true);
  if(!entry?.signs) return null;
  const parts=[];
  let from=0;
  for(const at of entry.signs.sort((a,b)=>a-b)) { parts.push(entry.body.slice(from,at)); from=at; }
  return [...parts,entry.body.slice(from)].join('@');
}
export function editableDynamic(body,sheets,names) {
  return editable(body,sheets,names,false)?.body ?? null;
}
function editable(body,sheets,names,older) {
  if(typeof body!=='string' || body.length>8191) return;
  try { return read('='+visibleFormula(body),sheets,names,older); }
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
