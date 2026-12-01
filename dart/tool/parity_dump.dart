// Writes the same dump as the JavaScript, Python and .NET SDKs, so CI can check that all four agree exactly:
//   dart run tool/parity_dump.dart out.json [broken.json]
import 'dart:convert';
import 'dart:io';

import 'package:fajfield_einvoice/fajfield_einvoice.dart';

void main(List<String> args) {
  final out = <String, Map<String, Object?>>{'validate': {}, 'parse': {}, 'rebuilt': {}, 'explain': {}};
  List<Map<String, dynamic>> issues(List<Issue> xs) => [for (final i in xs) i.toJson()];
  final files = Directory('../spec/invoices').listSync().whereType<File>().where((f) => f.path.endsWith('.json'));
  for (final f in files) {
    final n = f.uri.pathSegments.last;
    final inv = jsonDecode(f.readAsStringSync()) as Map;
    out['validate']![n] = issues(validate(inv));
    out['explain']![n] = explain(inv);
  }
  if (args.length > 1) {
    final broken = jsonDecode(File(args[1]).readAsStringSync()) as Map;
    broken.forEach((k, v) => out['validate']![k as String] = issues(validate(v as Map)));
  }
  final samples = Directory('../tools/rules/samples');
  if (samples.existsSync()) {
    for (final f in samples.listSync().whereType<File>().where((f) => f.path.endsWith('.xml'))) {
      final n = f.uri.pathSegments.last;
      final p = fromPintAE(f.readAsStringSync());
      out['parse']![n] = p.toJson();
      out['validate']!['s:$n'] = issues(validate(p.invoice));
      out['rebuilt']![n] = toPintAE(p.invoice);
    }
  }
  File(args[0]).writeAsStringSync(jsonEncode(out));
}
