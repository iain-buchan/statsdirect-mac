"""Offline regression checks through the arm64 workbook bridge.

python3 Tests/GraphicalModels/workbook-engine.py .build/workbook-driver [Excel-resaved Coaching study files ...]
"""
import base64
from contextlib import contextmanager
from copy import deepcopy
import json
from pathlib import Path
import runpy
import subprocess
import sys
import tempfile
from xml.etree import ElementTree as XML
from zipfile import ZipFile, ZIP_DEFLATED

HERE = Path(__file__).resolve().parent
ENGINE = HERE.parents[1] / 'FullEngine/publish/StatsDirectEngine.dylib'
OOXML = runpy.run_path(str(HERE / 'workbook-check.py'))
PART, BOOK, RELS, NS = (OOXML[key] for key in ('PART', 'BOOK', 'RELS', 'NS'))
checks = 0


def check(value, case):
    global checks
    if not value:
        raise AssertionError(case)
    checks += 1


def call(action, **request):
    driver.stdin.write(json.dumps(dict(action=action, **request)) + '\n')
    driver.stdin.flush()
    return json.loads(driver.stdout.readline())


@contextmanager
def opened(path):
    result = call('open', path=str(path))
    if 'id' not in result:
        raise AssertionError((path, result))
    try:
        yield result
    finally:
        if not call('close', id=result['id']).get('ok'):
            raise AssertionError('close failed')


def save(path, source=None, cells=(), sheet='Study', refusal=False, **request):
    before = path.read_bytes() if path.exists() else None
    if source:
        request['id'] = source['id']
    result = call('save', path=str(path), sheets=[dict(name=sheet, cells=cells)], **request)
    if refusal:
        check('error' in result, (path, 'must refuse'))
        check((path.read_bytes() if path.exists() else None) == before, (path, 'destination changed'))
        check(not list(path.parent.glob('.statsdirect-save-*')), 'staging leaked')
    else:
        check(result.get('ok'), (path, result))


def attachment(doc):
    return {key: doc[key] for key in ('graphicalModels', 'graphicalAnchors')}


def patch(source, target, transform):
    with ZipFile(source) as archive:
        parts = {k: archive.read(k) for k in archive.namelist()}
    transform(parts)
    with ZipFile(target, 'w', compression=ZIP_DEFLATED) as archive:
        for name, raw in parts.items():
            archive.writestr(name, raw)


def excel_saved(path, tmp):
    """Read-only checks for the optional real Excel coaching specimens and generated equivalents."""
    src = path.read_bytes()
    with ZipFile(path) as archive:
        parts = {k: archive.read(k) for k in archive.namelist()}
    items = [name for name in parts if name.startswith('customXml/item') and
             XML.fromstring(parts[name]).tag == OOXML['MODEL']]
    check(len(items) == 1, 'expected a single model item')
    item = items[0]
    data = json.loads(base64.b64decode(XML.fromstring(parts[item]).text))
    book = XML.fromstring(parts[BOOK])
    sheet = book.find(NS+'sheets')[0].get('name')
    # In the paired trial the renamed sheets have a new column C. The original
    # diagram still says C; both sets of workbook names must now resolve to D.
    letters = 'ABCDE' if sheet == 'Study' else 'ABDEF'
    anchors = {}
    for model in data['models']:
        for node in model['diagram']['nodes']:
            if node['id'] in model['anchors']:
                c = 'ABCDE'.index(node['link']['column'])
                anchors[model['anchors'][node['id']]] = dict(sheet=sheet, row=1, column=letters[c])
    check(len(anchors) == 5 * len(data['models']), 'five anchors per model')
    dest = tmp / 'numbered-copy.xlsx'
    with opened(path) as doc:
        check(doc.get('graphicalModels') == data, (path.name,'numbered model missing or changed'))
        check(doc.get('graphicalAnchors') == anchors, (path.name, 'incorrect moved names'))
        save(dest, doc, sheet=sheet)
        check(src == dest.read_bytes(), 'ordinary Save As')
        revised = deepcopy(data)
        revised['models'][0]['diagram']['nodes'][2]['label'] = 'Edited after Excel'
        save(dest, doc, sheet=sheet, graphicalModels=revised, graphicalAnchors=anchors)
        with ZipFile(dest) as archive:
            check(len(archive.namelist()) == len(parts) and set(archive.namelist()) == set(parts),
                  'duplicate item or missing properties')
            check(all(archive.read(k) == raw for k, raw in parts.items() if k not in (BOOK,item)),
                  'unrelated parts changed')
        with opened(dest) as again:
            check(again['graphicalModels'] == revised and again['graphicalAnchors'] == anchors,
                  'model edit and reopen')
            check(again['sheets'] == doc['sheets'], 'worksheet cells changed')
        save(dest, doc, sheet=sheet, cells=[dict(col=12, row=22, kind='text', text='M23')])
        with opened(dest) as again:
            check(attachment(again) == attachment(doc), 'ordinary cell edit broke models')
            check(any(c['text']=='M23' for c in again['sheets'][0]['cells']), 'missing edit')
        with ZipFile(dest) as archive:
            check(all(archive.read(k) == raw for k, raw in parts.items() if k.startswith('customXml/')),
                  'cell edit changed private parts')
    check(src == path.read_bytes(), 'fixture modified')
    print('PASS', path.name, item, len(data['models']), 'models', len(anchors), 'anchors', sheet, letters)


def numbered_cases(tmp, native, ordinary, meta):
    # Simulate Excel's customXml/itemN.xml with a foreign application in item1.
    # Its properties are descriptive data only. They cannot grant workbook ownership.
    item = 'customXml/item7.xml'
    prop = 'customXml/itemProps7.xml'
    item_rels = 'customXml/_rels/item7.xml.rels'
    office = OOXML['OFFICE']
    rel = OOXML['REL']
    types_path = '[Content_Types].xml'
    xml_type = '{http://schemas.openxmlformats.org/package/2006/content-types}Override'

    def foreign(parts):
        parts['customXml/item1.xml'] = b'<models xmlns="urn:unrelated:1">private</models>'
        rels = XML.fromstring(parts[RELS])
        XML.SubElement(rels, rel+'Relationship', Id='other', Type=office+'/customXml',
                       Target='../customXml/item1.xml')
        parts[RELS] = XML.tostring(rels)

    def excel(parts):
        foreign(parts)
        parts[item] = parts.pop(PART)
        rels = XML.fromstring(parts[RELS])
        next(r for r in rels if r.get('Target') == '../'+PART).set('Target', '/'+item)
        parts[RELS] = XML.tostring(rels)
        links = XML.Element(rel+'Relationships')
        XML.SubElement(links, rel+'Relationship', Id='rId7', Type=office+'/customXmlProps', Target='itemProps7.xml')
        parts[item_rels] = XML.tostring(links)
        parts[prop] = b'<properties><description>test</description></properties>'
        types = XML.fromstring(parts[types_path])
        types.remove(next(t for t in types if t.get('PartName') == '/'+PART))
        XML.SubElement(types, xml_type, PartName='/'+prop,
                       ContentType='application/vnd.openxmlformats-officedocument.customXmlProperties+xml')
        parts[types_path] = XML.tostring(types)

    src, dst = tmp/'numbered.xlsx', tmp/'numbered-edit.xlsx'
    patch(ordinary, src, foreign)
    with opened(src) as first:
        check('graphicalModels' not in first and 'graphicalModelsWarning' not in first, 'foreign only')
        save(dst, first, **meta)
        with opened(dst) as after:
            check(attachment(after) == meta, 'initial attachment alongside foreign item')
    patch(native, src, excel)
    excel_saved(src, tmp)
    with opened(src) as first:
        save(dst, first, graphicalModels=dict(meta['graphicalModels'],models=[],active=''), graphicalAnchors={})
        with ZipFile(dst) as archive:
            check(item not in archive.namelist() and item_rels not in archive.namelist() and
                  'customXml/item1.xml' in archive.namelist(), 'remove only model and its relationships')
        with opened(dst) as after:
            check('graphicalModels' not in after and 'graphicalModelsWarning' not in after, 'last model removed')

    # An Office cleanup may strip all custom XML and relationships but leave
    # hidden workbook-level anchor names behind. Do not invent a replacement.
    def strip_custom(parts):
        for name in list(parts):
            if name.startswith('customXml/'):
                del parts[name]
        for key, attr, prefix in [(RELS,'Target','../customXml/'), (RELS,'Target','/customXml/'),
                                  (types_path,'PartName','/customXml/')]:
            xml = XML.fromstring(parts[key])
            for entry in list(xml):
                if entry.get(attr,'').startswith(prefix):
                    xml.remove(entry)
            parts[key] = XML.tostring(xml)

    for original in (src, native):
        stripped = tmp/'xml-stripped.xlsx'
        patch(original, stripped, strip_custom)
        with ZipFile(stripped) as z:
            check(not any(k.startswith('customXml/') for k in z.namelist()) and
                  b'customXml' not in z.read(RELS) and b'customXml' not in z.read(types_path),
                  'all custom XML and relationships removed')
        with opened(stripped) as incomplete:
            warning = incomplete.get('graphicalModelsWarning','')
            check('missing' in warning and 'preserved' not in warning, 'missing diagrams after XML removal')
            check('graphicalModels' not in incomplete and 'graphicalAnchors' not in incomplete and
                  incomplete['cellCount'] == 5, 'worksheet accessible with no fabricated links')
            save(stripped, incomplete, refusal=True, **meta)

    def lookalikes(parts):
        xml = XML.fromstring(parts[BOOK])
        names = xml.find(NS+'definedNames')
        for name, attrs in zip(names, [
                dict(name='_SDGM_'+'a'*32, hidden='0'),
                dict(name='_SDGM_'+'b'*32, localSheetId='0'),
                dict(name='_SDGM_'+'c'*31),
                dict(name='_SDGM_'+'D'*32),
                dict(name='InvoiceTotals')]):
            name.attrib.update(attrs)
        parts[BOOK] = XML.tostring(xml)
    control = tmp/'non-anchor-names.xlsx'
    patch(stripped, control, lookalikes)
    with opened(control) as other:
        check('graphicalModelsWarning' not in other and 'graphicalModels' not in other, 'unrelated names')
        save(dst, other, **meta)
    with ZipFile(control) as a, ZipFile(dst) as b:
        def definitions(z):
            return {name.get('name'):(name.attrib,name.text) for name in XML.fromstring(z.read(BOOK)).find(NS+'definedNames')}
        before, after = definitions(a), definitions(b)
        check(len(before) == 5 and all(after[k] == v for k,v in before.items()), 'preserve unrelated names')

    def damage(parts):
        rels = XML.fromstring(parts[RELS])
        link = next(r for r in rels if r.get('Target') == '/'+item)
        if kind == 'no relation':
            rels.remove(link)
        elif kind == 'duplicate relation':
            XML.SubElement(rels,rel+'Relationship',Id='repeated',Type=office+'/customXml',Target='../'+item)
        elif kind == 'external':
            link.set('TargetMode','External')
        elif kind == 'missing item':
            del parts[item]
        elif kind == 'two model items':
            parts[PART] = parts[item]
            XML.SubElement(rels,rel+'Relationship',Id='old',Type=office+'/customXml',Target='../'+PART)
        elif kind == 'bad content':
            parts[item] = b'<models xmlns="urn:statsdirect:graphical-models:1">broken</models>'
        elif kind == 'future':
            parts[item] = parts[item].replace(b'graphical-models:1',b'graphical-models:2')
        elif kind == 'dtd':
            root = XML.fromstring(parts[item])
            parts[item] = b'<!DOCTYPE models [<!ENTITY t "do not resolve">]>' + XML.tostring(root)
        else:
            link.set('Target',kind)
        parts[RELS] = XML.tostring(rels)

    for kind in ('no relation','duplicate relation','external','missing item','two model items',
                 'bad content','future','dtd','../../'+item,'https://example.invalid/'+item,
                 '../customXml%2Fitem7.xml','../customXml/item7.xml#fragment'):
        target = tmp/'damaged-item.xlsx'
        patch(src,target,damage)
        with opened(target) as bad:
            check(bad.get('graphicalModelsWarning') and 'graphicalModels' not in bad and
                  'graphicalAnchors' not in bad and bad['cellCount']==5, kind)
            save(dst,bad,refusal=True,**meta)


def run(tmp):
    OOXML['fixtures'](tmp)
    ordinary = tmp / 'ordinary.xlsx'
    native = tmp / 'native.xlsx'
    edit = [dict(col=9, row=10, kind='text', text='J11')]
    headers = [dict(col=i, row=0, kind='text', text=title)
               for i, title in enumerate(OOXML['HEADINGS'].values())]
    with opened(tmp / 'standard.xlsx') as standard:
        meta = attachment(standard)
    save(native, cells=headers, **meta)
    OOXML['check_exchange'](native, HERE / 'mac-origin.json')
    save(ordinary, cells=headers)
    numbered_cases(tmp, native, ordinary, meta)
    with opened(ordinary) as original:
        check('graphicalModels' not in original, 'ordinary file')
        save(ordinary, original, **meta)
    with opened(ordinary) as again:
        check(attachment(again) == meta, 'in-place attachment')
        save(ordinary, again, cells=edit)
    with opened(ordinary) as again:
        check(attachment(again) == meta and again['cellCount'] == 6, 'in-place ordinary edit')

    # Coordinates, not the diagram's old names or strings, are authoritative.
    for case, columns in [('standard', 'ABCDE'), ('moved', 'BCDEF'), ('letters', 'ABCDE'),
                          ('renamed', 'ABCDE'), ('broken', 'ABE'), ('unsafe', ''), ('external', 'AB'),
                          ('multiple', 'ABCDEABCDE')]:
        src = tmp / (case + '.xlsx')
        dest = tmp / 'edited.xlsx'
        with opened(src) as first:
            data = attachment(first)
            refs = data['graphicalAnchors']
            sheet = "Study's follow-up" if case == 'moved' else 'Study'
            row = 4 if case == 'moved' else 1
            check(''.join(refs[n]['column'] for n in sorted(refs)) == columns, case)
            check(all(a['sheet'] == sheet and a['row'] == row for a in refs.values()), case)
            save(dest, first, sheet=sheet)
            check(src.read_bytes() == dest.read_bytes(), case + ' untouched Save As')
            for supplied in ({}, data):
                save(dest, first, sheet=sheet, cells=edit, **supplied)
                with opened(dest) as after:
                    check(attachment(after) == data, case + ' stale or lost link')
                    check(any(c['text'] == 'J11' for c in after['sheets'][0]['cells']), case + ' edit')
            if case == 'external':
                save(dest, first, refusal=True, **meta)
            if case == 'multiple':
                save(dest, first, **meta)
                with opened(dest) as after:
                    check(attachment(after) == meta, 'one remaining')
                    save(dest, after, graphicalModels=dict(meta['graphicalModels'], models=[], active=''),
                         graphicalAnchors={})
                with ZipFile(dest) as z:
                    check(PART not in z.namelist() and b'_SDGM_' not in z.read(BOOK) and
                          all(PART.encode() not in z.read(k) for k in ('[Content_Types].xml', RELS)), 'last removed')

    shifted = {key: dict(a, column=col) for (key, a), col in
               zip(sorted(meta['graphicalAnchors'].items()), 'ADEFG')}
    with opened(native) as original:
        for override in ({}, dict(meta, graphicalAnchors=shifted)):
            save(dest, original, inserts=[dict(name='Study', inserts=[dict(col=1, count=2)])], **override)
            with opened(dest) as after:
                check(after['graphicalAnchors'] == shifted, 'single shift')
                check([c['col'] for c in after['sheets'][0]['cells']] == [0, 3, 4, 5, 6], 'worksheet shift')
        for column, row in [('A', 0), ('XFE', 1), ('A', 1048577), ('B3', 1)]:
            bad = deepcopy(meta)
            next(iter(bad['graphicalAnchors'].values())).update(column=column, row=row)
            save(dest, original, refusal=True, **bad)
        save(dest, original, refusal=True, graphicalModels=dict(meta['graphicalModels'], extra='x' * 4194304))

    # Distinguish names of other consumers, even if they look like our reserved names.
    injected = tmp / 'third-party.xlsx'
    other = 'customXml/third-party.xml'
    def augment(parts):
        xml = XML.fromstring(parts[BOOK])
        names = xml.find(NS+'definedNames')
        XML.SubElement(names, NS+'definedName', name='Balance').text = "'Study'!$J$11"
        XML.SubElement(names, NS+'definedName', name='_SDGM_'+'f'*32, hidden='1').text = "'Study'!$K$12"
        parts[BOOK] = XML.tostring(xml)
        parts[other] = b'<other/>'
        rels = XML.fromstring(parts[RELS])
        XML.SubElement(rels, OOXML['REL']+'Relationship', Id='rOther',
                       Type=OOXML['OFFICE']+'/customXml', Target='../'+other)
        parts[RELS] = XML.tostring(rels)
    patch(native, injected, augment)
    with opened(injected) as third_party:
        revised = deepcopy(meta)
        model = revised['graphicalModels']['models'][0]
        model['diagram']['nodes'][2]['label'] = 'Práctica'
        save(dest, third_party, cells=edit, **revised)
        with opened(dest) as after:
            check(attachment(after) == revised, 'edited diagram')
        with ZipFile(dest) as z:
            book = XML.fromstring(z.read(BOOK))
            names = {e.get('name'): e.text for e in book.find(NS+'definedNames')}
            check(names['Balance'] == "'Study'!$J$11" and names['_SDGM_'+'f'*32] == "'Study'!$K$12",
                  'other names')
            check(z.read(other) == b'<other/>' and other.encode() in z.read(RELS), 'other XML and link')
        name = '_SDGM_'+'f'*32
        previous = model['anchors']['prior']
        model['anchors']['prior'] = name
        revised['graphicalAnchors'][name] = revised['graphicalAnchors'].pop(previous)
        save(dest, third_party, refusal=True, **revised)

    # Malformed application data must not hide ordinary cells, or become an empty valid model.
    def damage(parts):
        if kind == 'relationship':
            parts[RELS] = parts[RELS].replace(b'Target="../customXml/', b'TargetMode="External" Target="../customXml/')
        elif kind == 'namespace':
            parts[PART] = parts[PART].replace(b'models:1', b'models:2')
        elif kind == 'base64':
            parts[PART] = b'<models xmlns="urn:statsdirect:graphical-models:1">$</models>'
        else:
            data = deepcopy(meta['graphicalModels'])
            if kind == 'size':
                data['extra'] = 'x' * 4194304
            elif kind == 'count':
                data['models'] = [dict(data['models'][0], id=f'{i+1:032x}', anchors={}) for i in range(33)]
            elif kind == 'repeated':
                data['models'][0]['anchors']['exam'] = data['models'][0]['anchors']['prior']
            raw = json.dumps(data).encode()
            if kind == 'duplicate-key':
                raw = b'{"version":1,' + raw[1:]
            root = XML.Element(OOXML['MODEL'])
            root.text = base64.b64encode(raw).decode()
            parts[PART] = XML.tostring(root)

    for kind in ('bad-id', 'duplicate-id', 'relationship', 'namespace', 'base64',
                 'size', 'count', 'repeated', 'duplicate-key'):
        path = tmp / (kind+'.xlsx')
        if not path.exists():
            patch(native, path, damage)
        with opened(path) as bad:
            check(bad.get('graphicalModelsWarning') and 'graphicalModels' not in bad and
                  'graphicalAnchors' not in bad and bad['cellCount'] == 5, kind)
            save(dest, bad, refusal=True, **meta)


if __name__ == '__main__':
    driver = subprocess.Popen([sys.argv[1], ENGINE], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
    try:
        with tempfile.TemporaryDirectory() as folder:
            run(Path(folder))
            for path in sys.argv[2:]:
                excel_saved(Path(path).resolve(), Path(folder))
    finally:
        driver.stdin.close()
        driver.wait()
    check(driver.returncode == 0, 'native bridge')
    print('PASS:', checks, 'native graphical-workbook checks')
