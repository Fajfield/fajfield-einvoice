"""Minimal ISO Schematron (queryBinding xslt2) -> XSLT 3 compiler, enough for the Peppol PINT rule files.
Patterns become modes; within a pattern the first matching rule wins (template priorities), as in the standard.
Output of the compiled stylesheet: lines 'flag<TAB>id<TAB>location<TAB>message' for each failed assert."""
import sys
import lxml.etree as ET

SCH = 'http://purl.oclc.org/dsdl/schematron'
XSL = 'http://www.w3.org/1999/XSL/Transform'
q = lambda t: '{%s}%s' % (SCH, t)


def esc(s):
    return s.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;').replace('"', '&quot;')


def compile_sch(path):
    root = ET.parse(path).getroot()
    ns = {k: v for k, v in root.nsmap.items() if k and v not in (SCH, XSL)}
    ns.update({n.get('prefix'): n.get('uri') for n in root.iter(q('ns'))})
    ns.setdefault('xsd', 'http://www.w3.org/2001/XMLSchema')  # used undeclared in one official function
    out = ['<xsl:stylesheet version="3.0" xmlns:xsl="%s"' % XSL]
    out += [' xmlns:%s="%s"' % (p, u) for p, u in ns.items()]
    out.append(' exclude-result-prefixes="#all">')
    out.append('<xsl:output method="text"/>')
    for child in root:  # top-level xsl:function / xsl:key / sch:let
        if isinstance(child.tag, str) and child.tag.startswith('{%s}' % XSL):
            out.append(ET.tostring(child, encoding='unicode'))
        elif child.tag == q('let'):
            out.append('<xsl:variable name="%s" select="%s"/>' % (child.get('name'), esc(child.get('value'))))
    patterns = [p for p in root.iter(q('pattern')) if not p.get('abstract') == 'true']
    out.append('<xsl:template match="/">')
    for i, _ in enumerate(patterns):
        out.append('<xsl:apply-templates select="/" mode="p%d"/>' % i)
    out.append('</xsl:template>')
    for i, p in enumerate(patterns):
        for v in p.findall(q('let')):
            out.append('<xsl:variable name="%s" select="%s"/>' % (v.get('name'), esc(v.get('value'))))
        rules = p.findall(q('rule'))
        for j, r in enumerate(rules):
            pr = 1000 - j
            out.append('<xsl:template match="%s" mode="p%d" priority="%d">' % (esc(r.get('context')), i, pr))
            for v in r.findall(q('let')):
                out.append('<xsl:variable name="%s" select="%s"/>' % (v.get('name'), esc(v.get('value'))))
            for a in r:
                if a.tag not in (q('assert'), q('report')):
                    continue
                test = esc(a.get('test'))
                cond = 'not(%s)' % test if a.tag == q('assert') else test
                msg = ''.join(a.itertext()).strip().replace('\n', ' ')
                out.append('<xsl:if test="%s"><xsl:text>%s\t%s\t</xsl:text><xsl:value-of select="path()"/><xsl:text>\t%s&#10;</xsl:text></xsl:if>'
                           % (cond, esc(a.get('flag') or 'fatal'), esc(a.get('id') or ''), esc(msg)))
            out.append('<xsl:apply-templates select="@*|node()" mode="p%d"/></xsl:template>' % i)
        out.append('<xsl:template match="@*|node()" mode="p%d" priority="-10"><xsl:apply-templates select="@*|node()" mode="p%d"/></xsl:template>' % (i, i))
    out.append('</xsl:stylesheet>')
    return '\n'.join(out)


if __name__ == '__main__':
    sys.stdout.write(compile_sch(sys.argv[1]))
