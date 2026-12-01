import 'util.dart';

/// Rounds to 2 decimals, half away from zero, on the shortest decimal form (same as the JavaScript SDK).
double r2(num x) {
  final d = x.toDouble();
  if (!d.isFinite || d.abs() >= 1e15) return d;
  final s = d < 0 ? -1 : 1;
  if (d.abs().toString().contains('e')) return s * (d.abs() * 100).round() / 100;
  final n = double.parse('${d.abs()}e2').round();
  return s * double.parse('${n}e-2');
}

/// Amount for XML: up to 2 decimals, trailing zeros dropped.
String amt(num x) {
  var s = r2(x).toStringAsFixed(2);
  if (s.endsWith('.00')) {
    s = s.substring(0, s.length - 3);
  } else if (RegExp(r'\.\d0$').hasMatch(s)) {
    s = s.substring(0, s.length - 1);
  }
  return s == '-0' ? '0' : s;
}

/// Quantities and rates: up to 6 decimals.
String numStr(num x) {
  final d = x.toDouble();
  if (d == d.truncateToDouble() && d.abs() < 1e15) return d.toInt().toString();
  return g(double.parse(d.toStringAsFixed(6)));
}

/// VAT rate actually used for a category: the given rate, or the UAE default.
num? rateOf(Map vat) {
  final c = vat['category'];
  if (c == 'E' || c == 'O') return null;
  if (vat['rate'] != null) return vat['rate'] as num;
  return c == 'Z' ? 0 : 5;
}

const _flags = ['freeZone', 'deemedSupply', 'marginScheme', 'summary', 'continuous', 'disclosedAgent', 'eCommerce', 'exports'];

/// The 8 transaction flags, e.g. '00000001' for an export.
String transactionType(Object? t) => _flags.map((k) => truthy(at(t, k)) ? '1' : '0').join();

double _n(Object? v, [double fallback = 0]) => v is num ? v.toDouble() : fallback;

/// All the arithmetic: line amounts, VAT breakdown, totals and AED amounts. Returns the same keys as every Fajfield SDK.
Map<String, dynamic> calculate(Map inv) {
  final cur = (str(inv['currency']) ?? 'AED').toUpperCase();
  final double fx = cur == 'AED' ? 1 : _n(inv['exchangeRate'], double.nan);
  final lines = <Map<String, dynamic>>[];
  final src = arr(inv['lines']);
  for (var i = 0; i < src.length; i++) {
    final ln = obj(src[i]);
    final base = truthy(ln['baseQuantity']) ? _n(ln['baseQuantity']) : 1.0;
    final price = _n(ln['price'], double.nan);
    final gross = ln['grossPrice'] != null ? _n(ln['grossPrice']) : price;
    final net = r2(r2(_n(ln['quantity'], double.nan) * (price / base)) - _n(ln['discount']) + _n(ln['charge']));
    final vatMap = obj(ln['vat']);
    final rate = rateOf(vatMap);
    final cat = vatMap['category'];
    final double? vat = cat == 'E' ? null : (cat == 'S' ? r2(net * (rate ?? 0) / 100) : 0);
    lines.add({
      'line': ln, 'index': i, 'id': truthy(ln['id']) ? ln['id'].toString() : '${i + 1}', 'baseQuantity': base, 'grossPrice': gross,
      'priceDiscount': r2(gross - price), 'net': net, 'vat': vat, 'rate': rate,
      'aedAmount': r2((net + (vat ?? 0)) * fx), 'aedVat': vat == null ? null : r2(vat * fx),
    });
  }
  final groups = <String, Map<String, dynamic>>{};
  void add(Map v, double amount) {
    final rate = rateOf(v);
    final key = '${v['category']}|${rate == null ? '' : g(rate)}';
    final grp = groups.putIfAbsent(key, () => {
          'category': v['category'], 'rate': rate, 'taxable': 0.0, 'tax': 0.0,
          if (truthy(v['exemptionCode'])) 'exemptionCode': v['exemptionCode'],
          if (truthy(v['exemptionReason'])) 'exemptionReason': v['exemptionReason'],
        });
    grp['taxable'] = r2((grp['taxable'] as double) + amount);
  }

  for (final l in lines) {
    add(obj((l['line'] as Map)['vat']), l['net'] as double);
  }
  for (final a in arr(inv['allowances'])) {
    add(obj(at(a, 'vat')), -r2(_n(at(a, 'amount'))));
  }
  for (final c in arr(inv['charges'])) {
    add(obj(at(c, 'vat')), r2(_n(at(c, 'amount'))));
  }
  final breakdown = [
    for (final grp in groups.values)
      {...grp, 'tax': grp['category'] == 'S' ? r2((grp['taxable'] as double) * ((grp['rate'] as num?) ?? 0) / 100) : 0.0}
  ];
  double sum(Object? xs) => r2(arr(xs).fold<double>(0, (s, x) => s + r2(_n(at(x, 'amount')))));
  final lineExt = r2(lines.fold<double>(0, (s, l) => s + (l['net'] as double)));
  final allow = sum(inv['allowances']), charges = sum(inv['charges']);
  final taxExcl = r2(lineExt - allow + charges);
  final tax = r2(breakdown.fold<double>(0, (s, b) => s + (b['tax'] as double)));
  final taxIncl = r2(taxExcl + tax);
  final prepaid = r2(_n(inv['prepaid'])), rounding = r2(_n(inv['rounding']));
  return {
    'currency': cur, 'fx': fx, 'lines': lines, 'breakdown': breakdown,
    'totals': {
      'lineExtension': lineExt, 'allowances': allow, 'charges': charges, 'taxExclusive': taxExcl, 'tax': tax,
      'taxInclusive': taxIncl, 'prepaid': prepaid, 'rounding': rounding, 'payable': r2(taxIncl - prepaid + rounding),
    },
    'aed': {'tax': r2(tax * fx), 'totalInclVat': r2(taxIncl * fx)},
    'transactionType': transactionType(inv['transaction']),
  };
}
