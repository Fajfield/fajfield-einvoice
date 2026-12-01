// A tiny XML writer and reader: enough for UBL, no dependencies.

export const esc = (s: string): string => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

/** Builds indented XML. `el('cbc:ID', 'X', { schemeID: '0235' })` adds an element; `open/close` nest. */
export class XmlWriter {
  private out: string[] = ['<?xml version="1.0" encoding="UTF-8"?>'];
  private depth = 0;
  private pad() { return '  '.repeat(this.depth); }
  private attrs(a?: Record<string, string | undefined>) { return a ? Object.entries(a).filter(([, v]) => v != null && v !== '').map(([k, v]) => ` ${k}="${esc(String(v))}"`).join('') : ''; }
  open(name: string, a?: Record<string, string | undefined>) { this.out.push(`${this.pad()}<${name}${this.attrs(a)}>`); this.depth++; return this; }
  close(name: string) { this.depth--; this.out.push(`${this.pad()}</${name}>`); return this; }
  /** Adds an element with text. Skips it when the value is null, undefined or ''. */
  el(name: string, value: string | number | undefined | null, a?: Record<string, string | undefined>) {
    if (value == null || value === '') return this;
    this.out.push(`${this.pad()}<${name}${this.attrs(a)}>${esc(String(value))}</${name}>`);
    return this;
  }
  /** open + body + close, only if body adds something when `when` is true. */
  group(name: string, body: () => void, when = true, a?: Record<string, string | undefined>) { if (!when) return this; this.open(name, a); body(); return this.close(name); }
  toString() { return this.out.join('\n') + '\n'; }
}

/** A parsed element: local name (prefix removed), attributes, children and text. */
export type XNode = { name: string; attrs: Record<string, string>; children: XNode[]; text: string };

const unesc = (s: string) => s.replace(/&(lt|gt|quot|apos|amp|#(\d+)|#x([0-9a-fA-F]+));/g, (_m, n, d, h) => (d ? String.fromCodePoint(+d) : h ? String.fromCodePoint(parseInt(h, 16)) : ({ lt: '<', gt: '>', quot: '"', apos: "'", amp: '&' } as Record<string, string>)[n]));

/** Parses well-formed XML (no DTDs). Throws with the position on malformed input. */
export function parseXml(src: string): XNode {
  let i = 0;
  const root: XNode = { name: '#root', attrs: {}, children: [], text: '' };
  const stack = [root];
  const fail = (m: string): never => { const line = src.slice(0, i).split('\n').length; throw new Error(`XML error at line ${line}: ${m}`); };
  while (i < src.length) {
    const lt = src.indexOf('<', i);
    if (lt < 0) break;
    if (lt > i) stack[stack.length - 1].text += unesc(src.slice(i, lt));
    i = lt;
    if (src.startsWith('<?', i)) { i = src.indexOf('?>', i) + 2; continue; }
    if (src.startsWith('<!--', i)) { const e = src.indexOf('-->', i); if (e < 0) fail('unclosed comment'); i = e + 3; continue; }
    if (src.startsWith('<![CDATA[', i)) { const e = src.indexOf(']]>', i); if (e < 0) fail('unclosed CDATA'); stack[stack.length - 1].text += src.slice(i + 9, e); i = e + 3; continue; }
    if (src.startsWith('<!', i)) { i = src.indexOf('>', i) + 1; continue; }
    const end = src.indexOf('>', i);
    if (end < 0) fail('unclosed tag');
    const tag = src.slice(i + 1, end);
    i = end + 1;
    if (tag.startsWith('/')) {
      const name = local(tag.slice(1).trim()), top = stack.pop();
      if (!top || top.name !== name) fail(`</${name}> does not match <${top?.name}>`);
      continue;
    }
    const self = tag.endsWith('/');
    const body = self ? tag.slice(0, -1) : tag;
    const m = /^([^\s/]+)/.exec(body);
    if (!m) fail('bad tag');
    const node: XNode = { name: local(m![1]), attrs: {}, children: [], text: '' };
    for (const a of body.slice(m![1].length).matchAll(/([^\s=]+)\s*=\s*("([^"]*)"|'([^']*)')/g)) node.attrs[local(a[1])] = unesc(a[3] ?? a[4] ?? '');
    stack[stack.length - 1].children.push(node);
    if (!self) stack.push(node);
  }
  if (stack.length > 1) fail(`<${stack[stack.length - 1].name}> is never closed`);
  return root.children[0] ?? fail('no root element');
}
const local = (n: string) => (n.includes(':') ? n.slice(n.indexOf(':') + 1) : n);

/** First descendant along a path of local names: find(node, 'AccountingSupplierParty', 'Party'). */
export function find(n: XNode | undefined, ...path: string[]): XNode | undefined {
  let cur = n;
  for (const p of path) { cur = cur?.children.find((c) => c.name === p); if (!cur) return undefined; }
  return cur;
}
export const findAll = (n: XNode | undefined, name: string): XNode[] => n?.children.filter((c) => c.name === name) ?? [];
export const text = (n: XNode | undefined, ...path: string[]): string | undefined => { const f = find(n, ...path); return f ? f.text.trim() : undefined; };
