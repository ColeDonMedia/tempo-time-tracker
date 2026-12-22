using System.Windows.Media;

namespace Tempo;

/// <summary>One line of a client statement: an invoice (Charge) or a payment (Paid), with the running balance after it.</summary>
public record StatementLine(DateTime Date, string Number, bool IsPayment, string Method, decimal Charge, decimal Paid, decimal Balance);

/// <summary>One currency's part of a client statement. Aging = not yet due, 1-30, 31-60, 61-90 and over 90 days overdue at the end date.</summary>
public class Statement
{
    public string Currency = "";
    public decimal Opening, Charged, Received, Closing;
    public List<StatementLine> Lines = new();
    public decimal[] Aging = new decimal[5];
}

/// <summary>Client statements and payment receipts: the numbers, and their PDFs. No UI.</summary>
public static class Statements
{
    static DateTime Local(Invoice inv, DateTime utc)
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(inv.TimeZoneId); } catch { tz = TimeZoneInfo.Local; }
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
    }

    /// <summary>The money received on an invoice. One marked paid without (enough) payment rows counts the rest on the day it was marked.</summary>
    public static List<Payment> PaymentsOf(Invoice inv)
    {
        var list = inv.Payments.OrderBy(p => p.DateUtc).ToList();
        var rest = inv.GrandTotal - inv.AmountPaid;
        if (inv.Status == "Paid" && rest > 0) list.Add(new Payment { Id = "", DateUtc = inv.PaidUtc ?? inv.IssuedUtc, Amount = rest });
        return list;
    }

    static bool Mine(Invoice inv, Client c, Workspace d) =>
        InvoiceContacts.ClientOf(inv, d) is { } owner ? owner.Id == c.Id : string.Equals(inv.ClientName.Trim(), c.Name.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>What a client owed before the range, what was invoiced and received in it, and what is open at its end, one section per currency.</summary>
    public static List<Statement> For(Client c, DateTime fromLocal, DateTime toLocal, Workspace d)
    {
        var from = fromLocal.Date; var to = toLocal.Date;
        var result = new List<Statement>();
        var mine = d.Invoices.Where(i => i.Kind == "Invoice" && i.Status != "Void" && Mine(i, c, d) && Local(i, i.IssuedUtc).Date <= to);
        foreach (var group in mine.GroupBy(i => i.Currency.ToUpperInvariant()).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var s = new Statement { Currency = group.Key };
            var lines = new List<StatementLine>();
            foreach (var i in group)
            {
                var issued = Local(i, i.IssuedUtc).Date;
                if (issued < from) s.Opening += i.GrandTotal;
                else lines.Add(new(issued, i.Number, false, "", i.GrandTotal, 0, 0));
                var open = i.GrandTotal;
                foreach (var p in PaymentsOf(i))
                {
                    var day = Local(i, p.DateUtc).Date;
                    if (day > to) continue;
                    open -= p.Amount;
                    if (day < from) s.Opening -= p.Amount;
                    else lines.Add(new(day, i.Number, true, PaymentMethods.Of(p), 0, p.Amount, 0));
                }
                if (open > 0)
                {
                    int late = (to - Local(i, i.DueUtc).Date).Days;
                    s.Aging[late <= 0 ? 0 : late <= 30 ? 1 : late <= 60 ? 2 : late <= 90 ? 3 : 4] += open;
                }
            }
            var running = s.Opening;
            foreach (var l in lines.OrderBy(l => l.Date).ThenBy(l => l.IsPayment).ThenBy(l => l.Number, StringComparer.Ordinal))
            {
                running += l.Charge - l.Paid;
                s.Lines.Add(l with { Balance = running });
            }
            s.Charged = lines.Sum(l => l.Charge); s.Received = lines.Sum(l => l.Paid); s.Closing = running;
            if (s.Lines.Count > 0 || s.Closing != 0) result.Add(s);
        }
        return result;
    }

    /// <summary>What was still owed right after one payment (not what is owed today).</summary>
    public static decimal BalanceAfter(Invoice inv, Payment payment)
    {
        decimal paid = 0;
        foreach (var p in PaymentsOf(inv))
        {
            paid += p.Amount;
            if (ReferenceEquals(p, payment)) break;
        }
        return Math.Max(0, inv.GrandTotal - paid);
    }

    // ---------------- PDF ----------------
    static Color Hex(string h) => (Color)ColorConverter.ConvertFromString(h);
    static readonly Color Ink = Hex("#1E2B34"), Muted = Hex("#5E6A74"), Faint = Hex("#8A949C"), Rule = Hex("#DDE2E0"), Blue = Hex("#0068F0");
    const double M = 44;

    /// <summary>A page writer with a running position that starts a new page when the next block does not fit.</summary>
    sealed class Doc
    {
        public readonly PdfWriter W = new();
        public PdfWriter.Page Page;
        public double Y = M;
        public readonly double Width, Height;
        public Doc(string currency)
        {
            bool letter = Fmt.UsLetter(currency);
            Width = letter ? 612 : 595.28; Height = letter ? 792 : 841.89;
            Page = W.AddPage(Width, Height);
        }
        public double Right => Width - M;
        public void Room(double need) { if (Y + need > Height - M) { Page = W.AddPage(Width, Height); Y = M; } }
        public void Para(double x, double width, string text, double size, bool bold, Color color)
        {
            foreach (var line in W.Wrap(text, width, size, bold)) { Room(size * 1.35); Page.Text(x, Y, line, size, bold, color); Y += size * 1.35; }
        }

        /// <summary>Who it is from (left), what it is (right), then who it is for.</summary>
        public void Head(string title, string date, Invoice from, string to, string toEmail, string toAddress, string lang)
        {
            var name = string.IsNullOrWhiteSpace(from.StudioName) ? Loc.For(lang, "Your studio") : from.StudioName;
            Page.TextRight(Right, Y - 2, title, 22, true, Blue);
            Page.TextRight(Right, Y + 30, date, 10, false, Muted);
            var width = (Width - 2 * M) * 0.5;
            Para(M, width, name, 17, true, Ink);
            foreach (var t in new[] { from.StudioEmail, from.StudioAddress }) if (!string.IsNullOrWhiteSpace(t)) Para(M, width, t, 10, false, Muted);
            Y = Math.Max(Y, M + 48) + 12;
            Page.Line(M, Y, Right, Y, 0.8, Rule); Y += 16;
            Page.Text(M, Y, Loc.For(lang, "BILL TO"), 8, true, Faint); Y += 13;
            Para(M, width, to, 11, true, Ink);
            foreach (var t in new[] { toEmail, toAddress }) if (!string.IsNullOrWhiteSpace(t)) Para(M, width, t, 10, false, Muted);
            Y += 20;
        }

        public void Pair(string label, string value, bool big = false)
        {
            Room(big ? 26 : 16);
            Page.Text(Right - 250, Y + (big ? 3 : 0), label, big ? 12 : 10, true, big ? Ink : Muted);
            Page.TextRight(Right, Y, value, big ? 15 : 10, true, big ? Blue : Ink);
            Y += big ? 26 : 16;
        }
    }

    public static void WritePdf(Client c, List<Statement> statements, DateTime fromLocal, DateTime toLocal, string lang, string path)
    {
        string Tr(string s) => Loc.For(lang, s);
        string D(DateTime d) => Fmt.Date(d, lang);
        // the header is taken from the newest invoice to this client, which carries the studio details it was issued with
        var latest = State.Data.Invoices.Where(i => Mine(i, c, State.Data)).OrderByDescending(i => i.IssuedUtc).FirstOrDefault() ?? new Invoice();
        var doc = new Doc(statements.FirstOrDefault()?.Currency ?? latest.Currency);
        doc.Head(Tr("STATEMENT"), D(fromLocal) + " – " + D(toLocal), latest, c.Name, c.Email, c.Address, lang);

        double cw = doc.Width - 2 * M;
        double xDate = M, xText = M + cw * 0.17, rCharge = M + cw * 0.66, rPaid = M + cw * 0.82, rBal = doc.Right;
        foreach (var s in statements)
        {
            string Mo(decimal v) => Fmt.Money(v, s.Currency);
            void Columns()
            {
                doc.Page.Text(xDate, doc.Y, Tr("DATE"), 8, true, Faint);
                doc.Page.Text(xText, doc.Y, Tr("DESCRIPTION"), 8, true, Faint);
                doc.Page.TextRight(rCharge, doc.Y, Tr("INVOICED"), 8, true, Faint);
                doc.Page.TextRight(rPaid, doc.Y, Tr("RECEIVED"), 8, true, Faint);
                doc.Page.TextRight(rBal, doc.Y, Tr("BALANCE"), 8, true, Faint);
                doc.Y += 14;
                doc.Page.Line(M, doc.Y, doc.Right, doc.Y, 1, Rule); doc.Y += 6;
            }
            doc.Room(90);
            if (statements.Count > 1) { doc.Page.Text(M, doc.Y, s.Currency, 12, true, Ink); doc.Y += 20; }
            Columns();
            doc.Page.Text(xText, doc.Y, Tr("Opening balance"), 10, false, Muted); doc.Page.TextRight(rBal, doc.Y, Mo(s.Opening), 10, true, Ink); doc.Y += 16;
            foreach (var l in s.Lines)
            {
                var text = l.IsPayment
                    ? Tr("Payment") + "  " + l.Number + (l.Method.Length > 0 ? "  ·  " + Tr(l.Method) : "")
                    : Tr("Invoice") + "  " + l.Number;
                var wrapped = doc.W.Wrap(text, rCharge - 70 - xText, 10, false);
                if (doc.Y + wrapped.Count * 13.5 + 3 > doc.Height - M) { doc.Page = doc.W.AddPage(doc.Width, doc.Height); doc.Y = M; Columns(); }
                doc.Page.Text(xDate, doc.Y, D(l.Date), 10, false, Muted);
                if (!l.IsPayment) doc.Page.TextRight(rCharge, doc.Y, Mo(l.Charge), 10, false, Ink);
                else doc.Page.TextRight(rPaid, doc.Y, Mo(l.Paid), 10, false, Ink);
                doc.Page.TextRight(rBal, doc.Y, Mo(l.Balance), 10, false, Ink);
                foreach (var w in wrapped) { doc.Page.Text(xText, doc.Y, w, 10, false, Ink); doc.Y += 13.5; }
                doc.Y += 3;
            }
            doc.Y += 8;
            doc.Pair(Tr("BALANCE DUE"), Mo(s.Closing), true);
            if (s.Aging.Sum() > 0)
            {
                doc.Room(36);
                var heads = new[] { Tr("Not yet due"), Tr("1–30 days"), Tr("31–60 days"), Tr("61–90 days"), Tr("Over 90 days") };
                for (int i = 0; i < 5; i++)
                {
                    double r = M + cw * (i + 1) / 5;
                    doc.Page.TextRight(r, doc.Y, heads[i], 8, true, Faint);
                    doc.Page.TextRight(r, doc.Y + 13, Mo(s.Aging[i]), 10, true, Ink);
                }
                doc.Y += 36;
            }
            doc.Y += 14;
        }
        doc.W.Save(path, Tr("STATEMENT") + " " + c.Name);
    }

    public static void WriteReceipt(Invoice inv, Payment p, string path)
    {
        var lang = inv.Language;
        string Tr(string s) => Loc.For(lang, s);
        string Mo(decimal v) => Fmt.Money(v, inv.Currency);
        var doc = new Doc(inv.Currency);
        var day = Fmt.Date(Local(inv, p.DateUtc), lang);
        doc.Head(Tr("RECEIPT"), day, inv, inv.ClientName, inv.ClientEmail, inv.ClientAddress, lang);
        doc.Pair(Tr("Invoice"), inv.Number);
        doc.Pair(Tr("Payment date"), day);
        var method = PaymentMethods.Of(p);
        if (method.Length > 0) doc.Pair(Tr("Payment method"), Tr(method));
        if (!string.IsNullOrWhiteSpace(p.Reference)) doc.Pair(Tr("Reference"), p.Reference);
        doc.Pair(Tr("Invoice total"), Mo(inv.GrandTotal));
        doc.Y += 6; doc.Page.Line(doc.Right - 250, doc.Y, doc.Right, doc.Y, 0.8, Rule); doc.Y += 10;
        doc.Pair(Tr("Amount received"), Mo(p.Amount), true);
        doc.Pair(Tr("Balance after this payment"), Mo(BalanceAfter(inv, p)));
        doc.Y += 16;
        doc.Para(M, doc.Width - 2 * M, Tr("Thank you for your payment."), 10, false, Muted);
        doc.W.Save(path, Tr("RECEIPT") + " " + inv.Number);
    }
}
