// Writes the UAE e-invoice: Peppol PINT AE, UBL 2.1 XML (invoice or credit note).
// Element order follows the UBL 2.1 schema; content follows the PINT AE specification and its official samples.
import { amt, calculate, num, rateOf, type Calc } from './calc.js';
import type { Address, AllowanceCharge, Invoice, Party, Vat } from './model.js';
import { XmlWriter } from './xml.js';

export const PINT_AE = {
  customizationId: 'urn:peppol:pint:billing-1@ae-1',
  profileId: 'urn:peppol:bis:billing',
  ns: {
    invoice: 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2',
    creditNote: 'urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2',
    cac: 'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2',
    cbc: 'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2',
  },
} as const;

const uuid4 = () => (globalThis.crypto?.randomUUID ? globalThis.crypto.randomUUID() : 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => { const r = (Math.random() * 16) | 0; return (c === 'x' ? r : (r & 3) | 8).toString(16); }));

/** Fills in what the SDK can decide on its own (UUID, default type code), without changing the caller's object. */
export function prepare(inv: Invoice): Invoice {
  const credit = inv.kind === 'credit-note';
  return { ...inv, uuid: inv.uuid || uuid4(), typeCode: inv.typeCode || (credit ? '381' : '380'), currency: (inv.currency || 'AED').toUpperCase() };
}

/** Builds the PINT AE XML. Use `validate()` first; this function writes what it is given. */
export function toPintAE(input: Invoice, computed?: Calc): string {
  const inv = prepare(input), c = computed ?? calculate(inv), cur = c.currency;
  const credit = inv.kind === 'credit-note', root = credit ? 'CreditNote' : 'Invoice', lineTag = credit ? 'cac:CreditNoteLine' : 'cac:InvoiceLine';
  const money = (x: number, currency = cur) => ({ v: amt(x), a: { currencyID: currency } });
  const w = new XmlWriter();
  const M = (name: string, x: number, currency = cur) => { const m = money(x, currency); w.el(name, m.v, m.a); };
  w.open(root, { xmlns: credit ? PINT_AE.ns.creditNote : PINT_AE.ns.invoice, 'xmlns:cac': PINT_AE.ns.cac, 'xmlns:cbc': PINT_AE.ns.cbc });
  w.el('cbc:CustomizationID', PINT_AE.customizationId).el('cbc:ProfileID', PINT_AE.profileId).el('cbc:ProfileExecutionID', c.transactionType);
  w.el('cbc:ID', inv.number).el('cbc:UUID', inv.uuid).el('cbc:IssueDate', inv.issueDate).el('cbc:IssueTime', inv.issueTime);
  if (!credit) w.el('cbc:DueDate', inv.dueDate);
  w.el(credit ? 'cbc:CreditNoteTypeCode' : 'cbc:InvoiceTypeCode', inv.typeCode).el('cbc:Note', inv.note);
  w.el('cbc:DocumentCurrencyCode', cur);
  if (cur !== 'AED') w.el('cbc:TaxCurrencyCode', 'AED');
  w.el('cbc:BuyerReference', inv.buyerReference);
  w.group('cac:InvoicePeriod', () => { w.el('cbc:StartDate', inv.period!.start).el('cbc:EndDate', inv.period!.end).el('cbc:DescriptionCode', inv.period!.frequency); }, !!inv.period);
  if (credit) w.group('cac:DiscrepancyResponse', () => w.el('cbc:ResponseCode', inv.creditNote?.reason), !!inv.creditNote?.reason);
  w.group('cac:OrderReference', () => w.el('cbc:ID', inv.orderReference), !!inv.orderReference);
  w.group('cac:BillingReference', () => w.group('cac:InvoiceDocumentReference', () => { w.el('cbc:ID', inv.creditNote!.invoiceNumber).el('cbc:IssueDate', inv.creditNote!.invoiceDate); }), !!inv.creditNote?.invoiceNumber);
  if (cur !== 'AED') w.group('cac:AdditionalDocumentReference', () => { w.el('cbc:ID', 'AED').el('cbc:DocumentTypeCode', 'aedtotal-incl-vat').el('cbc:DocumentDescription', amt(c.aed.totalInclVat)); });
  w.group('cac:AccountingSupplierParty', () => party(w, inv.seller, true));
  w.group('cac:AccountingCustomerParty', () => party(w, inv.buyer, false));
  w.group('cac:BuyerCustomerParty', () => w.group('cac:Party', () => w.group('cac:PartyIdentification', () => w.el('cbc:ID', inv.freeZoneBeneficiaryId))), !!inv.freeZoneBeneficiaryId);
  w.group('cac:SellerSupplierParty', () => w.group('cac:Party', () => w.group('cac:PartyIdentification', () => w.el('cbc:ID', inv.principalTrn))), !!inv.principalTrn);
  const d = inv.delivery;
  w.group('cac:Delivery', () => {
    w.el('cbc:ActualDeliveryDate', d!.date);
    w.group('cac:DeliveryLocation', () => w.group('cac:Address', () => address(w, d!.address!)), !!d!.address);
    w.group('cac:DeliveryParty', () => w.group('cac:PartyName', () => w.el('cbc:Name', d!.partyName)), !!d!.partyName);
  }, !!(d && (d.date || d.address || d.partyName)));
  w.group('cac:DeliveryTerms', () => w.el('cbc:ID', d!.incoterms, { schemeID: 'Incoterms' }), !!d?.incoterms);
  const p = inv.payment;
  w.group('cac:PaymentMeans', () => {
    w.el('cbc:PaymentMeansCode', p!.means);
    w.group('cac:CardAccount', () => { w.el('cbc:PrimaryAccountNumberID', 'XXXXXXXXXXXX' + p!.card!.last4).el('cbc:NetworkID', p!.card!.network || 'NA').el('cbc:HolderName', p!.card!.holder); }, !!p!.card);
    w.group('cac:PayeeFinancialAccount', () => { w.el('cbc:ID', p!.accountId).el('cbc:Name', p!.accountName); }, !!p!.accountId);
  }, !!p?.means);
  w.group('cac:PaymentTerms', () => w.el('cbc:Note', p!.terms), !!p?.terms);
  for (const a of inv.allowances || []) allowanceCharge(w, a, false, cur);
  for (const a of inv.charges || []) allowanceCharge(w, a, true, cur);
  if (cur !== 'AED') w.group('cac:TaxExchangeRate', () => { w.el('cbc:SourceCurrencyCode', cur).el('cbc:TargetCurrencyCode', 'AED').el('cbc:CalculationRate', num(c.fx)); });
  w.group('cac:TaxTotal', () => {
    M('cbc:TaxAmount', c.totals.tax);
    for (const b of c.breakdown) w.group('cac:TaxSubtotal', () => {
      M('cbc:TaxableAmount', b.taxable); M('cbc:TaxAmount', b.tax);
      taxCategory(w, 'cac:TaxCategory', { category: b.category, rate: b.rate }, false);
    });
  });
  if (cur !== 'AED') w.group('cac:TaxTotal', () => M('cbc:TaxAmount', c.aed.tax, 'AED'));
  w.group('cac:LegalMonetaryTotal', () => {
    M('cbc:LineExtensionAmount', c.totals.lineExtension); M('cbc:TaxExclusiveAmount', c.totals.taxExclusive); M('cbc:TaxInclusiveAmount', c.totals.taxInclusive);
    if (inv.allowances?.length) M('cbc:AllowanceTotalAmount', c.totals.allowances);
    if (inv.charges?.length) M('cbc:ChargeTotalAmount', c.totals.charges);
    if (c.totals.prepaid) M('cbc:PrepaidAmount', c.totals.prepaid);
    if (c.totals.rounding) M('cbc:PayableRoundingAmount', c.totals.rounding);
    M('cbc:PayableAmount', c.totals.payable);
  });
  for (const l of c.lines) {
    const ln = l.line;
    w.group(lineTag, () => {
      w.el('cbc:ID', l.id);
      w.el(credit ? 'cbc:CreditedQuantity' : 'cbc:InvoicedQuantity', num(ln.quantity), { unitCode: ln.unit || 'H87' });
      M('cbc:LineExtensionAmount', l.net);
      if (ln.discount) w.group('cac:AllowanceCharge', () => { w.el('cbc:ChargeIndicator', 'false').el('cbc:AllowanceChargeReasonCode', '95').el('cbc:AllowanceChargeReason', ln.discountReason || 'Discount'); M('cbc:Amount', ln.discount!); });
      if (ln.charge) w.group('cac:AllowanceCharge', () => { w.el('cbc:ChargeIndicator', 'true').el('cbc:AllowanceChargeReason', ln.chargeReason || 'Charge'); M('cbc:Amount', ln.charge!); });
      w.group('cac:Item', () => {
        w.el('cbc:Description', ln.description || ln.name).el('cbc:Name', ln.name);
        w.group('cac:SellersItemIdentification', () => w.el('cbc:ID', ln.sellerItemId), !!ln.sellerItemId);
        w.group('cac:StandardItemIdentification', () => w.el('cbc:ID', ln.standardItemId!.id, { schemeID: ln.standardItemId!.scheme }), !!ln.standardItemId);
        w.group('cac:AdditionalItemIdentification', () => w.el('cbc:ID', ln.serviceCode, { schemeID: 'SAC' }), !!ln.serviceCode);
        w.group('cac:CommodityClassification', () => {
          w.el('cbc:NatureCode', ln.reverseChargeType).el('cbc:CommodityCode', ln.itemType);
          w.el('cbc:ItemClassificationCode', ln.hsCode, { listID: 'HS' });
        }, !!(ln.itemType || ln.hsCode || ln.reverseChargeType));
        taxCategory(w, 'cac:ClassifiedTaxCategory', ln.vat, true);
      });
      w.group('cac:Price', () => {
        M('cbc:PriceAmount', ln.price);
        w.el('cbc:BaseQuantity', num(l.baseQuantity), { unitCode: ln.unit || 'H87' });
        w.group('cac:AllowanceCharge', () => { w.el('cbc:ChargeIndicator', 'false'); M('cbc:Amount', l.priceDiscount); M('cbc:BaseAmount', l.grossPrice); });
      });
      w.group('cac:ItemPriceExtension', () => {
        M('cbc:Amount', l.aedAmount, 'AED');
        if (l.aedVat != null) w.group('cac:TaxTotal', () => M('cbc:TaxAmount', l.aedVat!, 'AED'));
      });
    });
  }
  w.close(root);
  return w.toString();
}

function party(w: XmlWriter, p: Party, seller: boolean) {
  w.group('cac:Party', () => {
    const ep = p.endpoint || (p.tin ? { scheme: '0235', id: p.tin } : undefined);
    w.el('cbc:EndpointID', ep?.id, { schemeID: ep?.scheme });
    w.group('cac:PartyName', () => w.el('cbc:Name', p.tradingName), !!p.tradingName);
    w.group('cac:PostalAddress', () => address(w, p.address));
    w.group('cac:PartyTaxScheme', () => { w.el('cbc:CompanyID', p.trn); w.group('cac:TaxScheme', () => w.el('cbc:ID', 'VAT')); }, !!p.trn);
    // The seller's TIN as a tax registration identifier is only needed when there is no TRN.
    w.group('cac:PartyTaxScheme', () => { w.el('cbc:CompanyID', p.tin); w.group('cac:TaxScheme', () => w.el('cbc:ID', 'TAX')); }, seller && !p.trn && !!p.tin);
    w.group('cac:PartyLegalEntity', () => {
      w.el('cbc:RegistrationName', p.name);
      const l = p.legalId;
      if (l) w.el('cbc:CompanyID', l.id, { schemeAgencyID: l.type, schemeAgencyName: l.type === 'PAS' ? l.passportCountry : l.authority });
    });
    w.group('cac:Contact', () => { w.el('cbc:Name', p.contact!.name).el('cbc:Telephone', p.contact!.phone).el('cbc:ElectronicMail', p.contact!.email); }, !!(p.contact && (p.contact.name || p.contact.phone || p.contact.email)));
  });
}

function address(w: XmlWriter, a: Address) {
  w.el('cbc:StreetName', a.street).el('cbc:AdditionalStreetName', a.street2).el('cbc:CityName', a.city).el('cbc:PostalZone', a.postalCode).el('cbc:CountrySubentity', a.emirate);
  w.group('cac:Country', () => w.el('cbc:IdentificationCode', (a.country || 'AE').toUpperCase()));
}

function taxCategory(w: XmlWriter, tag: string, v: Vat, withExemption: boolean) {
  const rate = rateOf(v);
  w.group(tag, () => {
    w.el('cbc:ID', v.category).el('cbc:Percent', rate == null ? undefined : num(rate));
    if (withExemption && v.category === 'E') w.el('cbc:TaxExemptionReasonCode', v.exemptionCode).el('cbc:TaxExemptionReason', v.exemptionReason);
    w.group('cac:TaxScheme', () => w.el('cbc:ID', 'VAT'));
  });
}

function allowanceCharge(w: XmlWriter, a: AllowanceCharge, charge: boolean, cur: string) {
  w.group('cac:AllowanceCharge', () => {
    w.el('cbc:ChargeIndicator', charge ? 'true' : 'false').el('cbc:AllowanceChargeReasonCode', a.reasonCode).el('cbc:AllowanceChargeReason', a.reason);
    w.el('cbc:Amount', amt(a.amount), { currencyID: cur });
    const rate = rateOf(a.vat);
    w.group('cac:TaxCategory', () => {
      w.el('cbc:ID', a.vat.category).el('cbc:Percent', rate == null ? (a.vat.category === 'E' ? '0' : undefined) : num(rate));
      if (a.vat.category === 'E') w.el('cbc:TaxExemptionReasonCode', a.vat.exemptionCode).el('cbc:TaxExemptionReason', a.vat.exemptionReason);
      w.group('cac:TaxScheme', () => w.el('cbc:ID', 'VAT'));
    });
  });
}
