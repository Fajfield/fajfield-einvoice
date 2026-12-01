// Parity dump from the JavaScript SDK (the reference). Run from the repo root: node tools/parity/js_dump.mjs out.json
import fs from 'node:fs'; import path from 'node:path';
import * as sdk from '../../js/dist/index.js';
const broken = JSON.parse(fs.readFileSync('spec/broken.json', 'utf8'));
const out = { validate: {}, parse: {}, rebuilt: {}, explain: {} };
for (const f of fs.readdirSync('spec/invoices').filter(f => f.endsWith('.json'))) { const inv = JSON.parse(fs.readFileSync('spec/invoices/'+f,'utf8')); out.validate[f] = sdk.validate(inv); out.explain[f] = sdk.explain(inv); }
for (const [k, inv] of Object.entries(broken)) out.validate[k] = sdk.validate(inv);
for (const f of fs.readdirSync('tools/rules/samples').filter(f => f.endsWith('.xml'))) {
  const p = sdk.fromPintAE(fs.readFileSync('tools/rules/samples/'+f,'utf8')); out.parse[f] = p; out.validate['s:'+f] = sdk.validate(p.invoice);
  out.rebuilt[f] = sdk.toPintAE(p.invoice);
}
fs.writeFileSync(process.argv[2], JSON.stringify(out));
