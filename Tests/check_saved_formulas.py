"""Check the XML a test saved, independently of the app's reader, writer and evaluator."""
import json
import re
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile


# File spellings of newer calls, including the file's functions for @ and #.
# Kept here so that omissions by the writer are visible to the tests.
FUTURE = frozenset("""
    ANCHORARRAY SINGLE LET LAMBDA ISOMITTED BYCOL BYROW MAP REDUCE SCAN MAKEARRAY
    SEQUENCE RANDARRAY SORTBY UNIQUE XLOOKUP XMATCH CHOOSECOLS CHOOSEROWS DROP EXPAND
    HSTACK TAKE TOCOL TOROW TRIMRANGE VSTACK WRAPCOLS WRAPROWS GROUPBY PERCENTOF PIVOTBY
    ARRAYTOTEXT CONCAT ENCODEURL FILTERXML NUMBERVALUE REGEXEXTRACT REGEXREPLACE REGEXTEST
    TEXTAFTER TEXTBEFORE TEXTJOIN TEXTSPLIT UNICHAR UNICODE VALUETOTEXT
    DAYS FORMULATEXT IFNA IFS ISFORMULA ISOWEEKNUM SHEET SHEETS SWITCH XOR
    ACOT ACOTH AGGREGATE ARABIC BASE CEILING.MATH CEILING.PRECISE COMBINA COT COTH CSC CSCH
    DECIMAL FLOOR.MATH FLOOR.PRECISE MUNIT SEC SECH MAXIFS MINIFS PDURATION RRI
    BITAND BITLSHIFT BITOR BITRSHIFT BITXOR ERF.PRECISE ERFC.PRECISE
    IMCOSH IMCOT IMCSC IMCSCH IMSEC IMSECH IMSINH IMTAN
    BETA.DIST BETA.INV BINOM.DIST BINOM.DIST.RANGE BINOM.INV
    CHISQ.DIST CHISQ.DIST.RT CHISQ.INV CHISQ.INV.RT CHISQ.TEST
    CONFIDENCE.NORM CONFIDENCE.T COVARIANCE.P COVARIANCE.S EXPON.DIST
    F.DIST F.DIST.RT F.INV F.INV.RT F.TEST FORECAST.LINEAR
    FORECAST.ETS FORECAST.ETS.CONFINT FORECAST.ETS.SEASONALITY FORECAST.ETS.STAT
    GAMMA GAMMA.DIST GAMMA.INV GAMMALN.PRECISE GAUSS HYPGEOM.DIST LOGNORM.DIST LOGNORM.INV
    MODE.MULT MODE.SNGL NEGBINOM.DIST NORM.DIST NORM.INV NORM.S.DIST NORM.S.INV
    PERCENTILE.EXC PERCENTILE.INC PERCENTRANK.EXC PERCENTRANK.INC PERMUTATIONA PHI
    POISSON.DIST QUARTILE.EXC QUARTILE.INC RANK.AVG RANK.EQ SKEW.P STDEV.P STDEV.S
    T.DIST T.DIST.2T T.DIST.RT T.INV T.INV.2T T.TEST VAR.P VAR.S WEIBULL.DIST Z.TEST
""".split())

QUOTED = re.compile(r''' "(?:[^"]|"")*" | '(?:[^']|'')*' ''', re.X)
ERROR = re.compile(r'#[A-Z0-9_/]+!')
ANY_ERROR = re.compile(r'#(?:N/A|[A-Z][A-Z0-9_/]*[!?]?)')
HANDED_TRUTH = re.compile(r'_XLETA\.(?:TRUE|FALSE)(?![\w.])')
CALL = re.compile(r'(?<![\w.\\])([A-Z_][A-Z_0-9.]*)(?=\s*\()')
MARKS = re.compile(r'^(?:_XLFN\.|_XLWS\.)+')
COLUMN, ROW = r'\$?[A-Z]{1,3}', r'\$?[0-9]+'
AXES = [re.compile(rf'(?<![\w.$]){unit}(\s*:\s*){unit}(?![\w.$!(])') for unit in (COLUMN, ROW)]
TRUTH = re.compile(r'(?<![\w.\]:!])(?:TRUE|FALSE)!')
LOST = re.compile(rf'#REF!\s*(?:{COLUMN}{ROW}|{COLUMN}\s*:\s*{COLUMN}|{ROW}\s*:\s*{ROW})(?![\w.$])')


def syntax(text):
    # Preserve the boundaries, but skip the contents of strings, quoted sheet names
    # and nested column labels. In a structured reference an apostrophe escapes one character.
    if not any(mark in text for mark in ('"', "'", '[')):
        return text.upper()
    parts = []
    i = 0
    while i < len(text):
        if text[i] == '[':
            depth = 1
            i += 1
            while i < len(text) and depth:
                c = text[i]
                i += 1
                if c == "'":
                    i += 1
                elif c == '[':
                    depth += 1
                elif c == ']':
                    depth -= 1
            parts.append('~')
        elif text[i] in ('"', "'") and (quoted := QUOTED.match(text, i)):
            i = quoted.end()
            parts.append('~')
        else:
            parts.append(text[i])
            i += 1
    return ''.join(parts).upper()


GIVES = re.compile(r'(?<![\w.])_XLFN\.(LET|LAMBDA)\s*\(')
GIVEN = re.compile(r'\s*_XL(?:PM|OP)\.([^\s(]+)\s*')


def arguments(plain, start):
    # What stands between the commas of a call, from after its bracket.
    parts, depth, begin = [], 0, start
    for i in range(start, len(plain)):
        c = plain[i]
        if c in '({':
            depth += 1
        elif c in ')}':
            if not depth:
                return parts + [plain[begin:i]]
            depth -= 1
        elif c == ',' and not depth:
            parts.append(plain[begin:i])
            begin = i + 1
    return parts + [plain[begin:]]


def unmarked(plain):
    # Excel removes _xlfn.LET(n,3,n*2) from the workbook, and shows #NAME? where only the use of n lacks its mark.
    plain = ANY_ERROR.sub('~', plain)
    for call in GIVES.finditer(plain):
        parts = arguments(plain, call.end())
        step = 2 if call[1] == 'LET' else 1
        for i in range(0, len(parts) - 1, step):
            name = GIVEN.fullmatch(parts[i])
            if not name:
                return True
            if any(re.search(r'(?<![\w.\\!:$])' + re.escape(name[1]) + r'(?![\w.\\]|\s*[(!:])', part) for part in parts[i + step:]):
                return True


def problem(text, shared=False):
    plain = syntax(text)
    if '\t' in plain or '\xa0' in plain:
        return 'tab or no-break space outside quotes or brackets'
    if re.search(r'\s!', plain):
        return 'white space before !'
    if ':' in plain and any(m[1] != ':' for axis in AXES for m in axis.finditer(plain)):
        return 'white space at : of whole rows or columns'
    if TRUTH.search(plain):
        return 'worksheet TRUE or FALSE without apostrophes'
    if LOST.search(plain):
        return 'address after #REF!'
    if HANDED_TRUTH.search(plain):
        return 'TRUE or FALSE as a function that is handed over'
    if shared and '!' in ERROR.sub('~', plain):
        return 'shared formula names a worksheet'
    if unmarked(plain):
        return 'name of LET or LAMBDA without _xlpm.'
    for call in CALL.findall(plain):
        name = MARKS.sub('', call)
        if name in ('FILTER', 'SORT'):
            prefix = '_xlfn._xlws.'
        elif name in FUTURE:
            prefix = '_xlfn.'
        else:
            continue
        if call != prefix.upper() + name:
            return 'expected ' + prefix + name


def check(path):
    with ZipFile(path) as book:
        sheets = [p for p in book.namelist() if p.startswith('xl/worksheets/') and p.endswith('.xml')]
        if not sheets:
            raise ValueError('no worksheets to check')
        for part in ['xl/workbook.xml', *sheets]:
            with book.open(part) as xml:
                for _, node in ET.iterparse(xml):
                    tag = node.tag.rsplit('}', 1)[-1]
                    if tag == 'c':
                        formula = node.find('{*}f')
                        where = node.get('r')
                    elif tag == 'definedName':
                        formula = node
                        where = node.get('name')
                    else:
                        if tag == 'row':
                            node.clear()
                        continue
                    if formula is not None and formula.text:
                        issue = problem(formula.text, formula.get('t') == 'shared')
                        if issue:
                            raise ValueError(f'{part} {where}: {issue} in {formula.text!r}')
                    node.clear()


if __name__ == '__main__':
    # One process per suite. Each line names one workbook to check before the app reopens it.
    for line in sys.stdin:
        try:
            check(json.loads(line))
            print('null')
        except Exception as exc:
            print(json.dumps(f'{type(exc).__name__}: {exc}'))
