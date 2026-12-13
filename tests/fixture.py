"""Synthetic annotations. No source drawings required."""
import io
from pypdf import PdfWriter
from pypdf.generic import read_object, NameObject, ArrayObject

w = PdfWriter()
p = w.add_blank_page(width=600, height=600)
p[NameObject('/Annots')] = ArrayObject()
def add(data,flags=4):
    a = read_object(io.BytesIO(b'<< /Type /Annot /C [0 0.5 0.8] /CA 0.6 /BS << /W 2 >> /F '+str(flags).encode()+b' '+data+b' >>'), None)
    p['/Annots'].append(w._add_object(a))
    return a

add(b'/Subtype /Line /NM (pipe-0) /Rect [49 99 551 101] /L [50 100 550 100] /LE [/ClosedArrow /OpenArrow]')
add(b'/Subtype /Square /NM (box) /Rect [100 300 200 400] /IC [1 1 0]')
add(b'/Subtype /Circle /NM (oval) /Rect [230 300 370 400] /IC [1 1 0]')
add(b'/Subtype /Polygon /NM (poly) /Rect [400 300 500 400] /Vertices [400 300 500 300 500 400 400 400] /IC [1 1 0]')
add(b'/Subtype /Line /NM (locked) /Rect [49 119 551 121] /L [50 120 550 120]',132)
m=add(br'''/Subtype /PolyLine /NM (length) /Rect [49 199 551 201] /Vertices [50 200 150 200 550 200]
/IT /PolyLineDimension /Contents (TEST\r5.00 m ) /RC (<body xmlns="http://www.w3.org/1999/xhtml"><p>TEST</p><p>5.00 m </p></body>)
/Measure << /Type /Measure /Subtype /RL /R (1 pt = 0.01 m) /X [<< /U (m) /C 0.01 >>] /D [<< /U (m) /C 1 >>] /A [<< /U (m2) /C 1 >>] >>''',516)
oc=w._add_object(read_object(io.BytesIO(b'<< /Type /OCG /Name (Synthetic) >>'),None))
m[NameObject('/OC')]=oc
props=read_object(io.BytesIO(b'<< /D << /BaseState /ON >> >>'),None)
props[NameObject('/OCGs')]=ArrayObject([oc])
w.root_object[NameObject('/OCProperties')]=props
w.write('obj/pipe-fixture.pdf')
