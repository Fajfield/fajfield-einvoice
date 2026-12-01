using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Fajfield.EInvoice
{
    /// <summary>Number helpers with PINT rounding (half away from zero, on the shortest decimal form of the number).</summary>
    public static class Num
    {
        public static double R2(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            var d = decimal.Parse(x.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
            return (double)Math.Round(d, 2, MidpointRounding.AwayFromZero);
        }
        /// <summary>Amount for XML: up to 2 decimals, trailing zeros dropped.</summary>
        public static string Amt(double x)
        {
            var s = R2(x).ToString("0.00", CultureInfo.InvariantCulture);
            if (s.EndsWith(".00")) s = s.Substring(0, s.Length - 3);
            else if (s.EndsWith("0")) s = s.Substring(0, s.Length - 1);
            return s == "-0" ? "0" : s;
        }
        /// <summary>Quantities and rates: up to 6 decimals.</summary>
        public static string Q(double x) => x == Math.Floor(x) && Math.Abs(x) < 1e15 ? ((long)x).ToString(CultureInfo.InvariantCulture) : G(Math.Round(x, 6, MidpointRounding.AwayFromZero));
        /// <summary>A number the way JavaScript prints it.</summary>
        public static string G(double x) => x == Math.Floor(x) && Math.Abs(x) < 1e15 ? ((long)x).ToString(CultureInfo.InvariantCulture) : x.ToString("R", CultureInfo.InvariantCulture);
        public static string G(double? x) => x.HasValue ? G(x.Value) : "";
    }

    public class LineCalc
    {
        public Line Line { get; set; }
        public int Index { get; set; }
        public string Id { get; set; }
        public double BaseQuantity { get; set; }
        public double GrossPrice { get; set; }
        public double PriceDiscount { get; set; }
        public double Net { get; set; }
        /// <summary>Null for exempt lines.</summary>
        public double? Vat { get; set; }
        public double? Rate { get; set; }
        public double AedAmount { get; set; }
        public double? AedVat { get; set; }
    }

    public class Breakdown
    {
        public string Category { get; set; }
        public double? Rate { get; set; }
        public double Taxable { get; set; }
        public double Tax { get; set; }
        public string ExemptionCode { get; set; }
        public string ExemptionReason { get; set; }
    }

    public class Totals
    {
        public double LineExtension { get; set; }
        public double Allowances { get; set; }
        public double Charges { get; set; }
        public double TaxExclusive { get; set; }
        public double Tax { get; set; }
        public double TaxInclusive { get; set; }
        public double Prepaid { get; set; }
        public double Rounding { get; set; }
        public double Payable { get; set; }
    }

    public class AedTotals { public double Tax { get; set; } public double TotalInclVat { get; set; } }

    public class Calculation
    {
        public string Currency { get; set; }
        public double Fx { get; set; }
        public List<LineCalc> Lines { get; set; }
        public List<Breakdown> Breakdown { get; set; }
        public Totals Totals { get; set; }
        public AedTotals Aed { get; set; }
        /// <summary>The 8 transaction flags, e.g. "00000001" for an export.</summary>
        public string TransactionType { get; set; }
    }

    public static class Calc
    {
        public static double? RateOf(Vat v)
        {
            if (v.Category == "E" || v.Category == "O") return null;
            if (v.Rate.HasValue) return v.Rate;
            return v.Category == "Z" ? 0 : 5;
        }

        public static string TransactionType(TransactionFlags t)
        {
            t = t ?? new TransactionFlags();
            var f = new[] { t.FreeZone, t.DeemedSupply, t.MarginScheme, t.Summary, t.Continuous, t.DisclosedAgent, t.ECommerce, t.Exports };
            return new string(f.Select(b => b ? '1' : '0').ToArray());
        }

        public static Calculation Calculate(Invoice inv)
        {
            var cur = (inv.Currency ?? "AED").ToUpperInvariant();
            var fx = cur == "AED" ? 1 : (inv.ExchangeRate ?? double.NaN);
            var lines = new List<LineCalc>();
            var src = inv.Lines ?? new List<Line>();
            for (var i = 0; i < src.Count; i++)
            {
                var ln = src[i];
                var bq = ln.BaseQuantity is double b && b != 0 ? b : 1;
                var price = ln.Price ?? double.NaN;
                var gross = ln.GrossPrice ?? price;
                var net = Num.R2(Num.R2((ln.Quantity ?? double.NaN) * (price / bq)) - (ln.Discount ?? 0) + (ln.Charge ?? 0));
                var rate = RateOf(ln.Vat);
                var cat = ln.Vat.Category;
                double? vat = cat == "E" ? (double?)null : cat == "S" ? Num.R2(net * (rate ?? 0) / 100) : 0;
                lines.Add(new LineCalc
                {
                    Line = ln, Index = i, Id = string.IsNullOrEmpty(ln.Id) ? (i + 1).ToString(CultureInfo.InvariantCulture) : ln.Id, BaseQuantity = bq, GrossPrice = gross,
                    PriceDiscount = Num.R2(gross - price), Net = net, Vat = vat, Rate = rate,
                    AedAmount = Num.R2((net + (vat ?? 0)) * fx), AedVat = vat.HasValue ? Num.R2(vat.Value * fx) : (double?)null,
                });
            }
            var groups = new List<Breakdown>();
            void Add(Vat v, double amount)
            {
                var rate = RateOf(v);
                var g = groups.FirstOrDefault(x => x.Category == v.Category && x.Rate == rate);
                if (g == null)
                {
                    g = new Breakdown { Category = v.Category, Rate = rate, ExemptionCode = string.IsNullOrEmpty(v.ExemptionCode) ? null : v.ExemptionCode, ExemptionReason = string.IsNullOrEmpty(v.ExemptionReason) ? null : v.ExemptionReason };
                    groups.Add(g);
                }
                g.Taxable = Num.R2(g.Taxable + amount);
            }
            foreach (var l in lines) Add(l.Line.Vat, l.Net);
            foreach (var a in inv.Allowances ?? new List<AllowanceCharge>()) Add(a.Vat, -Num.R2(a.Amount));
            foreach (var c in inv.Charges ?? new List<AllowanceCharge>()) Add(c.Vat, Num.R2(c.Amount));
            foreach (var g in groups) g.Tax = g.Category == "S" ? Num.R2(g.Taxable * (g.Rate ?? 0) / 100) : 0;
            double S(List<AllowanceCharge> xs) => Num.R2((xs ?? new List<AllowanceCharge>()).Sum(x => Num.R2(x.Amount)));
            var lineExt = Num.R2(lines.Sum(l => l.Net));
            var allow = S(inv.Allowances); var charges = S(inv.Charges);
            var taxExcl = Num.R2(lineExt - allow + charges);
            var tax = Num.R2(groups.Sum(g => g.Tax));
            var taxIncl = Num.R2(taxExcl + tax);
            var prepaid = Num.R2(inv.Prepaid ?? 0); var rounding = Num.R2(inv.Rounding ?? 0);
            return new Calculation
            {
                Currency = cur, Fx = fx, Lines = lines, Breakdown = groups,
                Totals = new Totals { LineExtension = lineExt, Allowances = allow, Charges = charges, TaxExclusive = taxExcl, Tax = tax, TaxInclusive = taxIncl, Prepaid = prepaid, Rounding = rounding, Payable = Num.R2(taxIncl - prepaid + rounding) },
                Aed = new AedTotals { Tax = Num.R2(tax * fx), TotalInclVat = Num.R2(taxIncl * fx) },
                TransactionType = TransactionType(inv.Transaction),
            };
        }
    }
}
