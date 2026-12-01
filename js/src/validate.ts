// Checks an invoice against the UAE rules before anything is sent, and explains every problem in plain words:
// which field, what is wrong, how to fix it, and the official PINT AE rule it comes from.
import { calculate, rateOf } from './calc.js';
import { CREDIT_REASONS, EMIRATES, INVOICE_TYPES, LEGAL_ID_TYPES, REVERSE_CHARGE_TYPES, VAT_CATEGORIES, type AllowanceCharge, type Address, type Invoice, type Party } from './model.js';

export type Issue = {
  severity: 'error' | 'warning';
  /** Stable code to match in your software, e.g. 'buyer.trn.format'. */
  code: string;
  /** Where in your invoice object: 'buyer.trn', 'lines[2].hsCode'. */
  path: string;
  message: string;
  /** How to fix it. */
  hint?: string;
  /** The PINT AE rule behind it, when there is one. */
  rule?: string;
};

export const TRN = /^1\d{12}03$/;
export const TIN = /^1\d{9}$/;
const DATE = /^\d{4}-\d{2}-\d{2}$/;
const validDate = (s?: string) => !!s && DATE.test(s) && !isNaN(Date.parse(s + 'T00:00:00Z')) && new Date(s + 'T00:00:00Z').toISOString().slice(0, 10) === s;

export function validate(inv: Invoice): Issue[] {
  const out: Issue[] = [];
  const err = (code: string, path: string, message: string, hint?: string, rule?: string) => out.push({ severity: 'error', code, path, message, ...(hint ? { hint } : {}), ...(rule ? { rule } : {}) });
  const warn = (code: string, path: string, message: string, hint?: string, rule?: string) => out.push({ severity: 'warning', code, path, message, ...(hint ? { hint } : {}), ...(rule ? { rule } : {}) });
  if (!inv || typeof inv !== 'object') { err('invoice.missing', '', 'No invoice was given.'); return out; }

  const credit = inv.kind === 'credit-note';
  const type = inv.typeCode || (credit ? '381' : '380');
  const outOfScope = type === '480' || type === '81';
  const t = inv.transaction || {};

  // ---- header ----
  if (!inv.number?.trim()) err('number.missing', 'number', 'The invoice number is missing.');
  if (!validDate(inv.issueDate)) err('issueDate.format', 'issueDate', `The issue date "${inv.issueDate ?? ''}" is not a valid date.`, "Use 'YYYY-MM-DD', for example '2026-11-30'.");
  if (inv.dueDate && !validDate(inv.dueDate)) err('dueDate.format', 'dueDate', `The due date "${inv.dueDate}" is not a valid date.`, "Use 'YYYY-MM-DD'.");
  if (inv.dueDate && validDate(inv.issueDate) && validDate(inv.dueDate) && inv.dueDate < inv.issueDate) warn('dueDate.beforeIssue', 'dueDate', 'The due date is before the issue date.');
  if (!(type in INVOICE_TYPES)) err('typeCode.unknown', 'typeCode', `Type code "${type}" is not used in the UAE.`, `Use one of: ${Object.keys(INVOICE_TYPES).join(', ')}.`);
  if (credit && !['381', '81'].includes(type)) err('typeCode.notCredit', 'typeCode', `A credit note cannot use type code ${type}.`, "Use '381' (tax credit note) or '81'.");
  if (!credit && ['381', '81'].includes(type)) err('typeCode.credit', 'typeCode', `Type code ${type} is a credit note.`, "Set kind: 'credit-note'.");
  const cur = (inv.currency || 'AED').toUpperCase();
  if (!/^[A-Z]{3}$/.test(cur)) err('currency.format', 'currency', `"${inv.currency}" is not a currency code.`, "Use a 3-letter ISO code such as 'AED' or 'USD'.");
  if (cur !== 'AED') {
    if (!(inv.exchangeRate! > 0)) err('exchangeRate.missing', 'exchangeRate', `The invoice is in ${cur}, so the exchange rate to AED is required.`, 'Set exchangeRate: how many AED one unit of the currency is worth, e.g. 3.6725 for USD.', 'ibr-159-ae');
    else if (!/^\d+(\.\d{1,6})?$/.test(String(inv.exchangeRate))) err('exchangeRate.decimals', 'exchangeRate', 'The exchange rate has more than 6 decimal places.', undefined, 'ibr-002-ae');
  }
  if (credit) {
    if (!inv.creditNote?.reason) err('creditNote.reason.missing', 'creditNote.reason', 'A credit note needs a reason.', `Use one of: ${Object.keys(CREDIT_REASONS).join(', ')}.`, 'ibr-055-ae');
    else if (!(inv.creditNote.reason in CREDIT_REASONS)) err('creditNote.reason.unknown', 'creditNote.reason', `"${inv.creditNote.reason}" is not a credit note reason code.`, `Use one of: ${Object.keys(CREDIT_REASONS).join(', ')}.`, 'ibr-001-ae');
    if (!inv.creditNote?.invoiceNumber) warn('creditNote.invoice.missing', 'creditNote.invoiceNumber', 'The credit note does not say which invoice it corrects.');
    if (t.summary || t.deemedSupply || t.marginScheme) err('transaction.credit', 'transaction', 'A credit note cannot be a summary invoice, deemed supply or margin scheme.', undefined, 'ibr-157-ae');
  }
  if (t.freeZone && !inv.freeZoneBeneficiaryId) err('freeZone.beneficiary', 'freeZoneBeneficiaryId', 'A free zone supply needs the beneficiary ID.', undefined, 'ibr-007-ae');
  if (t.disclosedAgent) {
    if (!inv.principalTrn) err('disclosedAgent.principal', 'principalTrn', "Disclosed agent billing needs the principal's TRN.", undefined, 'ibr-137-ae');
    else if (inv.principalTrn === inv.seller?.trn) err('disclosedAgent.sameTrn', 'principalTrn', "The principal's TRN must be different from the seller's TRN.", undefined, 'ibr-176-ae');
    else if (!TRN.test(inv.principalTrn)) err('principalTrn.format', 'principalTrn', `The principal's TRN "${inv.principalTrn}" is not valid.`, trnHint, 'ibr-132-ae');
  }
  if (t.summary && !inv.period) err('summary.period', 'period', 'A summary invoice needs the invoicing period (start and end dates).', undefined, 'ibr-138-ae');
  if (inv.period) {
    if (!validDate(inv.period.start) || !validDate(inv.period.end)) err('period.format', 'period', 'The invoicing period dates are not valid.', "Use 'YYYY-MM-DD'.");
    if (inv.period.frequency === 'OTH' && !inv.note) err('period.frequency.note', 'note', "Billing frequency is 'Other', so explain it in the note.", undefined, 'ibr-160-ae');
  }

  // ---- parties ----
  party(inv.seller, 'seller', true);
  party(inv.buyer, 'buyer', false);
  if (inv.seller && !outOfScope && !inv.seller.trn) err('seller.trn.missing', 'seller.trn', "The seller's TRN is required on a tax invoice.", trnHint, 'ibr-134-ae');
  if (inv.seller && !inv.seller.trn && !inv.seller.tin) err('seller.taxId.missing', 'seller', 'The seller needs a TRN or a TIN.', undefined, 'ibr-177-ae');
  const bep = endpointOf(inv.buyer);
  if (inv.buyer && bep?.scheme === '0235' && !/^[19]\d{9}$/.test(bep.id) && !inv.buyer.legalId) err('buyer.legalId.missing', 'buyer.legalId', "The buyer's legal registration (for example the trade licence) is required.", undefined, 'ibr-149-ae');
  if (inv.buyer && outOfScope && !inv.buyer.legalId) err('buyer.legalId.outOfScope', 'buyer.legalId', "This document type needs the buyer's legal registration.", undefined, 'ibr-136-ae');
  if (inv.buyer && !t.exports && bep?.scheme === '0235' && !/^1\d{9}$/.test(bep.id) && !inv.buyer.trn) err('buyer.trn.required', 'buyer.trn', "The buyer's TRN is required unless the buyer has a UAE TIN as its Peppol address, or this is an export.", undefined, 'ibr-135-ae');

  // ---- payment and delivery ----
  if (!credit && !outOfScope && !t.deemedSupply && !inv.payment?.means) err('payment.means.missing', 'payment.means', 'How the buyer pays is missing.', "Set payment.means, e.g. '30' credit transfer, '10' cash, '55' debit card.", 'ibr-191-ae');
  if (inv.payment?.means === '30' && !inv.payment.accountId) err('payment.account.missing', 'payment.accountId', 'For a credit transfer, the bank account (IBAN) to pay into is required.', undefined, 'ibr-192-ae');
  if (t.exports && inv.delivery && !(inv.delivery.address?.street && inv.delivery.address.city && inv.delivery.address.emirate)) err('delivery.address.export', 'delivery.address', 'For an export, the delivery address needs street, city and state or emirate.', undefined, 'ibr-152-ae');
  if (inv.delivery?.address) address(inv.delivery.address, 'delivery.address');

  // ---- lines ----
  if (!inv.lines?.length) err('lines.missing', 'lines', 'The invoice has no lines.');
  const cats = new Set<string>();
  (inv.lines || []).forEach((l, i) => {
    const p = `lines[${i}]`;
    if (!l.name?.trim()) err('line.name.missing', `${p}.name`, `Line ${i + 1} has no item name.`);
    if (typeof l.quantity !== 'number' || !isFinite(l.quantity)) err('line.quantity.invalid', `${p}.quantity`, `Line ${i + 1}: the quantity is not a number.`);
    if (typeof l.price !== 'number' || !isFinite(l.price) || l.price < 0) err('line.price.invalid', `${p}.price`, `Line ${i + 1}: the price must be a number of 0 or more.`);
    if (l.baseQuantity != null && !(l.baseQuantity > 0)) err('line.baseQuantity.invalid', `${p}.baseQuantity`, `Line ${i + 1}: the base quantity must be more than 0.`);
    if (l.grossPrice != null && l.grossPrice < l.price) err('line.grossPrice.low', `${p}.grossPrice`, `Line ${i + 1}: the price before discount is lower than the price.`);
    if (!l.vat || !(l.vat.category in VAT_CATEGORIES)) { err('line.vat.category', `${p}.vat.category`, `Line ${i + 1}: unknown VAT category "${l.vat?.category ?? ''}".`, `Use one of: ${Object.keys(VAT_CATEGORIES).join(', ')}.`, 'ibr-139-ae'); return; }
    cats.add(l.vat.category);
    vat(l.vat, `${p}.vat`, `Line ${i + 1}`, 'ibr-167-ae');
    if (l.vat.category === 'AE') {
      if (!l.reverseChargeType) err('line.reverseCharge.type', `${p}.reverseChargeType`, `Line ${i + 1} is reverse charge, so the type of goods or services is required.`, `Use one of: ${REVERSE_CHARGE_TYPES.join(', ')}.`, 'ibr-166-ae');
      else if (!(REVERSE_CHARGE_TYPES as readonly string[]).includes(l.reverseChargeType)) err('line.reverseCharge.unknown', `${p}.reverseChargeType`, `Line ${i + 1}: "${l.reverseChargeType}" is not a reverse charge type.`, `Use one of: ${REVERSE_CHARGE_TYPES.join(', ')}.`, 'ibr-006-ae');
      if (l.standardItemId?.scheme !== '0160') err('line.reverseCharge.gtin', `${p}.standardItemId`, `Line ${i + 1} is reverse charge, so the item's standard identifier (GTIN, scheme 0160) is required.`, undefined, 'ibr-174-ae');
      if (inv.buyer && !inv.buyer.trn) err('buyer.trn.reverseCharge', 'buyer.trn', "Reverse charge lines need the buyer's TRN.", undefined, 'ibr-103-ae');
    }
    if ((l.itemType === 'G' || l.itemType === 'B') && !l.hsCode) err('line.hsCode.missing', `${p}.hsCode`, `Line ${i + 1} is goods, so the HS code is required.`, undefined, 'ibr-184-ae');
    if (!l.itemType) warn('line.itemType.missing', `${p}.itemType`, `Line ${i + 1}: say whether it is goods ('G'), services ('S') or both ('B').`);
    if (l.hsCode && !/^\d+$/.test(l.hsCode)) warn('line.hsCode.format', `${p}.hsCode`, `Line ${i + 1}: the HS code "${l.hsCode}" should be digits only.`);
  });
  if ((type === '380' || type === '381') && cats.size && [...cats].every((c) => c === 'E' || c === 'O')) err('lines.onlyExempt', 'lines', 'A tax invoice or tax credit note needs at least one line that is not exempt or out of scope.', "If nothing on it is taxable, use typeCode '480' (commercial invoice).", 'ibr-151-ae');
  (inv.allowances || []).forEach((a, i) => allowanceCharge(a, `allowances[${i}]`, 'allowance', 'ibr-115-ae', 'ibr-168-ae'));
  (inv.charges || []).forEach((a, i) => allowanceCharge(a, `charges[${i}]`, 'charge', 'ibr-114-ae', 'ibr-169-ae'));

  // ---- totals ----
  if (!out.some((x) => x.severity === 'error')) {
    const c = calculate(inv);
    if (!credit && !t.deemedSupply && c.totals.payable > 0 && !inv.dueDate) err('dueDate.missing', 'dueDate', 'An amount is due, so the payment due date is required.', undefined, 'ibr-127-ae');
    if (c.totals.payable < 0) warn('totals.negative', 'lines', `The amount due is negative (${c.totals.payable}). Use a credit note instead.`);
  }
  return out;

  function party(p: Party | undefined, who: 'seller' | 'buyer', seller: boolean) {
    if (!p) { err(`${who}.missing`, who, `The ${who} is missing.`); return; }
    if (!p.name?.trim()) err(`${who}.name.missing`, `${who}.name`, `The ${who}'s legal name is missing.`);
    if (p.trn && !TRN.test(p.trn)) err(`${who}.trn.format`, `${who}.trn`, `The ${who}'s TRN "${p.trn}" is not valid.`, trnHint, 'ibr-132-ae');
    if (p.tin && !TIN.test(p.tin)) err(`${who}.tin.format`, `${who}.tin`, `The ${who}'s TIN "${p.tin}" is not valid.`, 'A TIN has 10 digits and starts with 1. It is usually the first 10 digits of the TRN.', 'ibr-148-ae');
    if (p.trn && p.tin && TRN.test(p.trn) && TIN.test(p.tin) && !p.trn.startsWith(p.tin)) warn(`${who}.tin.mismatch`, `${who}.tin`, `The ${who}'s TIN is not the start of its TRN. Check both numbers.`);
    const ep = endpointOf(p);
    if (!ep) err(`${who}.endpoint.missing`, `${who}.tin`, `The ${who} needs a Peppol address: give its TIN, or set endpoint.`, who === 'buyer' ? "For a buyer abroad without a UAE TIN, the official samples use endpoint { scheme: '0235', id: '9900000099' }." : undefined);
    if (seller && ep?.scheme === '0235' && !p.legalId) err('seller.legalId.missing', 'seller.legalId', "The seller's legal registration (for example the trade licence) is required.", undefined, 'ibr-150-ae');
    if (p.legalId) {
      const l = p.legalId, lp = `${who}.legalId`;
      const uae = endpointOf(p)?.scheme === '0235';
      if (uae && !l.type) err(`${who}.legalId.type.missing`, `${lp}.type`, `The type of the ${who}'s legal registration is required.`, `Use one of: ${Object.entries(LEGAL_ID_TYPES).map(([k, v]) => `${k} (${v})`).join(', ')}.`, seller ? 'ibr-181-ae' : 'ibr-180-ae');
      if (l.type && !(l.type in LEGAL_ID_TYPES)) err(`${who}.legalId.type`, `${lp}.type`, `"${l.type}" is not a legal registration type.`, `Use one of: ${Object.keys(LEGAL_ID_TYPES).join(', ')}.`, seller ? 'ibr-173-ae' : 'ibr-183-ae');
      if (!l.id?.trim()) err(`${who}.legalId.id`, `${lp}.id`, `The ${who}'s legal registration number is missing.`);
      if (uae && l.type === 'TL' && !l.authority) err(`${who}.legalId.authority`, `${lp}.authority`, `For a trade licence, the issuing authority is required.`, "For example 'Dubai Department of Economy and Tourism'.", seller ? 'ibr-172-ae' : 'ibr-101-ae');
      if (l.type === 'PAS' && !/^[A-Z]{2}$/.test(l.passportCountry || '')) err(`${who}.legalId.passportCountry`, `${lp}.passportCountry`, 'For a passport, the issuing country is required as a 2-letter code.', "For example 'IN' or 'GB'.", seller ? 'ibr-012-ae' : 'ibr-010-ae');
    }
    if (!p.address) err(`${who}.address.missing`, `${who}.address`, `The ${who}'s address is missing.`, undefined, seller ? 'ibr-143-ae' : 'ibr-144-ae');
    else address(p.address, `${who}.address`, seller ? 'ibr-143-ae' : 'ibr-144-ae');
  }
  function address(a: Address, path: string, rule?: string) {
    if (!a.street?.trim()) err('address.street.missing', `${path}.street`, `Address line 1 is missing (${path}).`, undefined, rule);
    if (!a.city?.trim()) err('address.city.missing', `${path}.city`, `The city is missing (${path}).`, undefined, rule);
    const country = (a.country || 'AE').toUpperCase();
    if (!/^[A-Z]{2}$/.test(country)) err('address.country.format', `${path}.country`, `"${a.country}" is not a 2-letter country code.`);
    if (!a.emirate) err('address.emirate.missing', `${path}.emirate`, country === 'AE' ? `The emirate is missing (${path}).` : `The state or region is missing (${path}).`, country === 'AE' ? `Use one of: ${Object.keys(EMIRATES).join(', ')}.` : undefined, rule);
    else if (country === 'AE' && !(a.emirate in EMIRATES)) err('address.emirate.unknown', `${path}.emirate`, `"${a.emirate}" is not an emirate code.`, `Use one of: ${Object.entries(EMIRATES).map(([k, v]) => `${k} (${v})`).join(', ')}.`, 'ibr-128-ae');
  }
  function vat(v: { category: string; rate?: number; exemptionCode?: string }, path: string, label: string, exemptRule: string) {
    const rate = rateOf(v as any);
    if (v.category === 'S' && rate !== 5) err('vat.rate.standard', `${path}.rate`, `${label}: the standard VAT rate in the UAE is 5%, not ${rate}%.`, undefined, 'ibr-190-ae');
    if (v.category === 'Z' && rate !== 0) err('vat.rate.zero', `${path}.rate`, `${label}: a zero-rated supply must have rate 0.`, undefined, 'ibr-120-ae');
    if (v.category === 'E' && !v.exemptionCode) err('vat.exemption.missing', `${path}.exemptionCode`, `${label} is exempt, so the exemption reason code is required.`, "For example 'DL8.46.2'.", exemptRule);
  }
  function allowanceCharge(a: AllowanceCharge, path: string, what: string, nRule: string, eRule: string) {
    if (!(a.amount > 0)) err(`${what}.amount`, `${path}.amount`, `The ${what} amount must be more than 0.`);
    if (!a.vat || !(a.vat.category in VAT_CATEGORIES)) { err(`${what}.vat`, `${path}.vat.category`, `The ${what} needs a VAT category.`, undefined, 'ibr-139-ae'); return; }
    if (a.vat.category === 'N') err(`${what}.vat.additional`, `${path}.vat.category`, `A document ${what} cannot use 'Standard rate additional VAT'.`, undefined, nRule);
    vat(a.vat, `${path}.vat`, `The ${what}`, eRule);
    if (!a.reason && !a.reasonCode) warn(`${what}.reason`, `${path}.reason`, `Say why the ${what} applies.`);
  }
}

const trnHint = 'A TRN has 15 digits, starts with 1 and ends with 03, for example 100234567800003.';
const endpointOf = (p?: Party) => p?.endpoint || (p?.tin ? { scheme: '0235', id: p.tin } : undefined);
