// All the arithmetic of an invoice, in one place, with the same rounding rules as PINT: each amount is
// rounded to 2 decimals where it is stated, and totals are sums of stated amounts.
import type { AllowanceCharge, Invoice, Line, Vat, VatCategory } from './model.js';

/** Round half away from zero to 2 decimals, without binary floating-point surprises (1.005 → 1.01). */
export const r2 = (x: number): number => { const s = Math.sign(x) || 1; return s * Number(Math.round(Number(Math.abs(x) + 'e2')) + 'e-2'); };
/** Format an amount for XML: up to 2 decimals, no trailing zeros needed, never exponent notation. */
export const amt = (x: number): string => r2(x).toFixed(2).replace(/\.00$/, '').replace(/(\.\d)0$/, '$1');
export const num = (x: number): string => (Number.isInteger(x) ? String(x) : String(Number(x.toFixed(6))));

/** VAT rate actually used for a category: the given rate, or the UAE default. */
export function rateOf(v: Vat): number | undefined {
  if (v.category === 'E' || v.category === 'O') return undefined;
  if (v.rate != null) return v.rate;
  return v.category === 'Z' ? 0 : 5;
}
/** Does this category carry tax on the invoice? Reverse charge and additional-rate categories state 0. */
const taxed = (c: VatCategory) => c === 'S';

export type LineCalc = {
  line: Line; index: number; id: string;
  baseQuantity: number; grossPrice: number; priceDiscount: number;
  /** Line net amount (IBT-131) = quantity × price ÷ base quantity − line discount + line charge. */
  net: number;
  /** Line VAT (BTAE-08 before conversion). 0 for zero-rated and reverse charge; undefined for exempt. */
  vat: number | undefined;
  /** Line amount in AED including VAT (BTAE-10). */
  aedAmount: number;
  /** Line VAT in AED (BTAE-08). */
  aedVat: number | undefined;
  rate: number | undefined;
};
export type Breakdown = { category: VatCategory; rate: number | undefined; taxable: number; tax: number; exemptionCode?: string; exemptionReason?: string };
export type Calc = {
  currency: string; fx: number;
  lines: LineCalc[];
  breakdown: Breakdown[];
  totals: { lineExtension: number; allowances: number; charges: number; taxExclusive: number; tax: number; taxInclusive: number; prepaid: number; rounding: number; payable: number };
  aed: { tax: number; totalInclVat: number };
  transactionType: string;
};

/** The 8-character transaction type (BTAE-02), one flag per special case. */
export function transactionType(t: Invoice['transaction'] = {}): string {
  return [t.freeZone, t.deemedSupply, t.marginScheme, t.summary, t.continuous, t.disclosedAgent, t.eCommerce, t.exports].map((b) => (b ? '1' : '0')).join('');
}

export function calculate(inv: Invoice): Calc {
  const currency = (inv.currency || 'AED').toUpperCase();
  const fx = currency === 'AED' ? 1 : inv.exchangeRate ?? NaN;
  const lines: LineCalc[] = inv.lines.map((line, index) => {
    const baseQuantity = line.baseQuantity || 1, grossPrice = line.grossPrice ?? line.price;
    const net = r2(r2(line.quantity * (line.price / baseQuantity)) - (line.discount || 0) + (line.charge || 0));
    const rate = rateOf(line.vat);
    const vat = line.vat.category === 'E' ? undefined : taxed(line.vat.category) ? r2(net * (rate || 0) / 100) : 0;
    return {
      line, index, id: line.id || String(index + 1), baseQuantity, grossPrice, priceDiscount: r2(grossPrice - line.price),
      net, vat, rate, aedAmount: r2((net + (vat || 0)) * fx), aedVat: vat == null ? undefined : r2(vat * fx),
    };
  });
  // VAT breakdown: one group per category and rate.
  const groups = new Map<string, Breakdown>();
  const add = (v: Vat, amount: number) => {
    const rate = rateOf(v), key = `${v.category}|${rate ?? ''}`;
    const g = groups.get(key) || { category: v.category, rate, taxable: 0, tax: 0, ...(v.exemptionCode ? { exemptionCode: v.exemptionCode } : {}), ...(v.exemptionReason ? { exemptionReason: v.exemptionReason } : {}) };
    g.taxable = r2(g.taxable + amount);
    groups.set(key, g);
  };
  for (const l of lines) add(l.line.vat, l.net);
  const sum = (xs: AllowanceCharge[] = []) => r2(xs.reduce((a, x) => a + r2(x.amount), 0));
  for (const a of inv.allowances || []) add(a.vat, -r2(a.amount));
  for (const c of inv.charges || []) add(c.vat, r2(c.amount));
  const breakdown = [...groups.values()].map((g) => ({ ...g, tax: taxed(g.category) ? r2(g.taxable * (g.rate || 0) / 100) : 0 }));
  const lineExtension = r2(lines.reduce((a, l) => a + l.net, 0)), allowances = sum(inv.allowances), charges = sum(inv.charges);
  const taxExclusive = r2(lineExtension - allowances + charges), tax = r2(breakdown.reduce((a, b) => a + b.tax, 0));
  const taxInclusive = r2(taxExclusive + tax), prepaid = r2(inv.prepaid || 0), rounding = r2(inv.rounding || 0);
  return {
    currency, fx, lines, breakdown,
    totals: { lineExtension, allowances, charges, taxExclusive, tax, taxInclusive, prepaid, rounding, payable: r2(taxInclusive - prepaid + rounding) },
    aed: { tax: r2(tax * fx), totalInclVat: r2(taxInclusive * fx) },
    transactionType: transactionType(inv.transaction),
  };
}
