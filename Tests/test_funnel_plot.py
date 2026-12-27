"""A funnel plot shows every unit of its table, and the names of its limits stay a line apart (Windows 5.4.30).

A user found that the funnel plot after a logistic regression left a unit out. The table named the unit, but the vertical axis stopped at 1.
A risk-adjusted proportion is observed / expected times the overall proportion, so in a small unit it can lie above 1. The data here are the
help's worked example with a ninth hospital, where both of two operations ended in death. The pictures are those that the Mac's engine draws.
"""
import json
import re
import sys

from test_menu import ROOT, Session
from test_models_539 import FAILED, PASSED, ask, check, select
from test_shared_engine_update import ReportText

NUMBER = r'(-?[\d.]+)'


class Picture:
    """The units (the plot's only ellipses), the numbers of the vertical axis and the names of the limits, from the top."""
    def __init__(self, state):
        svg = re.search(r'<svg.*?</svg>', state['html'], re.S).group(0)
        lines = [[float(n) for n in line] for line in re.findall(rf'<line x1="{NUMBER}" y1="{NUMBER}" x2="{NUMBER}" y2="{NUMBER}"', svg)]
        self.left, self.bottom, self.right, _ = max((line for line in lines if line[1] == line[3]), key=lambda line: line[2] - line[0])
        self.top = min(line[1] for line in lines if line[0] == line[2] == self.left)
        labels = [(float(x), float(y), re.sub(r'<[^>]+>|\s', '', text))
                  for x, y, text in re.findall(rf'<g transform="translate\({NUMBER},{NUMBER}\)">(.*?)</g>', svg, re.S)]
        self.highest = max(float(text) for x, _, text in labels if x < self.left and re.fullmatch(NUMBER, text))
        self.units = [(float(x), float(y)) for x, y in re.findall(rf'<ellipse cx="{NUMBER}" cy="{NUMBER}"', svg)]
        texts = [(float(x), float(y), float(size), ' '.join(re.sub(r'<[^>]+>', '', text).split()))
                 for x, y, text, size in ((x, y, text, re.search(r'font-size:([\d.]+)px', text).group(1))
                                          for x, y, text in re.findall(rf'<text x="{NUMBER}" y="{NUMBER}">(.*?)</text>', svg, re.S))]
        self.names = {text: (x, y) for x, y, _, text in texts}
        self.limits = sorted((y, text, size) for x, y, size, text in texts if x > self.right and text.endswith('%'))

    def shown(self, what, units):
        outside = [unit for unit in self.units if not (self.left <= unit[0] <= self.right and self.top <= unit[1] <= self.bottom)]
        check(len(self.units) == units and not outside, f'{what}: all {units} units lie in the picture', (len(self.units), outside))
        gaps = [below[0] - above[0] for above, below in zip(self.limits, self.limits[1:])]
        check([text for _, text, _ in self.limits] == ['99.8%', '95%', '95%', '99.8%'], f'{what}: the limits are named from the top 99.8%, 95%, 95%, 99.8%', self.limits)
        check(gaps and min(gaps) >= self.limits[0][2], f'{what}: the names of the limits are a line apart', gaps)


def example(operation):
    """The columns and settings of the help's worked example."""
    data = json.loads((ROOT / 'Tests/RScriptExamples' / (operation + '.json')).read_text())
    return {column['title']: column['values'] for question in data['inputs'] for column in question['columns']}, data['settings']


def picked(columns, *titles):
    return select(list(columns.items()), *(list(columns).index(title) for title in titles))


def after_logistic(session, columns, settings):
    run = ask(session, 'LogisticRegression', {
        'grouping': 'grouped', 'total': picked(columns, 'operations'), 'response': picked(columns, 'deaths'),
        'predictors': picked(columns, 'older', 'urgent'), 'intercept': True, 'weights': False}, keep=True)
    try:
        return ask(session, 'LogisticRegressionFunnelPlot', {
            'unit': picked(columns, 'hospital'), **{key: settings[key] for key in ('plot', 'targetkind', 'overdispersion')}}, parent=run['id'])
    finally:
        session.close(run['id'])


def funnels(session):
    columns, settings = example('LogisticRegressionFunnelPlot')
    Picture(after_logistic(session, columns, settings)).shown("the help's example after a logistic regression", 8)

    ninth = {'hospital': 'Ninth', 'operations': 2, 'deaths': 2}
    plot = after_logistic(session, {title: values + [ninth.get(title, 0)] for title, values in columns.items()}, settings)
    text, picture = ReportText(plot['html']), Picture(plot)
    row = next(row for row in text.rows if row[0] == 'Ninth')
    check(row[5].startswith('2.477') and row[-1] == 'above 99.8% limit', 'a small unit can have a risk-adjusted proportion above 1', row)
    check('Units outside the 95% limits = 4' in text.text and 'Units outside the 99.8% limits = 2' in text.text, 'the table counts the units outside the limits')
    picture.shown('with that small unit', 9)
    check(picture.highest >= 2.477 and picture.top <= picture.names['Ninth'][1] <= picture.bottom, 'the axis reaches it, and it is named there',
          (picture.highest, picture.names['Ninth']))

    # Graphics, Funnel: few cases in every unit, so that both lower limits end at 0, and a unit where everybody had the event
    hospitals = [('Ashby', 12, 2), ('Birch', 9, 1), ('Calder', 11, 3), ('Dale', 8, 1), ('Eden', 10, 2), ('Firth', 3, 3)]
    columns = {title: [unit[i] for unit in hospitals] for i, title in enumerate(('hospital', 'operations', 'deaths'))}
    plain = Picture(ask(session, 'FunnelPlot', {'grouping': 'grouped', 'unit': picked(columns, 'hospital'), 'events': picked(columns, 'deaths'),
                                                'total': picked(columns, 'operations'), 'targetkind': 'overall', 'overdispersion': False}))
    plain.shown('plain proportions of small units', 6)
    check(plain.highest == 1, 'plain proportions still end at 1', plain.highest)


if __name__ == '__main__':
    session = Session()
    try:
        funnels(session)
    finally:
        session.finish()
    print(f'FUNNEL PLOTS: {len(PASSED)} checks passed, {len(FAILED)} failed', flush=True)
    sys.exit(1 if FAILED else 0)
