"""Extract, Categorise and Text to Numbers: the Mac's forms give what the windows of StatsDirect for Windows give (ctlExtraction,
ctlFindAndReplaceData, frmCategorise and ctlTextToNumbers), through the actual engine bridge."""
import json
from test_menu import Session, columns, ROOT
s = Session()
def ask(operation, **answers):
    """The run, and the messages of a form that was asked again. An answer for a form is laid over what the form proposes; a list answers it again and again."""
    id, state = s.start(operation); said = []; turn = {}
    while state['state'] == 'input':
        p = state['prompt']; name = p.get('name') or p['prompt']
        if p.get('error'): said.append(p['error'])
        value = answers.get(name, answers.get('form') if p['kind'] == 'fields' else None)
        if isinstance(value, list): turn[name] = turn.get(name, -1) + 1; value = value[turn[name]]
        if p['kind'] == 'fields': value = {**{f['name']: f['defaultValue'] for f in p['fields']}, **(value or {})}
        assert value is not None, p
        s.request(action='answer', id=id, token=state['token'], value=value); state = s.wait(id)
    s.close(id); assert state['state'] == 'complete', state
    return state, said
def table(state):
    """The columns that a run gives, each with its title; a missing value is '*' and a blank cell ''."""
    f = state['frames'][0]; cells = {(c['col'], c['row']): c['text'] for c in f['cells']}
    return [[cells.get((c, r), '*') for r in range(f['lengths'][c] + 1)] for c in range(f['columns'])]
def named(**titled): return {'columns': [{'title': k, 'values': v} for k, v in titled.items()], 'source': 'Test fixture'}
def same(got, wanted, what): assert got == wanted, f'{what}\n   {got}\n   {wanted}'
try:
    # The two examples of the Help page Extract a Subset of Data
    sex, age, score = [1, 1, 1, 2, 2, 2, 2], [23, 33, 19, 21, 43, 39, 26], [2.3, 3.1, 3.2, 1.9, 4.2, 5, 1.1]
    data, by = named(Score=score), named(Sex=sex, Age=age)
    run, said = ask('GroupExtract', data=data, identifiers=by, form={'expression': 'X1=2 and X2>30'})
    same(table(run), [['Score {Sex=2 and Age>30}', '4.2', '5']], 'females over 30')
    assert '<p>2 data points out of 7 match your expression.</p>' in run['html'], run['html']
    run, said = ask('GroupExtract', data=data, identifiers=by, form={'expression': 'X1=2 and X2>30', 'positions': True})
    same(table(run), [['Score {Sex=2 and Age>30}', '*', '*', '*', '*', '4.2', '5', '*']], 'row positions kept')
    run, said = ask('GroupExtract', data=named(Drug=[67, 72, 81, 56, -7, 121, 44], Placebo=[72, 88, -9, 66, 91, 170, 66]), form={'expression': 'X<0', 'replacement': '""'})
    same(table(run), [['Drug', '67', '72', '81', '56', '', '121', '44'], ['Placebo', '72', '88', '', '66', '91', '170', '66']], 'negative values made blank')
    run, said = ask('GroupExtract', data=named(Drug=[67, '*', -7], Placebo=[72, 88, -9]), form={'expression': 'X < 0', 'replacement': 'X + 100'})
    same(table(run), [['Drug', '67', '', '93'], ['Placebo', '72', '88', '91']], 'values replaced by an expression')
    print('PASS: Extract takes the rows of the rule, keeps their positions if asked, and replaces values of several columns')

    # A rule that depends on a blank cell is neither true nor false, as in subset() of R. A row without a reading is not counted.
    run, said = ask('GroupExtract', data=named(Score=[1, 2, 3, 4, '*']), identifiers=named(Sex=[1, 2, '*', 2, 2]), form={'expression': 'X1<>1'})
    same(table(run)[0][1:], ['2', '4'], 'a blank identifier'); assert '2 data points out of 5 match your expression. One is left out for a blank identifier.' in run['html'], run['html']
    run, said = ask('GroupExtract', data=named(Score=[1, 2, 3]), identifiers=named(Sex=['*', 2, '*']), form={'expression': 'X1<>1'})
    assert '1 data points out of 3 match your expression. 2 are left out for blank identifiers.' in run['html'], run['html']
    # Worked out in a worksheet, 5.3-4.1 is 1.2000000000000002. It is the 1.2 that the cell shows.
    run, said = ask('GroupExtract', data=named(Score=[1, 2, 3]), identifiers=named(Change=[1.2000000000000002, 1.2, 1.3]), form={'expression': 'X1=1.2'})
    same(table(run)[0][1:], ['1', '2'], 'a number worked out with rounding')
    print('PASS: Extract leaves out rows whose rule depends on a blank cell, and says how many')

    wrong = [{'expression': e} for e in ('X1=', ' ', 'Sex=2', 'X3>1', 'X1>0 and X3>1', 'X1>', 'X1=2')]
    run, said = ask('GroupExtract', data=data, identifiers=by, form=wrong)
    same(said[:4], ['Invalid expression, you must enter an expression such as X1>0 or X1=1 etc.'] * 4, 'no rule')
    assert len(said) == 6 and all(m.startswith('Invalid expression. ') and len(m) > 24 for m in said[4:]), said
    run, said = ask('GroupExtract', data=named(A=[1, 2], B=[3, 4]), form=[{}, {'expression': 'X<0'}, {'expression': 'X<', 'replacement': '1'}, {'expression': 'X<2', 'replacement': 'X+'}, {'expression': 'X<2', 'replacement': '0'}])
    assert len(said) == 4 and all(m.startswith('Invalid expression. ') for m in said[2:]), said
    same(table(run), [['A', '0', '2'], ['B', '3', '4']], 'after wrong rules')
    print('PASS: a rule that is incomplete or names no selected column is asked for again')

    # The example of the Help page Categorise: IgM of 298 children
    igm = json.loads((ROOT/'Tests/RScriptExamples/HistogramPlot.json').read_text())
    def find(o):
        if isinstance(o, dict):
            if isinstance(o.get('columns'), list): return o['columns'][0]
            return next((f for f in map(find, o.values()) if f), None)
        return next((f for f in map(find, o) if f), None) if isinstance(o, list) else None
    igm = find(igm); values = igm['values']; assert len(values) == 298, len(values)
    igm = {'columns': [{'title': 'IgM', 'values': values}], 'source': 'Test fixture'}
    run, said = ask('GroupCategorise', data=igm, form={'key': True})
    codes, category, count = table(run)
    same(codes[0], 'Categorised: IgM', 'title'); same(category, ['category', '<= 0.5', '> 0.5; <= 0.7', '> 0.7; <= 1', '> 1'], 'quartiles'); same(count, ['count', '88', '73', '76', '61'], 'counts')
    same([codes[1:].count(str(i)) for i in range(1, 5)], [88, 73, 76, 61], 'codes')
    assert '<td>&gt; 0.5; &lt;= 0.7</td><td>73</td>' in run['html'], run['html'][:600]
    run, said = ask('GroupCategorise', data=igm, form={'groups': 'interval', 'minimum': 0, 'interval': .5, 'intervals': 10, 'title': 'IgM group'})
    same(len(run['frames'][0]['lengths']), 1, 'without the key, as on Windows'); same(table(run)[0][0], 'IgM group', 'title')
    same([table(run)[0][1:].count(str(i)) for i in range(1, 11)], [88, 149, 44, 11, 4, 1, 0, 0, 1, 0], 'ten intervals of 0.5 from 0')
    print('PASS: Categorise gives the counts of the worked example, in quartiles and in intervals')

    ages = named(Age=[0, .9, 1, 4, 5, 14, 14.99, 15, 19, 20, 24, 25, 34, 35, 64, 65, 74, 75, 84, 85, 101, '*'])
    for groups, wanted in {'ages-15-5': '1 1 1 1 1 1 1 2 2 3 3 4 5 6 11 12 13 14 15 16 16 *', 'ages-15-10': '1 1 1 1 1 1 1 2 2 2 2 3 3 4 6 7 7 8 8 9 9 *',
                           'ages-1-5': '1 1 2 2 3 4 4 5 5 6 6 7 8 9 14 15 16 17 18 19 19 *', 'ages-6': '1 1 2 2 3 3 3 4 4 4 4 4 4 5 5 6 6 7 7 7 7 *'}.items():
        run, said = ask('GroupCategorise', data=ages, form={'groups': groups, 'key': True})
        same(' '.join(table(run)[0][1:]), wanted, groups)
        assert table(run)[1][1].startswith('< ') and table(run)[1][-1].startswith('>= '), table(run)[1]
    print('PASS: a person of exactly 15 is in the group that starts at 15')

    ten = named(X=[10, 20, 30, 40, 50, 60, 70, 80, 90, 100])
    for cuts, wanted in {'1': ['<= 30', '> 30; <= 55', '> 55; <= 80', '> 80'], '2': ['<= 27.5', '> 27.5; <= 55', '> 55; <= 82.5', '> 82.5']}.items():
        run, said = ask('GroupCategorise', data=ten, form={'cuts': cuts, 'key': True}); same(table(run)[1][1:], wanted, 'quartiles by method ' + cuts)
    # 0.7 * 90 is 62.99999999999999: the seventh decile of 90 readings is still the mean of the 63rd and the 64th.
    run, said = ask('GroupCategorise', data=named(X=list(range(1, 91))), form={'groups': 'deciles', 'key': True})
    same(table(run)[2][1:], ['9'] * 10, 'deciles of 90 readings')
    # 150 + 2 * 0.2 is 150.4 and not 150.39999999999998: a reading of 150.4 is in the group that ends there.
    run, said = ask('GroupCategorise', data=named(X=[150.1, 150.2, 150.4, 150.5, 151]), form={'groups': 'interval', 'minimum': 150, 'interval': .2, 'intervals': 5})
    same(table(run)[0][1:], ['1', '1', '2', '3', '5'], 'limits in decimals')
    run, said = ask('GroupCategorise', data=named(X=[1, 2, 3, 4, 5, 6]), form=[{'groups': 'boundaries', 'boundaries': b} for b in ('', '4, 2', '2, x', '2, 4')] )
    same(table(run)[0][1:], ['1', '1', '2', '2', '3', '3'], 'boundaries that are typed')
    same(said, ['Enter numeric boundaries separated by commas.', 'Use strictly increasing boundaries.', 'Enter numeric boundaries separated by commas.'], 'wrong boundaries')
    run, said = ask('GroupCategorise', data=ten, form=[{'groups': 'interval', **w} for w in ({'minimum': ''}, {'interval': 0}, {'intervals': 1}, {'intervals': 2.5}, {})])
    same(said, ['Enter a minimum, an interval above 0 and two or more intervals.'] * 4, 'wrong intervals')
    print('PASS: Categorise places its limits as Windows does, and asks again for limits that cannot be used')

    text = named(Category=['TA', 'TA', 'TB', '*', 'TC', 'TB'])
    run, said = ask('TextCode', data=text); same(table(run), [['Category', '1', '1', '2', '*', '3', '2']], 'codes in order')
    run, said = ask('TextCode', data=text, form=[{'c0': '0.5', 'c1': 'high', 'c2': ''}, {'c0': '0.5', 'c1': '-2', 'c2': ''}])
    same(table(run), [['Category', '0.5', '0.5', '-2', '*', '*', '-2']], 'own codes')
    same(said, ['"high" is not a number. Enter a number as the code for "TB".'], 'a code that is no number')
    print('PASS: Text to Numbers takes any number as a code, and text without a code becomes a missing value')
    # Filtering uses the short display of a calculated number, but a pasted identifier of the same spelling stays text.
    # A column with no numbers needing a shorter form has no textRows, even if it has long numeric-looking texts.
    calculated, identifier = '2.9999999999999996', '0000000000000001.1'
    def filtered(match, marked, blank=False):
        cells = [calculated, calculated if marked else 'ABC', identifier, '3']
        scores = ['10', '20', '30', '40']
        selected = named(Score=scores, Code=cells)
        if marked: selected['columns'][1]['textRows'] = [0, 2]
        if blank: selected['columns'].insert(0, {'title': 'Empty', 'values': [''] * 4})
        selected.update(preserveRows=True, range={'firstRow': 2, 'lastRow': 5, 'columns': list(range(len(selected['columns'])))},
                        worksheet={'workbook': 'Filter.xlsx', 'sheet': 0, 'sheetName': 'Data', 'hasTitle': True})
        run, said = ask('ToggleFilters', data=selected, form={'column': 2, 'match': match})
        assert not said, said
        return table(run)
    for blank in (False, True):
        for marked in (False, True):
            same(filtered('0000', marked, blank), [['Score', '30'], ['Code', identifier]], 'leading zeros in a text identifier')
            same(filtered('9999', marked, blank), [['Score', '10'], ['Code', calculated]], 'hidden digits only count in the text')
            rows = [['Score', '20', '40'], ['Code', calculated, '3']] if marked else [['Score', '40'], ['Code', '3']]
            same(filtered('3', marked, blank), rows, 'a calculated number and a literal text in the same column')
        same(filtered(calculated, True, blank), [['Score', '10', '20'], ['Code', calculated, calculated]], 'full precision query')
    print('PASS: Filter worksheet rows selects calculated numbers and text identifiers without mixing them')
finally:
    s.finish()
