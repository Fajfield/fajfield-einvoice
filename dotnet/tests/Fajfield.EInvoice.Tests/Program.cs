// A dependency-free test runner: `dotnet run` runs the checks; `dotnet run -- dump out.json` also writes a parity
// dump compared against the JavaScript SDK in CI.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fajfield.EInvoice;

static class Program
{
    static int failed, passed;
    static void Check(string name, bool ok, string detail = "") { if (ok) passed++; else { failed++; Console.WriteLine($"FAIL {name} {detail}"); } }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "spec", "invoices"))) d = d.Parent;
        return d?.FullName ?? throw new Exception("spec/invoices not found");
    }

    static int Main(string[] args)
    {
        var root = Root();
        Invoice Load(string n) => Invoice.FromJson(File.ReadAllText(Path.Combine(root, "spec", "invoices", n + ".json")));

        var std = EInvoicing.Calculate(Load("standard"));
        Check("standard payable", std.Totals.Payable == 1054.83, std.Totals.Payable.ToString());
        Check("standard tax", std.Totals.Tax == 50.23);
        var usd = EInvoicing.Calculate(Load("export-usd"));
        Check("usd payable", usd.Totals.Payable == 12825);
        Check("usd aed total", usd.Aed.TotalInclVat == 47099.81, usd.Aed.TotalInclVat.ToString());

        var ei = new EInvoicing();
        foreach (var f in Directory.GetFiles(Path.Combine(root, "spec", "invoices"), "*.json"))
        {
            var r = ei.Build(File.ReadAllText(f));
            Check("builds " + Path.GetFileName(f), r.Ok && r.Xml.Contains(PintAE.CustomizationId), EInvoicing.Format(r.Errors));
        }

        var rt = Reader.FromXml(EInvoicing.ToXml(Load("standard")));
        Check("roundtrip no mismatches", rt.Mismatches.Count == 0, string.Join("; ", rt.Mismatches));
        Check("roundtrip totals", JsonMap.ToJson(EInvoicing.Calculate(rt.Invoice).Totals) == JsonMap.ToJson(std.Totals));

        var bad = Load("standard"); bad.Buyer.Trn = "123";
        Check("clear error code", EInvoicing.Validate(bad).Any(i => i.Code == "buyer.trn.format"));
        var br = ei.Build(bad);
        Check("not built", !br.Ok && br.Xml == null);
        try { ei.Build(bad, throwOnError: true); Check("throws", false); }
        catch (EInvoiceException e) { Check("exception code", e.Code == "buyer.trn.format"); }

        var mem = new MemorySink();
        var lr = new EInvoicing(LogLevel.Debug, mem).Build(Load("standard"));
        Check("logs build.done", mem.Entries.Any(e => e.Event == "build.done"));
        Check("trace id on every entry", mem.Entries.All(e => e.TraceId == lr.TraceId));

        var inv = Load("standard");
        var rep = EInvoicing.DebugReport(inv).ToJson();
        Check("report masked", !rep.Contains(inv.Seller.Trn) && !rep.Contains(inv.Buyer.Name));
        Check("report explains", rep.Contains("Amount due"));
        Check("describe flags", string.Join(",", Debugging.DescribeTransactionType("10000001")) == "Free zone supply,Export");
        try { Reader.FromXml("<Order/>"); Check("rejects non-invoice", false); } catch (FormatException) { Check("rejects non-invoice", true); }

        if (args.Length >= 2 && args[0] == "dump") Dump(root, args[1], args.Length > 2 ? args[2] : null);
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static object Issues(List<Issue> xs) => xs.Select(i =>
    {
        var d = new Dictionary<string, object> { ["severity"] = i.Severity, ["code"] = i.Code, ["path"] = i.Path, ["message"] = i.Message };
        if (i.Hint != null) d["hint"] = i.Hint; if (i.Rule != null) d["rule"] = i.Rule;
        return d;
    }).ToList();

    static void Dump(string root, string outPath, string brokenPath)
    {
        var o = new Dictionary<string, Dictionary<string, object>> { ["validate"] = new(), ["parse"] = new(), ["rebuilt"] = new(), ["explain"] = new() };
        foreach (var f in Directory.GetFiles(Path.Combine(root, "spec", "invoices"), "*.json"))
        {
            var inv = Invoice.FromJson(File.ReadAllText(f)); var n = Path.GetFileName(f);
            o["validate"][n] = Issues(EInvoicing.Validate(inv)); o["explain"][n] = EInvoicing.Explain(inv);
        }
        if (brokenPath != null)
        {
            var raw = (Dictionary<string, object>)JsonMap.ReadRaw(File.ReadAllText(brokenPath));
            foreach (var kv in raw) o["validate"][kv.Key] = Issues(EInvoicing.Validate(Invoice.FromJson(JsonMap.ToJson(kv.Value))));
        }
        var samples = Path.Combine(root, "tools", "rules", "samples");
        if (Directory.Exists(samples))
            foreach (var f in Directory.GetFiles(samples, "*.xml"))
            {
                var n = Path.GetFileName(f); var p = Reader.FromXml(File.ReadAllText(f));
                o["parse"][n] = new Dictionary<string, object> { ["invoice"] = JsonMap.ReadRaw(p.Invoice.ToJson()), ["stated"] = p.Stated, ["mismatches"] = p.Mismatches, ["customizationId"] = p.CustomizationId };
                o["validate"]["s:" + n] = Issues(EInvoicing.Validate(p.Invoice));
                o["rebuilt"][n] = EInvoicing.ToXml(p.Invoice);
            }
        File.WriteAllText(outPath, JsonMap.ToJson(o));
    }
}

