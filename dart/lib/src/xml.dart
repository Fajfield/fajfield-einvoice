import 'package:xml/xml.dart';

String _esc(String s) => s.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');

/// A tiny indented XML writer, enough for UBL. Empty values are left out. Output matches the other Fajfield SDKs byte for byte.
class XmlOut {
  final _out = <String>['<?xml version="1.0" encoding="UTF-8"?>'];
  var _depth = 0;

  String _attrs(Map<String, Object?>? a) =>
      a == null ? '' : a.entries.where((e) => e.value != null && e.value != '').map((e) => ' ${e.key}="${_esc(e.value.toString())}"').join();
  String get _pad => '  ' * _depth;

  XmlOut open(String name, [Map<String, Object?>? a]) {
    _out.add('$_pad<$name${_attrs(a)}>');
    _depth++;
    return this;
  }

  XmlOut close(String name) {
    _depth--;
    _out.add('$_pad</$name>');
    return this;
  }

  XmlOut el(String name, Object? value, [Map<String, Object?>? a]) {
    if (value == null || value == '') return this;
    _out.add('$_pad<$name${_attrs(a)}>${_esc(value.toString())}</$name>');
    return this;
  }

  XmlOut group(String name, void Function() body, [bool when = true]) {
    if (!when) return this;
    open(name);
    body();
    return close(name);
  }

  @override
  String toString() => '${_out.join('\n')}\n';
}

/// Parses XML; throws FormatException with the position on bad input.
XmlElement parseXml(String src) {
  try {
    return XmlDocument.parse(src).rootElement;
  } on XmlException catch (e) {
    throw FormatException('XML error: ${e.message}');
  }
}

/// First child by local name, following a path; namespace-agnostic.
XmlElement? find(XmlElement? n, List<String> path) {
  var cur = n;
  for (final p in path) {
    if (cur == null) return null;
    XmlElement? next;
    for (final c in cur.childElements) {
      if (c.name.local == p) {
        next = c;
        break;
      }
    }
    cur = next;
  }
  return cur;
}

List<XmlElement> findAll(XmlElement? n, String name) => n == null ? [] : n.childElements.where((c) => c.name.local == name).toList();

String? text(XmlElement? n, List<String> path) => find(n, path)?.innerText.trim();

String? attr(XmlElement? n, String name) => n?.getAttribute(name);
