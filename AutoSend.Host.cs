using System.IO;

namespace Tempo;

/// <summary>
/// Glue between the unattended sender and the running app: one engine per open data folder, fed from the live data, the DPAPI password
/// and the real SMTP transport. The UI thread runs Begin/Finish; only the network call runs on a worker.
/// </summary>
public static class AutoSendHost
{
    static AutoSendLocal? local; static string? localDir;
    static AutoReminderEngine? engine; static Workspace? engineData; static string? engineDir;
    static bool running;
    public static IMailTransport Transport = new SmtpTransport();   // replaced in tests

    /// <summary>False once the data (a restore, a different folder) was replaced after this engine was made, so a running loop knows to stop using it.</summary>
    public static bool IsCurrent(AutoReminderEngine eng) => ReferenceEquals(eng, engine) && ReferenceEquals(engineData, State.Data) && engineDir == State.Dir;

    static (DateTime At, bool Stripe, bool Square) keys;
    static (bool Configured, DateTime? At, string? Error) Svc(bool has, DateTime? at, string? err) => (has, at, err);
    /// <summary>Whether the last Stripe/Square payment check is recent enough to trust that nothing was paid unseen. The key lookup is cached for a minute.</summary>
    static bool PaymentsFresh(string dir)
    {
        if (DateTime.UtcNow - keys.At > TimeSpan.FromMinutes(1)) keys = (DateTime.UtcNow, SecretStore.Has(dir, IntegrationClient.Stripe), SecretStore.Has(dir, IntegrationClient.Square));
        return PaymentsFreshFrom(keys.Stripe, keys.Square);
    }
    internal static bool PaymentsFreshFrom(bool stripe, bool square) =>
        AutoReminders.PaymentsFresh(DateTime.UtcNow, Svc(stripe, IntegrationClient.LastStripeOkUtc, IntegrationClient.LastStripeError), Svc(square, IntegrationClient.LastSquareOkUtc, IntegrationClient.LastSquareError));

    public static AutoSendLocal Local
    {
        get { if (local == null || localDir != State.Dir) { local = AutoSendLocal.Load(State.Dir); localDir = State.Dir; engine = null; } return local; }
    }

    public static AutoReminderEngine Engine
    {
        get
        {
            var l = Local;
            if (engine == null || !ReferenceEquals(engineData, State.Data) || engineDir != State.Dir)
            {
                var dir = State.Dir; var d = State.Data;
                engine = new AutoReminderEngine(d, l, ReminderLocal.Current, Transport, () => DateTime.UtcNow, State.Tz,
                    () => SmtpSecret.Get(dir, d.Settings.SmtpHost, d.Settings.SmtpUser), RenderPdf, State.Save, () => l.Save(dir),
                    line => AutoSendLocal.AppendLog(dir, line), null, () => PaymentsFresh(dir));
                engineData = State.Data; engineDir = dir;
            }
            return engine;
        }
    }

    static byte[] RenderPdf(Invoice inv)
    {
        var path = InvoiceService.EmailPdfPath(inv);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        InvoiceService.WritePdf(inv, path);
        return File.ReadAllBytes(path);
    }

    /// <summary>One pass: prepare on the UI thread, send on a worker, record on the UI thread. Safe to call on a timer.</summary>
    public static async Task TickAsync()
    {
        if (running) return;
        running = true;
        try
        {
            for (int guard = 0; guard < 50; guard++)
            {
                var eng = Engine;   // fetched each round: after a restore or folder change the old engine is never used again
                var job = eng.Begin();
                if (job == null) break;
                var result = await Task.Run(() => { try { return Transport.Send(job.Config, job.Password, job.Mail); } catch (Exception ex) { return new SendResult(SendOutcome.Uncertain, ex.GetType().Name); } });
                Engine.Finish(job, result);   // the current engine records it (a replaced workspace still gets the result)
                if (!IsCurrent(eng)) break;
                if (result.Outcome != SendOutcome.Accepted && result.Outcome != SendOutcome.RecipientRejected) break;
            }
            State.Notify();
        }
        catch (Exception ex) { try { AutoSendLocal.AppendLog(State.Dir, $"{DateTime.UtcNow:O} host error {ex.GetType().Name}"); } catch { } }
        finally { running = false; }
    }

    /// <summary>Sends the test message to the from-address on a worker.</summary>
    public static Task<SendResult> SendTestAsync()
    {
        var eng = Engine;
        return Task.Run(() => eng.SendTest());
    }
}
