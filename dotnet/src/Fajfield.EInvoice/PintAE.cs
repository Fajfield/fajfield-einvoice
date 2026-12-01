using System;
using System.Collections.Generic;

namespace Fajfield.EInvoice
{
    /// <summary>Writes the UAE e-invoice: Peppol PINT AE, UBL 2.1 XML (invoice or credit note).</summary>
    public static class PintAE
    {
        public const string CustomizationId = "urn:peppol:pint:billing-1@ae-1";
        public const string ProfileId = "urn:peppol:bis:billing";
        const string NsInvoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
        const string NsCredit = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
        const string NsCac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        const string NsCbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

        static bool Has(string s) => !string.IsNullOrEmpty(s);

        /// <summary>A copy with what the SDK decides itself filled in: UUID, default type code, upper-case currency.</summary>
        public static Invoice Prepare(Invoice inv)
        {
            var c = inv.Clone();
            var credit = c.Kind == "credit-note";
            if (!Has(c.Uuid)) c.Uuid = Guid.NewGuid().ToString();
            if (!Has(c.TypeCode)) c.TypeCode = credit ? "381" : "380";
            c.Currency = (c.Currency ?? "AED").ToUpperInvariant();
            return c;
        }

        public static string ToXml(Invoice input, Calculation computed = null)
        {
            var inv = Prepare(input);
            var c = computed ?? Calc.Calculate(inv);
            var cur = c.Currency;
            var credit = inv.Kind == "credit-note";
            var root = credit ? "CreditNote" : "Invoice";
            var w = new XmlOut();
            void M(string name, double x, string currency = null) => w.El(name, Num.Amt(x), ("currencyID", currency ?? cur));
            w.Open(root, ("xmlns", credit ? NsCredit : NsInvoice), ("xmlns:cac", NsCac), ("xmlns:cbc", NsCbc));
            w.El("cbc:CustomizationID", CustomizationId).El("cbc:ProfileID", ProfileId).El("cbc:ProfileExecutionID", c.TransactionType);
            w.El("cbc:ID", inv.Number).El("cbc:UUID", inv.Uuid).El("cbc:IssueDate", inv.IssueDate).El("cbc:IssueTime", inv.IssueTime);
            if (!credit) w.El("cbc:DueDate", inv.DueDate);
            w.El(credit ? "cbc:CreditNoteTypeCode" : "cbc:InvoiceTypeCode", inv.TypeCode).El("cbc:Note", inv.Note);
            w.El("cbc:DocumentCurrencyCode", cur);
            if (cur != "AED") w.El("cbc:TaxCurrencyCode", "AED");
            w.El("cbc:BuyerReference", inv.BuyerReference);
            var per = inv.Period;
            w.Group("cac:InvoicePeriod", () => w.El("cbc:StartDate", per.Start).El("cbc:EndDate", per.End).El("cbc:DescriptionCode", per.Frequency), per != null);
            var cn = inv.CreditNote ?? new CreditNoteInfo();
            if (credit) w.Group("cac:DiscrepancyResponse", () => w.El("cbc:ResponseCode", cn.Reason), Has(cn.Reason));
            w.Group("cac:OrderReference", () => w.El("cbc:ID", inv.OrderReference), Has(inv.OrderReference));
            w.Group("cac:BillingReference", () => w.Group("cac:InvoiceDocumentReference", () => w.El("cbc:ID", cn.InvoiceNumber).El("cbc:IssueDate", cn.InvoiceDate)), Has(cn.InvoiceNumber));
            if (cur != "AED") w.Group("cac:AdditionalDocumentReference", () => w.El("cbc:ID", "AED").El("cbc:DocumentTypeCode", "aedtotal-incl-vat").El("cbc:DocumentDescription", Num.Amt(c.Aed.TotalInclVat)));
            w.Group("cac:AccountingSupplierParty", () => WriteParty(w, inv.Seller, true));
            w.Group("cac:AccountingCustomerParty", () => WriteParty(w, inv.Buyer, false));
            w.Group("cac:BuyerCustomerParty", () => w.Group("cac:Party", () => w.Group("cac:PartyIdentification", () => w.El("cbc:ID", inv.FreeZoneBeneficiaryId))), Has(inv.FreeZoneBeneficiaryId));
            w.Group("cac:SellerSupplierParty", () => w.Group("cac:Party", () => w.Group("cac:PartyIdentification", () => w.El("cbc:ID", inv.PrincipalTrn))), Has(inv.PrincipalTrn));
            var d = inv.Delivery ?? new Delivery();
            w.Group("cac:Delivery", () =>
            {
                w.El("cbc:ActualDeliveryDate", d.Date);
                w.Group("cac:DeliveryLocation", () => w.Group("cac:Address", () => WriteAddress(w, d.Address)), d.Address != null);
                w.Group("cac:DeliveryParty", () => w.Group("cac:PartyName", () => w.El("cbc:Name", d.PartyName)), Has(d.PartyName));
            }, Has(d.Date) || d.Address != null || Has(d.PartyName));
            w.Group("cac:DeliveryTerms", () => w.El("cbc:ID", d.Incoterms, ("schemeID", "Incoterms")), Has(d.Incoterms));
            var p = inv.Payment ?? new Payment();
            w.Group("cac:PaymentMeans", () =>
            {
                w.El("cbc:PaymentMeansCode", p.Means);
                var card = p.Card;
                w.Group("cac:CardAccount", () => w.El("cbc:PrimaryAccountNumberID", "XXXXXXXXXXXX" + card.Last4).El("cbc:NetworkID", Has(card.Network) ? card.Network : "NA").El("cbc:HolderName", card.Holder), card != null);
                w.Group("cac:PayeeFinancialAccount", () => w.El("cbc:ID", p.AccountId).El("cbc:Name", p.AccountName), Has(p.AccountId));
            }, Has(p.Means));
            w.Group("cac:PaymentTerms", () => w.El("cbc:Note", p.Terms), Has(p.Terms));
            foreach (var a in inv.Allowances ?? new List<AllowanceCharge>()) WriteAllowanceCharge(w, a, false, cur);
            foreach (var a in inv.Charges ?? new List<AllowanceCharge>()) WriteAllowanceCharge(w, a, true, cur);
            if (cur != "AED") w.Group("cac:TaxExchangeRate", () => w.El("cbc:SourceCurrencyCode", cur).El("cbc:TargetCurrencyCode", "AED").El("cbc:CalculationRate", Num.Q(c.Fx)));
            w.Group("cac:TaxTotal", () =>
            {
                M("cbc:TaxAmount", c.Totals.Tax);
                foreach (var b in c.Breakdown)
                    w.Group("cac:TaxSubtotal", () => { M("cbc:TaxableAmount", b.Taxable); M("cbc:TaxAmount", b.Tax); WriteTaxCategory(w, "cac:TaxCategory", new Vat { Category = b.Category, Rate = b.Rate }, false); });
            });
            if (cur != "AED") w.Group("cac:TaxTotal", () => M("cbc:TaxAmount", c.Aed.Tax, "AED"));
            var t = c.Totals;
            w.Group("cac:LegalMonetaryTotal", () =>
            {
                M("cbc:LineExtensionAmount", t.LineExtension); M("cbc:TaxExclusiveAmount", t.TaxExclusive); M("cbc:TaxInclusiveAmount", t.TaxInclusive);
                if (inv.Allowances?.Count > 0) M("cbc:AllowanceTotalAmount", t.Allowances);
                if (inv.Charges?.Count > 0) M("cbc:ChargeTotalAmount", t.Charges);
                if (t.Prepaid != 0) M("cbc:PrepaidAmount", t.Prepaid);
                if (t.Rounding != 0) M("cbc:PayableRoundingAmount", t.Rounding);
                M("cbc:PayableAmount", t.Payable);
            });
            foreach (var l in c.Lines)
            {
                var ln = l.Line;
                var unit = Has(ln.Unit) ? ln.Unit : "H87";
                w.Group(credit ? "cac:CreditNoteLine" : "cac:InvoiceLine", () =>
                {
                    w.El("cbc:ID", l.Id);
                    w.El(credit ? "cbc:CreditedQuantity" : "cbc:InvoicedQuantity", Num.Q(ln.Quantity ?? 0), ("unitCode", unit));
                    M("cbc:LineExtensionAmount", l.Net);
                    if ((ln.Discount ?? 0) != 0)
                        w.Group("cac:AllowanceCharge", () => { w.El("cbc:ChargeIndicator", "false").El("cbc:AllowanceChargeReasonCode", "95").El("cbc:AllowanceChargeReason", Has(ln.DiscountReason) ? ln.DiscountReason : "Discount"); M("cbc:Amount", ln.Discount.Value); });
                    if ((ln.Charge ?? 0) != 0)
                        w.Group("cac:AllowanceCharge", () => { w.El("cbc:ChargeIndicator", "true").El("cbc:AllowanceChargeReason", Has(ln.ChargeReason) ? ln.ChargeReason : "Charge"); M("cbc:Amount", ln.Charge.Value); });
                    w.Group("cac:Item", () =>
                    {
                        w.El("cbc:Description", Has(ln.Description) ? ln.Description : ln.Name).El("cbc:Name", ln.Name);
                        w.Group("cac:SellersItemIdentification", () => w.El("cbc:ID", ln.SellerItemId), Has(ln.SellerItemId));
                        var sid = ln.StandardItemId;
                        w.Group("cac:StandardItemIdentification", () => w.El("cbc:ID", sid.Id, ("schemeID", sid.Scheme)), sid != null);
                        w.Group("cac:AdditionalItemIdentification", () => w.El("cbc:ID", ln.ServiceCode, ("schemeID", "SAC")), Has(ln.ServiceCode));
                        w.Group("cac:CommodityClassification", () => w.El("cbc:NatureCode", ln.ReverseChargeType).El("cbc:CommodityCode", ln.ItemType).El("cbc:ItemClassificationCode", ln.HsCode, ("listID", "HS")),
                            Has(ln.ItemType) || Has(ln.HsCode) || Has(ln.ReverseChargeType));
                        WriteTaxCategory(w, "cac:ClassifiedTaxCategory", ln.Vat, true);
                    });
                    w.Group("cac:Price", () =>
                    {
                        M("cbc:PriceAmount", ln.Price ?? 0);
                        w.El("cbc:BaseQuantity", Num.Q(l.BaseQuantity), ("unitCode", unit));
                        w.Group("cac:AllowanceCharge", () => { w.El("cbc:ChargeIndicator", "false"); M("cbc:Amount", l.PriceDiscount); M("cbc:BaseAmount", l.GrossPrice); });
                    });
                    w.Group("cac:ItemPriceExtension", () =>
                    {
                        M("cbc:Amount", l.AedAmount, "AED");
                        if (l.AedVat.HasValue) w.Group("cac:TaxTotal", () => M("cbc:TaxAmount", l.AedVat.Value, "AED"));
                    });
                });
            }
            w.Close(root);
            return w.ToString();
        }

        static void WriteParty(XmlOut w, Party p, bool seller)
        {
            w.Group("cac:Party", () =>
            {
                var ep = p.Endpoint ?? (Has(p.Tin) ? new Endpoint { Scheme = "0235", Id = p.Tin } : null);
                w.El("cbc:EndpointID", ep?.Id, ("schemeID", ep?.Scheme));
                w.Group("cac:PartyName", () => w.El("cbc:Name", p.TradingName), Has(p.TradingName));
                w.Group("cac:PostalAddress", () => WriteAddress(w, p.Address));
                w.Group("cac:PartyTaxScheme", () => { w.El("cbc:CompanyID", p.Trn); w.Group("cac:TaxScheme", () => w.El("cbc:ID", "VAT")); }, Has(p.Trn));
                w.Group("cac:PartyTaxScheme", () => { w.El("cbc:CompanyID", p.Tin); w.Group("cac:TaxScheme", () => w.El("cbc:ID", "TAX")); }, seller && !Has(p.Trn) && Has(p.Tin));
                w.Group("cac:PartyLegalEntity", () =>
                {
                    w.El("cbc:RegistrationName", p.Name);
                    var l = p.LegalId;
                    if (l != null) w.El("cbc:CompanyID", l.Id, ("schemeAgencyID", l.Type), ("schemeAgencyName", l.Type == "PAS" ? l.PassportCountry : l.Authority));
                });
                var ct = p.Contact ?? new Contact();
                w.Group("cac:Contact", () => w.El("cbc:Name", ct.Name).El("cbc:Telephone", ct.Phone).El("cbc:ElectronicMail", ct.Email), Has(ct.Name) || Has(ct.Phone) || Has(ct.Email));
            });
        }

        static void WriteAddress(XmlOut w, Address a)
        {
            a = a ?? new Address();
            w.El("cbc:StreetName", a.Street).El("cbc:AdditionalStreetName", a.Street2).El("cbc:CityName", a.City).El("cbc:PostalZone", a.PostalCode).El("cbc:CountrySubentity", a.Emirate);
            w.Group("cac:Country", () => w.El("cbc:IdentificationCode", (Has(a.Country) ? a.Country : "AE").ToUpperInvariant()));
        }

        static void WriteTaxCategory(XmlOut w, string tag, Vat v, bool withExemption)
        {
            var rate = Calc.RateOf(v);
            w.Group(tag, () =>
            {
                w.El("cbc:ID", v.Category).El("cbc:Percent", rate.HasValue ? Num.Q(rate.Value) : null);
                if (withExemption && v.Category == "E") w.El("cbc:TaxExemptionReasonCode", v.ExemptionCode).El("cbc:TaxExemptionReason", v.ExemptionReason);
                w.Group("cac:TaxScheme", () => w.El("cbc:ID", "VAT"));
            });
        }

        static void WriteAllowanceCharge(XmlOut w, AllowanceCharge a, bool charge, string cur)
        {
            w.Group("cac:AllowanceCharge", () =>
            {
                w.El("cbc:ChargeIndicator", charge ? "true" : "false").El("cbc:AllowanceChargeReasonCode", a.ReasonCode).El("cbc:AllowanceChargeReason", a.Reason);
                w.El("cbc:Amount", Num.Amt(a.Amount), ("currencyID", cur));
                var v = a.Vat; var rate = Calc.RateOf(v);
                w.Group("cac:TaxCategory", () =>
                {
                    w.El("cbc:ID", v.Category).El("cbc:Percent", rate.HasValue ? Num.Q(rate.Value) : (v.Category == "E" ? "0" : null));
                    if (v.Category == "E") w.El("cbc:TaxExemptionReasonCode", v.ExemptionCode).El("cbc:TaxExemptionReason", v.ExemptionReason);
                    w.Group("cac:TaxScheme", () => w.El("cbc:ID", "VAT"));
                });
            });
        }
    }
}
