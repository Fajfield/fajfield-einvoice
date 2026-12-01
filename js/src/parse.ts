// Reads a PINT AE invoice or credit note (for example one received from a supplier) back into the invoice model,
// and reports where the stated totals differ from a fresh calculation.
import { calculate, r2 } from './calc.js';
import type { Address, AllowanceCharge, Invoice, Line, Party, Vat, VatCategory } from './model.js';
import { find, findAll, parseXml, text, type XNode } from './xml.js';

export type Parsed = {
  invoice: Invoice;
  /** Totals exactly as written in the file. */
  stated: { lineExtension?: number; taxExclusive?: number; tax?: number; taxInclusive?: number; payable?: number };
  /** Differences between the stated totals and the SDK's calculation, in plain words. Empty when they agree. */
  mismatches: string[];
  customizationId?: string;
};

const n = (s?: string) => (s == null || s === '' ? undefined : Number(s));

export function fromPintAE(xml: string): Parsed {
  const doc = parseXml(xml);
  if (doc.name !== 'Invoice' && doc.name !== 'CreditNote') throw new Error(`Not a UBL invoice or credit note (root element is <${doc.name}>).`);
  const credit = doc.name === 'CreditNote';
  const flags = text(doc, 'ProfileExecutionID') || '00000000';
  const f = (i: number) => flags[i] === '1';
  const lineTag = credit ? 'CreditNoteLine' : 'InvoiceLine';
  const pm = find(doc, 'PaymentMeans'), period = find(doc, 'InvoicePeriod'), del = find(doc, 'Delivery'), billing = find(doc, 'BillingReference', 'InvoiceDocumentReference');
  const transaction = { freeZone: f(0), deemedSupply: f(1), marginScheme: f(2), summary: f(3), continuous: f(4), disclosedAgent: f(5), eCommerce: f(6), exports: f(7) };
  const inv: Invoice = clean({
    kind: credit ? 'credit-note' : 'invoice',
    number: text(doc, 'ID') || '',
    uuid: text(doc, 'UUID'),
    issueDate: text(doc, 'IssueDate') || '',
    issueTime: text(doc, 'IssueTime'),
    dueDate: text(doc, 'DueDate') || text(pm, 'PaymentDueDate'),
    typeCode: (text(doc, credit ? 'CreditNoteTypeCode' : 'InvoiceTypeCode') as Invoice['typeCode']),
    currency: text(doc, 'DocumentCurrencyCode'),
    exchangeRate: n(text(doc, 'TaxExchangeRate', 'CalculationRate')),
    transaction: Object.values(transaction).some(Boolean) ? Object.fromEntries(Object.entries(transaction).filter(([, v]) => v)) : undefined,
    freeZoneBeneficiaryId: text(doc, 'BuyerCustomerParty', 'Party', 'PartyIdentification', 'ID'),
    principalTrn: text(doc, 'SellerSupplierParty', 'Party', 'PartyIdentification', 'ID'),
    period: period ? clean({ start: text(period, 'StartDate') || '', end: text(period, 'EndDate') || '', frequency: text(period, 'DescriptionCode') as any }) : undefined,
    seller: party(find(doc, 'AccountingSupplierParty', 'Party')),
    buyer: party(find(doc, 'AccountingCustomerParty', 'Party')),
    delivery: del || find(doc, 'DeliveryTerms') ? clean({ date: text(del, 'ActualDeliveryDate'), address: addr(find(del, 'DeliveryLocation', 'Address')), partyName: text(del, 'DeliveryParty', 'PartyName', 'Name'), incoterms: text(doc, 'DeliveryTerms', 'ID') }) : undefined,
    payment: pm ? clean({ means: text(pm, 'PaymentMeansCode') || '', accountId: text(pm, 'PayeeFinancialAccount', 'ID'), accountName: text(pm, 'PayeeFinancialAccount', 'Name'), terms: text(doc, 'PaymentTerms', 'Note') }) : undefined,
    note: text(doc, 'Note'),
    buyerReference: text(doc, 'BuyerReference'),
    orderReference: text(doc, 'OrderReference', 'ID'),
    creditNote: credit || billing ? clean({ reason: text(doc, 'DiscrepancyResponse', 'ResponseCode') as any, invoiceNumber: text(billing, 'ID') || '', invoiceDate: text(billing, 'IssueDate') }) : undefined,
    lines: findAll(doc, lineTag).map(line),
    allowances: ac(doc, false),
    charges: ac(doc, true),
    prepaid: n(text(doc, 'LegalMonetaryTotal', 'PrepaidAmount')),
    rounding: n(text(doc, 'LegalMonetaryTotal', 'PayableRoundingAmount')),
  });
  const lmt = find(doc, 'LegalMonetaryTotal');
  const docTax = findAll(doc, 'TaxTotal').find((t) => (find(t, 'TaxAmount')?.attrs.currencyID || inv.currency) === (inv.currency || 'AED'));
  const stated = clean({ lineExtension: n(text(lmt, 'LineExtensionAmount')), taxExclusive: n(text(lmt, 'TaxExclusiveAmount')), tax: n(text(docTax, 'TaxAmount')), taxInclusive: n(text(lmt, 'TaxInclusiveAmount')), payable: n(text(lmt, 'PayableAmount')) });
  const mismatches: string[] = [];
  try {
    const c = calculate(inv).totals as Record<string, number>;
    for (const [k, v] of Object.entries(stated)) if (v != null && Math.abs(r2(v) - c[k]) > 0.01) mismatches.push(`${k}: the file says ${v}, the lines add up to ${c[k]}`);
  } catch (e) { mismatches.push(`Could not recalculate: ${(e as Error).message}`); }
  return { invoice: inv, stated, mismatches, customizationId: text(doc, 'CustomizationID') };

  function party(p?: XNode): Party {
    const ep = find(p, 'EndpointID'), schemes = findAll(p, 'PartyTaxScheme');
    const trn = schemes.find((s) => text(s, 'TaxScheme', 'ID') === 'VAT');
    const tax = schemes.find((s) => text(s, 'TaxScheme', 'ID') === 'TAX');
    const le = find(p, 'PartyLegalEntity'), cid = find(le, 'CompanyID');
    const epId = ep?.text.trim(), epScheme = ep?.attrs.schemeID;
    const tin = text(tax, 'CompanyID') || (epScheme === '0235' && /^1\d{9}$/.test(epId || '') ? epId : undefined);
    const ty = cid?.attrs.schemeAgencyID as any;
    return clean({
      name: text(le, 'RegistrationName') || text(p, 'PartyName', 'Name') || '',
      tradingName: text(p, 'PartyName', 'Name'),
      trn: text(trn, 'CompanyID'),
      tin,
      endpoint: epId && !(epScheme === '0235' && epId === tin) ? { scheme: epScheme || '', id: epId } : undefined,
      legalId: cid ? clean({ type: ty, id: cid.text.trim(), ...(ty === 'PAS' ? { passportCountry: cid.attrs.schemeAgencyName } : { authority: cid.attrs.schemeAgencyName }) }) : undefined,
      address: addr(find(p, 'PostalAddress')) || { street: '', city: '' },
      contact: find(p, 'Contact') ? clean({ name: text(p, 'Contact', 'Name'), phone: text(p, 'Contact', 'Telephone'), email: text(p, 'Contact', 'ElectronicMail') }) : undefined,
    });
  }
  function addr(a?: XNode): Address | undefined {
    if (!a) return undefined;
    return clean({ street: text(a, 'StreetName') || '', street2: text(a, 'AdditionalStreetName'), city: text(a, 'CityName') || '', postalCode: text(a, 'PostalZone'), emirate: text(a, 'CountrySubentity'), country: text(a, 'Country', 'IdentificationCode') });
  }
  function vatOf(t?: XNode): Vat {
    return clean({ category: (text(t, 'ID') || 'S') as VatCategory, rate: n(text(t, 'Percent')), exemptionCode: text(t, 'TaxExemptionReasonCode'), exemptionReason: text(t, 'TaxExemptionReason') });
  }
  function line(l: XNode): Line {
    const item = find(l, 'Item'), price = find(l, 'Price'), cc = findAll(item, 'CommodityClassification');
    const pick = (name: string) => cc.map((c) => text(c, name)).find(Boolean);
    const hs = cc.map((c) => find(c, 'ItemClassificationCode')).find((x) => x && (x.attrs.listID === 'HS' || !x.attrs.listID));
    const qty = find(l, credit ? 'CreditedQuantity' : 'InvoicedQuantity');
    const acs = (charge: boolean) => findAll(l, 'AllowanceCharge').filter((a) => text(a, 'ChargeIndicator') === String(charge));
    const total = (xs: XNode[]) => r2(xs.reduce((s, a) => s + (n(text(a, 'Amount')) || 0), 0));
    const disc = total(acs(false)), chg = total(acs(true));
    const pac = find(price, 'AllowanceCharge'), sid = find(item, 'StandardItemIdentification', 'ID');
    return clean({
      id: text(l, 'ID'),
      name: text(item, 'Name') || '',
      description: text(item, 'Description'),
      quantity: n(qty?.text) ?? 0,
      unit: qty?.attrs.unitCode,
      price: n(text(price, 'PriceAmount')) ?? 0,
      baseQuantity: n(text(price, 'BaseQuantity')),
      grossPrice: n(text(pac, 'BaseAmount')),
      discount: disc || undefined,
      discountReason: disc ? acs(false).map((a) => text(a, 'AllowanceChargeReason')).filter(Boolean).join('; ') || undefined : undefined,
      charge: chg || undefined,
      chargeReason: chg ? acs(true).map((a) => text(a, 'AllowanceChargeReason')).filter(Boolean).join('; ') || undefined : undefined,
      vat: vatOf(find(item, 'ClassifiedTaxCategory')),
      itemType: pick('CommodityCode') as Line['itemType'],
      hsCode: hs?.text.trim(),
      serviceCode: findAll(item, 'AdditionalItemIdentification').map((x) => find(x, 'ID')).find((x) => x?.attrs.schemeID === 'SAC')?.text.trim(),
      reverseChargeType: pick('NatureCode'),
      sellerItemId: text(item, 'SellersItemIdentification', 'ID'),
      standardItemId: sid ? { scheme: sid.attrs.schemeID || '', id: sid.text.trim() } : undefined,
    });
  }
  function ac(d: XNode, charge: boolean): AllowanceCharge[] | undefined {
    const xs = findAll(d, 'AllowanceCharge').filter((a) => text(a, 'ChargeIndicator') === String(charge)).map((a) => clean({ amount: n(text(a, 'Amount')) || 0, reason: text(a, 'AllowanceChargeReason'), reasonCode: text(a, 'AllowanceChargeReasonCode'), vat: vatOf(find(a, 'TaxCategory')) }));
    return xs.length ? xs : undefined;
  }
}

/** Removes undefined values so parsed objects stay tidy. */
function clean<T extends object>(o: T): T {
  for (const k of Object.keys(o) as (keyof T)[]) if (o[k] === undefined) delete o[k];
  return o;
}
