"""Writes the UAE e-invoice: Peppol PINT AE, UBL 2.1 XML (invoice or credit note)."""
import uuid as _uuid
from .calc import amt, calculate, num, rate_of
from .xmlio import XmlWriter

PINT_AE = {
    'customizationId': 'urn:peppol:pint:billing-1@ae-1',
    'profileId': 'urn:peppol:bis:billing',
    'ns': {'invoice': 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2', 'creditNote': 'urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2',
           'cac': 'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2', 'cbc': 'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2'},
}


def prepare(inv: dict) -> dict:
    """Fills in what the SDK decides itself (UUID, default type code) on a copy."""
    credit = inv.get('kind') == 'credit-note'
    return {**inv, 'uuid': inv.get('uuid') or str(_uuid.uuid4()), 'typeCode': inv.get('typeCode') or ('381' if credit else '380'),
            'currency': (inv.get('currency') or 'AED').upper()}


def to_pint_ae(inp: dict, computed: dict = None) -> str:
    inv = prepare(inp)
    c = computed or calculate(inv)
    cur = c['currency']
    credit = inv.get('kind') == 'credit-note'
    root = 'CreditNote' if credit else 'Invoice'
    w = XmlWriter()
    M = lambda name, x, currency=cur: w.el(name, amt(x), {'currencyID': currency})
    g = lambda d, *ks: _get(d, *ks)
    w.open(root, {'xmlns': PINT_AE['ns']['creditNote' if credit else 'invoice'], 'xmlns:cac': PINT_AE['ns']['cac'], 'xmlns:cbc': PINT_AE['ns']['cbc']})
    w.el('cbc:CustomizationID', PINT_AE['customizationId']).el('cbc:ProfileID', PINT_AE['profileId']).el('cbc:ProfileExecutionID', c['transactionType'])
    w.el('cbc:ID', inv['number']).el('cbc:UUID', inv['uuid']).el('cbc:IssueDate', inv['issueDate']).el('cbc:IssueTime', inv.get('issueTime'))
    if not credit:
        w.el('cbc:DueDate', inv.get('dueDate'))
    w.el('cbc:CreditNoteTypeCode' if credit else 'cbc:InvoiceTypeCode', inv['typeCode']).el('cbc:Note', inv.get('note'))
    w.el('cbc:DocumentCurrencyCode', cur)
    if cur != 'AED':
        w.el('cbc:TaxCurrencyCode', 'AED')
    w.el('cbc:BuyerReference', inv.get('buyerReference'))
    per = inv.get('period')
    w.group('cac:InvoicePeriod', lambda: w.el('cbc:StartDate', per['start']).el('cbc:EndDate', per['end']).el('cbc:DescriptionCode', per.get('frequency')), bool(per))
    cn = inv.get('creditNote') or {}
    if credit:
        w.group('cac:DiscrepancyResponse', lambda: w.el('cbc:ResponseCode', cn.get('reason')), bool(cn.get('reason')))
    w.group('cac:OrderReference', lambda: w.el('cbc:ID', inv.get('orderReference')), bool(inv.get('orderReference')))
    w.group('cac:BillingReference', lambda: w.group('cac:InvoiceDocumentReference', lambda: w.el('cbc:ID', cn['invoiceNumber']).el('cbc:IssueDate', cn.get('invoiceDate'))), bool(cn.get('invoiceNumber')))
    if cur != 'AED':
        w.group('cac:AdditionalDocumentReference', lambda: w.el('cbc:ID', 'AED').el('cbc:DocumentTypeCode', 'aedtotal-incl-vat').el('cbc:DocumentDescription', amt(c['aed']['totalInclVat'])))
    w.group('cac:AccountingSupplierParty', lambda: _party(w, inv['seller'], True))
    w.group('cac:AccountingCustomerParty', lambda: _party(w, inv['buyer'], False))
    fz, pr = inv.get('freeZoneBeneficiaryId'), inv.get('principalTrn')
    w.group('cac:BuyerCustomerParty', lambda: w.group('cac:Party', lambda: w.group('cac:PartyIdentification', lambda: w.el('cbc:ID', fz))), bool(fz))
    w.group('cac:SellerSupplierParty', lambda: w.group('cac:Party', lambda: w.group('cac:PartyIdentification', lambda: w.el('cbc:ID', pr))), bool(pr))
    d = inv.get('delivery') or {}
    def delivery():
        w.el('cbc:ActualDeliveryDate', d.get('date'))
        w.group('cac:DeliveryLocation', lambda: w.group('cac:Address', lambda: _address(w, d['address'])), bool(d.get('address')))
        w.group('cac:DeliveryParty', lambda: w.group('cac:PartyName', lambda: w.el('cbc:Name', d.get('partyName'))), bool(d.get('partyName')))
    w.group('cac:Delivery', delivery, bool(d.get('date') or d.get('address') or d.get('partyName')))
    w.group('cac:DeliveryTerms', lambda: w.el('cbc:ID', d.get('incoterms'), {'schemeID': 'Incoterms'}), bool(d.get('incoterms')))
    p = inv.get('payment') or {}
    def payment():
        w.el('cbc:PaymentMeansCode', p['means'])
        card = p.get('card')
        w.group('cac:CardAccount', lambda: w.el('cbc:PrimaryAccountNumberID', 'XXXXXXXXXXXX' + card['last4']).el('cbc:NetworkID', card.get('network') or 'NA').el('cbc:HolderName', card.get('holder')), bool(card))
        w.group('cac:PayeeFinancialAccount', lambda: w.el('cbc:ID', p['accountId']).el('cbc:Name', p.get('accountName')), bool(p.get('accountId')))
    w.group('cac:PaymentMeans', payment, bool(p.get('means')))
    w.group('cac:PaymentTerms', lambda: w.el('cbc:Note', p['terms']), bool(p.get('terms')))
    for a in inv.get('allowances') or []: _allowance_charge(w, a, False, cur)
    for a in inv.get('charges') or []: _allowance_charge(w, a, True, cur)
    if cur != 'AED':
        w.group('cac:TaxExchangeRate', lambda: w.el('cbc:SourceCurrencyCode', cur).el('cbc:TargetCurrencyCode', 'AED').el('cbc:CalculationRate', num(c['fx'])))
    def tax_total():
        M('cbc:TaxAmount', c['totals']['tax'])
        for b in c['breakdown']:
            def sub(b=b):
                M('cbc:TaxableAmount', b['taxable']); M('cbc:TaxAmount', b['tax'])
                _tax_category(w, 'cac:TaxCategory', {'category': b['category'], 'rate': b['rate']}, False)
            w.group('cac:TaxSubtotal', sub)
    w.group('cac:TaxTotal', tax_total)
    if cur != 'AED':
        w.group('cac:TaxTotal', lambda: M('cbc:TaxAmount', c['aed']['tax'], 'AED'))
    t = c['totals']
    def lmt():
        M('cbc:LineExtensionAmount', t['lineExtension']); M('cbc:TaxExclusiveAmount', t['taxExclusive']); M('cbc:TaxInclusiveAmount', t['taxInclusive'])
        if inv.get('allowances'): M('cbc:AllowanceTotalAmount', t['allowances'])
        if inv.get('charges'): M('cbc:ChargeTotalAmount', t['charges'])
        if t['prepaid']: M('cbc:PrepaidAmount', t['prepaid'])
        if t['rounding']: M('cbc:PayableRoundingAmount', t['rounding'])
        M('cbc:PayableAmount', t['payable'])
    w.group('cac:LegalMonetaryTotal', lmt)
    for l in c['lines']:
        ln = l['line']
        def line(l=l, ln=ln):
            w.el('cbc:ID', l['id'])
            w.el('cbc:CreditedQuantity' if credit else 'cbc:InvoicedQuantity', num(ln['quantity']), {'unitCode': ln.get('unit') or 'H87'})
            M('cbc:LineExtensionAmount', l['net'])
            if ln.get('discount'):
                w.group('cac:AllowanceCharge', lambda: (w.el('cbc:ChargeIndicator', 'false').el('cbc:AllowanceChargeReasonCode', '95').el('cbc:AllowanceChargeReason', ln.get('discountReason') or 'Discount'), M('cbc:Amount', ln['discount'])))
            if ln.get('charge'):
                w.group('cac:AllowanceCharge', lambda: (w.el('cbc:ChargeIndicator', 'true').el('cbc:AllowanceChargeReason', ln.get('chargeReason') or 'Charge'), M('cbc:Amount', ln['charge'])))
            def item():
                w.el('cbc:Description', ln.get('description') or ln['name']).el('cbc:Name', ln['name'])
                w.group('cac:SellersItemIdentification', lambda: w.el('cbc:ID', ln.get('sellerItemId')), bool(ln.get('sellerItemId')))
                sid = ln.get('standardItemId')
                w.group('cac:StandardItemIdentification', lambda: w.el('cbc:ID', sid['id'], {'schemeID': sid['scheme']}), bool(sid))
                w.group('cac:AdditionalItemIdentification', lambda: w.el('cbc:ID', ln.get('serviceCode'), {'schemeID': 'SAC'}), bool(ln.get('serviceCode')))
                w.group('cac:CommodityClassification', lambda: w.el('cbc:NatureCode', ln.get('reverseChargeType')).el('cbc:CommodityCode', ln.get('itemType')).el('cbc:ItemClassificationCode', ln.get('hsCode'), {'listID': 'HS'}),
                        bool(ln.get('itemType') or ln.get('hsCode') or ln.get('reverseChargeType')))
                _tax_category(w, 'cac:ClassifiedTaxCategory', ln['vat'], True)
            w.group('cac:Item', item)
            def price():
                M('cbc:PriceAmount', ln['price'])
                w.el('cbc:BaseQuantity', num(l['baseQuantity']), {'unitCode': ln.get('unit') or 'H87'})
                w.group('cac:AllowanceCharge', lambda: (w.el('cbc:ChargeIndicator', 'false'), M('cbc:Amount', l['priceDiscount']), M('cbc:BaseAmount', l['grossPrice'])))
            w.group('cac:Price', price)
            def ext():
                M('cbc:Amount', l['aedAmount'], 'AED')
                if l['aedVat'] is not None:
                    w.group('cac:TaxTotal', lambda: M('cbc:TaxAmount', l['aedVat'], 'AED'))
            w.group('cac:ItemPriceExtension', ext)
        w.group('cac:CreditNoteLine' if credit else 'cac:InvoiceLine', line)
    w.close(root)
    return str(w)


def _get(d, *ks):
    for k in ks:
        d = (d or {}).get(k)
    return d


def _party(w, p, seller):
    def body():
        ep = p.get('endpoint') or ({'scheme': '0235', 'id': p['tin']} if p.get('tin') else None)
        w.el('cbc:EndpointID', ep and ep['id'], {'schemeID': ep and ep['scheme']})
        w.group('cac:PartyName', lambda: w.el('cbc:Name', p.get('tradingName')), bool(p.get('tradingName')))
        w.group('cac:PostalAddress', lambda: _address(w, p['address']))
        w.group('cac:PartyTaxScheme', lambda: (w.el('cbc:CompanyID', p.get('trn')), w.group('cac:TaxScheme', lambda: w.el('cbc:ID', 'VAT'))), bool(p.get('trn')))
        w.group('cac:PartyTaxScheme', lambda: (w.el('cbc:CompanyID', p.get('tin')), w.group('cac:TaxScheme', lambda: w.el('cbc:ID', 'TAX'))), seller and not p.get('trn') and bool(p.get('tin')))
        def legal():
            w.el('cbc:RegistrationName', p['name'])
            l = p.get('legalId')
            if l:
                w.el('cbc:CompanyID', l['id'], {'schemeAgencyID': l.get('type'), 'schemeAgencyName': l.get('passportCountry') if l.get('type') == 'PAS' else l.get('authority')})
        w.group('cac:PartyLegalEntity', legal)
        ct = p.get('contact') or {}
        w.group('cac:Contact', lambda: w.el('cbc:Name', ct.get('name')).el('cbc:Telephone', ct.get('phone')).el('cbc:ElectronicMail', ct.get('email')), bool(ct.get('name') or ct.get('phone') or ct.get('email')))
    w.group('cac:Party', body)


def _address(w, a):
    w.el('cbc:StreetName', a.get('street')).el('cbc:AdditionalStreetName', a.get('street2')).el('cbc:CityName', a.get('city')).el('cbc:PostalZone', a.get('postalCode')).el('cbc:CountrySubentity', a.get('emirate'))
    w.group('cac:Country', lambda: w.el('cbc:IdentificationCode', (a.get('country') or 'AE').upper()))


def _tax_category(w, tag, v, with_exemption):
    rate = rate_of(v)
    def body():
        w.el('cbc:ID', v['category']).el('cbc:Percent', None if rate is None else num(rate))
        if with_exemption and v['category'] == 'E':
            w.el('cbc:TaxExemptionReasonCode', v.get('exemptionCode')).el('cbc:TaxExemptionReason', v.get('exemptionReason'))
        w.group('cac:TaxScheme', lambda: w.el('cbc:ID', 'VAT'))
    w.group(tag, body)


def _allowance_charge(w, a, charge, cur):
    def body():
        w.el('cbc:ChargeIndicator', 'true' if charge else 'false').el('cbc:AllowanceChargeReasonCode', a.get('reasonCode')).el('cbc:AllowanceChargeReason', a.get('reason'))
        w.el('cbc:Amount', amt(a['amount']), {'currencyID': cur})
        v, rate = a['vat'], rate_of(a['vat'])
        def cat():
            w.el('cbc:ID', v['category']).el('cbc:Percent', ('0' if v['category'] == 'E' else None) if rate is None else num(rate))
            if v['category'] == 'E':
                w.el('cbc:TaxExemptionReasonCode', v.get('exemptionCode')).el('cbc:TaxExemptionReason', v.get('exemptionReason'))
            w.group('cac:TaxScheme', lambda: w.el('cbc:ID', 'VAT'))
        w.group('cac:TaxCategory', cat)
    w.group('cac:AllowanceCharge', body)
