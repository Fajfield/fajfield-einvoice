"""Reads a PINT AE invoice or credit note back into the invoice model, and reports where the stated totals differ from a fresh calculation."""
import re
from .calc import calculate, r2
from .xmlio import find, find_all, local, parse_xml, text


def _n(s):
    if s is None or s == '':
        return None
    f = float(s)
    return int(f) if f.is_integer() else f


def _clean(d):
    return {k: v for k, v in d.items() if v is not None}


def _txt(n):
    return (n.text or '').strip() if n is not None else None


def from_pint_ae(xml) -> dict:
    """Returns {'invoice', 'stated', 'mismatches', 'customizationId'}."""
    doc = parse_xml(xml)
    root = local(doc.tag)
    if root not in ('Invoice', 'CreditNote'):
        raise ValueError(f'Not a UBL invoice or credit note (root element is <{root}>).')
    credit = root == 'CreditNote'
    flags = text(doc, 'ProfileExecutionID') or '00000000'
    keys = ['freeZone', 'deemedSupply', 'marginScheme', 'summary', 'continuous', 'disclosedAgent', 'eCommerce', 'exports']
    transaction = {k: True for i, k in enumerate(keys) if i < len(flags) and flags[i] == '1'}
    pm, period, dl = find(doc, 'PaymentMeans'), find(doc, 'InvoicePeriod'), find(doc, 'Delivery')
    billing = find(doc, 'BillingReference', 'InvoiceDocumentReference')

    def addr(a):
        if a is None:
            return None
        return _clean({'street': text(a, 'StreetName') or '', 'street2': text(a, 'AdditionalStreetName'), 'city': text(a, 'CityName') or '',
                       'postalCode': text(a, 'PostalZone'), 'emirate': text(a, 'CountrySubentity'), 'country': text(a, 'Country', 'IdentificationCode')})

    def party(p):
        ep = find(p, 'EndpointID')
        schemes = find_all(p, 'PartyTaxScheme')
        trn = next((s for s in schemes if text(s, 'TaxScheme', 'ID') == 'VAT'), None)
        tax = next((s for s in schemes if text(s, 'TaxScheme', 'ID') == 'TAX'), None)
        le = find(p, 'PartyLegalEntity')
        cid = find(le, 'CompanyID')
        ep_id = _txt(ep)
        ep_scheme = ep.get('schemeID') if ep is not None else None
        tin = text(tax, 'CompanyID') or (ep_id if ep_scheme == '0235' and re.match(r'^1\d{9}$', ep_id or '') else None)
        legal = None
        if cid is not None:
            ty = cid.get('schemeAgencyID')
            legal = _clean({'type': ty, 'id': _txt(cid), ('passportCountry' if ty == 'PAS' else 'authority'): cid.get('schemeAgencyName')})
        ct = find(p, 'Contact')
        return _clean({
            'name': text(le, 'RegistrationName') or text(p, 'PartyName', 'Name') or '',
            'tradingName': text(p, 'PartyName', 'Name'),
            'trn': text(trn, 'CompanyID'),
            'tin': tin,
            'endpoint': {'scheme': ep_scheme or '', 'id': ep_id} if ep_id and not (ep_scheme == '0235' and ep_id == tin) else None,
            'legalId': legal,
            'address': addr(find(p, 'PostalAddress')) or {'street': '', 'city': ''},
            'contact': _clean({'name': text(ct, 'Name'), 'phone': text(ct, 'Telephone'), 'email': text(ct, 'ElectronicMail')}) if ct is not None else None,
        })

    def vat_of(t):
        return _clean({'category': text(t, 'ID') or 'S', 'rate': _n(text(t, 'Percent')), 'exemptionCode': text(t, 'TaxExemptionReasonCode'), 'exemptionReason': text(t, 'TaxExemptionReason')})

    def line(l):
        item, price = find(l, 'Item'), find(l, 'Price')
        cc = find_all(item, 'CommodityClassification')
        pick = lambda name: next((v for v in (text(c, name) for c in cc) if v), None)
        hs = next((x for x in (find(c, 'ItemClassificationCode') for c in cc) if x is not None and x.get('listID') in ('HS', None)), None)
        qty = find(l, 'CreditedQuantity' if credit else 'InvoicedQuantity')
        acs = lambda charge: [a for a in find_all(l, 'AllowanceCharge') if text(a, 'ChargeIndicator') == ('true' if charge else 'false')]
        total = lambda xs: r2(sum(_n(text(a, 'Amount')) or 0 for a in xs))
        disc, chg = total(acs(False)), total(acs(True))
        reasons = lambda xs: '; '.join(r for r in (text(a, 'AllowanceChargeReason') for a in xs) if r) or None
        pac, sid = find(price, 'AllowanceCharge'), find(item, 'StandardItemIdentification', 'ID')
        sac = next((x for x in (find(a, 'ID') for a in find_all(item, 'AdditionalItemIdentification')) if x is not None and x.get('schemeID') == 'SAC'), None)
        q = _n(_txt(qty))
        p = _n(text(price, 'PriceAmount'))
        return _clean({
            'id': text(l, 'ID'), 'name': text(item, 'Name') or '', 'description': text(item, 'Description'),
            'quantity': 0 if q is None else q, 'unit': qty.get('unitCode') if qty is not None else None,
            'price': 0 if p is None else p, 'baseQuantity': _n(text(price, 'BaseQuantity')), 'grossPrice': _n(text(pac, 'BaseAmount')),
            'discount': _int(disc) or None, 'discountReason': reasons(acs(False)) if disc else None,
            'charge': _int(chg) or None, 'chargeReason': reasons(acs(True)) if chg else None,
            'vat': vat_of(find(item, 'ClassifiedTaxCategory')), 'itemType': pick('CommodityCode'),
            'hsCode': _txt(hs), 'serviceCode': _txt(sac), 'reverseChargeType': pick('NatureCode'),
            'sellerItemId': text(item, 'SellersItemIdentification', 'ID'),
            'standardItemId': {'scheme': sid.get('schemeID') or '', 'id': _txt(sid)} if sid is not None else None,
        })

    def ac(charge):
        xs = [_clean({'amount': _n(text(a, 'Amount')) or 0, 'reason': text(a, 'AllowanceChargeReason'), 'reasonCode': text(a, 'AllowanceChargeReasonCode'), 'vat': vat_of(find(a, 'TaxCategory'))})
              for a in find_all(doc, 'AllowanceCharge') if text(a, 'ChargeIndicator') == ('true' if charge else 'false')]
        return xs or None

    inv = _clean({
        'kind': 'credit-note' if credit else 'invoice',
        'number': text(doc, 'ID') or '', 'uuid': text(doc, 'UUID'), 'issueDate': text(doc, 'IssueDate') or '', 'issueTime': text(doc, 'IssueTime'),
        'dueDate': text(doc, 'DueDate') or text(pm, 'PaymentDueDate'),
        'typeCode': text(doc, 'CreditNoteTypeCode' if credit else 'InvoiceTypeCode'),
        'currency': text(doc, 'DocumentCurrencyCode'), 'exchangeRate': _n(text(doc, 'TaxExchangeRate', 'CalculationRate')),
        'transaction': transaction or None,
        'freeZoneBeneficiaryId': text(doc, 'BuyerCustomerParty', 'Party', 'PartyIdentification', 'ID'),
        'principalTrn': text(doc, 'SellerSupplierParty', 'Party', 'PartyIdentification', 'ID'),
        'period': _clean({'start': text(period, 'StartDate') or '', 'end': text(period, 'EndDate') or '', 'frequency': text(period, 'DescriptionCode')}) if period is not None else None,
        'seller': party(find(doc, 'AccountingSupplierParty', 'Party')),
        'buyer': party(find(doc, 'AccountingCustomerParty', 'Party')),
        'delivery': _clean({'date': text(dl, 'ActualDeliveryDate'), 'address': addr(find(dl, 'DeliveryLocation', 'Address')), 'partyName': text(dl, 'DeliveryParty', 'PartyName', 'Name'),
                            'incoterms': text(doc, 'DeliveryTerms', 'ID')}) if dl is not None or find(doc, 'DeliveryTerms') is not None else None,
        'payment': _clean({'means': text(pm, 'PaymentMeansCode') or '', 'accountId': text(pm, 'PayeeFinancialAccount', 'ID'), 'accountName': text(pm, 'PayeeFinancialAccount', 'Name'),
                           'terms': text(doc, 'PaymentTerms', 'Note')}) if pm is not None else None,
        'note': text(doc, 'Note'), 'buyerReference': text(doc, 'BuyerReference'), 'orderReference': text(doc, 'OrderReference', 'ID'),
        'creditNote': _clean({'reason': text(doc, 'DiscrepancyResponse', 'ResponseCode'), 'invoiceNumber': text(billing, 'ID') or '', 'invoiceDate': text(billing, 'IssueDate')}) if credit or billing is not None else None,
        'lines': [line(l) for l in find_all(doc, 'CreditNoteLine' if credit else 'InvoiceLine')],
        'allowances': ac(False), 'charges': ac(True),
        'prepaid': _n(text(doc, 'LegalMonetaryTotal', 'PrepaidAmount')), 'rounding': _n(text(doc, 'LegalMonetaryTotal', 'PayableRoundingAmount')),
    })
    lmt = find(doc, 'LegalMonetaryTotal')
    want = inv.get('currency') or 'AED'
    doc_tax = next((t for t in find_all(doc, 'TaxTotal') if ((find(t, 'TaxAmount').get('currencyID') if find(t, 'TaxAmount') is not None else None) or inv.get('currency')) == want), None)
    stated = _clean({'lineExtension': _n(text(lmt, 'LineExtensionAmount')), 'taxExclusive': _n(text(lmt, 'TaxExclusiveAmount')), 'tax': _n(text(doc_tax, 'TaxAmount')),
                     'taxInclusive': _n(text(lmt, 'TaxInclusiveAmount')), 'payable': _n(text(lmt, 'PayableAmount'))})
    mismatches = []
    try:
        c = calculate(inv)['totals']
        for k, v in stated.items():
            if abs(r2(v) - c[k]) > 0.01:
                mismatches.append(f'{k}: the file says {v:g}, the lines add up to {c[k]:g}')
    except Exception as e:  # noqa: BLE001
        mismatches.append(f'Could not recalculate: {e}')
    out = {'invoice': inv, 'stated': stated, 'mismatches': mismatches}
    cz = text(doc, 'CustomizationID')
    if cz is not None:
        out['customizationId'] = cz
    return out


def _int(x):
    return int(x) if isinstance(x, float) and x.is_integer() else x
