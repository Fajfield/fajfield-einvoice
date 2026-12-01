/// Truthiness like JavaScript, for working with the JSON model.
bool truthy(Object? v) => v != null && v != false && v != '' && !(v is num && (v == 0 || v.isNaN));

/// The value at a key of a JSON object, or null.
dynamic at(Object? m, String k) => m is Map ? m[k] : null;

/// A JSON object as a typed map (empty when missing).
Map<String, dynamic> obj(Object? m) => m is Map ? m.cast<String, dynamic>() : <String, dynamic>{};

/// A JSON array as a list (empty when missing).
List<dynamic> arr(Object? m) => m is List ? m : const [];

/// A string value, or null when missing or empty.
String? str(Object? v) => v == null || v == '' ? null : v.toString();

/// Copies a JSON value deeply.
dynamic deepCopy(dynamic v) {
  if (v is Map) return <String, dynamic>{for (final e in v.entries) e.key.toString(): deepCopy(e.value)};
  if (v is List) return [for (final x in v) deepCopy(x)];
  return v;
}

/// Prints a number the way JavaScript does (12825, 3.6725).
String g(num? x) {
  if (x == null) return '';
  final d = x.toDouble();
  if (d.isFinite && d == d.truncateToDouble() && d.abs() < 1e15) return d.toInt().toString();
  return d.toString();
}
