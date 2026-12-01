/// Build, check and read UAE e-invoices (Peppol PINT AE, UBL 2.1) from Dart and Flutter.
///
/// ```dart
/// final ei = EInvoicing(logLevel: LogLevel.info);
/// final r = ei.build(invoice);          // checks, then writes PINT AE XML
/// if (!r.ok) print(EInvoicing.format(r.errors));
/// ```
library;

import 'src/calc.dart';
import 'src/debug.dart';
import 'src/log.dart';
import 'src/parse.dart';
import 'src/pint_ae.dart';
import 'src/util.dart';
import 'src/validate.dart';

export 'src/calc.dart' show calculate, r2, amt, rateOf, transactionType;
export 'src/debug.dart';
export 'src/log.dart';
export 'src/model.dart';
export 'src/parse.dart';
export 'src/pint_ae.dart';
export 'src/validate.dart';

/// Thrown by `build(throwOnError: true)` when the invoice has errors.
class EInvoiceException implements Exception {
  final List<Issue> issues;
  final String traceId;
  EInvoiceException(this.issues, this.traceId);

  /// The first error's code, e.g. 'buyer.trn.format'.
  String? get code {
    for (final i in issues) {
      if (i.isError) return i.code;
    }
    return null;
  }

  @override
  String toString() {
    final errs = issues.where((i) => i.isError);
    return 'EInvoiceException: the invoice has ${errs.length} problem(s):\n${formatIssues(errs)}';
  }
}

class BuildResult {
  final bool ok;

  /// The PINT AE XML, when ok (or when built with strict: false).
  final String? xml;
  final List<Issue> issues;
  final List<Issue> errors;
  final List<Issue> warnings;

  /// The invoice as sent, including the generated UUID. Store it.
  final Map<String, dynamic> invoice;
  final Map<String, dynamic> calculation;
  final String traceId;
  final double ms;
  BuildResult(this.ok, this.xml, this.issues, this.errors, this.warnings, this.invoice, this.calculation, this.traceId, this.ms);
}

/// The main entry point. Silent by default: pass `logLevel: LogLevel.debug` while integrating, or your own Logger.
class EInvoicing {
  final Logger logger;
  EInvoicing({Logger? logger, LogLevel? logLevel, LogSink? sink}) : logger = logger ?? (logLevel != null ? Logger(level: logLevel, sinks: sink != null ? [sink] : null) : Logger.silent);

  /// Checks the invoice and, if there are no errors, writes the XML. Never throws unless throwOnError is set.
  BuildResult build(Map input, {bool strict = true, bool throwOnError = false, String? traceId}) {
    final sw = Stopwatch()..start();
    final tid = traceId ?? newTraceId();
    final log = logger.child(tid);
    final inv = prepare(input);
    final lines = inv['lines'] is List ? (inv['lines'] as List).length : 0;
    log.info('build.start', 'Building ${inv['kind'] == 'credit-note' ? 'credit note' : 'invoice'} ${inv['number']}', {'lines': lines, 'currency': inv['currency'], 'uuid': inv['uuid']});
    final issues = log.time('validate', () => validate(inv));
    final errors = issues.where((i) => i.isError).toList(), warnings = issues.where((i) => !i.isError).toList();
    for (final e in errors) {
      log.warn('validate.error', '${e.path}: ${e.message}', {'code': e.code, 'rule': e.rule, 'hint': e.hint});
    }
    for (final w in warnings) {
      log.info('validate.warning', '${w.path}: ${w.message}', {'code': w.code});
    }
    final Map<String, dynamic> calc;
    try {
      calc = calculate(inv);
    } catch (e) {
      log.error('calculate.failed', e.toString());
      rethrow;
    }
    final totals = calc['totals'] as Map;
    log.debug('calculate.done', 'Totals', {...totals.cast<String, Object?>(), 'aed': calc['aed'], 'transactionType': calc['transactionType']});
    double ms() => sw.elapsedMicroseconds / 1000;
    if (errors.isNotEmpty && strict) {
      log.warn('build.rejected', 'Not built: ${errors.length} error(s)', {'codes': [for (final e in errors) e.code]});
      if (throwOnError) throw EInvoiceException(issues, tid);
      return BuildResult(false, null, issues, errors, warnings, inv, calc, tid, ms());
    }
    final xml = log.time('xml.write', () => toPintAE(inv, calc));
    log.info('build.done', 'Built ${inv['number']}: ${g(totals['payable'] as num)} ${calc['currency']} due, ${xml.length} bytes', {'errors': errors.length, 'warnings': warnings.length});
    return BuildResult(errors.isEmpty, xml, issues, errors, warnings, inv, calc, tid, ms());
  }

  /// Reads a received PINT AE invoice or credit note.
  Parsed parse(String xml) {
    final log = logger.child(newTraceId());
    final Parsed p;
    try {
      p = log.time('parse', () => fromPintAE(xml));
    } catch (e) {
      log.error('parse.failed', e.toString());
      rethrow;
    }
    log.info('parse.done', 'Read ${p.invoice['kind']} ${p.invoice['number']} from ${(p.invoice['seller'] as Map)['name']}', {'lines': (p.invoice['lines'] as List).length, 'mismatches': p.mismatches.length});
    for (final m in p.mismatches) {
      log.warn('parse.mismatch', m);
    }
    return p;
  }

  static List<Issue> check(Map inv) => validate(inv);
  static Map<String, dynamic> calc(Map inv) => calculate(inv);
  static String explainInvoice(Map inv) => explain(inv);
  static String format(Iterable<Issue> issues) => formatIssues(issues);
}
