"""Holds that a save must carry. Use only disposable synthetic XLSX.

A save after an edit drops the values the file held for its formulas. The page says which formula results it holds
(Grid/engine-calculation.mjs, holdsForSave), the writer marks those cells, and the reader reports the marks on reopening.

python3 -B Tests/test_held_results.py ./workbook-driver ./Engine/StatsDirectEngine.dylib
"""
import re
import unittest
from zipfile import ZipFile

from openpyxl import Workbook

import test_formula_authoring as io
from test_formula_authoring import entry, patch_xml

SHEET = "xl/worksheets/sheet1.xml"
ERROR = b'<!--StatsDirect:recheck-array-v1-->'
RESULT = b'<!--StatsDirect:held-result-v1-->'

# Four rows. A: numbers, with a zero in A3. B: a formula in each row, stored plainly. C and D: filled-down formulas, as Excel
# stores them (one master, the others naming it). B3 and D3 divide by zero, and the file holds #DIV/0! for them.
def shared(si, r, area, master):
    """A filled-down formula as Excel stores it: the first cell holds the text and the area, the others name it."""
    return f'<f t="shared" si="{si}" ref="{area}">{master}</f>' if r == 1 else f'<f t="shared" si="{si}"/>'


ROWS = ''.join(
    f'<row r="{r}"><c r="A{r}"><v>{a}</v></c>'
    f'<c r="B{r}"{e}><f>10/A{r}</f><v>{q}</v></c>'
    f'<c r="C{r}">{shared(0, r, "C1:C4", "A1*2")}<v>{a*2}</v></c>'
    f'<c r="D{r}"{e}>{shared(1, r, "D1:D4", "10/A1")}<v>{q}</v></c></row>'
    for r, a, q, e in [(1, 1, '10', ''), (2, 2, '5', ''), (3, 0, '#DIV/0!', ' t="e"'), (4, 4, '2.5', '')])


def marks(path):
    """Which cells carry which mark, read from the worksheet part as text."""
    with ZipFile(path) as z:
        sheet = z.read(SHEET)
    found = {}
    for cell in re.finditer(rb'<c r="([A-Z]+[0-9]+)"[^>]*>(.*?)</c>', sheet, re.S):
        kinds = ('error' if ERROR in cell[2] else '') + ('result' if RESULT in cell[2] else '')
        if kinds:
            found[cell[1].decode()] = kinds
    return found


def values(path):
    with ZipFile(path) as z:
        return len(re.findall(rb'<f[^>]*>[^<]*</f><v>|<f[^>]*/><v>', z.read(SHEET)))


class HeldResults(unittest.TestCase):
    # Same native JSON routes as test_formula_authoring.py.
    setUpClass = classmethod(io.WorkbookFormulaTest.setUpClass.__func__)
    tearDownClass = classmethod(io.WorkbookFormulaTest.tearDownClass.__func__)
    setUp = io.WorkbookFormulaTest.setUp
    request = io.WorkbookFormulaTest.request
    read = io.WorkbookFormulaTest.read
    save = io.WorkbookFormulaTest.save
    rejected = io.WorkbookFormulaTest.rejected

    def fixture(self):
        book = Workbook()
        book.active.title = 'Study'
        book.active['A1'] = 1
        book.save(self.inputs)
        def rows(parts):
            sheet = parts[SHEET].decode()
            sheet, n = re.subn(r'<sheetData>.*</sheetData>', '<sheetData>' + ROWS + '</sheetData>', sheet, flags=re.S)
            self.assertEqual(n, 1)
            parts[SHEET] = re.sub(r'<dimension ref="[^"]*"', '<dimension ref="A1:D4"', sheet).encode()
        patch_xml(self.inputs, rows)
        opened = self.read(self.inputs)
        self.assertEqual(opened['formulaCount'], 12)
        self.assertNotIn('priorFormulaErrors', opened['sheets'][0])
        self.assertNotIn('priorDifferences', opened['sheets'][0])
        return opened['id']

    def held(self, errors=(), results=()):
        return [dict(name='Study', errors=[list(c) for c in errors], results=[list(c) for c in results])]

    def test_without_holds_the_file_decides_as_before(self):
        source = self.fixture()
        self.save([entry(0, 0, '', 'number', '3')], id=source)
        # The plain formula that held an error keeps its refusal. The filled-down one beside it is missed.
        self.assertEqual(marks(self.saved), {'B3': 'error'})
        self.assertEqual(values(self.saved), 0)
        reopened = self.read(self.saved)
        self.assertEqual(reopened['sheets'][0]['priorFormulaErrors'], [[1, 2]])

    def test_a_corrected_formula_is_not_refused(self):
        # The session explained both errors (the divisor is zero) and the user corrected the divisor: nothing is held.
        source = self.fixture()
        self.save([entry(0, 2, '', 'number', '2')], id=source, holds=self.held())
        self.assertEqual(marks(self.saved), {})
        reopened = self.read(self.saved)['sheets'][0]
        self.assertNotIn('priorFormulaErrors', reopened)
        self.assertNotIn('priorDifferences', reopened)

    def test_holds_are_marked_on_every_form_of_formula_and_read_back(self):
        source = self.fixture()
        # D3: an unexplained error on a filled-down formula. B1 and C2: results that disagreed with the file.
        self.save([entry(0, 0, '', 'number', '3')], id=source, holds=self.held(errors=[(3, 2)], results=[(2, 1), (1, 0)]))
        self.assertEqual(marks(self.saved), {'D3': 'error', 'B1': 'result', 'C2': 'result'})
        self.assertEqual(values(self.saved), 0)
        reopened = self.read(self.saved)
        sheet = reopened['sheets'][0]
        self.assertEqual(sheet['priorFormulaErrors'], [[3, 2]])
        self.assertEqual(sheet['priorDifferences'], [[1, 0], [2, 1]])
        self.assertEqual(reopened['formulaCount'], 12)
        # The next save carries what the page still holds, and drops what it no longer names.
        self.save([entry(0, 0, '', 'number', '5')], id=reopened['id'], holds=self.held(errors=[(3, 2)], results=[(2, 1)]))
        self.assertEqual(marks(self.saved), {'D3': 'error', 'C2': 'result'})
        # A cell can carry both marks.
        self.save([entry(0, 0, '', 'number', '6')], id=reopened['id'], holds=self.held(errors=[(3, 2)], results=[(3, 2)]))
        self.assertEqual(marks(self.saved), {'D3': 'errorresult'})
        both = self.read(self.saved)['sheets'][0]
        self.assertEqual((both['priorFormulaErrors'], both['priorDifferences']), ([[3, 2]], [[3, 2]]))

    def test_marks_survive_a_save_that_sends_no_holds(self):
        source = self.fixture()
        self.save([entry(0, 0, '', 'number', '3')], id=source, holds=self.held(errors=[(3, 2)], results=[(1, 0)]))
        reopened = self.read(self.saved)
        self.save([entry(0, 0, '', 'number', '4')], id=reopened['id'])
        self.assertEqual(marks(self.saved), {'D3': 'error', 'B1': 'result'})

    def test_a_value_beside_a_mark_ends_it(self):
        # Excel drops the marks when it saves. Should another program keep one beside a new value, the value is compared afresh.
        source = self.fixture()
        self.save([entry(0, 0, '', 'number', '3')], id=source, holds=self.held(errors=[(1, 2)], results=[(1, 0)]))
        def recalculated(parts):
            sheet = parts[SHEET]
            for cell, value in ((b'B1', b'3.3333333333333335'), (b'B3', b'7')):
                sheet, n = re.subn(rb'(<c r="' + cell + rb'"[^>]*>.*?</f>)', rb'\1<v>' + value + rb'</v>', sheet, flags=re.S)
                self.assertEqual(n, 1)
            parts[SHEET] = sheet
        patch_xml(self.saved, recalculated)
        reopened = self.read(self.saved)
        self.assertNotIn('priorFormulaErrors', reopened['sheets'][0])
        self.assertNotIn('priorDifferences', reopened['sheets'][0])
        # Without holds from the page, a later save does not bring the marks back.
        self.save([entry(0, 0, '', 'number', '4')], id=reopened['id'])
        self.assertEqual(marks(self.saved), {})

    def test_a_formula_that_is_written_again_carries_the_mark_the_page_names_and_a_cell_without_a_formula_none(self):
        # B1 is typed anew: in question only where the page says so (the same formula again, or Undo). E1 is a new cell.
        cells = [entry(1, 0, '=A1+1'), entry(4, 0, '=A1+2'), entry(0, 0, '', 'number', '3')]
        source = self.fixture()
        self.save(cells, id=source, holds=self.held(errors=[(0, 1)], results=[(0, 3), (2, 1)]))
        self.assertEqual(marks(self.saved), {'C2': 'result'})
        source = self.read(self.inputs)['id']
        self.save(cells, id=source, holds=self.held(errors=[(1, 0), (0, 1)], results=[(1, 0), (4, 0), (0, 3)]))
        self.assertEqual(marks(self.saved), {'B1': 'errorresult', 'E1': 'result'})
        sheet = self.read(self.saved)['sheets'][0]
        self.assertEqual([sheet['priorFormulaErrors'], sheet['priorDifferences']], [[[1, 0]], [[1, 0], [4, 0]]])

    def test_a_save_without_an_edit_leaves_the_file_as_it_is(self):
        source = self.fixture()
        self.save([], id=source, holds=self.held(errors=[(3, 2)], results=[(1, 0)]))
        with ZipFile(self.inputs) as before, ZipFile(self.saved) as after:
            self.assertEqual(before.read(SHEET), after.read(SHEET))
        self.assertEqual(values(self.saved), 12)

    def test_a_hold_outside_the_worksheet_is_refused(self):
        source = self.fixture()
        for cell in ((-1, 0), (0, 1048576), (16384, 0)):
            self.rejected([entry(0, 0, '', 'number', '3')], id=source, holds=self.held(results=[cell]))
        self.rejected([entry(0, 0, '', 'number', '3')], id=source, holds=[dict(name='Study', errors=[[1]])])


if __name__ == '__main__':
    unittest.main(verbosity=2)
