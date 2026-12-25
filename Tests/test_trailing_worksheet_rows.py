"""5.4.20 worksheet selections. Drive real C ABI acquisitions, as in test_predictor_rows.py."""
import json
import unittest

from test_menu import Session
from test_predictor_rows import answer_until


def selection(*parts, first=2, mapped=None, titled=False):
    columns, slices = [], []
    for field, values in parts:
        cols = {'data':0,'id':1,'block':2,'outcome':3,'predictor':4,'weight':5,'second':6}
        columns.append({'title':field, 'values':list(values)})
        role = {'role':field,'sheetIndex':0,'sheetName':'Data'} if field in ('data','id','block','outcome') else {}
        count = len(values)
        slices.append(dict(column=cols[field], firstRow=first-int(titled),
                           lastRow=mapped[count-1] if mapped else first+count-1, hasTitle=titled,
                           **({'visibleRows':mapped[:count]} if mapped else {}), **role))
    return {'source':'Synthetic / Data', 'preserveRows':True,'slices':slices,'columns':columns,
            'worksheet':{'workbook':'Synthetic.xlsx','sheet':0,'sheetName':'Data'}}


def rectangle(field, values, **kwargs):
    ans = selection((field, values), **kwargs)
    origin, = ans.pop('slices')
    ans['range'] = {'columns':[origin.pop('column')], **origin}
    return ans


def grouped(data, ids, block=None, outcome=None, **kwargs):
    parts = [('data', data), ('id', ids)]
    if block is not None: parts.append(('block', block))
    if outcome is not None: parts.append(('outcome', outcome))
    result = selection(*parts, **kwargs)
    result['layout'] = 'long'
    for key in ['groupIdentifiers'] + (['blockIdentifiers'] if block is not None else []) + (['outcomeColumns'] if outcome is not None else []):
        result[key] = [result['columns'].pop(1)]
    return result


data, labels, blanks = [1, 3, 5, 8], ['a','a','b','b'], [None,'']
rows = [2, 3, 5, 8, 12, 14]
mlr, weighted = 'MultipleLinearRegression', 'WeightedUnivariateSummary'


class TrailingRows(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.s = Session()

    @classmethod
    def tearDownClass(cls):
        cls.s.finish()

    def refuse(self, operation, answers, target, words):
        state = answer_until(self.s, operation, answers, target, words)
        p = state.get('prompt') or {}
        self.assertEqual(p.get('name'), target, p)
        self.assertIn(words, p.get('error') or '', p)

    def compare(self, op, exact, padded, field='data', **answers):
        def run(selection):
            return self.s.run(op, {**answers,field:selection})
        before, after = run(exact), run(padded)
        self.assertTrue(before['values'])
        self.assertEqual(before['values'], after['values'])
        def recorded(state):
            return next(h['value']['columns'] for h in state['history'] if h.get('name')==field)
        self.assertEqual(recorded(before),recorded(after))

    def test_long_group_data(self):
        self.compare('TUnpaired', grouped(data, labels), grouped(data+blanks, labels, mapped=rows, titled=True))

    def test_long_identifier(self):
        self.compare('TUnpaired', grouped(data, labels), grouped(data, labels+blanks, mapped=rows))

    def test_block(self):
        v = [1, 2, 4, 6, 3, 6, 7, 9, 4, 5, 8, 10]
        g, b = ['A']*4+['B']*4+['C']*4, [1,2,3,4]*3
        self.compare('TwoWay',grouped(v,g,b),grouped(v,g,b+blanks))

    def test_nested(self):
        v = [1,2,3, 2,3,5, 4,5,7, 6,7,9]
        g, b = ['A']*6+['B']*6, (['a']*3+['b']*3)*2
        self.compare('TwoWayNested',grouped(v,g,b),grouped(v+blanks,g,b+blanks), 'data2d', layout2d='identifiers')

    def test_covariance_outcome(self):
        x = [1,2,3,4,5,2,3,4,5,6]
        y = [2,3,5,7,10,3,6,8,11,12]
        g = ['a']*5 + ['b']*5
        self.compare('GroupedCovariance',grouped(x,g,outcome=y),grouped(x,g+blanks,outcome=y+blanks), 'gcd', layoutCovariance='identifiers')

    def test_group_negative_controls(self):
        for entry in ['*',0,' ',12,'A']:
            for value in [grouped(data+['',entry],labels), grouped(data,labels+['',entry])]:
                self.refuse('TUnpaired', {'data':value}, 'data', 'must provide')
        self.refuse('TUnpaired', {'data':grouped(data,labels[:-1])}, 'data', 'must provide')
        # A missing identifier beside a value inside the common span remains an error.
        self.refuse('TUnpaired', {'data':grouped(data,labels[:2]+['', 'b']+blanks)}, 'data', 'no group identifier')

    def test_paired_equal_length_after_trim(self):
        for left, right in [(data+blanks,[2,3,8,7]), (data, [2,3,8,7]+blanks)]:
            result = self.s.run('TPaired',{'data':selection(('data', left),('second',right),mapped=rows)})
            record = next(i for i in json.loads(result['record'])['inputs'] if i['name']=='data')
            self.assertEqual([c['rows'] for c in record['columns']], [[2,8],[2,8]])

    def test_weights_mapped(self):
        for chosen in [selection(('weight',data+blanks),mapped=rows), rectangle('weight',data+blanks,mapped=rows)]:
            result = self.s.run(weighted,{'data':selection(('data',data),mapped=rows),'weights':chosen})
            item = next(i for i in json.loads(result['record'])['inputs'] if i['name']=='weights')
            self.assertEqual(item['columns'][0]['rows'],[2,8])
            self.assertFalse(item['columns'][0]['contiguousSource'])

    def test_weights_wrong_rows(self):
        self.refuse(weighted,{'data':selection(('data',data),mapped=rows),
                    'weights':selection(('weight',data+blanks),mapped=[2,4,5,8,12,14])}, 'weights','provides data from')

    def test_predictor_numeric_with_mapping(self):
        for chosen in [selection(('predictor',[1,2,3,4]+blanks),mapped=rows,titled=True),
                       rectangle('predictor',[1,2,3,4]+blanks,mapped=rows)]:
            result = self.s.run(mlr,{'outcome':selection(('outcome',data),mapped=rows),'predictors':chosen})
            item = next(i for i in json.loads(result['record'])['inputs'] if i['name']=='predictors')
            self.assertEqual(item['columns'][0]['rows'][-1],8)
            self.assertFalse(item['columns'][0]['contiguousSource'])

    def test_predictors_preflight_before_coding(self):
        def ask(*parts):
            return answer_until(self.s, mlr, {'outcome':selection(('outcome',data)),
                'predictors':selection(*parts)}, 'predictors', 'mixed predictors')['prompt']
        text = ('predictor',['A','B','C','A']+blanks)
        self.assertEqual(ask(text,('second',data))['title'],'Reference category')
        for suffix in [['', 0],['*',''],[' ',''],['', 'a']]:
            msg=ask(text,('second',data+suffix))
            self.assertEqual(msg['name'],'predictors')
            self.assertIn('column G provides 6 data rows',msg['error'])

    def test_longer_first_weights_and_predictors(self):
        for op, name, target in [(mlr,'outcome','predictors'), (weighted,'data','weights')]:
            def run(values):
                answer = selection((name,values),mapped=rows)
                follow = selection(('weight',[3,4,6,10]),mapped=rows)
                reply = self.s.run(op,{name:answer,target:follow})
                parts = [v for v in json.loads(reply['record'])['inputs'] if v['name'] in (name,target)]
                return reply['values'], parts
            exact = run(data)
            self.assertEqual(len(exact[1]),2)
            self.assertEqual(run(data+blanks), exact)

    def test_reverse_refusals_and_retry(self):
        # A shifted short range must not shorten the first accepted answer or consume the next attempt.
        previous = selection(('data',data+blanks),mapped=rows)
        wrong = selection(('weight',data),mapped=[2,4,5,8])
        self.refuse(weighted,{'data':previous,'weights':wrong},'weights','provides data from')
        token, state = self.s.start(weighted)
        try:
            def answer(value):
                self.s.request(action='answer', id=token, token=state['token'], value=value)
                return self.s.wait(token)
            state = answer(previous)
            self.assertEqual(state['prompt']['name'], 'weights')
            state = answer(wrong)
            self.assertIn('provides data from', state['prompt']['error'])
            self.assertEqual(state['prompt']['length'],6)
            # A new six-row selection with two actual weights must still be accepted.
            state = answer(selection(('weight',data+[4,3]),mapped=rows))
            self.assertNotEqual(state.get('prompt',{}).get('name'), 'weights')
            self.assertIn(state['state'], ['input','complete'])
        finally:
            self.s.close(token)
        for entry in ['*',' ',0,17]:
            outcome = selection(('data',data+[entry,'']),mapped=rows)
            self.refuse(weighted,{'data':outcome,'weights':selection(('weight',data),mapped=rows)},'weights','must provide 6 data rows')
        # An earlier weight selection may still have information in its final two rows.
        self.refuse(mlr,{'useWeights':True,'outcome':previous,'weights':selection(('weight',data+[4,3]),mapped=rows),
                         'predictors':selection(('predictor',data),mapped=rows)},'predictors','must provide 6 data rows')

    def test_predictor_wrong_rows_and_typed(self):
        outcome = selection(('outcome',data),mapped=rows)
        for chosen in [selection(('predictor',labels+blanks),mapped=[2,4,5,8,12,14]), rectangle('predictor',labels+blanks,first=3)]:
            self.refuse(mlr,{'outcome':outcome,'predictors':chosen},'predictors','provides data from')
        typed = {'columns':[{'title':'x','values':data+blanks}],'preserveRows':True}
        self.refuse(mlr,{'outcome':outcome,'predictors':typed},'predictors','must provide')


if __name__ == '__main__':
    import sys
    suite=unittest.defaultTestLoader.loadTestsFromTestCase(TrailingRows)
    sys.exit(not unittest.TextTestRunner(verbosity=2).run(suite).wasSuccessful())
