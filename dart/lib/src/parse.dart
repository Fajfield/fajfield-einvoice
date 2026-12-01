import 'package:xml/xml.dart';

import 'calc.dart';
import 'util.dart';
import 'xml.dart';

/// A received invoice read back into the model.
class Parsed {
  final Map<String, dynamic> invoice;

  /// Totals exactly as written in the file.
  final Map<String, num> stated;

  /// Where the stated totals differ from a fresh calculation, in plain words. Empty when they agree.
  final List<String> mismatches;
  final String? customizationId;
  Parsed(this.invoice, this.stated, this.mismatches, this.customizationId);
  Map<String, dynamic> toJson() => {'invoice': invoice, 'stated': stated, 'mismatches': mismatches, if (customizationId != null) 'customizationId': customizationId};
}

num? _n(String? s) {
  if (s == null || s.isEmpty) return null;
  final d = double.parse(s);
  return d == d.truncateToDouble() && d.abs() < 1e15 ? d.toInt() : d;
}

Map<String, dynamic> _clean(Map<String, dynamic> m) => {for (final e in m.entries) if (e.value != null) e.key: e.value};

String? _txt(XmlElement? n) => n?.innerText.trim();

String? _or(String? a, String? b) => (a == null || a.isEmpty) ? b : a;

/// Reads a PINT AE invoice or credit note back into the invoice model, and checks that its totals add up.
Parsed fromPintAE(String xml) {
  final doc = parseXml(xml);
  final root = doc.name.local;
  if (root != 'Invoice' && root != 'CreditNote') throw FormatException('Not a UBL invoice or credit note (root element is <$root>).');
  final credit = root == 'CreditNote';
  final flags = _or(text(doc, ['ProfileExecutionID']), '00000000')!;
  const keys = ['freeZone', 'deemedSupply', 'marginScheme', 'summary', 'continuous', 'disclosedAgent', 'eCommerce', 'exports'];
  final transaction = <String, dynamic>{for (var i = 0; i < keys.length; i++) if (i < flags.length && flags[i] == '1') keys[i]: true};
  final pm = find(doc, ['PaymentMeans']), period = find(doc, ['InvoicePeriod']), dl = find(doc, ['Delivery']);
  final billing = find(doc, ['BillingReference', 'InvoiceDocumentReference']);

  Map<String, dynamic>? addr(XmlElement? a) {
    if (a == null) return null;
    return _clean({
      'street': text(a, ['StreetName']) ?? '', 'street2': text(a, ['AdditionalStreetName']), 'city': text(a, ['CityName']) ?? '',
      'postalCode': text(a, ['PostalZone']), 'emirate': text(a, ['CountrySubentity']), 'country': text(a, ['Country', 'IdentificationCode']),
    });
  }

  Map<String, dynamic> party(XmlElement? p) {
    final ep = find(p, ['EndpointID']);
    final schemes = findAll(p, 'PartyTaxScheme');
    XmlElement? scheme(String id) {
      for (final s in schemes) {
        if (text(s, ['TaxScheme', 'ID']) == id) return s;
      }
      return null;
    }

    final le = find(p, ['PartyLegalEntity']);
    final cid = find(le, ['CompanyID']);
    final epId = _txt(ep), epScheme = attr(ep, 'schemeID');
    final tin = _or(text(scheme('TAX'), ['CompanyID']), epScheme == '0235' && RegExp(r'^1\d{9}$').hasMatch(epId ?? '') ? epId : null);
    Map<String, dynamic>? legal;
    if (cid != null) {
      final ty = attr(cid, 'schemeAgencyID');
      legal = _clean({'type': ty, 'id': _txt(cid), (ty == 'PAS' ? 'passportCountry' : 'authority'): attr(cid, 'schemeAgencyName')});
    }
    final ct = find(p, ['Contact']);
    return _clean({
      'name': _or(_or(text(le, ['RegistrationName']), text(p, ['PartyName', 'Name'])), '')!,
      'tradingName': text(p, ['PartyName', 'Name']),
      'trn': text(scheme('VAT'), ['CompanyID']),
      'tin': tin,
      'endpoint': (epId != null && epId.isNotEmpty && !(epScheme == '0235' && epId == tin)) ? {'scheme': epScheme ?? '', 'id': epId} : null,
      'legalId': legal,
      'address': addr(find(p, ['PostalAddress'])) ?? {'street': '', 'city': ''},
      'contact': ct == null ? null : _clean({'name': text(ct, ['Name']), 'phone': text(ct, ['Telephone']), 'email': text(ct, ['ElectronicMail'])}),
    });
  }

  Map<String, dynamic> vatOf(XmlElement? t) => _clean({
        'category': _or(text(t, ['ID']), 'S'), 'rate': _n(text(t, ['Percent'])),
        'exemptionCode': text(t, ['TaxExemptionReasonCode']), 'exemptionReason': text(t, ['TaxExemptionReason']),
      });

  num? whole(double x) => x == x.truncateToDouble() ? x.toInt() : x;

  Map<String, dynamic> line(XmlElement l) {
    final item = find(l, ['Item']), price = find(l, ['Price']);
    final cc = findAll(item, 'CommodityClassification');
    String? pick(String name) {
      for (final c in cc) {
        final v = text(c, [name]);
        if (v != null && v.isNotEmpty) return v;
      }
      return null;
    }

    XmlElement? hs;
    for (final c in cc) {
      final x = find(c, ['ItemClassificationCode']);
      if (x != null && (attr(x, 'listID') == 'HS' || attr(x, 'listID') == null)) {
        hs = x;
        break;
      }
    }
    final qty = find(l, [credit ? 'CreditedQuantity' : 'InvoicedQuantity']);
    List<XmlElement> acs(bool charge) => findAll(l, 'AllowanceCharge').where((a) => text(a, ['ChargeIndicator']) == (charge ? 'true' : 'false')).toList();
    double total(List<XmlElement> xs) => r2(xs.fold<num>(0, (s, a) => s + (_n(text(a, ['Amount'])) ?? 0)));
    String? reasons(List<XmlElement> xs) {
      final r = xs.map((a) => text(a, ['AllowanceChargeReason'])).where((x) => x != null && x.isNotEmpty).join('; ');
      return r.isEmpty ? null : r;
    }

    final disc = total(acs(false)), chg = total(acs(true));
    final pac = find(price, ['AllowanceCharge']), sid = find(item, ['StandardItemIdentification', 'ID']);
    XmlElement? sac;
    for (final a in findAll(item, 'AdditionalItemIdentification')) {
      final x = find(a, ['ID']);
      if (x != null && attr(x, 'schemeID') == 'SAC') {
        sac = x;
        break;
      }
    }
    return _clean({
      'id': text(l, ['ID']), 'name': text(item, ['Name']) ?? '', 'description': text(item, ['Description']),
      'quantity': _n(_txt(qty)) ?? 0, 'unit': attr(qty, 'unitCode'),
      'price': _n(text(price, ['PriceAmount'])) ?? 0, 'baseQuantity': _n(text(price, ['BaseQuantity'])), 'grossPrice': _n(text(pac, ['BaseAmount'])),
      'discount': disc != 0 ? whole(disc) : null, 'discountReason': disc != 0 ? reasons(acs(false)) : null,
      'charge': chg != 0 ? whole(chg) : null, 'chargeReason': chg != 0 ? reasons(acs(true)) : null,
      'vat': vatOf(find(item, ['ClassifiedTaxCategory'])), 'itemType': pick('CommodityCode'),
      'hsCode': _txt(hs), 'serviceCode': _txt(sac), 'reverseChargeType': pick('NatureCode'),
      'sellerItemId': text(item, ['SellersItemIdentification', 'ID']),
      'standardItemId': sid == null ? null : {'scheme': attr(sid, 'schemeID') ?? '', 'id': _txt(sid)},
    });
  }

  List<Map<String, dynamic>>? ac(bool charge) {
    final xs = [
      for (final a in findAll(doc, 'AllowanceCharge'))
        if (text(a, ['ChargeIndicator']) == (charge ? 'true' : 'false'))
          _clean({
            'amount': _n(text(a, ['Amount'])) ?? 0, 'reason': text(a, ['AllowanceChargeReason']),
            'reasonCode': text(a, ['AllowanceChargeReasonCode']), 'vat': vatOf(find(a, ['TaxCategory'])),
          })
    ];
    return xs.isEmpty ? null : xs;
  }

  final inv = _clean({
    'kind': credit ? 'credit-note' : 'invoice',
    'number': text(doc, ['ID']) ?? '', 'uuid': text(doc, ['UUID']), 'issueDate': text(doc, ['IssueDate']) ?? '', 'issueTime': text(doc, ['IssueTime']),
    'dueDate': _or(text(doc, ['DueDate']), text(pm, ['PaymentDueDate'])),
    'typeCode': text(doc, [credit ? 'CreditNoteTypeCode' : 'InvoiceTypeCode']),
    'currency': text(doc, ['DocumentCurrencyCode']), 'exchangeRate': _n(text(doc, ['TaxExchangeRate', 'CalculationRate'])),
    'transaction': transaction.isEmpty ? null : transaction,
    'freeZoneBeneficiaryId': text(doc, ['BuyerCustomerParty', 'Party', 'PartyIdentification', 'ID']),
    'principalTrn': text(doc, ['SellerSupplierParty', 'Party', 'PartyIdentification', 'ID']),
    'period': period == null ? null : _clean({'start': text(period, ['StartDate']) ?? '', 'end': text(period, ['EndDate']) ?? '', 'frequency': text(period, ['DescriptionCode'])}),
    'seller': party(find(doc, ['AccountingSupplierParty', 'Party'])),
    'buyer': party(find(doc, ['AccountingCustomerParty', 'Party'])),
    'delivery': dl != null || find(doc, ['DeliveryTerms']) != null
        ? _clean({
            'date': text(dl, ['ActualDeliveryDate']), 'address': addr(find(dl, ['DeliveryLocation', 'Address'])),
            'partyName': text(dl, ['DeliveryParty', 'PartyName', 'Name']), 'incoterms': text(doc, ['DeliveryTerms', 'ID']),
          })
        : null,
    'payment': pm == null
        ? null
        : _clean({
            'means': text(pm, ['PaymentMeansCode']) ?? '', 'accountId': text(pm, ['PayeeFinancialAccount', 'ID']),
            'accountName': text(pm, ['PayeeFinancialAccount', 'Name']), 'terms': text(doc, ['PaymentTerms', 'Note']),
          }),
    'note': text(doc, ['Note']), 'buyerReference': text(doc, ['BuyerReference']), 'orderReference': text(doc, ['OrderReference', 'ID']),
    'creditNote': credit || billing != null
        ? _clean({'reason': text(doc, ['DiscrepancyResponse', 'ResponseCode']), 'invoiceNumber': text(billing, ['ID']) ?? '', 'invoiceDate': text(billing, ['IssueDate'])})
        : null,
    'lines': [for (final l in findAll(doc, credit ? 'CreditNoteLine' : 'InvoiceLine')) line(l)],
    'allowances': ac(false), 'charges': ac(true),
    'prepaid': _n(text(doc, ['LegalMonetaryTotal', 'PrepaidAmount'])), 'rounding': _n(text(doc, ['LegalMonetaryTotal', 'PayableRoundingAmount'])),
  });
  final lmt = find(doc, ['LegalMonetaryTotal']);
  final want = inv['currency'] ?? 'AED';
  XmlElement? docTax;
  for (final t in findAll(doc, 'TaxTotal')) {
    if ((attr(find(t, ['TaxAmount']), 'currencyID') ?? inv['currency']) == want) {
      docTax = t;
      break;
    }
  }
  final stated = <String, num>{};
  void put(String k, num? v) {
    if (v != null) stated[k] = v;
  }

  put('lineExtension', _n(text(lmt, ['LineExtensionAmount'])));
  put('taxExclusive', _n(text(lmt, ['TaxExclusiveAmount'])));
  put('tax', _n(text(docTax, ['TaxAmount'])));
  put('taxInclusive', _n(text(lmt, ['TaxInclusiveAmount'])));
  put('payable', _n(text(lmt, ['PayableAmount'])));
  final mismatches = <String>[];
  try {
    final c = obj(calculate(inv)['totals']);
    stated.forEach((k, v) {
      if ((r2(v) - (c[k] as num)).abs() > 0.01) mismatches.add('$k: the file says ${g(v)}, the lines add up to ${g(c[k] as num)}');
    });
  } catch (e) {
    mismatches.add('Could not recalculate: $e');
  }
  return Parsed(inv, stated, mismatches, text(doc, ['CustomizationID']));
}
