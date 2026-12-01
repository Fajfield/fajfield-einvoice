using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Fajfield.EInvoice
{
    /// <summary>Thrown by Build(throwOnError: true) when the invoice has errors.</summary>
    public class EInvoiceException : Exception
    {
        public IReadOnlyList<Issue> Issues { get; }
        public string TraceId { get; }
        /// <summary>The first error's code, e.g. "buyer.trn.format".</summary>
        public string Code => Issues.FirstOrDefault(i => i.IsError)?.Code;
        public EInvoiceException(List<Issue> issues, string traceId)
            : base($"The invoice has {issues.Count(i => i.IsError)} problem(s):\n{Debugging.FormatIssues(issues.Where(i => i.IsError))}") { Issues = issues; TraceId = traceId; }
    }

    public class BuildResult
    {
        public bool Ok { get; set; }
        /// <summary>The PINT AE XML, when Ok (or when built with strict: false).</summary>
        public string Xml { get; set; }
        public List<Issue> Issues { get; set; }
        public List<Issue> Errors { get; set; }
        public List<Issue> Warnings { get; set; }
        /// <summary>The invoice as sent, including the generated UUID. Store it.</summary>
        public Invoice Invoice { get; set; }
        public Calculation Calculation { get; set; }
        public string TraceId { get; set; }
        public double Ms { get; set; }
    }

    /// <summary>
    /// The main entry point. Build, check and read UAE e-invoices (Peppol PINT AE).
    /// <code>
    /// var ei = new EInvoicing(LogLevel.Info);
    /// var r = ei.Build(invoice);
    /// if (!r.Ok) Console.WriteLine(EInvoicing.Format(r.Errors));
    /// </code>
    /// </summary>
    public class EInvoicing
    {
        public Logger Logger { get; }
        /// <summary>Silent by default.</summary>
        public EInvoicing() : this(Logger.Silent) { }
        /// <summary>Logs at this level to the console, or to the sinks you give.</summary>
        public EInvoicing(LogLevel level, params LogSink[] sinks) : this(new Logger(level, sinks)) { }
        public EInvoicing(Logger logger) { Logger = logger ?? Logger.Silent; }

        /// <summary>Checks the invoice and, if there are no errors, writes the XML. Never throws unless throwOnError is set.</summary>
        public BuildResult Build(Invoice input, bool strict = true, bool throwOnError = false, string traceId = null)
        {
            var sw = Stopwatch.StartNew();
            var tid = traceId ?? Logger.NewTraceId();
            var log = Logger.Child(tid);
            var inv = PintAE.Prepare(input);
            log.Info("build.start", $"Building {(inv.Kind == "credit-note" ? "credit note" : "invoice")} {inv.Number}", new Dictionary<string, object> { ["lines"] = inv.Lines?.Count ?? 0, ["currency"] = inv.Currency, ["uuid"] = inv.Uuid });
            var issues = log.Time("validate", () => Validator.Validate(inv));
            var errors = issues.Where(i => i.IsError).ToList(); var warnings = issues.Where(i => !i.IsError).ToList();
            foreach (var e in errors) log.Warn("validate.error", $"{e.Path}: {e.Message}", new Dictionary<string, object> { ["code"] = e.Code, ["rule"] = e.Rule, ["hint"] = e.Hint });
            foreach (var w in warnings) log.Info("validate.warning", $"{w.Path}: {w.Message}", new Dictionary<string, object> { ["code"] = w.Code });
            Calculation calc;
            try { calc = Calc.Calculate(inv); } catch (Exception e) { log.Error("calculate.failed", e.Message); throw; }
            log.Debug("calculate.done", "Totals", new Dictionary<string, object> { ["payable"] = calc.Totals.Payable, ["tax"] = calc.Totals.Tax, ["aedTotal"] = calc.Aed.TotalInclVat, ["transactionType"] = calc.TransactionType });
            if (errors.Count > 0 && strict)
            {
                log.Warn("build.rejected", $"Not built: {errors.Count} error(s)", new Dictionary<string, object> { ["codes"] = errors.Select(e => e.Code).ToList() });
                if (throwOnError) throw new EInvoiceException(issues, tid);
                return new BuildResult { Ok = false, Issues = issues, Errors = errors, Warnings = warnings, Invoice = inv, Calculation = calc, TraceId = tid, Ms = sw.Elapsed.TotalMilliseconds };
            }
            var xml = log.Time("xml.write", () => PintAE.ToXml(inv, calc));
            log.Info("build.done", $"Built {inv.Number}: {Num.G(calc.Totals.Payable)} {calc.Currency} due, {xml.Length} bytes", new Dictionary<string, object> { ["errors"] = errors.Count, ["warnings"] = warnings.Count });
            return new BuildResult { Ok = errors.Count == 0, Xml = xml, Issues = issues, Errors = errors, Warnings = warnings, Invoice = inv, Calculation = calc, TraceId = tid, Ms = sw.Elapsed.TotalMilliseconds };
        }

        /// <summary>Builds from the shared JSON model.</summary>
        public BuildResult Build(string invoiceJson, bool strict = true, bool throwOnError = false) => Build(Invoice.FromJson(invoiceJson), strict, throwOnError);

        /// <summary>Reads a received PINT AE invoice or credit note.</summary>
        public Parsed Parse(string xml)
        {
            var log = Logger.Child(Logger.NewTraceId());
            Parsed p;
            try { p = log.Time("parse", () => Reader.FromXml(xml)); }
            catch (Exception e) { log.Error("parse.failed", e.Message); throw; }
            log.Info("parse.done", $"Read {p.Invoice.Kind} {p.Invoice.Number} from {p.Invoice.Seller.Name}", new Dictionary<string, object> { ["lines"] = p.Invoice.Lines.Count, ["mismatches"] = p.Mismatches.Count });
            foreach (var m in p.Mismatches) log.Warn("parse.mismatch", m);
            return p;
        }

        public static List<Issue> Validate(Invoice inv) => Validator.Validate(inv);
        public static Calculation Calculate(Invoice inv) => Calc.Calculate(inv);
        public static string ToXml(Invoice inv) => PintAE.ToXml(inv);
        public static string Explain(Invoice inv) => Debugging.Explain(inv);
        public static DebugReport DebugReport(Invoice inv, bool redact = true, IEnumerable<LogEntry> logs = null, string traceId = null, Exception error = null) => Debugging.Report(inv, redact, logs, traceId, error);
        public static string Format(IEnumerable<Issue> issues) => Debugging.FormatIssues(issues);
    }
}
