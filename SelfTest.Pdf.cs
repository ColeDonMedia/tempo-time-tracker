using System.IO;

namespace Tempo;

// Dev-only: the self-test writes a gallery of sample PDFs next to its result file (only reachable with TEMPO_DATA_DIR set, like every dev flag),
// so a person can rasterize and look at units, job sites, payment methods and non-USD currencies in every template.
public static partial class SelfTest
{
    static Invoice GallerySample(string template, bool mixed, string currency = "USD", string lang = "en")
    {
        var inv = new Invoice
        {
            Language = lang, Number = "INV-2026-014", ProjectName = "Kitchen renovation", ClientName = "Dana Whitfield Construction & Design Ltd", ClientEmail = "dana@whitfield.example",
            ClientAddress = "400 Market Street, Suite 12\nSan Francisco, CA 94111", PoNumber = "PO-7731", Template = template, Currency = currency,
            IssuedUtc = DateTime.UtcNow, DueUtc = DateTime.UtcNow.AddDays(14), PeriodFrom = DateTime.Today.AddDays(-30), PeriodTo = DateTime.Today, TimeZoneId = "UTC",
            StudioName = "Studio North", StudioEmail = "hello@studionorth.example", StudioAddress = "12 Harbour Street\nPortland, OR 97201",
            TaxLabel = "Sales tax", TaxPercent = 8.5m, Note = "Thank you for your business.", PaymentInstructions = "Bank transfer to the account on file."
        };
        inv.Lines.Add(new InvoiceLine { Kind = "Time", Description = "Site measurement and layout", Hours = 3.5m, Rate = 95m, Amount = 332.5m });
        inv.Lines.Add(new InvoiceLine { Kind = "Time", Description = "Install cabinets, trim and finish carpentry for the north wall including all the hardware, adjustment of doors and drawers, caulking and touch-up paint, and a final walkthrough with the client to confirm everything is level and working", Hours = 12.25m, Rate = 95m, Amount = 1163.75m });
        if (mixed)
        {
            inv.JobSiteAddress = "88 Cedar Lane, Unit 4\nOakland, CA 94607";
            inv.Lines.Add(new InvoiceLine { Kind = "Custom", Description = "Cabinet pull, brushed brass", Hours = 3m, Rate = 24.5m, Amount = 73.5m, Unit = "each" });
            inv.Lines.Add(new InvoiceLine { Kind = "Custom", Description = "Porcelain floor tile", Hours = 126.5m, Rate = 6.75m, Amount = 853.88m, Unit = "sq ft" });
            inv.Lines.Add(new InvoiceLine { Kind = "Custom", Description = "Delivery", Hours = 1m, Rate = 40m, Amount = 40m, Unit = "twelve chars" });
            inv.Lines.Add(new InvoiceLine { Kind = "Expense", Description = "Dumpster rental", Amount = 120m });
            inv.Payments.Add(new Payment { Amount = 500m, DateUtc = DateTime.UtcNow.AddDays(-9), Method = "Venmo" });
            inv.Payments.Add(new Payment { Amount = 250m, DateUtc = DateTime.UtcNow.AddDays(-4), Method = "Bank transfer" });
            inv.Payments.Add(new Payment { Amount = 100m, DateUtc = DateTime.UtcNow.AddDays(-2), Method = "" });
        }
        InvoiceService.ApplyTotals(inv);
        return inv;
    }

    static void PdfGallery()
    {
        var keep = State.Data; var keepLang = Loc.Current;
        try
        {
            State.Data = new Workspace(); State.Normalize();
            var cases = new List<(string Name, Invoice Inv)>();
            foreach (var t in new[] { "Classic", "Minimal", "Bold" }) cases.Add(("mixed-" + t, GallerySample(t, true)));
            foreach (var t in new[] { "Classic", "Minimal", "Bold" }) cases.Add(("hourly-" + t, GallerySample(t, false)));
            cases.Add(("eur-de-Classic", GallerySample("Classic", true, "EUR", "de")));
            cases.Add(("jpy-Bold", GallerySample("Bold", true, "JPY", "en")));
            foreach (var (name, inv) in cases)
            {
                var path = Path.Combine(OutDir, "gallery-" + name + ".pdf");
                InvoiceService.WritePdf(inv, path);
                Check("pdf gallery: " + name + " is written", File.Exists(path) && new FileInfo(path).Length > 1000);
            }
        }
        finally { State.Data = keep; Loc.Set(keepLang); }
    }
}
