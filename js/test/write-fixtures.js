// Builds every shared fixture in ../spec/invoices into ../spec/out/*.xml (then: python3 ../tools/validate_pint.py ../spec/out/*.xml).
import { readFileSync, writeFileSync, readdirSync, mkdirSync } from 'node:fs';
import { createEInvoicing } from '../dist/index.js';
const spec = new URL('../../spec/', import.meta.url), ei = createEInvoicing();
mkdirSync(new URL('out/', spec), { recursive: true });
let bad = 0;
for (const f of readdirSync(new URL('invoices/', spec)).filter((f) => f.endsWith('.json'))) {
  const r = ei.build(JSON.parse(readFileSync(new URL(`invoices/${f}`, spec), 'utf8')));
  if (!r.ok) { bad++; console.log(`✗ ${f}\n${ei.format(r.errors)}`); continue; }
  writeFileSync(new URL(`out/${f.replace(/\.json$/, '.xml')}`, spec), r.xml);
  console.log(`✓ ${f}`);
}
process.exit(bad ? 1 : 0);
