"""Pass the engine-driver and the library, in that order. Uses only synthetic in-memory values."""
import json
import subprocess
import sys


def ask(name, request):
    line = subprocess.check_output([sys.argv[1], sys.argv[2], 'statsdirect_' + name],
                                   input=json.dumps(request) + '\n', text=True)
    return json.loads(line)


values = [2**-25, -(2**-25), 2**-958, -(2**-958)]
pointer = dict(name='data', kind='frame', mode='NumericReplaceMissing', file='test.xlsx',
               sheet='Tests', columns=[dict(title='z', column=1, rows=[1, 4], hasTitle=False)])
record = dict(version=1, operation='test', inputs=[pointer], parameters={})
frames = [dict(name='data', columns=[dict(title='z', values=values)])]
script = ask('r_script', dict(record=record, title='Test', frames=frames))['text']
# Inspect the executable assignment rather than the decimal comment above it.
literal = next(s for s in script.splitlines() if s.startswith('z <- c(')).split('(')[1].split(')')[0]
assert list(map(float.fromhex, literal.split(','))) == values, literal
for culture in ['en-GB', 'de-DE']:
    result = ask('calculator', dict(expression='1/33554432', culture=culture))['result']
    assert float(result.replace(',', '.')) == values[0], result
sample = [values[0]] * 60 + [1] * 60
shape = ask('measurement_check', dict(design='paired', read=dict(differences=sample)))['values']['shape']
assert shape['lowerQuartile'] == values[0], shape
print('PASS: R input vector, both calculator locales and the local paired measurement check')
