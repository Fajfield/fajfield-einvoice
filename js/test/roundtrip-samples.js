// Reads every official PINT AE sample (tools/rules/samples, from tools/fetch-rules.sh), checks the SDK finds no false
// errors and no total mismatches, and rebuilds each one into ../spec/out/samples for the official validator.
import { readFileSync, readdirSync, writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { fromPintAE, toPintAE, validate } from '../dist/index.js';
const src = new URL('../../tools/rules/samples/', import.meta.url), out = new URL('../../spec/out/samples/', import.meta.url);
if (!existsSync(src)) { console.log('No samples: run tools/fetch-rules.sh first.'); process.exit(1); }
mkdirSync(out, { recursive: true });
let bad = 0;
for (const f of readdirSync(src).filter((f) => f.endsWith('.xml'))) {
  const p = fromPintAE(readFileSync(new URL(f, src), 'utf8'));
  const errs = validate(p.invoice).filter((i) => i.severity === 'error');
  if (p.mismatches.length || errs.length) { bad++; console.log(`✗ ${f}: ${[...p.mismatches, ...errs.map((e) => e.code)].join('; ')}`); }
  writeFileSync(new URL(f.replace(/ /g, '_'), out), toPintAE(p.invoice));
}
console.log(bad ? `${bad} sample(s) with problems` : 'All samples read cleanly and were rebuilt.');
process.exit(bad ? 1 : 0);
