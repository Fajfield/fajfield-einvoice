import 'dart:convert';
import 'dart:math';

/// Log levels, lowest first.
enum LogLevel { debug, info, warn, error, silent }

/// One structured log entry.
class LogEntry {
  final DateTime time;
  final LogLevel level;
  final String event;
  final String message;
  final String? traceId;
  final double? ms;
  final Map<String, Object?>? data;
  LogEntry(this.time, this.level, this.event, this.message, {this.traceId, this.ms, this.data});

  Map<String, Object?> toJson() => {
        'time': time.toUtc().toIso8601String(), 'level': level.name, 'event': event, 'message': message,
        if (traceId != null) 'traceId': traceId, if (ms != null) 'ms': ms, if (data != null && data!.isNotEmpty) 'data': data,
      };

  /// `12:01:22.351 INFO  build.done [tr_8f2a] Built INV-1 4 ms`
  @override
  String toString() {
    final t = time.toUtc().toIso8601String().substring(11, 23);
    return '$t ${level.name.toUpperCase().padRight(5)} $event${traceId != null ? ' [$traceId]' : ''} $message${ms != null ? ' $ms ms' : ''}'
        '${data != null && data!.isNotEmpty ? ' ${jsonEncode(data, toEncodable: (o) => o.toString())}' : ''}';
  }
}

/// Where entries go: consoleSink, jsonSink(write), a MemorySink, or your own function.
typedef LogSink = void Function(LogEntry e);

void consoleSink(LogEntry e) => print(e);

/// One JSON object per line, for log collectors.
LogSink jsonSink([void Function(String line) write = print]) => (e) => write(jsonEncode(e.toJson(), toEncodable: (o) => o.toString()));

/// Keeps entries in memory: handy in tests and for attaching to a support report.
class MemorySink {
  final int max;
  final entries = <LogEntry>[];
  MemorySink([this.max = 1000]);
  void call(LogEntry e) {
    entries.add(e);
    if (entries.length > max) entries.removeAt(0);
  }

  void clear() => entries.clear();
}

final _rnd = Random();
String newTraceId() => 'tr_${List.generate(8, (_) => '0123456789abcdefghijklmnopqrstuvwxyz'[_rnd.nextInt(36)]).join()}';

/// Structured logging with trace ids and timings. A broken sink never breaks invoicing.
class Logger {
  final LogLevel level;
  final List<LogSink> sinks;
  final String? traceId;
  Logger({this.level = LogLevel.warn, List<LogSink>? sinks, this.traceId}) : sinks = sinks ?? const [consoleSink];

  /// Discards everything: the default, so the SDK is silent unless you ask.
  static final silent = Logger(level: LogLevel.silent, sinks: [(_) {}]);

  /// A logger whose entries all carry this trace id.
  Logger child(String traceId) => Logger(level: level, sinks: sinks, traceId: traceId);

  void debug(String event, String message, [Map<String, Object?>? data]) => _emit(LogLevel.debug, event, message, data);
  void info(String event, String message, [Map<String, Object?>? data]) => _emit(LogLevel.info, event, message, data);
  void warn(String event, String message, [Map<String, Object?>? data]) => _emit(LogLevel.warn, event, message, data);
  void error(String event, String message, [Map<String, Object?>? data]) => _emit(LogLevel.error, event, message, data);

  /// Runs fn, logging how long it took (and the error, if it throws).
  T time<T>(String event, T Function() fn) {
    final sw = Stopwatch()..start();
    double ms() => (sw.elapsedMicroseconds / 100).round() / 10;
    try {
      final r = fn();
      _emit(LogLevel.debug, event, 'done', null, ms());
      return r;
    } catch (e) {
      _emit(LogLevel.error, event, e.toString(), null, ms());
      rethrow;
    }
  }

  void _emit(LogLevel l, String event, String message, Map<String, Object?>? data, [double? ms]) {
    if (level == LogLevel.silent || l.index < level.index) return;
    final e = LogEntry(DateTime.now(), l, event, message, traceId: traceId, ms: ms, data: data);
    for (final s in sinks) {
      try {
        s(e);
      } catch (_) {/* never break invoicing */}
    }
  }
}
