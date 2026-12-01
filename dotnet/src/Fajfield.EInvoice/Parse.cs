using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Fajfield.EInvoice
{
    public class StatedTotals { public double? LineExtension { get; set; } public double? TaxExclusive { get; set; } public double? Tax { get; set; } public double? TaxInclusive { get; set; } public double? Payable { get; set; } }

    public class Parsed
    {
        public Invoice Invoice { get; set; }
        /// <summary>Totals exactly as written in the file.</summary>
        public StatedTotals Stated { get; set; }
        /// <summary>Where the stated totals differ from a fresh calculation, in plain words. Empty when they agree.</summary>
        public List<string> Mismatches { get; set; }
        public string CustomizationId { get; set; }
    }

    /// <summary>Reads a PINT AE invoice or credit note (for example one received from a supplier) back into the model.</summary>
    public static class Reader
    {
        static double? N(string s) => string.IsNullOrEmpty(s) ? (double?)null : double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        static string NE(string s) => string.IsNullOrEmpty(s) ? null : s;
        static string T(XElement n, params string[] p) => X.Text(n, p);

        public static Parsed FromXml(string xml)
        {
            XElement doc;
            try { doc = XDocument.Parse(xml).Root; }
            catch (XmlException e) { throw new FormatException($"XML error at line {e.LineNumber}: {e.Message}"); }
            var root = doc.Name.LocalName;
            if (root != "Invoice" && root != "CreditNote") throw new FormatException($"Not a UBL invoice or credit note (root element is <{root}>).");
            var credit = root == "CreditNote";
            var flags = NE(T(doc, "ProfileExecutionID")) ?? "00000000";
            bool F(int i) => i < flags.Length && flags[i] == '1';
            var tf = new TransactionFlags { FreeZone = F(0), DeemedSupply = F(1), MarginScheme = F(2), Summary = F(3), Continuous = F(4), DisclosedAgent = F(5), ECommerce = F(6), Exports = F(7) };
            var anyFlag = Enumerable.Range(0, 8).Any(F);
            var pm = X.Find(doc, "PaymentMeans"); var period = X.Find(doc, "InvoicePeriod"); var del = X.Find(doc, "Delivery");
            var billing = X.Find(doc, "BillingReference", "InvoiceDocumentReference");

            Address Addr(XElement a) => a == null ? null : new Address
            {
                Street = T(a, "StreetName") ?? "", Street2 = T(a, "AdditionalStreetName"), City = T(a, "CityName") ?? "",
                PostalCode = T(a, "PostalZone"), Emirate = T(a, "CountrySubentity"), Country = T(a, "Country", "IdentificationCode"),
            };
            Vat VatOf(XElement t) => new Vat { Category = NE(T(t, "ID")) ?? "S", Rate = N(T(t, "Percent")), ExemptionCode = T(t, "TaxExemptionReasonCode"), ExemptionReason = T(t, "TaxExemptionReason") };

            Party ReadParty(XElement p)
            {
                var ep = X.Find(p, "EndpointID"); var schemes = X.All(p, "PartyTaxScheme");
                var trn = schemes.FirstOrDefault(s => T(s, "TaxScheme", "ID") == "VAT");
                var tax = schemes.FirstOrDefault(s => T(s, "TaxScheme", "ID") == "TAX");
                var le = X.Find(p, "PartyLegalEntity"); var cid = X.Find(le, "CompanyID");
                var epId = ep?.Value.Trim(); var epScheme = X.Attr(ep, "schemeID");
                var tin = NE(T(tax, "CompanyID")) ?? (epScheme == "0235" && Regex.IsMatch(epId ?? "", @"^1\d{9}$") ? epId : null);
                LegalId legal = null;
                if (cid != null)
                {
                    var ty = X.Attr(cid, "schemeAgencyID");
                    legal = new LegalId { Type = ty, Id = cid.Value.Trim() };
                    if (ty == "PAS") legal.PassportCountry = X.Attr(cid, "schemeAgencyName"); else legal.Authority = X.Attr(cid, "schemeAgencyName");
                }
                var ct = X.Find(p, "Contact");
                return new Party
                {
                    Name = NE(T(le, "RegistrationName")) ?? NE(T(p, "PartyName", "Name")) ?? "",
                    TradingName = T(p, "PartyName", "Name"), Trn = T(trn, "CompanyID"), Tin = tin,
                    Endpoint = !string.IsNullOrEmpty(epId) && !(epScheme == "0235" && epId == tin) ? new Endpoint { Scheme = epScheme ?? "", Id = epId } : null,
                    LegalId = legal,
                    Address = Addr(X.Find(p, "PostalAddress")) ?? new Address { Street = "", City = "" },
                    Contact = ct == null ? null : new Contact { Name = T(ct, "Name"), Phone = T(ct, "Telephone"), Email = T(ct, "ElectronicMail") },
                };
            }

            Line ReadLine(XElement l)
            {
                var item = X.Find(l, "Item"); var price = X.Find(l, "Price"); var cc = X.All(item, "CommodityClassification");
                string Pick(string name) => cc.Select(c => T(c, name)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
                var hs = cc.Select(c => X.Find(c, "ItemClassificationCode")).FirstOrDefault(x => x != null && (X.Attr(x, "listID") == "HS" || X.Attr(x, "listID") == null));
                var qty = X.Find(l, credit ? "CreditedQuantity" : "InvoicedQuantity");
                List<XElement> Acs(bool charge) => X.All(l, "AllowanceCharge").Where(a => T(a, "ChargeIndicator") == (charge ? "true" : "false")).ToList();
                double Total(List<XElement> xs) => Num.R2(xs.Sum(a => N(T(a, "Amount")) ?? 0));
                string Reasons(List<XElement> xs) => NE(string.Join("; ", xs.Select(a => T(a, "AllowanceChargeReason")).Where(r => !string.IsNullOrEmpty(r))));
                var disc = Total(Acs(false)); var chg = Total(Acs(true));
                var pac = X.Find(price, "AllowanceCharge"); var sid = X.Find(item, "StandardItemIdentification", "ID");
                var sac = X.All(item, "AdditionalItemIdentification").Select(a => X.Find(a, "ID")).FirstOrDefault(x => x != null && X.Attr(x, "schemeID") == "SAC");
                return new Line
                {
                    Id = T(l, "ID"), Name = T(item, "Name") ?? "", Description = T(item, "Description"),
                    Quantity = N(qty?.Value.Trim()) ?? 0, Unit = X.Attr(qty, "unitCode"),
                    Price = N(T(price, "PriceAmount")) ?? 0, BaseQuantity = N(T(price, "BaseQuantity")), GrossPrice = N(T(pac, "BaseAmount")),
                    Discount = disc != 0 ? disc : (double?)null, DiscountReason = disc != 0 ? Reasons(Acs(false)) : null,
                    Charge = chg != 0 ? chg : (double?)null, ChargeReason = chg != 0 ? Reasons(Acs(true)) : null,
                    Vat = VatOf(X.Find(item, "ClassifiedTaxCategory")), ItemType = Pick("CommodityCode"),
                    HsCode = hs?.Value.Trim(), ServiceCode = sac?.Value.Trim(), ReverseChargeType = Pick("NatureCode"),
                    SellerItemId = T(item, "SellersItemIdentification", "ID"),
                    StandardItemId = sid == null ? null : new ItemId { Scheme = X.Attr(sid, "schemeID") ?? "", Id = sid.Value.Trim() },
                };
            }

            List<AllowanceCharge> Ac(bool charge)
            {
                var xs = X.All(doc, "AllowanceCharge").Where(a => T(a, "ChargeIndicator") == (charge ? "true" : "false"))
                    .Select(a => new AllowanceCharge { Amount = N(T(a, "Amount")) ?? 0, Reason = T(a, "AllowanceChargeReason"), ReasonCode = T(a, "AllowanceChargeReasonCode"), Vat = VatOf(X.Find(a, "TaxCategory")) }).ToList();
                return xs.Count > 0 ? xs : null;
            }

            var inv = new Invoice
            {
                Kind = credit ? "credit-note" : "invoice",
                Number = T(doc, "ID") ?? "", Uuid = T(doc, "UUID"), IssueDate = T(doc, "IssueDate") ?? "", IssueTime = T(doc, "IssueTime"),
                DueDate = NE(T(doc, "DueDate")) ?? T(pm, "PaymentDueDate"),
                TypeCode = T(doc, credit ? "CreditNoteTypeCode" : "InvoiceTypeCode"),
                Currency = T(doc, "DocumentCurrencyCode"), ExchangeRate = N(T(doc, "TaxExchangeRate", "CalculationRate")),
                Transaction = anyFlag ? tf : null,
                FreeZoneBeneficiaryId = T(doc, "BuyerCustomerParty", "Party", "PartyIdentification", "ID"),
                PrincipalTrn = T(doc, "SellerSupplierParty", "Party", "PartyIdentification", "ID"),
                Period = period == null ? null : new Period { Start = T(period, "StartDate") ?? "", End = T(period, "EndDate") ?? "", Frequency = T(period, "DescriptionCode") },
                Seller = ReadParty(X.Find(doc, "AccountingSupplierParty", "Party")),
                Buyer = ReadParty(X.Find(doc, "AccountingCustomerParty", "Party")),
                Delivery = del != null || X.Find(doc, "DeliveryTerms") != null
                    ? new Delivery { Date = T(del, "ActualDeliveryDate"), Address = Addr(X.Find(del, "DeliveryLocation", "Address")), PartyName = T(del, "DeliveryParty", "PartyName", "Name"), Incoterms = T(doc, "DeliveryTerms", "ID") } : null,
                Payment = pm == null ? null : new Payment { Means = T(pm, "PaymentMeansCode") ?? "", AccountId = T(pm, "PayeeFinancialAccount", "ID"), AccountName = T(pm, "PayeeFinancialAccount", "Name"), Terms = T(doc, "PaymentTerms", "Note") },
                Note = T(doc, "Note"), BuyerReference = T(doc, "BuyerReference"), OrderReference = T(doc, "OrderReference", "ID"),
                CreditNote = credit || billing != null ? new CreditNoteInfo { Reason = T(doc, "DiscrepancyResponse", "ResponseCode"), InvoiceNumber = T(billing, "ID") ?? "", InvoiceDate = T(billing, "IssueDate") } : null,
                Lines = X.All(doc, credit ? "CreditNoteLine" : "InvoiceLine").Select(ReadLine).ToList(),
                Allowances = Ac(false), Charges = Ac(true),
                Prepaid = N(T(doc, "LegalMonetaryTotal", "PrepaidAmount")), Rounding = N(T(doc, "LegalMonetaryTotal", "PayableRoundingAmount")),
            };
            var lmt = X.Find(doc, "LegalMonetaryTotal");
            var want = inv.Currency ?? "AED";
            var docTax = X.All(doc, "TaxTotal").FirstOrDefault(t => (X.Attr(X.Find(t, "TaxAmount"), "currencyID") ?? inv.Currency) == want);
            var stated = new StatedTotals { LineExtension = N(T(lmt, "LineExtensionAmount")), TaxExclusive = N(T(lmt, "TaxExclusiveAmount")), Tax = N(T(docTax, "TaxAmount")), TaxInclusive = N(T(lmt, "TaxInclusiveAmount")), Payable = N(T(lmt, "PayableAmount")) };
            var mismatches = new List<string>();
            try
            {
                var c = Calc.Calculate(inv).Totals;
                void Cmp(string k, double? v, double calc) { if (v.HasValue && Math.Abs(Num.R2(v.Value) - calc) > 0.01) mismatches.Add($"{k}: the file says {Num.G(v.Value)}, the lines add up to {Num.G(calc)}"); }
                Cmp("lineExtension", stated.LineExtension, c.LineExtension); Cmp("taxExclusive", stated.TaxExclusive, c.TaxExclusive); Cmp("tax", stated.Tax, c.Tax);
                Cmp("taxInclusive", stated.TaxInclusive, c.TaxInclusive); Cmp("payable", stated.Payable, c.Payable);
            }
            catch (Exception e) { mismatches.Add("Could not recalculate: " + e.Message); }
            return new Parsed { Invoice = inv, Stated = stated, Mismatches = mismatches, CustomizationId = T(doc, "CustomizationID") };
        }
    }
}
