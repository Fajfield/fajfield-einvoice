import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { createEInvoicing, createLogger, memorySink, validate, calculate, fromPintAE, explain, debugReport, describeTransactionType, EInvoiceError, TRN } from '../dist/index.js';

const dir = new URL('../../spec/invoices/', import.meta.url);
const fixtures = readdirSync(dir).filter((f) => f.endsWith('.json')).map((f) => [f, JSON.parse(readFileSync(new URL(f, dir), 'utf8'))]);
const ei = createEInvoicing();
const clone = (x) => JSON.parse(JSON.stringify(x));
const std = fixtures.find(([f]) => f === 'standard.json')[1];

for (const [name, inv] of fixtures) {
  test(`fixture ${name}: valid, builds, reads back with the same totals`, () => {
    const errors = validate(inv).filter((i) => i.severity === 'error');
    assert.deepEqual(errors, []);
    const r = ei.build(inv);
    assert.equal(r.ok, true);
    assert.match(r.xml, /urn:peppol:pint:billing-1@ae-1/);
    const p = fromPintAE(r.xml);
    assert.deepEqual(p.mismatches, []);
    assert.deepEqual(calculate(p.invoice).totals, r.calculation.totals);
    assert.equal(p.invoice.uuid, inv.uuid);
    assert.equal(p.invoice.lines.length, inv.lines.length);
  });
}

test('totals: standard invoice', () => {
  const c = calculate(std);
  // 40 × 18.5 = 740, 24 × 7.9 = 189.6, 75 → 1004.6; VAT 5% = 50.23
  assert.equal(c.totals.lineExtension, 1004.6);
  assert.equal(c.totals.tax, 50.23);
  assert.equal(c.totals.payable, 1054.83);
  assert.equal(c.transactionType, '00000000');
});

test('foreign currency: AED amounts and transaction flags', () => {
  const inv = fixtures.find(([f]) => f === 'export-usd.json')[1];
  const c = calculate(inv);
  assert.equal(c.totals.payable, 12825);
  assert.equal(c.aed.totalInclVat, 47099.81);
  assert.deepEqual(describeTransactionType(c.transactionType), ['Export']);
  const xml = ei.build(inv).xml;
  assert.match(xml, /<cbc:TaxCurrencyCode>AED<\/cbc:TaxCurrencyCode>/);
  assert.match(xml, /aedtotal-incl-vat/);
});

test('plain-language errors with fields, hints and official rules', () => {
  const bad = clone(std);
  bad.buyer.trn = '12345';
  bad.seller.address.emirate = 'Dubai';
  bad.lines[0].vat = { category: 'E' };
  bad.lines[1].vat = { category: 'S', rate: 15 };
  bad.currency = 'USD';
  const issues = validate(bad);
  const codes = issues.map((i) => i.code);
  for (const c of ['buyer.trn.format', 'address.emirate.unknown', 'vat.exemption.missing', 'vat.rate.standard', 'exchangeRate.missing']) assert.ok(codes.includes(c), `expected ${c} in ${codes}`);
  const trn = issues.find((i) => i.code === 'buyer.trn.format');
  assert.equal(trn.path, 'buyer.trn');
  assert.equal(trn.rule, 'ibr-132-ae');
  assert.match(trn.hint, /15 digits/);
  const em = issues.find((i) => i.code === 'address.emirate.unknown');
  assert.match(em.hint, /DXB \(Dubai\)/);
});

test('build refuses invalid invoices, or throws a typed error when asked', () => {
  const bad = clone(std); delete bad.buyer.trn; delete bad.buyer.tin;
  const r = ei.build(bad);
  assert.equal(r.ok, false);
  assert.equal(r.xml, undefined);
  assert.ok(r.errors.some((e) => e.code === 'buyer.endpoint.missing'));
  assert.throws(() => ei.build(bad, { throwOnError: true }), (e) => e instanceof EInvoiceError && e.code === r.errors[0].code && /problem/.test(e.message));
  assert.equal(ei.build(bad, { strict: false }).xml.length > 0, true);
});

test('logging: structured entries with a trace id per invoice', () => {
  const sink = memorySink();
  const e2 = createEInvoicing({ logger: createLogger({ level: 'debug', sink }) });
  const r = e2.build(std);
  const events = sink.entries.map((x) => x.event);
  for (const ev of ['build.start', 'validate', 'calculate.done', 'xml.write', 'build.done']) assert.ok(events.includes(ev), `missing ${ev}`);
  assert.ok(sink.entries.every((x) => x.traceId === r.traceId));
  assert.ok(sink.entries.find((x) => x.event === 'xml.write').ms >= 0);
  sink.clear();
  const bad = clone(std); bad.seller.trn = 'x';
  e2.build(bad);
  assert.ok(sink.entries.some((x) => x.event === 'validate.error' && x.data.code === 'seller.trn.format'));
});

test('debugging: explain and a masked support report', () => {
  const text = explain(std);
  assert.match(text, /40 × 18\.5 = 740\.00 AED/);
  assert.match(text, /Amount due\s+1054\.83 AED/);
  const rep = debugReport(std);
  const json = JSON.stringify(rep);
  assert.equal(rep.redacted, true);
  assert.ok(!json.includes(std.seller.trn) && !json.includes(std.payment.accountId), 'TRN and IBAN must be masked');
  assert.ok(json.includes('Basmati rice'), 'item names stay');
  assert.equal(rep.calculation.totals.payable, 1054.83);
  assert.equal(TRN.test(std.seller.trn), true);
});

test('parse: reports totals that do not add up', () => {
  const xml = ei.build(std).xml.replace('<cbc:PayableAmount currencyID="AED">1054.83</cbc:PayableAmount>', '<cbc:PayableAmount currencyID="AED">1100</cbc:PayableAmount>');
  const p = fromPintAE(xml);
  assert.equal(p.mismatches.length, 1);
  assert.match(p.mismatches[0], /payable: the file says 1100, the lines add up to 1054\.83/);
  assert.throws(() => fromPintAE('<Order/>'), /Not a UBL invoice/);
  assert.throws(() => fromPintAE('<Invoice><cbc:ID>1</Invoice>'), /XML error at line 1/);
});
