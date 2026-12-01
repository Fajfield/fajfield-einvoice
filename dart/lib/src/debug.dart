import 'calc.dart';
import 'log.dart';
import 'model.dart';
import 'util.dart';
import 'validate.dart';

const sdkVersion = '0.1.0';
const spec = {'country': 'AE', 'name': 'Peppol PINT AE', 'version': '1.0.4'};
const _flags = ['Free zone supply', 'Deemed supply', 'Margin scheme', 'Summary invoice', 'Continuous supplies', 'Disclosed agent billing', 'E-commerce supply', 'Export'];

/// '10000001' → ['Free zone supply', 'Export'].
List<String> describeTransactionType(String code) {
  if (!RegExp(r'^[01]{8}$').hasMatch(code)) return ['Not a valid transaction type: "$code" (must be 8 characters of 0 and 1)'];
  final on = [for (var i = 0; i < 8; i++) if (code[i] == '1') _flags[i]];
  return on.isEmpty ? ['Standard supply'] : on;
}

/// Plain-words names for codes. kind: vat, type, payment, creditReason.
String describeCode(String kind, String code) {
  final table = {'vat': vatCategories, 'type': invoiceTypes, 'payment': paymentMeans, 'creditReason': creditReasons}[kind] ?? const {};
  return table[code] ?? 'Unknown $kind code "$code"';
}

String _f(Object? x) => x == null ? '-' : (x as num).toStringAsFixed(2);

/// A readable breakdown: every line's maths, the VAT groups, the totals and AED amounts.
String explain(Map inv, [Map<String, dynamic>? calc]) {
  final c = calc ?? calculate(inv);
  final String cur = c['currency'];
  final out = <String>[
    '${inv['kind'] == 'credit-note' ? 'Credit note' : 'Invoice'} ${inv['number']}  ${inv['issueDate']}  $cur${cur != 'AED' ? ' (1 $cur = ${g(c['fx'] as num)} AED)' : ''}',
    'Transaction: ${describeTransactionType(c['transactionType'] as String).join(', ')} [${c['transactionType']}]',
    '',
    'Lines',
  ];
  for (final l in arr(c['lines'])) {
    final ln = obj(l['line']);
    final per = l['baseQuantity'] != 1 ? ' per ${g(l['baseQuantity'] as num)}' : '';
    final was = truthy(l['priceDiscount']) ? ' (was ${g(l['grossPrice'] as num)})' : '';
    final disc = truthy(ln['discount']) ? ' − discount ${g(ln['discount'] as num)}' : '';
    final cat = obj(ln['vat'])['category'] as String;
    out.add('  ${l['id']}. ${ln['name']}');
    out.add('     ${g(ln['quantity'] as num?)} × ${g(ln['price'] as num?)}$per$was$disc = ${_f(l['net'])} $cur');
    out.add('     VAT $cat ${describeCode('vat', cat)}${l['rate'] != null ? ' ${g(l['rate'] as num)}%' : ''}: ${_f(l['vat'])}   in AED: amount ${_f(l['aedAmount'])}, VAT ${_f(l['aedVat'])}');
  }
  final allowances = arr(inv['allowances']), charges = arr(inv['charges']);
  if (allowances.isNotEmpty || charges.isNotEmpty) {
    out.addAll(['', 'Document allowances and charges']);
    for (final a in allowances) {
      out.add('  − ${_f(a['amount'])}  ${str(a['reason']) ?? str(a['reasonCode']) ?? 'allowance'} (VAT ${at(a['vat'], 'category')})');
    }
    for (final a in charges) {
      out.add('  + ${_f(a['amount'])}  ${str(a['reason']) ?? str(a['reasonCode']) ?? 'charge'} (VAT ${at(a['vat'], 'category')})');
    }
  }
  out.addAll(['', 'VAT breakdown']);
  for (final b in arr(c['breakdown'])) {
    final rate = b['rate'] != null ? '${g(b['rate'] as num)}%' : '';
    out.add('  ${(b['category'] as String).padRight(2)} ${rate.padRight(4)} taxable ${_f(b['taxable']).padLeft(12)}   VAT ${_f(b['tax']).padLeft(10)}');
  }
  final t = obj(c['totals']);
  out.addAll(['', 'Totals', '  Lines              ${_f(t['lineExtension']).padLeft(12)}']);
  if (truthy(t['allowances'])) out.add('  − Allowances       ${_f(t['allowances']).padLeft(12)}');
  if (truthy(t['charges'])) out.add('  + Charges          ${_f(t['charges']).padLeft(12)}');
  out.addAll([
    '  Without VAT        ${_f(t['taxExclusive']).padLeft(12)}',
    '  VAT                ${_f(t['tax']).padLeft(12)}',
    '  With VAT           ${_f(t['taxInclusive']).padLeft(12)}',
  ]);
  if (truthy(t['prepaid'])) out.add('  − Prepaid          ${_f(t['prepaid']).padLeft(12)}');
  out.add('  Amount due         ${_f(t['payable']).padLeft(12)} $cur');
  if (cur != 'AED') out.add('  In AED: VAT ${_f(at(c['aed'], 'tax'))}, total with VAT ${_f(at(c['aed'], 'totalInclVat'))}');
  return out.join('\n');
}

/// Keeps enough to recognise a value: '100234567800003' → '100•••••••••003'.
String? mask(Object? v) {
  if (v == null || v == '') return v as String?;
  final s = v.toString();
  if (s.length <= 4) return '•' * s.length;
  final keep = s.length ~/ 4 < 4 ? s.length ~/ 4 : 4;
  return s.substring(0, keep) + '•' * (s.length - keep * 2) + s.substring(s.length - keep);
}

/// A copy with names, tax numbers, addresses, contacts and bank details masked. Amounts and codes stay.
Map<String, dynamic> redact(Map inv) {
  final c = deepCopy(inv) as Map<String, dynamic>;
  void m(Object? d, List<String> keys) {
    if (d is! Map) return;
    for (final k in keys) {
      if (truthy(d[k])) d[k] = mask(d[k]);
    }
  }

  for (final p in [c['seller'], c['buyer']]) {
    if (p is! Map) continue;
    m(p, ['name', 'tradingName', 'trn', 'tin']);
    m(p['endpoint'], ['id']);
    m(p['legalId'], ['id']);
    m(p['address'], ['street', 'street2', 'postalCode']);
    if (p['contact'] is Map) m(p['contact'], (p['contact'] as Map).keys.cast<String>().toList());
  }
  m(c['payment'], ['accountId', 'accountName']);
  m(at(c['delivery'], 'address'), ['street']);
  m(c, ['principalTrn', 'freeZoneBeneficiaryId']);
  return c;
}

/// Everything needed to investigate a problem, in one JSON-ready map. Safe for a support ticket when redactData is true (default).
Map<String, dynamic> debugReport(Map inv, {bool redactData = true, List<LogEntry>? logs, String? traceId, Object? error, StackTrace? stack}) {
  Map<String, dynamic>? calc;
  String? expl;
  try {
    calc = calculate(inv);
    expl = explain(inv, calc);
  } catch (_) {/* reported through issues */}
  if (calc != null && redactData) {
    calc = {...calc, 'lines': [for (final l in arr(calc['lines'])) {...obj(l), 'line': redact({'x': l['line']})['x']}]};
  }
  const runtime = bool.fromEnvironment('dart.library.js_interop') ? 'dart (web)' : 'dart';
  return {
    'sdk': 'fajfield_einvoice $sdkVersion', 'spec': spec, 'createdAt': DateTime.now().toUtc().toIso8601String(), 'runtime': runtime,
    if (traceId != null) 'traceId': traceId,
    'redacted': redactData, 'invoice': redactData ? redact(inv) : inv,
    'issues': [for (final i in validate(inv)) i.toJson()], 'calculation': calc, 'explanation': expl,
    if (logs != null) 'logs': [for (final e in logs.length > 200 ? logs.sublist(logs.length - 200) : logs) e.toJson()],
    if (error != null) 'error': '$error${stack != null ? '\n$stack' : ''}',
  };
}

/// Formats issues as lines for a console or log file.
String formatIssues(Iterable<Issue> issues) {
  if (issues.isEmpty) return 'No problems found.';
  return issues.map((i) => '${i.isError ? '✗' : '!'} ${i.path.isEmpty ? '(invoice)' : i.path}: ${i.message}${i.hint != null ? '\n    → ${i.hint}' : ''}${i.rule != null ? '  [${i.rule}]' : ''}').join('\n');
}
