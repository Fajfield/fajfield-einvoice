using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Fajfield.EInvoice
{
    public class DebugReport
    {
        public string Sdk { get; set; }
        public string Spec { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Runtime { get; set; }
        public string TraceId { get; set; }
        public bool Redacted { get; set; }
        public Invoice Invoice { get; set; }
        public List<Issue> Issues { get; set; }
        public Calculation Calculation { get; set; }
        public string Explanation { get; set; }
        public List<LogEntry> Logs { get; set; }
        public string Error { get; set; }
        /// <summary>The report as JSON, ready to attach to a support ticket.</summary>
        public string ToJson() => JsonMap.ToJson(this);
    }

    /// <summary>How every amount was calculated, codes in plain words, and a support report with personal data masked.</summary>
    public static class Debugging
    {
        public const string SdkVersion = "0.1.0";
        public const string Spec = "Peppol PINT AE 1.0.4 (AE)";
        static readonly string[] Flags = { "Free zone supply", "Deemed supply", "Margin scheme", "Summary invoice", "Continuous supplies", "Disclosed agent billing", "E-commerce supply", "Export" };

        public static List<string> DescribeTransactionType(string code)
        {
            if (code == null || !Regex.IsMatch(code, "^[01]{8}$")) return new List<string> { $"Not a valid transaction type: \"{code}\" (must be 8 characters of 0 and 1)" };
            var on = Flags.Where((_, i) => code[i] == '1').ToList();
            return on.Count > 0 ? on : new List<string> { "Standard supply" };
        }

        /// <summary>kind: vat, type, payment, creditReason.</summary>
        public static string Describe(string kind, string code)
        {
            var t = kind == "vat" ? Codes.VatCategories : kind == "type" ? Codes.InvoiceTypes : kind == "payment" ? Codes.PaymentMeans : Codes.CreditReasons;
            return code != null && t.TryGetValue(code, out var v) ? v : $"Unknown {kind} code \"{code}\"";
        }

        static string F(double? x) => x.HasValue ? x.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-";

        /// <summary>A readable breakdown: every line's maths, the VAT groups, the totals and AED amounts.</summary>
        public static string Explain(Invoice inv, Calculation c = null)
        {
            c = c ?? Calc.Calculate(inv);
            var cur = c.Currency; var o = new List<string>();
            o.Add($"{(inv.Kind == "credit-note" ? "Credit note" : "Invoice")} {inv.Number}  {inv.IssueDate}  {cur}{(cur != "AED" ? $" (1 {cur} = {Num.G(c.Fx)} AED)" : "")}");
            o.Add($"Transaction: {string.Join(", ", DescribeTransactionType(c.TransactionType))} [{c.TransactionType}]");
            o.Add(""); o.Add("Lines");
            foreach (var l in c.Lines)
            {
                var ln = l.Line;
                var per = l.BaseQuantity != 1 ? $" per {Num.G(l.BaseQuantity)}" : "";
                o.Add($"  {l.Id}. {ln.Name}");
                o.Add($"     {Num.G(ln.Quantity)} × {Num.G(ln.Price)}{per}{(l.PriceDiscount != 0 ? $" (was {Num.G(l.GrossPrice)})" : "")}{((ln.Discount ?? 0) != 0 ? $" − discount {Num.G(ln.Discount)}" : "")} = {F(l.Net)} {cur}");
                o.Add($"     VAT {ln.Vat.Category} {Describe("vat", ln.Vat.Category)}{(l.Rate.HasValue ? $" {Num.G(l.Rate)}%" : "")}: {F(l.Vat)}   in AED: amount {F(l.AedAmount)}, VAT {F(l.AedVat)}");
            }
            if (inv.Allowances?.Count > 0 || inv.Charges?.Count > 0)
            {
                o.Add(""); o.Add("Document allowances and charges");
                foreach (var a in inv.Allowances ?? new List<AllowanceCharge>()) o.Add($"  − {F(a.Amount)}  {a.Reason ?? a.ReasonCode ?? "allowance"} (VAT {a.Vat.Category})");
                foreach (var a in inv.Charges ?? new List<AllowanceCharge>()) o.Add($"  + {F(a.Amount)}  {a.Reason ?? a.ReasonCode ?? "charge"} (VAT {a.Vat.Category})");
            }
            o.Add(""); o.Add("VAT breakdown");
            foreach (var b in c.Breakdown) o.Add($"  {b.Category,-2} {(b.Rate.HasValue ? Num.G(b.Rate) + "%" : ""),-4} taxable {F(b.Taxable),12}   VAT {F(b.Tax),10}");
            var t = c.Totals;
            o.Add(""); o.Add("Totals");
            o.Add($"  Lines              {F(t.LineExtension),12}");
            if (t.Allowances != 0) o.Add($"  − Allowances       {F(t.Allowances),12}");
            if (t.Charges != 0) o.Add($"  + Charges          {F(t.Charges),12}");
            o.Add($"  Without VAT        {F(t.TaxExclusive),12}"); o.Add($"  VAT                {F(t.Tax),12}"); o.Add($"  With VAT           {F(t.TaxInclusive),12}");
            if (t.Prepaid != 0) o.Add($"  − Prepaid          {F(t.Prepaid),12}");
            o.Add($"  Amount due         {F(t.Payable),12} {cur}");
            if (cur != "AED") o.Add($"  In AED: VAT {F(c.Aed.Tax)}, total with VAT {F(c.Aed.TotalInclVat)}");
            return string.Join("\n", o);
        }

        /// <summary>Keeps enough to recognise a value: "100234567800003" → "100•••••••••003".</summary>
        public static string Mask(string v)
        {
            if (string.IsNullOrEmpty(v)) return v;
            if (v.Length <= 4) return new string('•', v.Length);
            var keep = Math.Min(4, v.Length / 4);
            return v.Substring(0, keep) + new string('•', v.Length - keep * 2) + v.Substring(v.Length - keep);
        }

        /// <summary>A copy with names, tax numbers, addresses, contacts and bank details masked. Amounts and codes stay.</summary>
        public static Invoice Redact(Invoice inv)
        {
            var c = inv.Clone();
            foreach (var p in new[] { c.Seller, c.Buyer })
            {
                if (p == null) continue;
                p.Name = Mask(p.Name); p.TradingName = Mask(p.TradingName); p.Trn = Mask(p.Trn); p.Tin = Mask(p.Tin);
                if (p.Endpoint != null) p.Endpoint.Id = Mask(p.Endpoint.Id);
                if (p.LegalId != null) p.LegalId.Id = Mask(p.LegalId.Id);
                if (p.Address != null) { p.Address.Street = Mask(p.Address.Street); p.Address.Street2 = Mask(p.Address.Street2); p.Address.PostalCode = Mask(p.Address.PostalCode); }
                if (p.Contact != null) { p.Contact.Name = Mask(p.Contact.Name); p.Contact.Phone = Mask(p.Contact.Phone); p.Contact.Email = Mask(p.Contact.Email); }
            }
            if (c.Payment != null) { c.Payment.AccountId = Mask(c.Payment.AccountId); c.Payment.AccountName = Mask(c.Payment.AccountName); }
            if (c.Delivery?.Address != null) c.Delivery.Address.Street = Mask(c.Delivery.Address.Street);
            c.PrincipalTrn = Mask(c.PrincipalTrn); c.FreeZoneBeneficiaryId = Mask(c.FreeZoneBeneficiaryId);
            return c;
        }

        /// <summary>Everything needed to investigate a problem. Safe for a support ticket when redact is true (the default).</summary>
        public static DebugReport Report(Invoice inv, bool redact = true, IEnumerable<LogEntry> logs = null, string traceId = null, Exception error = null)
        {
            Calculation calc = null; string expl = null;
            try { calc = Calc.Calculate(inv); expl = Explain(inv, calc); } catch { /* reported through issues */ }
            var shown = redact ? Redact(inv) : inv;
            if (calc != null && redact) { var rc = Calc.Calculate(shown); for (var i = 0; i < calc.Lines.Count; i++) calc.Lines[i].Line = rc.Lines[i].Line; }
            return new DebugReport
            {
                Sdk = "Fajfield.EInvoice " + SdkVersion, Spec = Spec, CreatedAt = DateTime.UtcNow, Runtime = RuntimeInformation.FrameworkDescription, TraceId = traceId,
                Redacted = redact, Invoice = shown, Issues = Validator.Validate(inv), Calculation = calc, Explanation = expl,
                Logs = logs?.Reverse().Take(200).Reverse().ToList(), Error = error?.ToString(),
            };
        }

        public static string FormatIssues(IEnumerable<Issue> issues)
        {
            var list = issues.ToList();
            if (list.Count == 0) return "No problems found.";
            return string.Join("\n", list.Select(i => $"{(i.IsError ? "✗" : "!")} {(string.IsNullOrEmpty(i.Path) ? "(invoice)" : i.Path)}: {i.Message}{(i.Hint != null ? $"\n    → {i.Hint}" : "")}{(i.Rule != null ? $"  [{i.Rule}]" : "")}"));
        }
    }
}
