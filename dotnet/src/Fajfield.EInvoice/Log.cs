using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace Fajfield.EInvoice
{
    public enum LogLevel { Debug = 10, Info = 20, Warn = 30, Error = 40, Silent = 99 }

    public class LogEntry
    {
        public DateTime Time { get; set; }
        public LogLevel Level { get; set; }
        public string Event { get; set; }
        public string Message { get; set; }
        public string TraceId { get; set; }
        public double? Ms { get; set; }
        public IDictionary<string, object> Data { get; set; }
        /// <summary>One JSON object, for log collectors.</summary>
        public string ToJson()
        {
            var d = new Dictionary<string, object> { ["time"] = Time.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture), ["level"] = Level.ToString().ToLowerInvariant(), ["event"] = Event, ["message"] = Message, ["traceId"] = TraceId, ["ms"] = Ms, ["data"] = Data };
            return JsonMap.ToJson(d.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value));
        }
        /// <summary>`12:01:22.351 INFO  build.done [tr_8f2a] Built INV-1 4 ms`</summary>
        public override string ToString() =>
            $"{Time:HH:mm:ss.fff} {Level.ToString().ToUpperInvariant(),-5} {Event}{(TraceId != null ? $" [{TraceId}]" : "")} {Message}{(Ms.HasValue ? $" {Num.G(Ms.Value)} ms" : "")}{(Data != null && Data.Count > 0 ? " " + JsonMap.ToJson(Data) : "")}";
    }

    /// <summary>Where log entries go. Use Logger.Console, Logger.Json(write), a MemorySink, or your own (ILogger, Serilog: one lambda).</summary>
    public delegate void LogSink(LogEntry entry);

    /// <summary>Keeps entries in memory: handy in tests and for attaching to a support report.</summary>
    public sealed class MemorySink
    {
        readonly int max;
        public List<LogEntry> Entries { get; } = new List<LogEntry>();
        public MemorySink(int max = 1000) { this.max = max; }
        public void Add(LogEntry e) { lock (Entries) { Entries.Add(e); if (Entries.Count > max) Entries.RemoveAt(0); } }
        public void Clear() { lock (Entries) Entries.Clear(); }
        public static implicit operator LogSink(MemorySink m) => m.Add;
    }

    /// <summary>Structured logging with trace ids and timings. A broken sink never breaks invoicing.</summary>
    public sealed class Logger
    {
        readonly LogSink[] sinks;
        public LogLevel Level { get; }
        public string TraceId { get; }

        public Logger(LogLevel level = LogLevel.Warn, params LogSink[] sinks) : this(level, null, sinks) { }
        Logger(LogLevel level, string traceId, LogSink[] sinks)
        {
            Level = level; TraceId = traceId;
            this.sinks = sinks == null || sinks.Length == 0 ? new LogSink[] { ConsoleSink } : sinks;
        }

        public static readonly LogSink ConsoleSink = e => { if (e.Level >= LogLevel.Warn) System.Console.Error.WriteLine(e); else System.Console.WriteLine(e); };
        public static LogSink JsonSink(Action<string> write) => e => write(e.ToJson());
        /// <summary>Discards everything: the default, so the SDK is silent unless you ask.</summary>
        public static readonly Logger Silent = new Logger(LogLevel.Silent, e => { });
        public static string NewTraceId() => "tr_" + Guid.NewGuid().ToString("N").Substring(0, 8);

        public Logger Child(string traceId) => new Logger(Level, traceId, sinks);
        public void Debug(string ev, string msg, IDictionary<string, object> data = null) => Emit(LogLevel.Debug, ev, msg, data);
        public void Info(string ev, string msg, IDictionary<string, object> data = null) => Emit(LogLevel.Info, ev, msg, data);
        public void Warn(string ev, string msg, IDictionary<string, object> data = null) => Emit(LogLevel.Warn, ev, msg, data);
        public void Error(string ev, string msg, IDictionary<string, object> data = null) => Emit(LogLevel.Error, ev, msg, data);

        /// <summary>Runs fn, logging how long it took (and the error, if it throws).</summary>
        public T Time<T>(string ev, Func<T> fn)
        {
            var sw = Stopwatch.StartNew();
            try { var r = fn(); Emit(LogLevel.Debug, ev, "done", null, Math.Round(sw.Elapsed.TotalMilliseconds, 1)); return r; }
            catch (Exception e) { Emit(LogLevel.Error, ev, e.Message, null, Math.Round(sw.Elapsed.TotalMilliseconds, 1)); throw; }
        }

        void Emit(LogLevel level, string ev, string msg, IDictionary<string, object> data, double? ms = null)
        {
            if (level < Level || Level == LogLevel.Silent) return;
            var e = new LogEntry { Time = DateTime.UtcNow, Level = level, Event = ev, Message = msg, TraceId = TraceId, Ms = ms, Data = data };
            foreach (var s in sinks) { try { s(e); } catch { /* never break invoicing */ } }
        }
    }
}
