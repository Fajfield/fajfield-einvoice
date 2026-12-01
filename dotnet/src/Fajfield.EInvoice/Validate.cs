using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Fajfield.EInvoice
{
    /// <summary>One problem: which field, what is wrong, how to fix it, and the official rule it comes from.</summary>
    public class Issue
    {
        /// <summary>"error" or "warning".</summary>
        public string Severity { get; set; }
        /// <summary>Stable code, e.g. "buyer.trn.format". Safe to switch on.</summary>
        public string Code { get; set; }
        /// <summary>Field path in the JSON model, e.g. "lines[0].vat.rate".</summary>
        public string Path { get; set; }
        public string Message { get; set; }
        public string Hint { get; set; }
        /// <summary>Official PINT AE rule id, e.g. "ibr-132-ae".</summary>
        public string Rule { get; set; }
        public bool IsError => Severity == "error";
        public override string ToString() => $"{Severity} {Path}: {Message}";
    }

    public static class Validator
    {
        public static readonly Regex Trn = new Regex(@"^1\d{12}03$");
        public static readonly Regex Tin = new Regex(@"^1\d{9}$");
        const string TrnHint = "A TRN has 15 digits, starts with 1 and ends with 03, for example 100234567800003.";
        static bool Has(string s) => !string.IsNullOrWhiteSpace(s);
        static bool ValidDate(string s) => s != null && Regex.IsMatch(s, @"^\d{4}-\d{2}-\d{2}$") && DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        static string List(IEnumerable<string> xs) => string.Join(", ", xs);
        static Endpoint EndpointOf(Party p) => p == null ? null : p.Endpoint ?? (string.IsNullOrEmpty(p.Tin) ? null : new Endpoint { Scheme = "0235", Id = p.Tin });

        public static List<Issue> Validate(Invoice inv)
        {
            var o = new List<Issue>();
            void Err(string code, string path, string message, string hint = null, string rule = null) => o.Add(new Issue { Severity = "error", Code = code, Path = path, Message = message, Hint = hint, Rule = rule });
            void Warn(string code, string path, string message, string hint = null, string rule = null) => o.Add(new Issue { Severity = "warning", Code = code, Path = path, Message = message, Hint = hint, Rule = rule });
            if (inv == null) { Err("invoice.missing", "", "No invoice was given."); return o; }
            var credit = inv.Kind == "credit-note";
            var typ = Has(inv.TypeCode) ? inv.TypeCode : credit ? "381" : "380";
            var outOfScope = typ == "480" || typ == "81";
            var t = inv.Transaction ?? new TransactionFlags();
            if (!Has(inv.Number)) Err("number.missing", "number", "The invoice number is missing.");
            if (!ValidDate(inv.IssueDate)) Err("issueDate.format", "issueDate", $"The issue date \"{inv.IssueDate}\" is not a valid date.", "Use 'YYYY-MM-DD', for example '2026-11-30'.");
            if (Has(inv.DueDate) && !ValidDate(inv.DueDate)) Err("dueDate.format", "dueDate", $"The due date \"{inv.DueDate}\" is not a valid date.", "Use 'YYYY-MM-DD'.");
            if (Has(inv.DueDate) && ValidDate(inv.IssueDate) && ValidDate(inv.DueDate) && string.CompareOrdinal(inv.DueDate, inv.IssueDate) < 0) Warn("dueDate.beforeIssue", "dueDate", "The due date is before the issue date.");
            if (!Codes.InvoiceTypes.ContainsKey(typ)) Err("typeCode.unknown", "typeCode", $"Type code \"{typ}\" is not used in the UAE.", $"Use one of: {List(Codes.InvoiceTypes.Keys)}.");
            if (credit && typ != "381" && typ != "81") Err("typeCode.notCredit", "typeCode", $"A credit note cannot use type code {typ}.", "Use '381' (tax credit note) or '81'.");
            if (!credit && (typ == "381" || typ == "81")) Err("typeCode.credit", "typeCode", $"Type code {typ} is a credit note.", "Set kind: 'credit-note'.");
            var cur = (inv.Currency ?? "AED").ToUpperInvariant();
            if (!Regex.IsMatch(cur, "^[A-Z]{3}$")) Err("currency.format", "currency", $"\"{inv.Currency}\" is not a currency code.", "Use a 3-letter ISO code such as 'AED' or 'USD'.");
            if (cur != "AED")
            {
                if (!(inv.ExchangeRate > 0)) Err("exchangeRate.missing", "exchangeRate", $"The invoice is in {cur}, so the exchange rate to AED is required.", "Set exchangeRate: how many AED one unit of the currency is worth, e.g. 3.6725 for USD.", "ibr-159-ae");
                else if (!Regex.IsMatch(Num.G(inv.ExchangeRate.Value), @"^\d+(\.\d{1,6})?$")) Err("exchangeRate.decimals", "exchangeRate", "The exchange rate has more than 6 decimal places.", null, "ibr-002-ae");
            }
            var cn = inv.CreditNote ?? new CreditNoteInfo();
            if (credit)
            {
                var reasons = List(Codes.CreditReasons.Keys);
                if (!Has(cn.Reason)) Err("creditNote.reason.missing", "creditNote.reason", "A credit note needs a reason.", $"Use one of: {reasons}.", "ibr-055-ae");
                else if (!Codes.CreditReasons.ContainsKey(cn.Reason)) Err("creditNote.reason.unknown", "creditNote.reason", $"\"{cn.Reason}\" is not a credit note reason code.", $"Use one of: {reasons}.", "ibr-001-ae");
                if (!Has(cn.InvoiceNumber)) Warn("creditNote.invoice.missing", "creditNote.invoiceNumber", "The credit note does not say which invoice it corrects.");
                if (t.Summary || t.DeemedSupply || t.MarginScheme) Err("transaction.credit", "transaction", "A credit note cannot be a summary invoice, deemed supply or margin scheme.", null, "ibr-157-ae");
            }
            if (t.FreeZone && !Has(inv.FreeZoneBeneficiaryId)) Err("freeZone.beneficiary", "freeZoneBeneficiaryId", "A free zone supply needs the beneficiary ID.", null, "ibr-007-ae");
            if (t.DisclosedAgent)
            {
                var pt = inv.PrincipalTrn;
                if (!Has(pt)) Err("disclosedAgent.principal", "principalTrn", "Disclosed agent billing needs the principal's TRN.", null, "ibr-137-ae");
                else if (pt == inv.Seller?.Trn) Err("disclosedAgent.sameTrn", "principalTrn", "The principal's TRN must be different from the seller's TRN.", null, "ibr-176-ae");
                else if (!Trn.IsMatch(pt)) Err("principalTrn.format", "principalTrn", $"The principal's TRN \"{pt}\" is not valid.", TrnHint, "ibr-132-ae");
            }
            var per = inv.Period;
            if (t.Summary && per == null) Err("summary.period", "period", "A summary invoice needs the invoicing period (start and end dates).", null, "ibr-138-ae");
            if (per != null)
            {
                if (!ValidDate(per.Start) || !ValidDate(per.End)) Err("period.format", "period", "The invoicing period dates are not valid.", "Use 'YYYY-MM-DD'.");
                if (per.Frequency == "OTH" && !Has(inv.Note)) Err("period.frequency.note", "note", "Billing frequency is 'Other', so explain it in the note.", null, "ibr-160-ae");
            }

            void CheckAddress(Address a, string path, string rule = null)
            {
                if (!Has(a.Street)) Err("address.street.missing", path + ".street", $"Address line 1 is missing ({path}).", null, rule);
                if (!Has(a.City)) Err("address.city.missing", path + ".city", $"The city is missing ({path}).", null, rule);
                var country = (Has(a.Country) ? a.Country : "AE").ToUpperInvariant();
                if (!Regex.IsMatch(country, "^[A-Z]{2}$")) Err("address.country.format", path + ".country", $"\"{a.Country}\" is not a 2-letter country code.");
                var em = a.Emirate;
                if (string.IsNullOrEmpty(em))
                    Err("address.emirate.missing", path + ".emirate", country == "AE" ? $"The emirate is missing ({path})." : $"The state or region is missing ({path}).", country == "AE" ? $"Use one of: {List(Codes.Emirates.Keys)}." : null, rule);
                else if (country == "AE" && !Codes.Emirates.ContainsKey(em))
                    Err("address.emirate.unknown", path + ".emirate", $"\"{em}\" is not an emirate code.", "Use one of: " + List(Codes.Emirates.Select(kv => $"{kv.Key} ({kv.Value})")) + ".", "ibr-128-ae");
            }

            void CheckParty(Party p, string who, bool seller)
            {
                if (p == null) { Err(who + ".missing", who, $"The {who} is missing."); return; }
                if (!Has(p.Name)) Err(who + ".name.missing", who + ".name", $"The {who}'s legal name is missing.");
                if (Has(p.Trn) && !Trn.IsMatch(p.Trn)) Err(who + ".trn.format", who + ".trn", $"The {who}'s TRN \"{p.Trn}\" is not valid.", TrnHint, "ibr-132-ae");
                if (Has(p.Tin) && !Tin.IsMatch(p.Tin)) Err(who + ".tin.format", who + ".tin", $"The {who}'s TIN \"{p.Tin}\" is not valid.", "A TIN has 10 digits and starts with 1. It is usually the first 10 digits of the TRN.", "ibr-148-ae");
                if (Has(p.Trn) && Has(p.Tin) && Trn.IsMatch(p.Trn) && Tin.IsMatch(p.Tin) && !p.Trn.StartsWith(p.Tin, StringComparison.Ordinal)) Warn(who + ".tin.mismatch", who + ".tin", $"The {who}'s TIN is not the start of its TRN. Check both numbers.");
                var ep = EndpointOf(p);
                if (ep == null) Err(who + ".endpoint.missing", who + ".tin", $"The {who} needs a Peppol address: give its TIN, or set endpoint.",
                    who == "buyer" ? "For a buyer abroad without a UAE TIN, the official samples use endpoint { scheme: '0235', id: '9900000099' }." : null);
                if (seller && ep != null && ep.Scheme == "0235" && p.LegalId == null) Err("seller.legalId.missing", "seller.legalId", "The seller's legal registration (for example the trade licence) is required.", null, "ibr-150-ae");
                var l = p.LegalId;
                if (l != null)
                {
                    var lp = who + ".legalId"; var uae = ep != null && ep.Scheme == "0235";
                    if (uae && string.IsNullOrEmpty(l.Type)) Err(who + ".legalId.type.missing", lp + ".type", $"The type of the {who}'s legal registration is required.", "Use one of: " + List(Codes.LegalIdTypes.Select(kv => $"{kv.Key} ({kv.Value})")) + ".", seller ? "ibr-181-ae" : "ibr-180-ae");
                    if (!string.IsNullOrEmpty(l.Type) && !Codes.LegalIdTypes.ContainsKey(l.Type)) Err(who + ".legalId.type", lp + ".type", $"\"{l.Type}\" is not a legal registration type.", $"Use one of: {List(Codes.LegalIdTypes.Keys)}.", seller ? "ibr-173-ae" : "ibr-183-ae");
                    if (!Has(l.Id)) Err(who + ".legalId.id", lp + ".id", $"The {who}'s legal registration number is missing.");
                    if (uae && l.Type == "TL" && string.IsNullOrEmpty(l.Authority)) Err(who + ".legalId.authority", lp + ".authority", "For a trade licence, the issuing authority is required.", "For example 'Dubai Department of Economy and Tourism'.", seller ? "ibr-172-ae" : "ibr-101-ae");
                    if (l.Type == "PAS" && !Regex.IsMatch(l.PassportCountry ?? "", "^[A-Z]{2}$")) Err(who + ".legalId.passportCountry", lp + ".passportCountry", "For a passport, the issuing country is required as a 2-letter code.", "For example 'IN' or 'GB'.", seller ? "ibr-012-ae" : "ibr-010-ae");
                }
                if (p.Address == null) Err(who + ".address.missing", who + ".address", $"The {who}'s address is missing.", null, seller ? "ibr-143-ae" : "ibr-144-ae");
                else CheckAddress(p.Address, who + ".address", seller ? "ibr-143-ae" : "ibr-144-ae");
            }

            var s = inv.Seller; var b = inv.Buyer;
            CheckParty(s, "seller", true); CheckParty(b, "buyer", false);
            if (s != null && !outOfScope && string.IsNullOrEmpty(s.Trn)) Err("seller.trn.missing", "seller.trn", "The seller's TRN is required on a tax invoice.", TrnHint, "ibr-134-ae");
            if (s != null && string.IsNullOrEmpty(s.Trn) && string.IsNullOrEmpty(s.Tin)) Err("seller.taxId.missing", "seller", "The seller needs a TRN or a TIN.", null, "ibr-177-ae");
            var bep = EndpointOf(b);
            if (b != null && bep != null && bep.Scheme == "0235" && !Regex.IsMatch(bep.Id ?? "", @"^[19]\d{9}$") && b.LegalId == null) Err("buyer.legalId.missing", "buyer.legalId", "The buyer's legal registration (for example the trade licence) is required.", null, "ibr-149-ae");
            if (b != null && outOfScope && b.LegalId == null) Err("buyer.legalId.outOfScope", "buyer.legalId", "This document type needs the buyer's legal registration.", null, "ibr-136-ae");
            if (b != null && !t.Exports && bep != null && bep.Scheme == "0235" && !Regex.IsMatch(bep.Id ?? "", @"^1\d{9}$") && string.IsNullOrEmpty(b.Trn)) Err("buyer.trn.required", "buyer.trn", "The buyer's TRN is required unless the buyer has a UAE TIN as its Peppol address, or this is an export.", null, "ibr-135-ae");
            var pay = inv.Payment ?? new Payment();
            if (!credit && !outOfScope && !t.DeemedSupply && string.IsNullOrEmpty(pay.Means)) Err("payment.means.missing", "payment.means", "How the buyer pays is missing.", "Set payment.means, e.g. '30' credit transfer, '10' cash, '55' debit card.", "ibr-191-ae");
            if (pay.Means == "30" && string.IsNullOrEmpty(pay.AccountId)) Err("payment.account.missing", "payment.accountId", "For a credit transfer, the bank account (IBAN) to pay into is required.", null, "ibr-192-ae");
            var dl = inv.Delivery;
            if (t.Exports && dl != null && !(Has(dl.Address?.Street) && Has(dl.Address?.City) && Has(dl.Address?.Emirate))) Err("delivery.address.export", "delivery.address", "For an export, the delivery address needs street, city and state or emirate.", null, "ibr-152-ae");
            if (dl?.Address != null) CheckAddress(dl.Address, "delivery.address");

            void CheckVat(Vat v, string path, string label, string exemptRule)
            {
                var rate = Calc.RateOf(v);
                if (v.Category == "S" && rate != 5) Err("vat.rate.standard", path + ".rate", $"{label}: the standard VAT rate in the UAE is 5%, not {Num.G(rate)}%.", null, "ibr-190-ae");
                if (v.Category == "Z" && rate != 0) Err("vat.rate.zero", path + ".rate", $"{label}: a zero-rated supply must have rate 0.", null, "ibr-120-ae");
                if (v.Category == "E" && string.IsNullOrEmpty(v.ExemptionCode)) Err("vat.exemption.missing", path + ".exemptionCode", $"{label} is exempt, so the exemption reason code is required.", "For example 'DL8.46.2'.", exemptRule);
            }

            var lines = inv.Lines ?? new List<Line>();
            if (lines.Count == 0) Err("lines.missing", "lines", "The invoice has no lines.");
            var cats = new HashSet<string>();
            var rcTypes = List(Codes.ReverseChargeTypes);
            for (var i = 0; i < lines.Count; i++)
            {
                var l = lines[i]; var p = $"lines[{i}]"; var n = i + 1;
                if (!Has(l.Name)) Err("line.name.missing", p + ".name", $"Line {n} has no item name.");
                if (!l.Quantity.HasValue || double.IsNaN(l.Quantity.Value)) Err("line.quantity.invalid", p + ".quantity", $"Line {n}: the quantity is not a number.");
                if (!(l.Price >= 0)) Err("line.price.invalid", p + ".price", $"Line {n}: the price must be a number of 0 or more.");
                if (l.BaseQuantity.HasValue && !(l.BaseQuantity > 0)) Err("line.baseQuantity.invalid", p + ".baseQuantity", $"Line {n}: the base quantity must be more than 0.");
                if (l.GrossPrice.HasValue && l.Price.HasValue && l.GrossPrice < l.Price) Err("line.grossPrice.low", p + ".grossPrice", $"Line {n}: the price before discount is lower than the price.");
                var v = l.Vat;
                if (v == null || v.Category == null || !Codes.VatCategories.ContainsKey(v.Category))
                {
                    Err("line.vat.category", p + ".vat.category", $"Line {n}: unknown VAT category \"{v?.Category}\".", $"Use one of: {List(Codes.VatCategories.Keys)}.", "ibr-139-ae"); continue;
                }
                cats.Add(v.Category);
                CheckVat(v, p + ".vat", $"Line {n}", "ibr-167-ae");
                if (v.Category == "AE")
                {
                    var rt = l.ReverseChargeType;
                    if (string.IsNullOrEmpty(rt)) Err("line.reverseCharge.type", p + ".reverseChargeType", $"Line {n} is reverse charge, so the type of goods or services is required.", $"Use one of: {rcTypes}.", "ibr-166-ae");
                    else if (!Codes.ReverseChargeTypes.Contains(rt)) Err("line.reverseCharge.unknown", p + ".reverseChargeType", $"Line {n}: \"{rt}\" is not a reverse charge type.", $"Use one of: {rcTypes}.", "ibr-006-ae");
                    if (l.StandardItemId?.Scheme != "0160") Err("line.reverseCharge.gtin", p + ".standardItemId", $"Line {n} is reverse charge, so the item's standard identifier (GTIN, scheme 0160) is required.", null, "ibr-174-ae");
                    if (b != null && string.IsNullOrEmpty(b.Trn)) Err("buyer.trn.reverseCharge", "buyer.trn", "Reverse charge lines need the buyer's TRN.", null, "ibr-103-ae");
                }
                if ((l.ItemType == "G" || l.ItemType == "B") && string.IsNullOrEmpty(l.HsCode)) Err("line.hsCode.missing", p + ".hsCode", $"Line {n} is goods, so the HS code is required.", null, "ibr-184-ae");
                if (string.IsNullOrEmpty(l.ItemType)) Warn("line.itemType.missing", p + ".itemType", $"Line {n}: say whether it is goods ('G'), services ('S') or both ('B').");
                if (!string.IsNullOrEmpty(l.HsCode) && !Regex.IsMatch(l.HsCode, @"^\d+$")) Warn("line.hsCode.format", p + ".hsCode", $"Line {n}: the HS code \"{l.HsCode}\" should be digits only.");
            }
            if ((typ == "380" || typ == "381") && cats.Count > 0 && cats.All(c => c == "E" || c == "O")) Err("lines.onlyExempt", "lines", "A tax invoice or tax credit note needs at least one line that is not exempt or out of scope.", "If nothing on it is taxable, use typeCode '480' (commercial invoice).", "ibr-151-ae");

            void CheckAc(AllowanceCharge a, string path, string what, string nRule, string eRule)
            {
                if (!(a.Amount > 0)) Err(what + ".amount", path + ".amount", $"The {what} amount must be more than 0.");
                var v = a.Vat;
                if (v == null || v.Category == null || !Codes.VatCategories.ContainsKey(v.Category)) { Err(what + ".vat", path + ".vat.category", $"The {what} needs a VAT category.", null, "ibr-139-ae"); return; }
                if (v.Category == "N") Err(what + ".vat.additional", path + ".vat.category", $"A document {what} cannot use 'Standard rate additional VAT'.", null, nRule);
                CheckVat(v, path + ".vat", $"The {what}", eRule);
                if (string.IsNullOrEmpty(a.Reason) && string.IsNullOrEmpty(a.ReasonCode)) Warn(what + ".reason", path + ".reason", $"Say why the {what} applies.");
            }
            for (var i = 0; i < (inv.Allowances?.Count ?? 0); i++) CheckAc(inv.Allowances[i], $"allowances[{i}]", "allowance", "ibr-115-ae", "ibr-168-ae");
            for (var i = 0; i < (inv.Charges?.Count ?? 0); i++) CheckAc(inv.Charges[i], $"charges[{i}]", "charge", "ibr-114-ae", "ibr-169-ae");
            if (!o.Any(x => x.IsError))
            {
                var c = Calc.Calculate(inv);
                if (!credit && !t.DeemedSupply && c.Totals.Payable > 0 && string.IsNullOrEmpty(inv.DueDate)) Err("dueDate.missing", "dueDate", "An amount is due, so the payment due date is required.", null, "ibr-127-ae");
                if (c.Totals.Payable < 0) Warn("totals.negative", "lines", $"The amount due is negative ({Num.G(c.Totals.Payable)}). Use a credit note instead.");
            }
            return o;
        }
    }
}
