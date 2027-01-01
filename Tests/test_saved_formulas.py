"""Small independent controls for the saved formula check. No app or Excel needed."""
from io import BytesIO
from unittest import TestCase, main
from xml.sax.saxutils import escape
from zipfile import ZipFile, ZIP_DEFLATED
from check_saved_formulas import check


def inspect(text, shared=False, name=False):
    # Exercise both namespace spellings, escaped entities, a second worksheet
    # and a formula-free shared follower. Only the caller's formula is in doubt.
    ns = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
    formula = escape(text, {'"': '&quot;', '\t': '&#9;', '\xa0': '&#160;'})
    names = f'<definedNames><definedName name="rate">{formula}</definedName></definedNames>' if name else ''
    attr = ' t="shared" si="0" ref="C1:C2"' if shared else ''
    cells = f'<c r="C1"><f{attr}>{formula}</f></c>' if not name else ''
    follower = '<row r="2"><c r="C2"><f t="shared" si="0"/></c></row>' if shared else ''
    file = BytesIO()
    with ZipFile(file, 'w', ZIP_DEFLATED) as book:
        book.writestr('xl/workbook.xml', f'<workbook xmlns="{ns}">{names}</workbook>')
        book.writestr('xl/worksheets/sheet1.xml', f'<s:worksheet xmlns:s="{ns}"><s:sheetData/></s:worksheet>')
        book.writestr('xl/worksheets/sheet2.xml', f'<worksheet xmlns="{ns}"><sheetData>'
                      f'<row r="1">{cells}</row>{follower}</sheetData></worksheet>')
    check(file)


class SavedFormulaTest(TestCase):
    def test_rejected_in_cells_and_names(self):
        for text in ('#REF!A2', 'SUM(#ref!$B$2:$B$3)', 'COUNT(#REF!1:1)', 'COUNT(#REF!$A:$B)',
                     'Data !A1', "'Data'\n!A1", 'SUM($1 :2)', 'SUM(1:\n$2)', 'SUM($a :$B)', 'SUM(A: B)',
                     '1+\t2', 'A1\xa0+2', 'SEQUENCE(3)', 'SEQUENCE (3)', 'ifna(_xlfn.XMATCH(3,A1:A3),0)',
                     '_xlfn.FILTER(A1:A3,B1:B3)', '_xlws.SORT(A1:A3)', '_xlfn._xlws.UNIQUE(A:A)',
                     'LET(_xlpm.n,1,_xlpm.n)', 'LAMBDA(_xlpm.x,_xlpm.x)', 'SINGLE(A:A)', 'SUM(ANCHORARRAY(A1))',
                     'TRUE!A1', 'SUM(1,False!$A$1:B2)', '_xlfn.LET(n,3,n*2)', '_xlfn.LET(_xlpm.n,3,n*2)', '_xlfn.LET(n,3,_xlpm.n*2)', '_xlfn.LET(_xlpm.a,1,b,2,_xlpm.a)',
                     '_xlfn.LET(_xlpm.f,_xleta.TRUE,IF(_xlpm.f,1,2))',
                     'SUM(_xlfn.MAP(A1:A3,_xlfn.LAMBDA(x,x*2)))', '_xlfn.LAMBDA(_xlpm.x,_xlpm.y,_xlpm.x+Y)(1,2)'):
            for name in (False, True):
                with self.subTest(text=text, name=name), self.assertRaisesRegex(ValueError, 'workbook.xml rate' if name else 'sheet2.xml C1'):
                    inspect(text, name=name)

    def test_shared(self):
        for text in ('Data!A1', "'O''Brien'!B2", 'SUM(Other!#REF!)'):
            with self.subTest(text=text), self.assertRaisesRegex(ValueError, 'shared formula'):
                inspect(text, shared=True)
            inspect(text)
        inspect('IFERROR(#REF!,IFERROR(#DIV/0!,"Data!B2"))', shared=True)

    def test_accepted(self):
        for text in ("SUM('O''Brien'! \n $A$1 : $B$2, \n 1 + 2 )", 'SUM($A:$C,1:5, #REF! #REF!)',
                     '"a ""!"" #REF!A1 A : C 2 : 4\t\xa0 SEQUENCE(4)"', "'A ! SEQUENCE(2)'!A1",
                     '_xlfn._xlws.SORT(_xlfn._xlws.FILTER(A:A,B:B))', '_xlfn.BYROW(A1:C2,_xleta.SUM)',
                     '_xlfn.LET(_xlpm.f,_xlfn.LAMBDA(_xlpm.n,_xlpm.n),_xlpm.f(1))', '_xlfn.LET(_xlpm.sum,5,SUM(_xlpm.sum,1,A:A))',
                     '_xlfn.LET(_xlpm.f,TRUE,IF(_xlpm.f,1,2))', '_xlfn.LET(_xlpm.a,2,IFERROR(#N/A,_xlpm.a))',
                     '_xlfn.LET(_xlpm.n,n,"n, n"&_xlpm.n)', '_xlfn.LAMBDA(_xlpm.x,_xlop.y,{1,2}*_xlpm.x)(1)', '_xlfn.LAMBDA(3)()',
                     'SUM(_xlfn.ANCHORARRAY(Data!A1),_xlfn.SINGLE(B:B))', 'SEQUENCE!A1+Name.SEQUENCE(2)', "'TRUE'!A1+Not.TRUE!A1+TRUE",
                     "SUM(Trial[[#Data],[It''s \t!\xa0 A : B '[mg']]])", 'SUM(Table1[Year !])', 'SUM(A$1 : B$2,$A1:\n$B2)'):
            inspect(text)
            inspect(text, name=True)


if __name__ == '__main__':
    main()
