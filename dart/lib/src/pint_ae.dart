import 'dart:math';

import 'calc.dart';
import 'util.dart';
import 'xml.dart';

/// Peppol PINT AE identifiers.
class PintAE {
  static const customizationId = 'urn:peppol:pint:billing-1@ae-1';
  static const profileId = 'urn:peppol:bis:billing';
  static const nsInvoice = 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2';
  static const nsCreditNote = 'urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2';
  static const nsCac = 'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2';
  static const nsCbc = 'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2';
}

String _uuid() {
  final r = Random.secure();
  final b = List<int>.generate(16, (_) => r.nextInt(256));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  final h = b.map((x) => x.toRadixString(16).padLeft(2, '0')).join();
  return '${h.substring(0, 8)}-${h.substring(8, 12)}-${h.substring(12, 16)}-${h.substring(16, 20)}-${h.substring(20)}';
}

/// A copy with what the SDK decides itself filled in: UUID, default type code, upper-case currency.
Map<String, dynamic> prepare(Map inv) {
  final credit = inv['kind'] == 'credit-note';
  final c = deepCopy(inv) as Map<String, dynamic>;
  c['uuid'] = str(inv['uuid']) ?? _uuid();
  c['typeCode'] = str(inv['typeCode']) ?? (credit ? '381' : '380');
  c['currency'] = (str(inv['currency']) ?? 'AED').toUpperCase();
  return c;
}

/// Writes the UAE e-invoice: Peppol PINT AE, UBL 2.1 XML (invoice or credit note).
String toPintAE(Map input, [Map<String, dynamic>? computed]) {
  final inv = prepare(input);
  final c = computed ?? calculate(inv);
  final String cur = c['currency'];
  final credit = inv['kind'] == 'credit-note';
  final root = credit ? 'CreditNote' : 'Invoice';
  final w = XmlOut();
  void m(String name, num x, [String? currency]) => w.el(name, amt(x), {'currencyID': currency ?? cur});
  final aed = obj(c['aed']), t = obj(c['totals']);
  w.open(root, {'xmlns': credit ? PintAE.nsCreditNote : PintAE.nsInvoice, 'xmlns:cac': PintAE.nsCac, 'xmlns:cbc': PintAE.nsCbc});
  w.el('cbc:CustomizationID', PintAE.customizationId).el('cbc:ProfileID', PintAE.profileId).el('cbc:ProfileExecutionID', c['transactionType']);
  w.el('cbc:ID', inv['number']).el('cbc:UUID', inv['uuid']).el('cbc:IssueDate', inv['issueDate']).el('cbc:IssueTime', inv['issueTime']);
  if (!credit) w.el('cbc:DueDate', inv['dueDate']);
  w.el(credit ? 'cbc:CreditNoteTypeCode' : 'cbc:InvoiceTypeCode', inv['typeCode']).el('cbc:Note', inv['note']);
  w.el('cbc:DocumentCurrencyCode', cur);
  if (cur != 'AED') w.el('cbc:TaxCurrencyCode', 'AED');
  w.el('cbc:BuyerReference', inv['buyerReference']);
  final per = inv['period'];
  w.group('cac:InvoicePeriod', () => w.el('cbc:StartDate', at(per, 'start')).el('cbc:EndDate', at(per, 'end')).el('cbc:DescriptionCode', at(per, 'frequency')), truthy(per));
  final cn = obj(inv['creditNote']);
  if (credit) w.group('cac:DiscrepancyResponse', () => w.el('cbc:ResponseCode', cn['reason']), truthy(cn['reason']));
  w.group('cac:OrderReference', () => w.el('cbc:ID', inv['orderReference']), truthy(inv['orderReference']));
  w.group('cac:BillingReference', () => w.group('cac:InvoiceDocumentReference', () => w.el('cbc:ID', cn['invoiceNumber']).el('cbc:IssueDate', cn['invoiceDate'])), truthy(cn['invoiceNumber']));
  if (cur != 'AED') {
    w.group('cac:AdditionalDocumentReference', () => w.el('cbc:ID', 'AED').el('cbc:DocumentTypeCode', 'aedtotal-incl-vat').el('cbc:DocumentDescription', amt(aed['totalInclVat'] as num)));
  }
  w.group('cac:AccountingSupplierParty', () => _party(w, obj(inv['seller']), true));
  w.group('cac:AccountingCustomerParty', () => _party(w, obj(inv['buyer']), false));
  final fz = inv['freeZoneBeneficiaryId'], pr = inv['principalTrn'];
  w.group('cac:BuyerCustomerParty', () => w.group('cac:Party', () => w.group('cac:PartyIdentification', () => w.el('cbc:ID', fz))), truthy(fz));
  w.group('cac:SellerSupplierParty', () => w.group('cac:Party', () => w.group('cac:PartyIdentification', () => w.el('cbc:ID', pr))), truthy(pr));
  final d = obj(inv['delivery']);
  w.group('cac:Delivery', () {
    w.el('cbc:ActualDeliveryDate', d['date']);
    w.group('cac:DeliveryLocation', () => w.group('cac:Address', () => _address(w, obj(d['address']))), truthy(d['address']));
    w.group('cac:DeliveryParty', () => w.group('cac:PartyName', () => w.el('cbc:Name', d['partyName'])), truthy(d['partyName']));
  }, truthy(d['date']) || truthy(d['address']) || truthy(d['partyName']));
  w.group('cac:DeliveryTerms', () => w.el('cbc:ID', d['incoterms'], {'schemeID': 'Incoterms'}), truthy(d['incoterms']));
  final p = obj(inv['payment']);
  w.group('cac:PaymentMeans', () {
    w.el('cbc:PaymentMeansCode', p['means']);
    final card = p['card'];
    w.group('cac:CardAccount',
        () => w.el('cbc:PrimaryAccountNumberID', 'XXXXXXXXXXXX${at(card, 'last4')}').el('cbc:NetworkID', str(at(card, 'network')) ?? 'NA').el('cbc:HolderName', at(card, 'holder')), truthy(card));
    w.group('cac:PayeeFinancialAccount', () => w.el('cbc:ID', p['accountId']).el('cbc:Name', p['accountName']), truthy(p['accountId']));
  }, truthy(p['means']));
  w.group('cac:PaymentTerms', () => w.el('cbc:Note', p['terms']), truthy(p['terms']));
  for (final a in arr(inv['allowances'])) {
    _allowanceCharge(w, obj(a), false, cur);
  }
  for (final a in arr(inv['charges'])) {
    _allowanceCharge(w, obj(a), true, cur);
  }
  if (cur != 'AED') {
    w.group('cac:TaxExchangeRate', () => w.el('cbc:SourceCurrencyCode', cur).el('cbc:TargetCurrencyCode', 'AED').el('cbc:CalculationRate', numStr(c['fx'] as num)));
  }
  w.group('cac:TaxTotal', () {
    m('cbc:TaxAmount', t['tax'] as num);
    for (final b in arr(c['breakdown'])) {
      w.group('cac:TaxSubtotal', () {
        m('cbc:TaxableAmount', b['taxable'] as num);
        m('cbc:TaxAmount', b['tax'] as num);
        _taxCategory(w, 'cac:TaxCategory', {'category': b['category'], 'rate': b['rate']}, false);
      });
    }
  });
  if (cur != 'AED') w.group('cac:TaxTotal', () => m('cbc:TaxAmount', aed['tax'] as num, 'AED'));
  w.group('cac:LegalMonetaryTotal', () {
    m('cbc:LineExtensionAmount', t['lineExtension'] as num);
    m('cbc:TaxExclusiveAmount', t['taxExclusive'] as num);
    m('cbc:TaxInclusiveAmount', t['taxInclusive'] as num);
    if (arr(inv['allowances']).isNotEmpty) m('cbc:AllowanceTotalAmount', t['allowances'] as num);
    if (arr(inv['charges']).isNotEmpty) m('cbc:ChargeTotalAmount', t['charges'] as num);
    if (truthy(t['prepaid'])) m('cbc:PrepaidAmount', t['prepaid'] as num);
    if (truthy(t['rounding'])) m('cbc:PayableRoundingAmount', t['rounding'] as num);
    m('cbc:PayableAmount', t['payable'] as num);
  });
  for (final l in arr(c['lines'])) {
    final ln = obj(l['line']);
    final unit = str(ln['unit']) ?? 'H87';
    w.group(credit ? 'cac:CreditNoteLine' : 'cac:InvoiceLine', () {
      w.el('cbc:ID', l['id']);
      w.el(credit ? 'cbc:CreditedQuantity' : 'cbc:InvoicedQuantity', numStr((ln['quantity'] as num?) ?? 0), {'unitCode': unit});
      m('cbc:LineExtensionAmount', l['net'] as num);
      if (truthy(ln['discount'])) {
        w.group('cac:AllowanceCharge', () {
          w.el('cbc:ChargeIndicator', 'false').el('cbc:AllowanceChargeReasonCode', '95').el('cbc:AllowanceChargeReason', str(ln['discountReason']) ?? 'Discount');
          m('cbc:Amount', ln['discount'] as num);
        });
      }
      if (truthy(ln['charge'])) {
        w.group('cac:AllowanceCharge', () {
          w.el('cbc:ChargeIndicator', 'true').el('cbc:AllowanceChargeReason', str(ln['chargeReason']) ?? 'Charge');
          m('cbc:Amount', ln['charge'] as num);
        });
      }
      w.group('cac:Item', () {
        w.el('cbc:Description', str(ln['description']) ?? ln['name']).el('cbc:Name', ln['name']);
        w.group('cac:SellersItemIdentification', () => w.el('cbc:ID', ln['sellerItemId']), truthy(ln['sellerItemId']));
        final sid = ln['standardItemId'];
        w.group('cac:StandardItemIdentification', () => w.el('cbc:ID', at(sid, 'id'), {'schemeID': at(sid, 'scheme')}), truthy(sid));
        w.group('cac:AdditionalItemIdentification', () => w.el('cbc:ID', ln['serviceCode'], {'schemeID': 'SAC'}), truthy(ln['serviceCode']));
        w.group('cac:CommodityClassification',
            () => w.el('cbc:NatureCode', ln['reverseChargeType']).el('cbc:CommodityCode', ln['itemType']).el('cbc:ItemClassificationCode', ln['hsCode'], {'listID': 'HS'}),
            truthy(ln['itemType']) || truthy(ln['hsCode']) || truthy(ln['reverseChargeType']));
        _taxCategory(w, 'cac:ClassifiedTaxCategory', obj(ln['vat']), true);
      });
      w.group('cac:Price', () {
        m('cbc:PriceAmount', ln['price'] as num);
        w.el('cbc:BaseQuantity', numStr(l['baseQuantity'] as num), {'unitCode': unit});
        w.group('cac:AllowanceCharge', () {
          w.el('cbc:ChargeIndicator', 'false');
          m('cbc:Amount', l['priceDiscount'] as num);
          m('cbc:BaseAmount', l['grossPrice'] as num);
        });
      });
      w.group('cac:ItemPriceExtension', () {
        m('cbc:Amount', l['aedAmount'] as num, 'AED');
        if (l['aedVat'] != null) w.group('cac:TaxTotal', () => m('cbc:TaxAmount', l['aedVat'] as num, 'AED'));
      });
    });
  }
  w.close(root);
  return w.toString();
}

void _party(XmlOut w, Map<String, dynamic> p, bool seller) {
  w.group('cac:Party', () {
    final ep = p['endpoint'] ?? (truthy(p['tin']) ? {'scheme': '0235', 'id': p['tin']} : null);
    w.el('cbc:EndpointID', at(ep, 'id'), {'schemeID': at(ep, 'scheme')});
    w.group('cac:PartyName', () => w.el('cbc:Name', p['tradingName']), truthy(p['tradingName']));
    w.group('cac:PostalAddress', () => _address(w, obj(p['address'])));
    w.group('cac:PartyTaxScheme', () {
      w.el('cbc:CompanyID', p['trn']);
      w.group('cac:TaxScheme', () => w.el('cbc:ID', 'VAT'));
    }, truthy(p['trn']));
    w.group('cac:PartyTaxScheme', () {
      w.el('cbc:CompanyID', p['tin']);
      w.group('cac:TaxScheme', () => w.el('cbc:ID', 'TAX'));
    }, seller && !truthy(p['trn']) && truthy(p['tin']));
    w.group('cac:PartyLegalEntity', () {
      w.el('cbc:RegistrationName', p['name']);
      final l = p['legalId'];
      if (truthy(l)) {
        w.el('cbc:CompanyID', at(l, 'id'), {'schemeAgencyID': at(l, 'type'), 'schemeAgencyName': at(l, 'type') == 'PAS' ? at(l, 'passportCountry') : at(l, 'authority')});
      }
    });
    final ct = obj(p['contact']);
    w.group('cac:Contact', () => w.el('cbc:Name', ct['name']).el('cbc:Telephone', ct['phone']).el('cbc:ElectronicMail', ct['email']),
        truthy(ct['name']) || truthy(ct['phone']) || truthy(ct['email']));
  });
}

void _address(XmlOut w, Map<String, dynamic> a) {
  w.el('cbc:StreetName', a['street']).el('cbc:AdditionalStreetName', a['street2']).el('cbc:CityName', a['city']).el('cbc:PostalZone', a['postalCode']).el('cbc:CountrySubentity', a['emirate']);
  w.group('cac:Country', () => w.el('cbc:IdentificationCode', (str(a['country']) ?? 'AE').toUpperCase()));
}

void _taxCategory(XmlOut w, String tag, Map v, bool withExemption) {
  final rate = rateOf(v);
  w.group(tag, () {
    w.el('cbc:ID', v['category']).el('cbc:Percent', rate == null ? null : numStr(rate));
    if (withExemption && v['category'] == 'E') w.el('cbc:TaxExemptionReasonCode', v['exemptionCode']).el('cbc:TaxExemptionReason', v['exemptionReason']);
    w.group('cac:TaxScheme', () => w.el('cbc:ID', 'VAT'));
  });
}

void _allowanceCharge(XmlOut w, Map<String, dynamic> a, bool charge, String cur) {
  w.group('cac:AllowanceCharge', () {
    w.el('cbc:ChargeIndicator', charge ? 'true' : 'false').el('cbc:AllowanceChargeReasonCode', a['reasonCode']).el('cbc:AllowanceChargeReason', a['reason']);
    w.el('cbc:Amount', amt(a['amount'] as num), {'currencyID': cur});
    final v = obj(a['vat']);
    final rate = rateOf(v);
    w.group('cac:TaxCategory', () {
      w.el('cbc:ID', v['category']).el('cbc:Percent', rate == null ? (v['category'] == 'E' ? '0' : null) : numStr(rate));
      if (v['category'] == 'E') w.el('cbc:TaxExemptionReasonCode', v['exemptionCode']).el('cbc:TaxExemptionReason', v['exemptionReason']);
      w.group('cac:TaxScheme', () => w.el('cbc:ID', 'VAT'));
    });
  });
}
