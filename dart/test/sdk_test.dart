import 'dart:convert';
import 'dart:io';

import 'package:fajfield_einvoice/fajfield_einvoice.dart';
import 'package:test/test.dart';

Map<String, dynamic> load(String n) => jsonDecode(File('../spec/invoices/$n.json').readAsStringSync()) as Map<String, dynamic>;

void main() {
  test('standard totals', () {
    final t = calculate(load('standard'))['totals'] as Map;
    expect(t['payable'], 1054.83);
    expect(t['tax'], 50.23);
  });

  test('USD export AED total', () {
    final c = calculate(load('export-usd'));
    expect((c['totals'] as Map)['payable'], 12825);
    expect((c['aed'] as Map)['totalInclVat'], 47099.81);
  });

  test('all fixtures build clean', () {
    final ei = EInvoicing();
    for (final f in Directory('../spec/invoices').listSync().whereType<File>().where((f) => f.path.endsWith('.json'))) {
      final r = ei.build(jsonDecode(f.readAsStringSync()) as Map);
      expect(r.ok, isTrue, reason: '${f.path}: ${EInvoicing.format(r.errors)}');
      expect(r.xml, contains(PintAE.customizationId));
    }
  });

  test('XML is byte-identical to the JavaScript SDK', () {
    final out = Directory('../spec/out');
    if (!out.existsSync()) {
      markTestSkipped('run js/test/write-fixtures.js first');
      return;
    }
    for (final f in out.listSync().whereType<File>().where((f) => f.path.endsWith('.xml'))) {
      final name = f.uri.pathSegments.last.replaceAll('.xml', '');
      final inv = load(name);
      expect(toPintAE(inv), f.readAsStringSync(), reason: name);
    }
  });

  test('round trip', () {
    final inv = load('standard');
    final p = fromPintAE(toPintAE(inv));
    expect(p.mismatches, isEmpty);
    expect(calculate(p.invoice)['totals'], calculate(inv)['totals']);
  });

  test('clear errors', () {
    final inv = load('standard');
    (inv['buyer'] as Map)['trn'] = '123';
    expect(validate(inv).map((i) => i.code), contains('buyer.trn.format'));
    final r = EInvoicing().build(inv);
    expect(r.ok, isFalse);
    expect(r.xml, isNull);
    expect(() => EInvoicing().build(inv, throwOnError: true), throwsA(isA<EInvoiceException>().having((e) => e.code, 'code', 'buyer.trn.format')));
  });

  test('logging and trace ids', () {
    final mem = MemorySink();
    final r = EInvoicing(logLevel: LogLevel.debug, sink: mem.call).build(load('standard'));
    expect(mem.entries.map((e) => e.event), contains('build.done'));
    expect(mem.entries.every((e) => e.traceId == r.traceId), isTrue);
  });

  test('debug report is masked', () {
    final inv = load('standard');
    final rep = jsonEncode(debugReport(inv));
    expect(rep, isNot(contains((inv['seller'] as Map)['trn'] as String)));
    expect(rep, contains('Amount due'));
    expect(describeTransactionType('10000001'), ['Free zone supply', 'Export']);
  });

  test('rejects non-invoice', () {
    expect(() => fromPintAE('<Order/>'), throwsFormatException);
  });
}
