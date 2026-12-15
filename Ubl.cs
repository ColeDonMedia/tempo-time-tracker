using System.IO;
using System.Globalization;
using System.Text;
using System.Xml;

namespace Tempo;

/// <summary>
/// UBL 2.1 invoice XML in the shape of Peppol BIS Billing 3.0 (customization/profile ids, parties, lines, tax breakdown, monetary totals, payment means).
/// Best effort: it is NOT validated against the official Peppol / EN16931 schematron. Tempo stores addresses as free text and has no country code, bank account or
/// endpoint registry, so those mandatory-for-Peppol parts are approximated or left out. Factur-X / ZUGFeRD (PDF/A-3 with embedded XML) is not implemented.
/// Pure and deterministic: same invoice in, same text out, invariant culture.
/// </summary>
public static class Ubl
{
    const string NsInvoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    const string NsCac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    const string NsCbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public const string CustomizationId = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0";
    public const string ProfileId = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";

    /// <summary>The invoice as UBL XML text (UTF-8 declaration, two-space indent, LF line ends). Quotes are refused.</summary>
    public static string Build(Invoice inv)
    {
        if (inv.Kind == "Quote") throw new InvoiceException("A quote can't be sent as an e-invoice. Convert it to an invoice first.");
        var inv_ = CultureInfo.InvariantCulture;
        int dec = Fmt.Decimals(inv.Currency);
        string cur = Clean(inv.Currency);
        string Amt(decimal v) => v.ToString("F" + dec, inv_);
        string Pct(decimal v) => v.ToString("0.##", inv_);
        string Qty(decimal v) => v.ToString("0.####", inv_);
        string Price(decimal v) => dec == 0 ? Amt(v) : v.ToString("0.00##", inv_);
        TimeZoneInfo tz; try { tz = TimeZoneInfo.FindSystemTimeZoneById(inv.TimeZoneId); } catch { tz = TimeZoneInfo.Local; }
        string Day(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz).ToString("yyyy-MM-dd", inv_);

        decimal taxable = inv.Subtotal - inv.DiscountAmount;
        var taxLines = InvoiceService.TaxLines(inv);
        // one subtotal per rate: category S (percent), AE for reverse charge, Z when nothing is charged
        var subs = new List<(string Cat, decimal Pct, decimal Base, decimal Tax)>();
        if (inv.ReverseCharge) subs.Add(("AE", 0m, taxable, 0m));
        else if (taxLines.Count == 0) subs.Add(("Z", 0m, taxable, 0m));
        else foreach (var g in taxLines.GroupBy(t => t.Percent))
            subs.Add(("S", g.Key, taxable, g.Sum(t => InvoiceService.TaxFor(taxable, t.Percent))));
        if (inv.LateFeeAmount != 0)
        {
            int z = subs.FindIndex(x => x.Cat == "Z");
            if (z >= 0) subs[z] = ("Z", 0m, subs[z].Base + inv.LateFeeAmount, 0m); else subs.Add(("Z", 0m, inv.LateFeeAmount, 0m));
        }
        var (lineCat, linePct) = inv.ReverseCharge ? ("AE", 0m) : taxLines.Count > 0 ? ("S", taxLines[0].Percent) : ("Z", 0m);
        decimal taxTotal = subs.Sum(x => x.Tax);

        var ms = new MemoryStream();
        var ws = new XmlWriterSettings { Indent = true, IndentChars = "  ", NewLineChars = "\n", NewLineHandling = NewLineHandling.Replace, Encoding = new UTF8Encoding(false), CheckCharacters = false };
        using (var w = XmlWriter.Create(ms, ws))
        {
            void Open(string pfx, string name) => w.WriteStartElement(pfx, name, pfx == "cac" ? NsCac : NsCbc);
            void Text(string name, string value, params (string K, string V)[] attrs)
            {
                Open("cbc", name);
                foreach (var (k, v) in attrs) w.WriteAttributeString(k, Clean(v));
                w.WriteString(Clean(value)); w.WriteEndElement();
            }
            void Money(string name, decimal v) => Text(name, Amt(v), ("currencyID", cur));
            void Close() => w.WriteEndElement();
            void TaxCat(string cat, decimal pct, bool reason)
            {
                Open("cac", "TaxCategory"); Text("ID", cat); Text("Percent", Pct(pct));
                if (reason) { Text("TaxExemptionReasonCode", "VATEX-EU-AE"); Text("TaxExemptionReason", "Reverse charge"); }
                Open("cac", "TaxScheme"); Text("ID", "VAT"); Close(); Close();
            }
            void Party(string role, string name, string email, string address, string taxId)
            {
                Open("cac", role); Open("cac", "Party");
                if (email.Length > 0) Text("EndpointID", email, ("schemeID", "EM"));
                Open("cac", "PartyName"); Text("Name", name); Close();
                if (address.Length > 0) { Open("cac", "PostalAddress"); Text("StreetName", string.Join(", ", address.Split('\n', '\r').Select(x => x.Trim()).Where(x => x.Length > 0))); Close(); }
                if (taxId.Length > 0) { Open("cac", "PartyTaxScheme"); Text("CompanyID", taxId); Open("cac", "TaxScheme"); Text("ID", "VAT"); Close(); Close(); }
                Open("cac", "PartyLegalEntity"); Text("RegistrationName", name); Close();
                if (email.Length > 0) { Open("cac", "Contact"); Text("ElectronicMail", email); Close(); }
                Close(); Close();
            }

            w.WriteStartDocument();
            w.WriteStartElement("Invoice", NsInvoice);
            w.WriteAttributeString("xmlns", "cac", null, NsCac);
            w.WriteAttributeString("xmlns", "cbc", null, NsCbc);
            Text("CustomizationID", CustomizationId);
            Text("ProfileID", ProfileId);
            Text("ID", inv.Number);
            Text("IssueDate", Day(inv.IssuedUtc));
            Text("DueDate", Day(inv.DueUtc));
            Text("InvoiceTypeCode", "380");
            if (!string.IsNullOrWhiteSpace(inv.Note)) Text("Note", inv.Note.Trim());
            Text("DocumentCurrencyCode", cur);
            if (!string.IsNullOrWhiteSpace(inv.PoNumber)) Text("BuyerReference", inv.PoNumber.Trim());
            Party("AccountingSupplierParty", Name(inv.StudioName, "Supplier"), (inv.StudioEmail ?? "").Trim(), (inv.StudioAddress ?? "").Trim(), (inv.TaxId ?? "").Trim());
            Party("AccountingCustomerParty", Name(inv.ClientName, "Customer"), (inv.ClientEmail ?? "").Trim(), (inv.ClientAddress ?? "").Trim(), (inv.ClientTaxId ?? "").Trim());

            Open("cac", "PaymentMeans"); Text("PaymentMeansCode", "30");
            if (!string.IsNullOrWhiteSpace(inv.PaymentInstructions)) Text("InstructionNote", inv.PaymentInstructions.Trim());
            Text("PaymentID", inv.Number); Close();

            if (inv.DiscountAmount != 0)
            {
                Open("cac", "AllowanceCharge"); Text("ChargeIndicator", "false"); Text("AllowanceChargeReason", "Discount"); Money("Amount", inv.DiscountAmount);
                TaxCat(lineCat, linePct, inv.ReverseCharge); Close();
            }
            if (inv.LateFeeAmount != 0)
            {
                Open("cac", "AllowanceCharge"); Text("ChargeIndicator", "true"); Text("AllowanceChargeReason", "Late fee"); Money("Amount", inv.LateFeeAmount);
                TaxCat("Z", 0m, false); Close();
            }

            Open("cac", "TaxTotal"); Money("TaxAmount", taxTotal);
            foreach (var (cat, pct, bas, tax) in subs)
            {
                Open("cac", "TaxSubtotal"); Money("TaxableAmount", bas); Money("TaxAmount", tax); TaxCat(cat, pct, cat == "AE"); Close();
            }
            Close();

            decimal exclusive = taxable + inv.LateFeeAmount;
            Open("cac", "LegalMonetaryTotal");
            Money("LineExtensionAmount", inv.Subtotal);
            Money("TaxExclusiveAmount", exclusive);
            Money("TaxInclusiveAmount", inv.GrandTotal);
            if (inv.DiscountAmount != 0) Money("AllowanceTotalAmount", inv.DiscountAmount);
            if (inv.LateFeeAmount != 0) Money("ChargeTotalAmount", inv.LateFeeAmount);
            if (inv.AmountPaid != 0) Money("PrepaidAmount", inv.AmountPaid);
            Money("PayableAmount", inv.Balance);
            Close();

            for (int n = 0; n < inv.Lines.Count; n++)
            {
                var l = inv.Lines[n];
                bool timed = l.Kind is "Time" or "" or "Custom";
                string unit = l.Kind is "Time" or "" || (l.Kind == "Custom" && (l.Unit.Length == 0 || l.Unit.Equals("hours", StringComparison.OrdinalIgnoreCase))) ? "HUR" : "C62";
                Open("cac", "InvoiceLine");
                Text("ID", (n + 1).ToString(inv_));
                Text("InvoicedQuantity", timed ? Qty(l.Hours) : "1", ("unitCode", timed ? unit : "C62"));
                Money("LineExtensionAmount", l.Amount);
                Open("cac", "Item"); Text("Name", string.IsNullOrWhiteSpace(l.Description) ? "Item" : l.Description.Trim());
                Open("cac", "ClassifiedTaxCategory"); Text("ID", lineCat); Text("Percent", Pct(linePct));
                Open("cac", "TaxScheme"); Text("ID", "VAT"); Close(); Close(); Close();
                Open("cac", "Price"); Text("PriceAmount", timed ? Price(l.Rate) : Price(l.Amount), ("currencyID", cur)); Close();
                Close();
            }
            w.WriteEndElement();
            w.WriteEndDocument();
        }
        return new UTF8Encoding(false).GetString(ms.ToArray());
    }

    /// <summary>Writes the XML as UTF-8 without a byte-order mark.</summary>
    public static void Save(Invoice inv, string path) => File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(Build(inv)));

    static string Name(string s, string fallback) => string.IsNullOrWhiteSpace(s) ? fallback : s.Trim();

    /// <summary>Drops characters XML 1.0 cannot hold (control characters, lone surrogates) so a stray one never breaks the export.</summary>
    static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[++i]); }
            else if (XmlConvert.IsXmlChar(c)) sb.Append(c);
        }
        return sb.ToString();
    }
}
