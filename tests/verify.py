from pathlib import Path
from os import environ
from pypdf import PdfReader

root = Path(environ['PIPESPLIT_DATA_DIR'])
for filename, count in [('saved.pdf', 4), ('closed.pdf', 6)]:
    pdf = PdfReader(root / filename)
    all_marks = [v.get_object() for v in pdf.pages[0]['/Annots']]
    parts = [v for v in all_marks if v['/NM'].startswith('PipeSplit-')]
    assert len(parts) == count and len({a['/NM'] for a in parts}) == count
    assert all(a['/BS']['/W'] == 2 and a['/CA'] == 0.6 and a['/C'] == [0, 0.5, 0.8] for a in parts)
    assert all(a['/AP']['/N'].get_data() for a in parts)
    assert any(a['/NM'] == 'locked' and a['/F'] == 132 for a in all_marks)
    if filename == 'closed.pdf':
        assert all(a['/Subtype'] == '/PolyLine' and '/IC' not in a for a in parts)
        continue
    assert parts[0]['/LE'] == ['/ClosedArrow', '/None']
    assert parts[1]['/LE'] == ['/None', '/OpenArrow']
    assert parts[0]['/L'] == [50, 100, 300, 100] and parts[1]['/L'] == [300, 100, 550, 100]
    for a in parts[2:]:
        assert a['/F'] == 516 and a['/OC']['/Name'] == 'Synthetic'
        assert a['/Measure']['/X'][0]['/C'] == 0.01
        assert a['/Contents'].strip() == 'TEST\r2.50 m' and '2.50 m' in a['/RC']
print('PASS saved PDF structures')
