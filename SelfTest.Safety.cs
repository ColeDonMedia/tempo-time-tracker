using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tempo;

// Security-review fixes for the AI-assistant and payment changes: persistence of payment tools, one summary notice per inbox pass,
// volume caps, the audit mark, null-safe loading, Undo and the "address set by an assistant" flag.
public static partial class SelfTest
{
    static Invoice SafetyInvoice(string number, decimal total, string clientId = "c1", string clientName = "Acme") => new()
    {
        Number = number, Kind = "Invoice", Status = "Issued", ClientId = clientId, ClientName = clientName, ClientEmail = "ap@acme.example", Currency = "USD", TimeZoneId = "UTC",
        IssuedUtc = DateTime.UtcNow, DueUtc = DateTime.UtcNow.AddDays(14), PeriodFrom = DateTime.UtcNow.Date, PeriodTo = DateTime.UtcNow.Date,
        Lines = { new InvoiceLine { Description = "Work", Hours = 1, Rate = total, Amount = total, Kind = "Custom" } }, Subtotal = total, Total = total
    };

    static string WsJson() => JsonSerializer.Serialize(State.Data);

    static void McpSafetyTests()
    {
        var keep = State.Data; var keepLang = Loc.Current; var keepClock = McpLimits.Clock;
        Loc.Set("en");
        try
        {
            // ---------- 1. payment tools save (headless --mcp loads, runs one tool and exits) ----------
            State.Data = new Workspace(); State.Normalize();
            var d = State.Data; d.Settings.AllowAiChanges = true; d.Settings.CurrencyCode = "USD";
            d.Clients.Add(new Client { Id = "c1", Name = "Acme", Email = "ap@acme.example" });
            d.Projects.Add(new Project { Id = "p1", Name = "Site", Client = "Acme", ClientId = "c1", HourlyRate = 100 });
            d.Invoices.Add(SafetyInvoice("INV-S1", 500m)); d.Invoices.Add(SafetyInvoice("INV-S2", 300m));
            State.Save();
            int changed = 0; Action onChanged = () => changed++; State.Changed += onChanged;
            var rp = Tool("record_payment", "{\"invoice_number\":\"INV-S1\",\"amount\":200,\"method\":\"Cash\"}");
            State.Data = new Workspace(); State.Load();
            var s1 = State.Data.Invoices.First(i => i.Number == "INV-S1");
            Check("safety: record_payment is saved to disk (a fresh load sees the payment)", !rp.IsError && s1.Payments.Count == 1 && s1.Payments[0].Amount == 200m && s1.Balance == 300m, rp.Text + " / payments " + s1.Payments.Count);
            var mp = Tool("mark_paid", "{\"invoice_number\":\"INV-S2\"}");
            State.Data = new Workspace(); State.Load();
            var s2 = State.Data.Invoices.First(i => i.Number == "INV-S2");
            Check("safety: mark_paid is saved to disk (a fresh load sees it paid)", !mp.IsError && s2.Status == "Paid" && s2.Payments.Count == 1, mp.Text + " / " + s2.Status);
            Check("safety: record_payment and mark_paid raise State.Changed so an open window refreshes", changed >= 2, changed.ToString());
            State.Changed -= onChanged;

            // every write tool leaves the file equal to memory
            State.Data = new Workspace(); State.Normalize(); State.Data.Settings.AllowAiChanges = true; State.Data.Settings.CurrencyCode = "USD";
            State.Data.Invoices.Add(SafetyInvoice("INV-S9", 80m, "c9", "Zed")); State.Data.Clients.Add(new Client { Id = "c9", Name = "Zed" }); State.Save();
            var writes = new (string Tool, string Args)[]
            {
                ("add_client", "{\"name\":\"Beta\",\"email\":\"b@beta.example\"}"),
                ("add_project", "{\"name\":\"Roof\",\"client\":\"Beta\",\"hourly_rate\":50}"),
                ("update_project", "{\"project\":\"Roof\",\"append_notes\":\"hello\"}"),
                ("add_milestone", "{\"project\":\"Roof\",\"title\":\"Start\"}"),
                ("complete_milestone", "{\"project\":\"Roof\",\"milestone\":\"Start\"}"),
                ("create_invoice", "{\"client\":\"Beta\",\"amount\":40,\"description\":\"Visit\"}"),
                ("record_payment", "{\"invoice_number\":\"INV-S9\",\"amount\":10}"),
                ("mark_paid", "{\"invoice_number\":\"INV-S9\"}"),
            };
            foreach (var (tool, args) in writes)
            {
                var o = Tool(tool, args);
                var mem = WsJson();
                var fileData = File.ReadAllText(State.DataPath);
                var onDisk = JsonSerializer.Deserialize<Workspace>(fileData, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
                Check($"safety: {tool} is on disk right after the call", !o.IsError && JsonSerializer.Serialize(onDisk) == mem, o.Text);
            }

            // ---------- 2. one summary notice per inbox pass ----------
            ToolOutcome T(string key, string arg) => new() { ToastKey = key, ToastArg = arg };
            Check("safety notice: nothing to say gives no notice", McpInbox.Summarize(new List<ToolOutcome>()) == null && McpInbox.Summarize(new List<ToolOutcome> { ToolOutcome.Ok("x"), ToolOutcome.Fail("y") }) == null);
            Check("safety notice: one change keeps its own sentence", McpInbox.Summarize(new List<ToolOutcome> { T(McpTools.ToastInvoice, "INV-1") }) == "An AI assistant created invoice INV-1");
            var three = McpInbox.Summarize(new List<ToolOutcome> { T(McpTools.ToastInvoice, "INV-1"), T(McpTools.ToastPayment, "INV-1"), T(McpTools.ToastClient, "Acme") });
            Check("safety notice: several changes collapse into one summary naming each", three == "An AI assistant made 3 changes: created invoice INV-1; recorded a payment on INV-1; added client “Acme”", three);
            var many = McpInbox.Summarize(Enumerable.Range(1, 7).Select(i => T(McpTools.ToastPaid, "INV-" + i)).ToList());
            Check("safety notice: a long list is cut with a count of the rest and stays short enough for a tray balloon", many != null && many.StartsWith("An AI assistant made 7 changes: ") && many.Contains("3 more") && many.Length < 255, many);
            Check("safety notice: errors and changes without a notice text are not counted",
                  McpInbox.Summarize(new List<ToolOutcome> { T(McpTools.ToastPaid, "INV-1"), ToolOutcome.Fail("no"), ToolOutcome.Ok("quiet") }) == "An AI assistant marked INV-1 as paid");
            Loc.Set("es");
            var es = McpInbox.Summarize(new List<ToolOutcome> { T(McpTools.ToastInvoice, "INV-1"), T(McpTools.ToastPaid, "INV-1") });
            Check("safety notice: the summary is translated", es != null && es.Contains("2") && !es.Contains("An AI assistant") && !es.Contains("created invoice"), es);
            Loc.Set("en");

            // ---------- 3. volume caps ----------
            var now0 = new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc); var clock = now0; McpLimits.Clock = () => clock;
            State.Data = new Workspace(); State.Normalize(); d = State.Data; d.Settings.AllowAiChanges = true; d.Settings.CurrencyCode = "USD";
            d.Clients.Add(new Client { Id = "c1", Name = "Acme", Email = "ap@acme.example" });
            var ci1 = Tool("create_invoice", "{\"client\":\"Acme\",\"amount\":120,\"description\":\"Faucet repair\"}");
            Check("safety caps: a first invoice is created and marked as the assistant's", !ci1.IsError && d.Invoices.Count == 1 && d.Invoices[0].CreatedBy == "AI assistant" && d.Invoices[0].CreatedUtc == now0, ci1.Text);
            string Snap() => d.Invoices.Count + "|" + d.InvoiceCounter + "|" + WsJson().Length;
            var before = Snap();
            clock = now0.AddMinutes(5);
            var dup = Tool("create_invoice", "{\"client\":\"Acme\",\"amount\":120,\"description\":\"faucet repair\"}");
            Check("safety caps: the same client, amount and description within 10 minutes is refused and tells the user to create it in Tempo",
                  dup.IsError && dup.Text.Contains("10 minutes") && dup.Text.Contains("in Tempo") && Snap() == before, dup.Text);
            var difAmt = Tool("create_invoice", "{\"client\":\"Acme\",\"amount\":121,\"description\":\"Faucet repair\"}");
            var difDesc = Tool("create_invoice", "{\"client\":\"Acme\",\"amount\":120,\"description\":\"Faucet repair 2\"}");
            Check("safety caps: a different amount or description is not a duplicate", !difAmt.IsError && !difDesc.IsError && d.Invoices.Count == 3, difAmt.Text + difDesc.Text);
            clock = now0.AddMinutes(11);
            var again = Tool("create_invoice", "{\"client\":\"Acme\",\"amount\":120,\"description\":\"Faucet repair\"}");
            Check("safety caps: the same invoice is allowed again after 10 minutes", !again.IsError && d.Invoices.Count == 4, again.Text);
            for (int i = 0; i < 16; i++) Tool("create_invoice", "{\"client\":\"Acme\",\"amount\":" + (200 + i) + ",\"description\":\"Job " + i + "\"}");
            Check("safety caps: twenty invoices in an hour are allowed", d.Invoices.Count == 20, d.Invoices.Count.ToString());
            before = Snap();
            var over = Tool("create_invoice", "{\"client\":\"Acme\",\"amount\":999,\"description\":\"One too many\"}");
            Check("safety caps: the 21st invoice in a rolling hour is refused, naming the limit, and changes nothing", over.IsError && over.Text.Contains("20") && Snap() == before, over.Text);
            clock = now0.AddMinutes(73);
            var later = Tool("create_invoice", "{\"client\":\"Acme\",\"amount\":999,\"description\":\"After the hour\"}");
            Check("safety caps: once the hour has passed new invoices are allowed", !later.IsError, later.Text);
            Check("safety caps: invoices made in Tempo itself are never counted",
                  McpLimits.CheckInvoice(new Workspace { Invoices = Enumerable.Range(0, 30).Select(i => { var x = SafetyInvoice("U" + i, 10m); x.CreatedUtc = clock; return x; }).ToList() }, SafetyInvoice("N", 10m), clock) == null);

            State.Data = new Workspace(); State.Normalize(); d = State.Data; d.Settings.AllowAiChanges = true; d.Settings.CurrencyCode = "USD";
            d.Invoices.Add(SafetyInvoice("INV-P1", 1000m));
            for (int i = 0; i < 50; i++) { var r = Tool("record_payment", "{\"invoice_number\":\"INV-P1\",\"amount\":1}"); if (r.IsError) { Check("safety caps: payment " + (i + 1) + " refused too early", false, r.Text); break; } }
            var inv = d.Invoices[0]; before = inv.Payments.Count + "|" + inv.Balance + "|" + inv.Status;
            var p51 = Tool("record_payment", "{\"invoice_number\":\"INV-P1\",\"amount\":1}");
            Check("safety caps: fifty payments per invoice are allowed, the 51st is refused, naming the limit, and changes nothing",
                  p51.IsError && p51.Text.Contains("50") && before == inv.Payments.Count + "|" + inv.Balance + "|" + inv.Status && inv.Payments.Count == 50, p51.Text);
            var mpd = Tool("mark_paid", "{\"invoice_number\":\"INV-P1\"}");
            Check("safety caps: mark_paid obeys the payment cap too", mpd.IsError && inv.Payments.Count == 50 && inv.Status == "Issued", mpd.Text);
            inv.Payments.Add(new Payment { Amount = 1m, DateUtc = clock });   // payments the user typed in don't count
            Check("safety caps: only the assistant's own payments are counted", inv.Payments.Count == 51 && McpLimits.CheckPayment(inv) != null && McpLimits.CheckPayment(new Invoice { Payments = Enumerable.Range(0, 60).Select(_ => new Payment()).ToList() }) == null);
            McpLimits.Clock = keepClock;

            // ---------- 4. audit mark on payments ----------
            State.Data = new Workspace(); State.Normalize(); d = State.Data; d.Settings.AllowAiChanges = true; d.Settings.CurrencyCode = "USD";
            d.Invoices.Add(SafetyInvoice("INV-A1", 100m)); d.Invoices.Add(SafetyInvoice("INV-A2", 100m));
            Tool("record_payment", "{\"invoice_number\":\"INV-A1\",\"amount\":30}"); Tool("mark_paid", "{\"invoice_number\":\"INV-A2\"}");
            var userPay = InvoiceService.RecordPayment(d.Invoices[0], 5m, DateTime.UtcNow, "Cash", "");
            Check("safety audit: payments recorded through MCP carry the AI assistant mark, the user's own do not",
                  d.Invoices[0].Payments[0].Source == "AI assistant" && d.Invoices[1].Payments[0].Source == "AI assistant" && userPay.Source == "", d.Invoices[0].Payments[0].Source);
            Check("safety audit: the Record payment list says 'added by AI assistant' for those payments only",
                  InvoiceService.PaymentAuditNote(d.Invoices[0].Payments[0]) == "added by AI assistant" && InvoiceService.PaymentAuditNote(userPay) == "");
            Loc.Set("de");
            Check("safety audit: the note is translated", InvoiceService.PaymentAuditNote(d.Invoices[0].Payments[0]) is { Length: > 0 } nde && nde != "added by AI assistant", InvoiceService.PaymentAuditNote(d.Invoices[0].Payments[0]));
            Loc.Set("en");
            Check("safety audit: the client-facing PDF payment line never mentions the source",
                  !InvoiceService.PaymentLine(d.Invoices[0], d.Invoices[0].Payments[0]).Contains("assistant", StringComparison.OrdinalIgnoreCase));
            var pjson = JsonSerializer.Serialize(new Payment { Source = "AI assistant" });
            State.Data = new Workspace(); State.Data.Invoices.Add(SafetyInvoice("INV-A3", 10m)); State.Data.Invoices[0].Payments.Add(new Payment { Amount = 1, Source = "AI assistant" });
            State.Save(); State.Data = new Workspace(); State.Load();
            Check("safety audit: the mark survives a save and load", State.Data.Invoices[0].Payments[0].Source == "AI assistant" && pjson.Contains("Source"));

            // ---------- 5. null-safe loading ----------
            const string nullJson = """
            { "Projects": [ { "Id": "pn", "Name": "Nulls", "Client": "Nully", "ClientId": "cn", "HourlyRate": 10, "JobSiteAddress": null, "JobStatus": null, "Notes": null } ],
              "Clients": [ { "Id": "cn", "Name": "Nully", "Email": "n@x.example", "Phone": null, "ContactName": null, "EmailSetBy": null, "Address": "" } ],
              "Invoices": [ { "Id": "in1", "Number": "INV-N-1", "ProjectId": "pn", "ClientName": "Nully", "ClientId": "cn", "JobSiteAddress": null, "CreatedBy": null, "TimeZoneId": "UTC", "Currency": "USD",
                 "IssuedUtc": "2026-11-12T04:11:24Z", "DueUtc": "2026-11-26T04:11:24Z", "PeriodFrom": "2026-10-12T00:00:00Z", "PeriodTo": "2026-11-11T00:00:00Z",
                 "Lines": [ { "Description": "Thing", "Hours": 2, "Rate": 50, "Amount": 100, "Kind": "Custom", "Unit": null } ], "Timesheet": [ { "Description": "t", "Hours": 1, "Unit": null } ],
                 "Subtotal": 100, "Total": 100, "Status": "Issued", "Kind": "Invoice", "Template": "Classic",
                 "Payments": [ { "Id": "pp1", "DateUtc": "2026-11-23T04:11:24Z", "Amount": 10, "Note": null, "Method": null, "Reference": null, "Source": null } ] } ],
              "Settings": {}, "Billing": {}, "Timer": {} }
            """;
            File.WriteAllText(State.DataPath, nullJson);
            State.LoadNotice = null; State.Data = new Workspace(); State.Load();
            var nd = State.Data; var ni = nd.Invoices[0]; var np = ni.Payments[0];
            Check("safety nulls: a file with explicit nulls loads without a damage notice", State.LoadNotice == null && nd.Invoices.Count == 1, State.LoadNotice);
            Check("safety nulls: new string fields become empty strings on load",
                  nd.Projects[0].JobSiteAddress == "" && nd.Projects[0].JobStatus == "" && nd.Clients[0].Phone == "" && nd.Clients[0].ContactName == "" && nd.Clients[0].EmailSetBy == ""
                  && ni.JobSiteAddress == "" && ni.CreatedBy == "" && ni.Lines[0].Unit == "" && ni.Timesheet[0].Unit == "" && np.Method == "" && np.Note == "" && np.Source == "" && np.Reference == "");
            var pdfPath = Path.Combine(State.Dir, "nulls-test.pdf");
            bool rendered; try { InvoiceService.WritePdf(ni, pdfPath); rendered = File.Exists(pdfPath) && new FileInfo(pdfPath).Length > 500; } catch (Exception ex) { rendered = false; Check("safety nulls: PDF threw", false, ex.ToString()); }
            Check("safety nulls: the loaded invoice renders a PDF", rendered);
            var tfJson = JsonSerializer.Serialize(new Client { Id = "sc", Name = "Peer client" });
            var tfNode = JsonNode.Parse(tfJson)!.AsObject(); tfNode["Phone"] = null; tfNode["ContactName"] = null;
            var peerInv = JsonNode.Parse(JsonSerializer.Serialize(SafetyInvoice("INV-PEER", 10m)))!.AsObject(); peerInv["JobSiteAddress"] = null; peerInv["Payments"] = new JsonArray(new JsonObject { ["Id"] = "pq", ["Amount"] = 1, ["Method"] = null, ["Note"] = null, ["Source"] = null });
            var remote = new SyncFile
            {
                DeviceId = "peer", WrittenUtc = now0.AddMinutes(1), Items =
                {
                    new SyncItem { Kind = "Client", Id = "sc", StampUtc = now0.AddMinutes(1), Data = JsonDocument.Parse(tfNode.ToJsonString()).RootElement.Clone() },
                    new SyncItem { Kind = "Invoice", Id = peerInv["Id"]!.GetValue<string>(), StampUtc = now0.AddMinutes(1), Data = JsonDocument.Parse(peerInv.ToJsonString()).RootElement.Clone() }
                }
            };
            var localWs = new Workspace();
            Sync.Step(localWs, new SyncState(), new[] { remote }, "me", "Me", now0.AddMinutes(2));
            Check("safety nulls: records arriving from a sync peer are null-guarded too",
                  localWs.Clients.Count == 1 && localWs.Clients[0].Phone == "" && localWs.Clients[0].ContactName == "" && localWs.Invoices.Count == 1 && localWs.Invoices[0].JobSiteAddress == ""
                  && localWs.Invoices[0].Payments[0].Method == "" && localWs.Invoices[0].Payments[0].Note == "" && localWs.Invoices[0].Payments[0].Source == "");

            // ---------- 6. Undo never restores Paid over a balance ----------
            State.Data = new Workspace(); State.Normalize(); d = State.Data;
            var up = SafetyInvoice("INV-U1", 100m);
            d.Invoices.Add(up);
            InvoiceService.RecordPayment(up, 100m, DateTime.UtcNow, "Cash", "");
            var removed = TrashBin.RemovePayments(up, up.Payments.ToList(), reopen: true);
            up.LateFeeAmount = 25m;   // a late fee lands while the payments are in the trash
            bool ok = TrashBin.Restore(removed);
            Check("safety undo: restoring payments onto a bigger total leaves the invoice Issued with the balance showing", ok && up.Status == "Issued" && up.PaidUtc == null && up.Balance == 25m && up.Payments.Count == 1, up.Status + " / " + up.Balance);
            var up2 = SafetyInvoice("INV-U2", 100m); d.Invoices.Add(up2);
            InvoiceService.RecordPayment(up2, 100m, DateTime.UtcNow, "Cash", "");
            var removed2 = TrashBin.RemovePayments(up2, up2.Payments.ToList(), reopen: true);
            Check("safety undo: when the payments still cover the total it goes back to Paid", TrashBin.Restore(removed2) && up2.Status == "Paid" && up2.Balance == 0m && up2.PaidUtc != null, up2.Status);

            // ---------- 7. recipient set by an assistant ----------
            State.Data = new Workspace(); State.Normalize(); d = State.Data; d.Settings.AllowAiChanges = true; d.Settings.CurrencyCode = "USD";
            d.Clients.Add(new Client { Id = "u1", Name = "Typed", Email = "typed@x.example" });
            d.Clients.Add(new Client { Id = "u2", Name = "Empty" });
            Tool("add_client", "{\"name\":\"Fresh\",\"email\":\"fresh@x.example\"}");
            Tool("add_client", "{\"name\":\"Empty\",\"email\":\"filled@x.example\"}");
            Tool("add_client", "{\"name\":\"Typed\",\"email\":\"other@x.example\"}");
            Tool("add_client", "{\"name\":\"NoMail\"}");
            Tool("add_project", "{\"name\":\"P\",\"client\":\"BrandNew\",\"client_email\":\"bn@x.example\"}");
            Check("safety recipient: a new client with an email from an assistant is marked",
                  d.Clients.First(c => c.Name == "Fresh").EmailSetBy == "AI assistant" && d.Clients.First(c => c.Name == "BrandNew").EmailSetBy == "AI assistant");
            Check("safety recipient: filling in a missing email is marked; an email the user typed is untouched and unmarked",
                  d.Clients.First(c => c.Name == "Empty").EmailSetBy == "AI assistant" && d.Clients.First(c => c.Name == "Typed").EmailSetBy == "" && d.Clients.First(c => c.Name == "Typed").Email == "typed@x.example");
            Check("safety recipient: a client added without an email is not marked", d.Clients.First(c => c.Name == "NoMail").EmailSetBy == "");

            var fresh = d.Clients.First(c => c.Name == "Fresh");
            var fi = SafetyInvoice("INV-R1", 10m, fresh.Id, "Fresh"); fi.ClientEmail = "fresh@x.example"; d.Invoices.Add(fi);
            Check("safety recipient: composing for an assistant-set address asks first, naming the address", InvoiceContacts.AssistantAddress(fi, d) == "fresh@x.example");
            var ti = SafetyInvoice("INV-R2", 10m, "u1", "Typed"); ti.ClientEmail = "typed@x.example"; d.Invoices.Add(ti);
            Check("safety recipient: an address the user typed needs no question", InvoiceContacts.AssistantAddress(ti, d) == null);
            var viaClient = SafetyInvoice("INV-R3", 10m, fresh.Id, "Fresh"); viaClient.ClientEmail = ""; d.Invoices.Add(viaClient);
            Check("safety recipient: it also asks when the address comes from the client record", InvoiceContacts.AssistantAddress(viaClient, d) == "fresh@x.example");
            var own = SafetyInvoice("INV-R4", 10m, fresh.Id, "Fresh"); own.ClientEmail = "different@x.example"; d.Invoices.Add(own);
            Check("safety recipient: an invoice with its own, different address is not affected", InvoiceContacts.AssistantAddress(own, d) == null);
            InvoiceContacts.SetEmailByUser(fresh, "fresh@x.example");
            Check("safety recipient: saving the same address in Tempo keeps the mark", fresh.EmailSetBy == "AI assistant");
            InvoiceContacts.ConfirmAssistantAddress(fi, d);
            Check("safety recipient: accepting the address clears the mark", fresh.EmailSetBy == "" && InvoiceContacts.AssistantAddress(fi, d) == null);
            var emp = d.Clients.First(c => c.Name == "Empty");
            InvoiceContacts.SetEmailByUser(emp, "mine@x.example");
            Check("safety recipient: editing the email in Tempo changes it and clears the mark", emp.Email == "mine@x.example" && emp.EmailSetBy == "");
        }
        finally { State.Data = keep; Loc.Set(keepLang); McpLimits.Clock = keepClock; }
    }
}
