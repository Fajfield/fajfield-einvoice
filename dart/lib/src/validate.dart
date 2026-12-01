import 'calc.dart';
import 'model.dart';
import 'util.dart';

final trnPattern = RegExp(r'^1\d{12}03$');
final tinPattern = RegExp(r'^1\d{9}$');
const _trnHint = 'A TRN has 15 digits, starts with 1 and ends with 03, for example 100234567800003.';

/// One problem: which field, what is wrong, how to fix it, and the official rule it comes from.
class Issue {
  /// 'error' or 'warning'.
  final String severity;

  /// Stable code, e.g. 'buyer.trn.format'. Safe to switch on.
  final String code;

  /// Field path in the JSON model, e.g. 'lines[0].vat.rate'.
  final String path;
  final String message;
  final String? hint;

  /// Official PINT AE rule id, e.g. 'ibr-132-ae'.
  final String? rule;
  const Issue(this.severity, this.code, this.path, this.message, [this.hint, this.rule]);
  bool get isError => severity == 'error';
  Map<String, dynamic> toJson() => {'severity': severity, 'code': code, 'path': path, 'message': message, if (hint != null) 'hint': hint, if (rule != null) 'rule': rule};
  @override
  String toString() => '$severity $path: $message';
}

bool _validDate(Object? s) {
  if (s is! String || !RegExp(r'^\d{4}-\d{2}-\d{2}$').hasMatch(s)) return false;
  final d = DateTime.tryParse(s);
  return d != null && d.toIso8601String().startsWith(s);
}

Map? _endpoint(Object? p) {
  if (p is! Map) return null;
  if (truthy(p['endpoint'])) return p['endpoint'] as Map;
  return truthy(p['tin']) ? {'scheme': '0235', 'id': p['tin']} : null;
}

bool _blank(Object? s) => s == null || s.toString().trim().isEmpty;

/// Checks an invoice against the UAE rules and explains every problem.
List<Issue> validate(Object? input) {
  final out = <Issue>[];
  void err(String code, String path, String message, [String? hint, String? rule]) => out.add(Issue('error', code, path, message, hint, rule));
  void warn(String code, String path, String message, [String? hint, String? rule]) => out.add(Issue('warning', code, path, message, hint, rule));
  if (input is! Map) {
    err('invoice.missing', '', 'No invoice was given.');
    return out;
  }
  final inv = input;
  final credit = inv['kind'] == 'credit-note';
  final String typ = str(inv['typeCode']) ?? (credit ? '381' : '380');
  final outOfScope = typ == '480' || typ == '81';
  final t = obj(inv['transaction']);
  if (_blank(inv['number'])) err('number.missing', 'number', 'The invoice number is missing.');
  if (!_validDate(inv['issueDate'])) err('issueDate.format', 'issueDate', 'The issue date "${inv['issueDate'] ?? ''}" is not a valid date.', "Use 'YYYY-MM-DD', for example '2026-11-30'.");
  if (truthy(inv['dueDate']) && !_validDate(inv['dueDate'])) err('dueDate.format', 'dueDate', 'The due date "${inv['dueDate']}" is not a valid date.', "Use 'YYYY-MM-DD'.");
  if (truthy(inv['dueDate']) && _validDate(inv['issueDate']) && _validDate(inv['dueDate']) && (inv['dueDate'] as String).compareTo(inv['issueDate'] as String) < 0) {
    warn('dueDate.beforeIssue', 'dueDate', 'The due date is before the issue date.');
  }
  if (!invoiceTypes.containsKey(typ)) err('typeCode.unknown', 'typeCode', 'Type code "$typ" is not used in the UAE.', 'Use one of: ${invoiceTypes.keys.join(', ')}.');
  if (credit && typ != '381' && typ != '81') err('typeCode.notCredit', 'typeCode', 'A credit note cannot use type code $typ.', "Use '381' (tax credit note) or '81'.");
  if (!credit && (typ == '381' || typ == '81')) err('typeCode.credit', 'typeCode', 'Type code $typ is a credit note.', "Set kind: 'credit-note'.");
  final cur = (str(inv['currency']) ?? 'AED').toUpperCase();
  if (!RegExp(r'^[A-Z]{3}$').hasMatch(cur)) err('currency.format', 'currency', '"${inv['currency']}" is not a currency code.', "Use a 3-letter ISO code such as 'AED' or 'USD'.");
  if (cur != 'AED') {
    final fx = inv['exchangeRate'];
    if (!(fx is num && fx > 0)) {
      err('exchangeRate.missing', 'exchangeRate', 'The invoice is in $cur, so the exchange rate to AED is required.', 'Set exchangeRate: how many AED one unit of the currency is worth, e.g. 3.6725 for USD.', 'ibr-159-ae');
    } else if (!RegExp(r'^\d+(\.\d{1,6})?$').hasMatch(g(fx))) {
      err('exchangeRate.decimals', 'exchangeRate', 'The exchange rate has more than 6 decimal places.', null, 'ibr-002-ae');
    }
  }
  final cn = obj(inv['creditNote']);
  if (credit) {
    final reasons = creditReasons.keys.join(', ');
    if (!truthy(cn['reason'])) {
      err('creditNote.reason.missing', 'creditNote.reason', 'A credit note needs a reason.', 'Use one of: $reasons.', 'ibr-055-ae');
    } else if (!creditReasons.containsKey(cn['reason'])) {
      err('creditNote.reason.unknown', 'creditNote.reason', '"${cn['reason']}" is not a credit note reason code.', 'Use one of: $reasons.', 'ibr-001-ae');
    }
    if (!truthy(cn['invoiceNumber'])) warn('creditNote.invoice.missing', 'creditNote.invoiceNumber', 'The credit note does not say which invoice it corrects.');
    if (truthy(t['summary']) || truthy(t['deemedSupply']) || truthy(t['marginScheme'])) {
      err('transaction.credit', 'transaction', 'A credit note cannot be a summary invoice, deemed supply or margin scheme.', null, 'ibr-157-ae');
    }
  }
  if (truthy(t['freeZone']) && !truthy(inv['freeZoneBeneficiaryId'])) err('freeZone.beneficiary', 'freeZoneBeneficiaryId', 'A free zone supply needs the beneficiary ID.', null, 'ibr-007-ae');
  if (truthy(t['disclosedAgent'])) {
    final pt = inv['principalTrn'];
    if (!truthy(pt)) {
      err('disclosedAgent.principal', 'principalTrn', "Disclosed agent billing needs the principal's TRN.", null, 'ibr-137-ae');
    } else if (pt == at(inv['seller'], 'trn')) {
      err('disclosedAgent.sameTrn', 'principalTrn', "The principal's TRN must be different from the seller's TRN.", null, 'ibr-176-ae');
    } else if (!trnPattern.hasMatch(pt.toString())) {
      err('principalTrn.format', 'principalTrn', 'The principal\'s TRN "$pt" is not valid.', _trnHint, 'ibr-132-ae');
    }
  }
  final per = inv['period'];
  if (truthy(t['summary']) && !truthy(per)) err('summary.period', 'period', 'A summary invoice needs the invoicing period (start and end dates).', null, 'ibr-138-ae');
  if (truthy(per)) {
    if (!_validDate(at(per, 'start')) || !_validDate(at(per, 'end'))) err('period.format', 'period', 'The invoicing period dates are not valid.', "Use 'YYYY-MM-DD'.");
    if (at(per, 'frequency') == 'OTH' && !truthy(inv['note'])) err('period.frequency.note', 'note', "Billing frequency is 'Other', so explain it in the note.", null, 'ibr-160-ae');
  }

  void address(Map a, String path, [String? rule]) {
    if (_blank(a['street'])) err('address.street.missing', '$path.street', 'Address line 1 is missing ($path).', null, rule);
    if (_blank(a['city'])) err('address.city.missing', '$path.city', 'The city is missing ($path).', null, rule);
    final country = (str(a['country']) ?? 'AE').toUpperCase();
    if (!RegExp(r'^[A-Z]{2}$').hasMatch(country)) err('address.country.format', '$path.country', '"${a['country']}" is not a 2-letter country code.');
    final em = a['emirate'];
    if (!truthy(em)) {
      err('address.emirate.missing', '$path.emirate', country == 'AE' ? 'The emirate is missing ($path).' : 'The state or region is missing ($path).',
          country == 'AE' ? 'Use one of: ${emirates.keys.join(', ')}.' : null, rule);
    } else if (country == 'AE' && !emirates.containsKey(em)) {
      err('address.emirate.unknown', '$path.emirate', '"$em" is not an emirate code.', 'Use one of: ${emirates.entries.map((e) => '${e.key} (${e.value})').join(', ')}.', 'ibr-128-ae');
    }
  }

  void party(Object? pp, String who, bool seller) {
    if (!truthy(pp) || pp is! Map) {
      err('$who.missing', who, 'The $who is missing.');
      return;
    }
    final p = pp;
    final trn = str(p['trn']), tin = str(p['tin']);
    if (_blank(p['name'])) err('$who.name.missing', '$who.name', "The $who's legal name is missing.");
    if (trn != null && !trnPattern.hasMatch(trn)) err('$who.trn.format', '$who.trn', 'The $who\'s TRN "$trn" is not valid.', _trnHint, 'ibr-132-ae');
    if (tin != null && !tinPattern.hasMatch(tin)) {
      err('$who.tin.format', '$who.tin', 'The $who\'s TIN "$tin" is not valid.', 'A TIN has 10 digits and starts with 1. It is usually the first 10 digits of the TRN.', 'ibr-148-ae');
    }
    if (trn != null && tin != null && trnPattern.hasMatch(trn) && tinPattern.hasMatch(tin) && !trn.startsWith(tin)) {
      warn('$who.tin.mismatch', '$who.tin', "The $who's TIN is not the start of its TRN. Check both numbers.");
    }
    final ep = _endpoint(p);
    if (ep == null) {
      err('$who.endpoint.missing', '$who.tin', 'The $who needs a Peppol address: give its TIN, or set endpoint.',
          who == 'buyer' ? "For a buyer abroad without a UAE TIN, the official samples use endpoint { scheme: '0235', id: '9900000099' }." : null);
    }
    if (seller && ep != null && ep['scheme'] == '0235' && !truthy(p['legalId'])) {
      err('seller.legalId.missing', 'seller.legalId', "The seller's legal registration (for example the trade licence) is required.", null, 'ibr-150-ae');
    }
    final l = p['legalId'];
    if (truthy(l)) {
      final lp = '$who.legalId';
      final uae = ep != null && ep['scheme'] == '0235';
      final ty = str(at(l, 'type'));
      if (uae && ty == null) {
        err('$who.legalId.type.missing', '$lp.type', "The type of the $who's legal registration is required.",
            'Use one of: ${legalIdTypes.entries.map((e) => '${e.key} (${e.value})').join(', ')}.', seller ? 'ibr-181-ae' : 'ibr-180-ae');
      }
      if (ty != null && !legalIdTypes.containsKey(ty)) err('$who.legalId.type', '$lp.type', '"$ty" is not a legal registration type.', 'Use one of: ${legalIdTypes.keys.join(', ')}.', seller ? 'ibr-173-ae' : 'ibr-183-ae');
      if (_blank(at(l, 'id'))) err('$who.legalId.id', '$lp.id', "The $who's legal registration number is missing.");
      if (uae && ty == 'TL' && !truthy(at(l, 'authority'))) {
        err('$who.legalId.authority', '$lp.authority', 'For a trade licence, the issuing authority is required.', "For example 'Dubai Department of Economy and Tourism'.", seller ? 'ibr-172-ae' : 'ibr-101-ae');
      }
      if (ty == 'PAS' && !RegExp(r'^[A-Z]{2}$').hasMatch((at(l, 'passportCountry') ?? '').toString())) {
        err('$who.legalId.passportCountry', '$lp.passportCountry', 'For a passport, the issuing country is required as a 2-letter code.', "For example 'IN' or 'GB'.", seller ? 'ibr-012-ae' : 'ibr-010-ae');
      }
    }
    if (!truthy(p['address'])) {
      err('$who.address.missing', '$who.address', "The $who's address is missing.", null, seller ? 'ibr-143-ae' : 'ibr-144-ae');
    } else {
      address(p['address'] as Map, '$who.address', seller ? 'ibr-143-ae' : 'ibr-144-ae');
    }
  }

  final seller = inv['seller'], buyer = inv['buyer'];
  party(seller, 'seller', true);
  party(buyer, 'buyer', false);
  if (truthy(seller) && !outOfScope && !truthy(at(seller, 'trn'))) err('seller.trn.missing', 'seller.trn', "The seller's TRN is required on a tax invoice.", _trnHint, 'ibr-134-ae');
  if (truthy(seller) && !truthy(at(seller, 'trn')) && !truthy(at(seller, 'tin'))) err('seller.taxId.missing', 'seller', 'The seller needs a TRN or a TIN.', null, 'ibr-177-ae');
  final bep = _endpoint(buyer);
  final bepId = (at(bep, 'id') ?? '').toString();
  if (truthy(buyer) && bep != null && bep['scheme'] == '0235' && !RegExp(r'^[19]\d{9}$').hasMatch(bepId) && !truthy(at(buyer, 'legalId'))) {
    err('buyer.legalId.missing', 'buyer.legalId', "The buyer's legal registration (for example the trade licence) is required.", null, 'ibr-149-ae');
  }
  if (truthy(buyer) && outOfScope && !truthy(at(buyer, 'legalId'))) err('buyer.legalId.outOfScope', 'buyer.legalId', "This document type needs the buyer's legal registration.", null, 'ibr-136-ae');
  if (truthy(buyer) && !truthy(t['exports']) && bep != null && bep['scheme'] == '0235' && !RegExp(r'^1\d{9}$').hasMatch(bepId) && !truthy(at(buyer, 'trn'))) {
    err('buyer.trn.required', 'buyer.trn', "The buyer's TRN is required unless the buyer has a UAE TIN as its Peppol address, or this is an export.", null, 'ibr-135-ae');
  }
  final pay = obj(inv['payment']);
  if (!credit && !outOfScope && !truthy(t['deemedSupply']) && !truthy(pay['means'])) {
    err('payment.means.missing', 'payment.means', 'How the buyer pays is missing.', "Set payment.means, e.g. '30' credit transfer, '10' cash, '55' debit card.", 'ibr-191-ae');
  }
  if (pay['means'] == '30' && !truthy(pay['accountId'])) err('payment.account.missing', 'payment.accountId', 'For a credit transfer, the bank account (IBAN) to pay into is required.', null, 'ibr-192-ae');
  final dl = inv['delivery'];
  if (truthy(t['exports']) && truthy(dl)) {
    final a = at(dl, 'address');
    if (!(truthy(at(a, 'street')) && truthy(at(a, 'city')) && truthy(at(a, 'emirate')))) {
      err('delivery.address.export', 'delivery.address', 'For an export, the delivery address needs street, city and state or emirate.', null, 'ibr-152-ae');
    }
  }
  if (truthy(at(dl, 'address'))) address(at(dl, 'address') as Map, 'delivery.address');

  void vat(Map v, String path, String label, String exemptRule) {
    final rate = rateOf(v);
    if (v['category'] == 'S' && rate != 5) err('vat.rate.standard', '$path.rate', '$label: the standard VAT rate in the UAE is 5%, not ${g(rate)}%.', null, 'ibr-190-ae');
    if (v['category'] == 'Z' && rate != 0) err('vat.rate.zero', '$path.rate', '$label: a zero-rated supply must have rate 0.', null, 'ibr-120-ae');
    if (v['category'] == 'E' && !truthy(v['exemptionCode'])) err('vat.exemption.missing', '$path.exemptionCode', '$label is exempt, so the exemption reason code is required.', "For example 'DL8.46.2'.", exemptRule);
  }

  final lines = arr(inv['lines']);
  if (lines.isEmpty) err('lines.missing', 'lines', 'The invoice has no lines.');
  final cats = <String>{};
  final rcTypes = reverseChargeTypes.join(', ');
  for (var i = 0; i < lines.length; i++) {
    final l = obj(lines[i]);
    final p = 'lines[$i]', n = i + 1;
    if (_blank(l['name'])) err('line.name.missing', '$p.name', 'Line $n has no item name.');
    if (l['quantity'] is! num) err('line.quantity.invalid', '$p.quantity', 'Line $n: the quantity is not a number.');
    final pr = l['price'];
    if (pr is! num || pr < 0) err('line.price.invalid', '$p.price', 'Line $n: the price must be a number of 0 or more.');
    if (l['baseQuantity'] != null && !((l['baseQuantity'] as num) > 0)) err('line.baseQuantity.invalid', '$p.baseQuantity', 'Line $n: the base quantity must be more than 0.');
    if (l['grossPrice'] != null && pr is num && (l['grossPrice'] as num) < pr) err('line.grossPrice.low', '$p.grossPrice', 'Line $n: the price before discount is lower than the price.');
    final v = obj(l['vat']);
    if (!vatCategories.containsKey(v['category'])) {
      err('line.vat.category', '$p.vat.category', 'Line $n: unknown VAT category "${v['category'] ?? ''}".', 'Use one of: ${vatCategories.keys.join(', ')}.', 'ibr-139-ae');
      continue;
    }
    cats.add(v['category'] as String);
    vat(v, '$p.vat', 'Line $n', 'ibr-167-ae');
    if (v['category'] == 'AE') {
      final rt = l['reverseChargeType'];
      if (!truthy(rt)) {
        err('line.reverseCharge.type', '$p.reverseChargeType', 'Line $n is reverse charge, so the type of goods or services is required.', 'Use one of: $rcTypes.', 'ibr-166-ae');
      } else if (!reverseChargeTypes.contains(rt)) {
        err('line.reverseCharge.unknown', '$p.reverseChargeType', 'Line $n: "$rt" is not a reverse charge type.', 'Use one of: $rcTypes.', 'ibr-006-ae');
      }
      if (at(l['standardItemId'], 'scheme') != '0160') {
        err('line.reverseCharge.gtin', '$p.standardItemId', "Line $n is reverse charge, so the item's standard identifier (GTIN, scheme 0160) is required.", null, 'ibr-174-ae');
      }
      if (truthy(buyer) && !truthy(at(buyer, 'trn'))) err('buyer.trn.reverseCharge', 'buyer.trn', "Reverse charge lines need the buyer's TRN.", null, 'ibr-103-ae');
    }
    if ((l['itemType'] == 'G' || l['itemType'] == 'B') && !truthy(l['hsCode'])) err('line.hsCode.missing', '$p.hsCode', 'Line $n is goods, so the HS code is required.', null, 'ibr-184-ae');
    if (!truthy(l['itemType'])) warn('line.itemType.missing', '$p.itemType', "Line $n: say whether it is goods ('G'), services ('S') or both ('B').");
    if (truthy(l['hsCode']) && !RegExp(r'^\d+$').hasMatch(l['hsCode'].toString())) warn('line.hsCode.format', '$p.hsCode', 'Line $n: the HS code "${l['hsCode']}" should be digits only.');
  }
  if ((typ == '380' || typ == '381') && cats.isNotEmpty && cats.every((c) => c == 'E' || c == 'O')) {
    err('lines.onlyExempt', 'lines', 'A tax invoice or tax credit note needs at least one line that is not exempt or out of scope.', "If nothing on it is taxable, use typeCode '480' (commercial invoice).", 'ibr-151-ae');
  }

  void ac(Map a, String path, String what, String nRule, String eRule) {
    if (!(a['amount'] is num && (a['amount'] as num) > 0)) err('$what.amount', '$path.amount', 'The $what amount must be more than 0.');
    final v = obj(a['vat']);
    if (!vatCategories.containsKey(v['category'])) {
      err('$what.vat', '$path.vat.category', 'The $what needs a VAT category.', null, 'ibr-139-ae');
      return;
    }
    if (v['category'] == 'N') err('$what.vat.additional', '$path.vat.category', "A document $what cannot use 'Standard rate additional VAT'.", null, nRule);
    vat(v, '$path.vat', 'The $what', eRule);
    if (!truthy(a['reason']) && !truthy(a['reasonCode'])) warn('$what.reason', '$path.reason', 'Say why the $what applies.');
  }

  final allowances = arr(inv['allowances']), charges = arr(inv['charges']);
  for (var i = 0; i < allowances.length; i++) {
    ac(obj(allowances[i]), 'allowances[$i]', 'allowance', 'ibr-115-ae', 'ibr-168-ae');
  }
  for (var i = 0; i < charges.length; i++) {
    ac(obj(charges[i]), 'charges[$i]', 'charge', 'ibr-114-ae', 'ibr-169-ae');
  }
  if (!out.any((x) => x.isError)) {
    final totals = obj(calculate(inv)['totals']);
    final payable = totals['payable'] as num;
    if (!credit && !truthy(t['deemedSupply']) && payable > 0 && !truthy(inv['dueDate'])) err('dueDate.missing', 'dueDate', 'An amount is due, so the payment due date is required.', null, 'ibr-127-ae');
    if (payable < 0) warn('totals.negative', 'lines', 'The amount due is negative (${g(payable)}). Use a credit note instead.');
  }
  return out;
}
