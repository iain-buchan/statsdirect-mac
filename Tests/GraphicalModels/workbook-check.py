"""Independent OOXML controls for the synthetic coaching workbook, standard library only.

python3 Tests/GraphicalModels/workbook-check.py --fixtures /tmp/graph-examples
python3 Tests/GraphicalModels/workbook-check.py --exchange /tmp/graph-examples/standard.xlsx
python3 Tests/GraphicalModels/workbook-check.py --exchange windows-return.xlsx --origin mac-origin.xlsx
python3 Tests/GraphicalModels/workbook-check.py --exchange saved-windows-origin.xlsx --kept windows-origin.xlsx
"""
import argparse
import base64
import copy
import hashlib
import json
from pathlib import Path
import re
from xml.etree import ElementTree as XML
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

HERE = Path(__file__).parent
BOOK = 'xl/workbook.xml'
SHEET = 'xl/worksheets/sheet1.xml'
RELS = 'xl/_rels/workbook.xml.rels'
PART = 'customXml/statsdirect-graphical-models.xml'
NS = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
REL = '{http://schemas.openxmlformats.org/package/2006/relationships}'
OFFICE = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
MODEL = '{urn:statsdirect:graphical-models:1}models'
HEADINGS = dict(zip('ABCDE', ['Prior score', 'Coaching', 'Practice', 'Exam score', 'Survey reply']))
WINDOWS_ROWS = [
    [42, 1, 5, 61, 1], [55, 0, 3, 62, 0], [64, 1, 6, 78, 1], [48, 1, 4, 66, 0],
    [77, 0, 2, 79, 1], [53, 0, 3, 58, 1], [68, 1, 7, 83, 1], [70, 0, 3, 75, 0],
    [57, 1, 6, 75, 1], [81, 0, 5, 92, 1], [72, 1, 4, 80, 0], [62, 0, 2, 68, 1],
]


def fixtures(dest):
    """Simulate Excel changes without calling either production reader or writer."""
    dest.mkdir(parents=True, exist_ok=True)
    with ZipFile(HERE / 'Coaching study.xlsx') as z:
        template = {k: z.read(k) for k in z.namelist()}
    graph = json.loads((HERE / 'mac-origin.json').read_text(encoding='utf8'))
    XML.register_namespace('r', OFFICE)
    for case in ('standard', 'moved', 'renamed', 'letters', 'broken', 'unsafe',
                 'external', 'duplicate-id', 'bad-id', 'multiple'):
        book, sheet = (XML.fromstring(template[p]) for p in (BOOK, SHEET))
        rels = XML.fromstring(template[RELS])
        XML.SubElement(rels, REL+'Relationship', Id='rIdStatistics', Type=OFFICE+'/customXml', Target='../'+PART)
        names = book.find(NS+'definedNames')
        models = []
        for i in range(2 if case in ('multiple', 'duplicate-id') else 1):
            d = copy.deepcopy(graph)
            anchors = {}
            if i:
                d['title'] = 'Second model'
                d['nodes'][2]['label'] = 'Second practice'
                d['adjust'] = []
            for j, node in enumerate(d['nodes']):
                if not node['link']:
                    continue
                name = f'_SDGM_{10*i+j+1:032x}'
                anchors[node['id']] = name
                XML.SubElement(names, NS+'definedName', name=name, hidden='1').text = (
                    "'Study'!$" + node['link']['column'] + '$1')
            models.append(dict(id=f'{i+1:032x}', diagram=d, anchors=anchors))

        # The stored coordinates stay stale so only the defined names can identify moved cells.
        practice = models[0]['diagram']['nodes'][2]
        if case == 'moved':
            book.find(NS+'sheets')[0].set('name', "Study's follow-up")
            sheet.find(NS+'dimension').set('ref', 'B4:F4')
            row = sheet.find(NS+'sheetData')[0]
            row.set('r', '4')
            for child, cell, col in zip(names, row, 'BCDEF'):
                child.text = "'Study''s follow-up'!$" + col + '$4'
                cell.set('r', col+'4')
        if case == 'renamed':
            sheet.find(NS+'sheetData')[0][2].find(NS+'is/'+NS+'t').text = 'Practice revised'
        if case == 'letters':
            practice['link'].update(row=0, heading='')
        if case == 'broken':
            names[2].text = '#REF!'
            names.remove(names[3])
        if case == 'unsafe':
            for n, target in zip(names, ["'Study'!A1", "'Study'!$B$1:$C$1", "OFFSET('Study'!$C$1,0,0)",
                                         "'Study'!$XFE$1", "'Study'!$E$1048577"]):
                n.text = target
        if case == 'external':
            # Deliberately invalid bracketed reference only. No external part or relationship.
            names[2].text = "'[Fictional.xlsx]Study'!$C$1"
            names[3].set('localSheetId', '0')
            names[4].set('hidden', '0')
        if case == 'bad-id':
            models[0]['id'] = '123!'
        if case == 'duplicate-id':
            models[1]['id'] = models[0]['id']
        doc = dict(format='StatsDirect-Workbook-DAG', version=1, active=models[-1]['id'], models=models)
        part = XML.Element(MODEL)
        part.text = base64.b64encode(json.dumps(doc, ensure_ascii=False).encode()).decode('ascii')
        parts = template.copy()
        for k, e in [(BOOK, book), (RELS, rels), (SHEET, sheet), (PART, part)]:
            parts[k] = XML.tostring(e, encoding='utf-8', xml_declaration=True)
        with ZipFile(dest / (case+'.xlsx'), 'x') as z:
            for path, raw in parts.items():
                z.writestr(ZipInfo(path), raw, compress_type=ZIP_DEFLATED)
        print('Created', case)


def require(ok, message):
    if not ok:
        raise ValueError(message)


def shape(obj, fields):
    require(isinstance(obj, dict) and set(obj) == set(fields.split()), 'Expected fields '+fields)


def check_exchange(path, expected=None):
    """Deliberately stricter than a general XLSX reader. Inspect only the tiny synthetic example."""
    with ZipFile(path) as z:
        require(len(z.namelist()) == len(set(z.namelist())), 'Duplicate ZIP member')
        require(sum(item.file_size for item in z.infolist()) < 2**20, 'Unexpected size for example')
        allowed = (r'(\[Content_Types\]\.xml|_rels/\.rels|docProps/(app|core)\.xml|xl/(workbook\.xml|'
                   r'_rels/workbook\.xml\.rels|worksheets/sheet1\.xml|sharedStrings\.xml|styles\.xml|theme/theme1\.xml))')
        require(all(k == PART or re.fullmatch(allowed, k) for k in z.namelist()), 'Unexpected part')
        parts = {k: XML.fromstring(z.read(k)) for k in z.namelist()}
    types, book, rels = parts['[Content_Types].xml'], parts[BOOK], parts[RELS]
    override = [x.get('ContentType') for x in types if x.get('PartName') == '/'+PART]
    default = [x.get('ContentType') for x in types if x.get('Extension') == 'xml']
    require((override or default) == ['application/xml'], 'Wrong model content type')
    for name in ('_rels/.rels', RELS):
        require(all(x.get('TargetMode', 'Internal') == 'Internal' for x in parts[name]), 'External target')
        require(len(parts[name]) == len({x.get('Id') for x in parts[name]}), 'Duplicate relationship id')
    roots = [x for x in parts['_rels/.rels'] if x.get('Type') == OFFICE+'/officeDocument']
    require(len(roots) == 1 and roots[0].get('Target') in (BOOK, '/'+BOOK), 'Workbook relationship')
    custom = [x for x in rels.findall(REL+'Relationship') if x.get('Type') == OFFICE+'/customXml']
    require(len(custom) == 1 and custom[0].get('Target') == '../'+PART, 'Missing workbook relationship')
    sheets = book.find(NS+'sheets')
    require(len(sheets) == 1 and sheets[0].get('name') == 'Study', 'Unexpected worksheets')
    sid = sheets[0].get('{'+OFFICE+'}id')
    require(any(x.get('Id') == sid and x.get('Type') == OFFICE+'/worksheet' and
                x.get('Target') in ('worksheets/sheet1.xml', '/'+SHEET) for x in rels), 'Sheet mismatch')
    # SpreadsheetGear can omit sequential row and cell addresses. Demand dense
    # rows and check every explicit address against the expected coordinate.
    rows = parts[SHEET].find(NS+'sheetData').findall(NS+'row')
    require(len(rows) in (1, 13), 'Expected just headings or the 12 synthetic cases')
    require(len(list(parts[SHEET].iter(NS+'c'))) == 5*len(rows), 'Unexpected cell count')
    for i, row in enumerate(rows, 1):
        require(int(row.get('r', i)) == i and len(row) == 5, 'Unexpected worksheet row')
        for j, cell in enumerate(row):
            address = 'ABCDE'[j]+str(i)
            require(cell.get('r', address) == address and cell.find(NS+'f') is None, 'Unexpected address or formula')
            if i > 1:
                require(cell.get('t', 'n') == 'n' and cell.findtext(NS+'v') == str(WINDOWS_ROWS[i-2][j]),
                        'Unexpected value in synthetic row')
    strings = []
    if 'xl/sharedStrings.xml' in parts:
        strings = [''.join(t.text or '' for t in item.iter(NS+'t')) for item in parts['xl/sharedStrings.xml']]
    actual = []
    used = set()
    for cell in rows[0]:
        if cell.get('t') == 's':
            index = int(cell.findtext(NS+'v'))
            require(0 <= index < len(strings), 'Invalid shared string index')
            used.add(index)
            value = strings[index]
        else:
            require(cell.get('t') == 'inlineStr', 'Non-text heading')
            value = ''.join(t.text or '' for t in cell.iter(NS+'t'))
        actual.append(value)
    require(len(used) == len(strings), 'Unused shared strings')
    require(actual == list(HEADINGS.values()), 'Unexpected headers')
    part = parts[PART]
    require(part.tag == MODEL and not len(part), 'Model element or namespace')
    doc = json.loads(base64.b64decode(part.text, validate=True).decode('utf8'))
    shape(doc, 'format version active models')
    require(doc['format'] == 'StatsDirect-Workbook-DAG' and doc['version'] == 1, 'Workbook format')
    require(len(doc['models']) == 1, 'Expected one diagram')
    entry = doc['models'][0]
    shape(entry, 'id diagram anchors')
    require(re.fullmatch('[0-9a-f]{32}', entry['id']) and entry['id'] == doc['active'], 'Active model id')
    graph = entry['diagram']
    shape(graph, 'format version title nodes edges exposure outcome adjust groups')
    require(graph['format'] == 'StatsDirect-DAG' and graph['version'] == 1, 'Diagram format')
    require(len(graph['nodes']) in (5, 6), 'Unexpected node count')
    require(len({n['id'] for n in graph['nodes']}) == len(graph['nodes']), 'Duplicate node id')
    anchor_map = entry['anchors']
    require(len(anchor_map) == 5 and len(set(anchor_map.values())) == 5, 'Five distinct anchors required')
    require(set(anchor_map) == {n['id'] for n in graph['nodes'] if not n['hidden']}, 'Anchor ownership')
    names = book.find(NS+'definedNames')
    require(len(names) == 5, 'Expected exactly five defined names')
    columns = {}
    for name in names:
        key = name.get('name')
        require(re.fullmatch('_SDGM_[a-f0-9]{32}', key) and key not in columns, 'Invalid anchor')
        require(name.get('hidden') in ('1', 'true') and 'localSheetId' not in name.attrib, 'Name scope')
        match = re.fullmatch(r"(?:'Study'|Study)!\$([A-E])\$1", name.text)
        require(match, 'Invalid absolute cell')
        columns[key] = match[1]
    require(set(columns.values()) == set(HEADINGS), 'Anchors must cover A:E exactly')
    for node in graph['nodes']:
        shape(node, 'id label x y group time pin hidden link')
        link = node['link']
        if node['hidden']:
            require(link is None and node['id'] not in anchor_map, 'Unexpected unmeasured link')
            continue
        shape(link, 'workbook sheet row column heading')
        require(not re.search(r'[/\\:]', link['workbook']), 'File path in model')
        c = columns[anchor_map[node['id']]]
        require((link['sheet'], link['row'], link['column'], link['heading']) == ('Study', 1, c, HEADINGS[c]),
                'Link and anchor disagree')
    if expected:
        original = json.loads(expected.read_text(encoding='utf8'))
        for node, other in zip(graph['nodes'], original['nodes']):
            if node['link'] and other['link']:
                other['link']['workbook'] = node['link']['workbook']
        require(graph == original, 'Diagram differs from expected beyond the workbook name')
    print('PASS', path.name, f'five Study anchors, A1:E{len(rows)}, one active diagram, SHA-256',
          hashlib.sha256(path.read_bytes()).hexdigest())
    return doc, len(rows)


def check_edit(original, result):
    """Only the Practice edit differs. A Save As may refresh the workbook name."""
    before, size = copy.deepcopy(original)
    after, saved_size = result
    require(size == saved_size, 'Worksheet size changed')
    nodes = before['models'][0]['diagram']['nodes']
    for node, other in zip(nodes, after['models'][0]['diagram']['nodes']):
        if node['link'] and other['link']:
            node['link']['workbook'] = other['link']['workbook']
    practice = next(n for n in nodes if n['link'] and n['link']['column'] == 'C')
    if size == 1:
        practice['label'] = 'Practice – Windows workbook'
    else:
        practice['label'] = 'Practice – Mac workbook'
        practice['x'] += 6
        practice['y'] += 6
    require(before == after, 'Unexpected changes to diagram, active model or anchors')
    print('PASS expected Practice edit, workbook cells and link identities preserved')


def check_kept(original, result):
    """A workbook saved by a version that no longer writes the editor's changes: every diagram, the active one and the
    anchors are as they were. A Save As may refresh the workbook name in the links."""
    before, size = copy.deepcopy(original)
    after, saved_size = result
    require(size == saved_size, 'Worksheet size changed')
    require(len(before['models']) == len(after['models']), 'The save added or removed a diagram')
    for model, other in zip(before['models'], after['models']):
        for node, peer in zip(model['diagram']['nodes'], other['diagram']['nodes']):
            if node['link'] and peer['link']:
                node['link']['workbook'] = peer['link']['workbook']
    require(before == after, 'The save changed a diagram, the active model or an anchor')
    print('PASS the save kept every diagram, the active model and the anchors: no edit made in the editor was written')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--fixtures', type=Path, metavar='DIRECTORY', help='Write fresh fixtures without overwriting')
    mode.add_argument('--exchange', type=Path, metavar='FILE')
    parser.add_argument('--expected', type=Path, metavar='JSON')
    parser.add_argument('--origin', type=Path, metavar='FILE', help='Verify the agreed Mac or Windows edit')
    parser.add_argument('--kept', type=Path, metavar='FILE', help='Verify that the save changed no diagram of this workbook')
    args = parser.parse_args()
    if args.fixtures:
        if args.expected or args.origin or args.kept:
            parser.error('--expected, --origin and --kept require --exchange')
        fixtures(args.fixtures)
    else:
        result = check_exchange(args.exchange, args.expected)
        if args.origin:
            check_edit(check_exchange(args.origin), result)
        if args.kept:
            check_kept(check_exchange(args.kept), result)
