// Debugging helpers: see exactly how every amount was calculated, decode codes into words, and produce a
// support report you can share safely (personal and tax data masked).
import { calculate, type Calc } from './calc.js';
import type { LogEntry } from './log.js';
import { CREDIT_REASONS, INVOICE_TYPES, PAYMENT_MEANS, VAT_CATEGORIES, type Invoice } from './model.js';
import { validate, type Issue } from './validate.js';

export const SDK_VERSION = '0.1.0';
export const SPEC = { country: 'AE', name: 'Peppol PINT AE', version: '1.0.4' } as const;

const FLAGS = ['Free zone supply', 'Deemed supply', 'Margin scheme', 'Summary invoice', 'Continuous supplies', 'Disclosed agent billing', 'E-commerce supply', 'Export'];

/** '10000001' → ['Free zone supply', 'Export']. */
export function describeTransactionType(code: string): string[] {
  if (!/^[01]{8}$/.test(code)) return [`Not a valid transaction type: "${code}" (must be 8 characters of 0 and 1)`];
  const on = FLAGS.filter((_, i) => code[i] === '1');
  return on.length ? on : ['Standard supply'];
}

/** Plain-words names for codes: describe('vat', 'AE') → 'Reverse charge'. */
export function describe(kind: 'vat' | 'type' | 'payment' | 'creditReason', code: string): string {
  const table: Record<string, Record<string, string>> = { vat: VAT_CATEGORIES, type: INVOICE_TYPES, payment: PAYMENT_MEANS, creditReason: CREDIT_REASONS };
  return table[kind][code] ?? `Unknown ${kind} code "${code}"`;
}

/** A readable breakdown of the invoice: every line's maths, the VAT groups, the totals and AED amounts. */
export function explain(inv: Invoice, c: Calc = calculate(inv)): string {
  const cur = c.currency, f = (x: number | undefined) => (x == null ? '-' : x.toFixed(2));
  const out: string[] = [];
  out.push(`${inv.kind === 'credit-note' ? 'Credit note' : 'Invoice'} ${inv.number}  ${inv.issueDate}  ${cur}${cur !== 'AED' ? ` (1 ${cur} = ${c.fx} AED)` : ''}`);
  out.push(`Transaction: ${describeTransactionType(c.transactionType).join(', ')} [${c.transactionType}]`);
  out.push('', 'Lines');
  for (const l of c.lines) {
    const ln = l.line, per = l.baseQuantity !== 1 ? ` per ${l.baseQuantity}` : '';
    out.push(`  ${l.id}. ${ln.name}`);
    out.push(`     ${ln.quantity} × ${ln.price}${per}${l.priceDiscount ? ` (was ${l.grossPrice})` : ''}${ln.discount ? ` − discount ${ln.discount}` : ''} = ${f(l.net)} ${cur}`);
    out.push(`     VAT ${ln.vat.category} ${describe('vat', ln.vat.category)}${l.rate != null ? ` ${l.rate}%` : ''}: ${f(l.vat)}   in AED: amount ${f(l.aedAmount)}, VAT ${f(l.aedVat)}`);
  }
  if (inv.allowances?.length || inv.charges?.length) {
    out.push('', 'Document allowances and charges');
    for (const a of inv.allowances || []) out.push(`  − ${f(a.amount)}  ${a.reason || a.reasonCode || 'allowance'} (VAT ${a.vat.category})`);
    for (const a of inv.charges || []) out.push(`  + ${f(a.amount)}  ${a.reason || a.reasonCode || 'charge'} (VAT ${a.vat.category})`);
  }
  out.push('', 'VAT breakdown');
  for (const b of c.breakdown) out.push(`  ${b.category.padEnd(2)} ${(b.rate != null ? b.rate + '%' : '').padEnd(4)} taxable ${f(b.taxable).padStart(12)}   VAT ${f(b.tax).padStart(10)}`);
  const t = c.totals;
  out.push('', 'Totals');
  out.push(`  Lines              ${f(t.lineExtension).padStart(12)}`);
  if (t.allowances) out.push(`  − Allowances       ${f(t.allowances).padStart(12)}`);
  if (t.charges) out.push(`  + Charges          ${f(t.charges).padStart(12)}`);
  out.push(`  Without VAT        ${f(t.taxExclusive).padStart(12)}`, `  VAT                ${f(t.tax).padStart(12)}`, `  With VAT           ${f(t.taxInclusive).padStart(12)}`);
  if (t.prepaid) out.push(`  − Prepaid          ${f(t.prepaid).padStart(12)}`);
  out.push(`  Amount due         ${f(t.payable).padStart(12)} ${cur}`);
  if (cur !== 'AED') out.push(`  In AED: VAT ${f(c.aed.tax)}, total with VAT ${f(c.aed.totalInclVat)}`);
  return out.join('\n');
}

/** Masks a value but keeps enough to recognise it: '100234567800003' → '1002••••••••003'. */
export function mask(v: string | undefined): string | undefined {
  if (!v) return v;
  if (v.length <= 4) return '•'.repeat(v.length);
  const keep = Math.min(4, Math.floor(v.length / 4));
  return v.slice(0, keep) + '•'.repeat(v.length - keep * 2) + v.slice(-keep);
}

/** A copy of the invoice with names, tax numbers, addresses, contacts and bank details masked. Amounts and codes stay. */
export function redact(inv: Invoice): Invoice {
  const copy: any = JSON.parse(JSON.stringify(inv));
  const parties = [copy.seller, copy.buyer];
  for (const p of parties) {
    if (!p) continue;
    for (const k of ['name', 'tradingName', 'trn', 'tin']) p[k] = mask(p[k]);
    if (p.endpoint) p.endpoint.id = mask(p.endpoint.id);
    if (p.legalId) { p.legalId.id = mask(p.legalId.id); }
    if (p.address) { p.address.street = mask(p.address.street); p.address.street2 = mask(p.address.street2); p.address.postalCode = mask(p.address.postalCode); }
    if (p.contact) for (const k of Object.keys(p.contact)) p.contact[k] = mask(p.contact[k]);
  }
  if (copy.payment) { copy.payment.accountId = mask(copy.payment.accountId); copy.payment.accountName = mask(copy.payment.accountName); }
  if (copy.delivery?.address) copy.delivery.address.street = mask(copy.delivery.address.street);
  copy.principalTrn = mask(copy.principalTrn); copy.freeZoneBeneficiaryId = mask(copy.freeZoneBeneficiaryId);
  return copy;
}

export type DebugReport = {
  sdk: string; spec: typeof SPEC; createdAt: string; runtime: string; traceId?: string;
  redacted: boolean; invoice: Invoice; issues: Issue[]; calculation?: Calc; explanation?: string; logs?: LogEntry[]; error?: string;
};

/**
 * Everything needed to investigate a problem, in one JSON object: the (masked) invoice, the issues, the full
 * calculation and recent log entries. Safe to attach to a support ticket when `redact` is true (the default).
 */
export function debugReport(inv: Invoice, opts: { redact?: boolean; logs?: LogEntry[]; traceId?: string; error?: unknown } = {}): DebugReport {
  const red = opts.redact !== false;
  let calculation: Calc | undefined, explanation: string | undefined;
  try { calculation = calculate(inv); explanation = explain(inv, calculation); } catch { /* reported through issues */ }
  const proc = (globalThis as any).process;
  const runtime = proc?.versions?.node ? `node ${proc.versions.node}` : typeof navigator !== 'undefined' ? navigator.userAgent : 'unknown';
  return {
    sdk: `@fajfield/einvoice ${SDK_VERSION}`, spec: SPEC, createdAt: new Date().toISOString(), runtime, traceId: opts.traceId,
    redacted: red, invoice: red ? redact(inv) : inv, issues: validate(inv),
    calculation: calculation && red ? { ...calculation, lines: calculation.lines.map((l) => ({ ...l, line: { ...l.line } })) } : calculation,
    explanation, logs: opts.logs?.slice(-200), error: opts.error ? String((opts.error as Error)?.stack || opts.error) : undefined,
  };
}

/** Formats issues as lines for a console or log file. */
export function formatIssues(issues: Issue[]): string {
  if (!issues.length) return 'No problems found.';
  return issues.map((i) => `${i.severity === 'error' ? '✗' : '!'} ${i.path || '(invoice)'}: ${i.message}${i.hint ? `\n    → ${i.hint}` : ''}${i.rule ? `  [${i.rule}]` : ''}`).join('\n');
}
