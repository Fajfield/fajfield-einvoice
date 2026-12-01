"""A tiny XML writer and reader, enough for UBL. Standard library only."""
import xml.etree.ElementTree as ET


def esc(s: str) -> str:
    return str(s).replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;').replace('"', '&quot;')


class XmlWriter:
    def __init__(self):
        self.out = ['<?xml version="1.0" encoding="UTF-8"?>']
        self.depth = 0

    def _attrs(self, a):
        return ''.join(f' {k}="{esc(v)}"' for k, v in (a or {}).items() if v not in (None, ''))

    def open(self, name, a=None):
        self.out.append(f"{'  ' * self.depth}<{name}{self._attrs(a)}>"); self.depth += 1; return self

    def close(self, name):
        self.depth -= 1; self.out.append(f"{'  ' * self.depth}</{name}>"); return self

    def el(self, name, value, a=None):
        if value is None or value == '':
            return self
        self.out.append(f"{'  ' * self.depth}<{name}{self._attrs(a)}>{esc(value)}</{name}>"); return self

    def group(self, name, body, when=True, a=None):
        if not when:
            return self
        self.open(name, a); body(); return self.close(name)

    def __str__(self):
        return '\n'.join(self.out) + '\n'


def local(tag: str) -> str:
    return tag.split('}', 1)[1] if '}' in tag else tag


def parse_xml(src: str):
    try:
        return ET.fromstring(src.encode('utf-8') if isinstance(src, str) else src)
    except ET.ParseError as e:
        raise ValueError(f'XML error at line {e.position[0]}: {e}') from None


def find(n, *path):
    cur = n
    for p in path:
        if cur is None:
            return None
        cur = next((c for c in cur if local(c.tag) == p), None)
    return cur


def find_all(n, name):
    return [] if n is None else [c for c in n if local(c.tag) == name]


def text(n, *path):
    f = find(n, *path)
    return (f.text or '').strip() if f is not None else None
