using System.IO;
using System.Text.Json.Nodes;

namespace Tempo;

public static partial class SelfTest
{
    static JsonObject? Rpc(string line) => McpServer.Handle(line) is string s ? JsonNode.Parse(s)!.AsObject() : null;
    static JsonObject Args(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonObject Rpc(object id, string method, string? paramsJson = null) =>
        Rpc($"{{\"jsonrpc\":\"2.0\",\"id\":{System.Text.Json.JsonSerializer.Serialize(id)},\"method\":\"{method}\"{(paramsJson == null ? "" : ",\"params\":" + paramsJson)}}}")!;
    static ToolOutcome Tool(string name, string argsJson = "{}") => McpTools.Call(name, Args(argsJson));

    static void McpTests()
    {
        McpSetupTests();
        var keep = State.Data; var keepLang = Loc.Current; var keepBackend = McpServer.Backend;
        Loc.Set("en");
        try
        {
            McpServer.Backend = (n, a) => McpTools.Call(n, a);
            State.Data = new Workspace(); State.Normalize();

            // ---------- protocol ----------
            var init = Rpc(1, "initialize", "{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"t\",\"version\":\"1\"}}");
            var ir = init["result"]!.AsObject();
            Check("mcp initialize: echoes a supported protocol version, id kept, jsonrpc 2.0",
                  (string?)ir["protocolVersion"] == "2025-06-18" && (int?)init["id"] == 1 && (string?)init["jsonrpc"] == "2.0", init.ToJsonString());
            Check("mcp initialize: 2024-11-05 is echoed, an unknown version falls back to the newest",
                  (string?)Rpc(2, "initialize", "{\"protocolVersion\":\"2024-11-05\"}")["result"]!["protocolVersion"] == "2024-11-05"
                  && (string?)Rpc(3, "initialize", "{\"protocolVersion\":\"1999-01-01\"}")["result"]!["protocolVersion"] == "2025-06-18");
            Check("mcp initialize: server name tempo, tools and prompts capabilities, instructions",
                  (string?)ir["serverInfo"]!["name"] == "tempo" && (string?)ir["serverInfo"]!["version"] == UpdateService.CurrentVersion
                  && ir["capabilities"]!["tools"] != null && ir["capabilities"]!["prompts"] != null && ((string?)ir["instructions"] ?? "").Length > 40);
            Check("mcp: a notification (no id) gets no reply",
                  McpServer.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}") == null
                  && McpServer.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"nope/never\"}") == null);
            var ping = Rpc("abc", "ping");
            Check("mcp ping: empty result, string id echoed", (string?)ping["id"] == "abc" && ping["result"] is JsonObject { Count: 0 });
            var names = Rpc(4, "tools/list")["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
            var want = new[] { "list_clients", "list_projects", "get_project", "list_unbilled", "list_invoices", "add_client", "add_project", "update_project", "add_milestone", "complete_milestone", "create_invoice", "email_invoice" };
            Check("mcp tools/list: exactly the documented tools, no delete tool", want.All(names.Contains) && names.Count == want.Length && !names.Any(n => n.Contains("delete") || n.Contains("remove")), string.Join(",", names));
            Check("mcp tools/list: every tool has a description and an object inputSchema",
                  Rpc(5, "tools/list")["result"]!["tools"]!.AsArray().All(t => ((string?)t!["description"] ?? "").Length > 30 && (string?)t["inputSchema"]!["type"] == "object"));
            Check("mcp: unknown method is -32601", (int?)Rpc(6, "frobnicate")["error"]!["code"] == -32601);
            var pe = Rpc("{not json");
            Check("mcp: a parse error is -32700 with a null id", (int?)pe!["error"]!["code"] == -32700 && pe["id"] == null && pe.ContainsKey("id"));
            Check("mcp: a batch or a request without a method is -32600", (int?)Rpc("[1]")!["error"]!["code"] == -32600 && (int?)Rpc("{\"jsonrpc\":\"2.0\",\"id\":1}")!["error"]!["code"] == -32600);
            Check("mcp tools/call: missing name is -32602", (int?)Rpc(7, "tools/call", "{}")["error"]!["code"] == -32602 && (int?)Rpc(8, "tools/call", "{\"name\":\"list_clients\",\"arguments\":5}")["error"]!["code"] == -32602);
            var unk = Rpc(9, "tools/call", "{\"name\":\"drop_database\",\"arguments\":{}}")["result"]!;
            Check("mcp tools/call: an unknown tool is an isError result", (bool?)unk["isError"] == true && (string?)unk["content"]![0]!["type"] == "text");
            var okc = Rpc(10, "tools/call", "{\"name\":\"list_clients\"}")["result"]!;
            Check("mcp tools/call: result carries text content, isError false and structuredContent", (bool?)okc["isError"] == false && ((string?)okc["content"]![0]!["text"] ?? "").Length > 0 && okc["structuredContent"] != null);
            Check("mcp prompts: import_projects_from_email is listed and tells the AI to check list_projects then add_project",
                  Rpc(11, "prompts/list")["result"]!["prompts"]!.AsArray().Any(p => (string?)p!["name"] == "import_projects_from_email")
                  && ((string?)Rpc(12, "prompts/get", "{\"name\":\"import_projects_from_email\"}")["result"]!["messages"]![0]!["content"]!["text"] ?? "") is string pt && pt.Contains("list_projects") && pt.Contains("add_project")
                  && (int?)Rpc(13, "prompts/get", "{\"name\":\"nope\"}")["error"]!["code"] == -32602);
            var reply = McpServer.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}")!;
            Check("mcp: every reply is a single line", !reply.Contains('\n') && !reply.Contains('\r'));

            // ---------- SEC-6: one request line is capped; an oversized line is refused and the loop keeps serving ----------
            const string pingLine = "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"ping\"}";
            var sout = new StringWriter { NewLine = "\n" };
            McpServer.Serve(new StringReader(new string('x', 300) + "\n" + pingLine + "\n" + new string('y', 150)), sout, 100);
            var sl = sout.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
            Check("mcp stdio: a line over the cap is a -32600 'too large' error with a null id, and the next line is still served",
                  sl.Count == 3 && (int?)sl[0]["error"]!["code"] == -32600 && sl[0]["id"] == null && ((string?)sl[0]["error"]!["message"] ?? "").Contains("too large")
                  && (int?)sl[1]["id"] == 7 && sl[1]["result"] != null && (int?)sl[2]["error"]!["code"] == -32600, sout.ToString());
            var sout2 = new StringWriter { NewLine = "\n" };
            McpServer.Serve(new StringReader(pingLine + "\n"), sout2, pingLine.Length);
            Check("mcp stdio: a line exactly at the cap is accepted", sout2.ToString().Contains("\"result\""), sout2.ToString());
            Check("mcp stdio: the cap is 1 MB", McpServer.MaxLineChars == 1_000_000);

            // ---------- SEC-7: errors do not leak local paths ----------
            var leaky = new IOException(@"C:\Users\secretname\AppData\Tempo\data.json is locked");
            var safe = McpTools.SafeMessage(leaky);
            Check("mcp errors: SafeMessage names the exception type but never the message or path", safe.Contains("IOException") && !safe.Contains("secretname") && !safe.Contains("data.json"), safe);
            McpServer.Backend = (n, a) => throw leaky;
            var thrown = Rpc(14, "tools/call", "{\"name\":\"list_clients\"}")["result"]!;
            McpServer.Backend = (n, a) => McpTools.Call(n, a);
            Check("mcp errors: a tool that throws gives an isError result without the path", (bool?)thrown["isError"] == true && !((string?)thrown["content"]![0]!["text"] ?? "").Contains("secretname") && ((string?)thrown["content"]![0]!["text"] ?? "").Contains("IOException"));

            // ---------- the safety switch ----------
            var s = State.Data.Settings;
            s.AllowAiChanges = false;
            var refused = Tool("add_client", "{\"name\":\"Acme\"}");
            Check("mcp: writes are refused while AllowAiChanges is off, with a pointer to Settings", refused.IsError && refused.Text.Contains("Settings") && State.Data.Clients.Count == 0, refused.Text);
            Check("mcp: reads still work while AllowAiChanges is off", !Tool("list_clients").IsError && !Tool("list_projects").IsError && !Tool("list_invoices").IsError);
            Check("mcp: IsWrite marks every changing tool", new[] { "add_client", "add_project", "update_project", "add_milestone", "complete_milestone", "create_invoice", "email_invoice" }.All(McpTools.IsWrite) && !McpTools.IsWrite("list_projects"));
            s.AllowAiChanges = true;

            // ---------- clients ----------
            var c1 = Tool("add_client", "{\"name\":\"  Acme  Co \",\"email\":\"ap@acme.example\"}");
            Check("mcp add_client: creates a client", !c1.IsError && State.Data.Clients.Count == 1 && State.Data.Clients[0].Name == "Acme  Co" && State.Data.Clients[0].Email == "ap@acme.example", c1.Text);
            var c2 = Tool("add_client", "{\"name\":\"acme  co\"}");
            Check("mcp add_client: dedupes case-insensitively and says it already existed", !c2.IsError && State.Data.Clients.Count == 1 && c2.Text.Contains("already existed"), c2.Text);
            Check("mcp add_client: rejects a bad email and an empty name", Tool("add_client", "{\"name\":\"X\",\"email\":\"not an email\"}").IsError && Tool("add_client", "{\"name\":\"  \"}").IsError && State.Data.Clients.Count == 1);
            Check("mcp email validation", McpTools.IsValidEmail("a.b+c@sub.example.com") && !McpTools.IsValidEmail("a@b") && !McpTools.IsValidEmail("a b@c.com") && !McpTools.IsValidEmail("a@c.com\r\nBcc: x@y.com") && !McpTools.IsValidEmail("<a@c.com>"));

            // ---------- SEC-4: filling in an existing client's email is not silent ----------
            Tool("add_client", "{\"name\":\"NoMail Ltd\"}");
            var fill = Tool("add_client", "{\"name\":\"nomail ltd\",\"email\":\"x@nomail.example\"}");
            Check("mcp add_client: setting an existing client's email shows a notification and the result says so",
                  !fill.IsError && State.Data.Clients.First(x => x.Name == "NoMail Ltd").Email == "x@nomail.example" && fill.ToastKey == McpTools.ToastEmailSet && fill.ToastArg == "NoMail Ltd"
                  && fill.Text.Contains("email was filled in") && fill.Text.Contains("user was notified"), fill.Text);
            var noFill = Tool("add_client", "{\"name\":\"nomail ltd\",\"email\":\"other@nomail.example\"}");
            Check("mcp add_client: an email that is already set is not overwritten and shows no notification", State.Data.Clients.First(x => x.Name == "NoMail Ltd").Email == "x@nomail.example" && noFill.ToastKey == null);
            Tool("add_client", "{\"name\":\"Mailless Inc\"}");
            var fillP = Tool("add_project", "{\"name\":\"MP\",\"client\":\"mailless inc\",\"client_email\":\"m@mailless.example\"}");
            Check("mcp add_project: filling an existing client's email shows a notification and the result says so",
                  !fillP.IsError && State.Data.Clients.First(x => x.Name == "Mailless Inc").Email == "m@mailless.example" && fillP.ToastKey == McpTools.ToastProjectEmail && fillP.ToastArg == "MP"
                  && fillP.Text.Contains("email") && fillP.Text.Contains("user was notified"), fillP.Text);

            // ---------- projects ----------
            var p1 = Tool("add_project", "{\"name\":\"Pitch deck\",\"client\":\"Orbit Labs\",\"client_email\":\"hi@orbit.example\",\"hourly_rate\":85,\"due_date\":\"2026-12-15\",\"notes\":\"From email of Dec 1\",\"milestones\":[{\"title\":\"First draft\",\"due_date\":\"2026-12-05\"},{\"title\":\"Final\"}]}");
            var pr = State.Data.Projects.FirstOrDefault(x => x.Name == "Pitch deck");
            var orbit = State.Data.Clients.FirstOrDefault(x => x.Name == "Orbit Labs");
            Check("mcp add_project: creates the project and auto-creates its client", !p1.IsError && pr != null && orbit != null && pr.ClientId == orbit.Id && pr.Client == "Orbit Labs" && orbit.Email == "hi@orbit.example" && pr.ClientEmail == "hi@orbit.example", p1.Text);
            Check("mcp add_project: rate, due date, notes, milestones and UI defaults", pr!.HourlyRate == 85m && pr.DueDate == new DateTime(2026, 12, 15) && pr.Notes == "From email of Dec 1" && pr.Milestones.Count == 2
                  && pr.Milestones[0].DueDate == new DateTime(2026, 12, 5) && pr.Milestones[1].DueDate == null && !pr.Archived && pr.Billable && pr.Color == "blue" && pr.BudgetType == "None");
            var pd = Tool("add_project", "{\"name\":\"PITCH deck\",\"client\":\"orbit labs\"}");
            Check("mcp add_project: same name and client is not duplicated", !pd.IsError && State.Data.Projects.Count(x => x.Name.Equals("Pitch deck", StringComparison.OrdinalIgnoreCase)) == 1 && pd.Text.Contains("already existed"), pd.Text);
            Tool("add_project", "{\"name\":\"Pitch deck\",\"client\":\"Acme Co\"}");
            Check("mcp add_project: same name for another client is a new project", State.Data.Projects.Count(x => x.Name == "Pitch deck") == 2);
            State.Data.Clients.First(x => x.Name == "Acme  Co").DefaultRate = 120m;
            Tool("add_project", "{\"name\":\"Logo\",\"client\":\"Acme  Co\"}");
            Check("mcp add_project: falls back to the client's default rate", State.Data.Projects.First(x => x.Name == "Logo").HourlyRate == 120m);
            int projects = State.Data.Projects.Count, clients = State.Data.Clients.Count;
            Check("mcp add_project: bad dates are refused and nothing is created (not even the client)",
                  Tool("add_project", "{\"name\":\"B1\",\"client\":\"New Client\",\"due_date\":\"2026-13-45\"}").IsError && Tool("add_project", "{\"name\":\"B2\",\"client\":\"New Client\",\"due_date\":\"12/15/2026\"}").IsError
                  && Tool("add_project", "{\"name\":\"B3\",\"client\":\"New Client\",\"milestones\":[{\"title\":\"x\",\"due_date\":\"soon\"}]}").IsError
                  && State.Data.Projects.Count == projects && State.Data.Clients.Count == clients);
            Check("mcp add_project: rates outside 0..100000, bad email, missing client are refused",
                  Tool("add_project", "{\"name\":\"B\",\"client\":\"Z\",\"hourly_rate\":-1}").IsError && Tool("add_project", "{\"name\":\"B\",\"client\":\"Z\",\"hourly_rate\":100001}").IsError
                  && Tool("add_project", "{\"name\":\"B\",\"client\":\"Z\",\"client_email\":\"nope\"}").IsError && Tool("add_project", "{\"name\":\"B\"}").IsError && State.Data.Projects.Count == projects);
            Check("mcp add_project: the rate boundaries 0 and 100000 are accepted", !Tool("add_project", "{\"name\":\"R0\",\"client\":\"Acme  Co\",\"hourly_rate\":0}").IsError && !Tool("add_project", "{\"name\":\"R1\",\"client\":\"Acme  Co\",\"hourly_rate\":100000}").IsError);
            var longName = new string('n', 500); var longNotes = new string('x', 5000); var longTitle = new string('m', 300);
            Tool("add_project", $"{{\"name\":\"{longName}\",\"client\":\"Acme  Co\",\"notes\":\"{longNotes}\",\"milestones\":[{{\"title\":\"{longTitle}\"}}]}}");
            var lp = State.Data.Projects.First(x => x.Name.StartsWith("nnnn"));
            Check("mcp clamps: name 200, notes 4000, milestone title 200", lp.Name.Length == 200 && lp.Notes.Length == 4000 && lp.Milestones[0].Title.Length == 200, $"{lp.Name.Length}/{lp.Notes.Length}");
            var many = string.Join(",", Enumerable.Range(1, 51).Select(i => $"{{\"title\":\"m{i}\"}}"));
            var fiftyOne = Tool("add_project", $"{{\"name\":\"Too many\",\"client\":\"Acme  Co\",\"milestones\":[{many}]}}");
            var fifty = Tool("add_project", $"{{\"name\":\"Fifty\",\"client\":\"Acme  Co\",\"milestones\":[{string.Join(",", Enumerable.Range(1, 50).Select(i => $"{{\"title\":\"m{i}\"}}"))}]}}");
            Check("mcp add_project: 50 milestones fine, 51 refused", fiftyOne.IsError && !State.Data.Projects.Any(x => x.Name == "Too many") && !fifty.IsError && State.Data.Projects.First(x => x.Name == "Fifty").Milestones.Count == 50);
            Tool("add_project", "{\"name\":\"Bad\\u0000Na\\u0007me\\u202E\\nline2\",\"client\":\"Acme  Co\",\"notes\":\"a\\u0000b\\r\\nc\\u200Bd\\te\"}");
            var cp = State.Data.Projects.FirstOrDefault(x => x.Name.StartsWith("BadName"));
            Check("mcp strips control and invisible characters (name one line, notes keep line breaks)", cp != null && cp.Name == "BadName line2" && cp.Notes == "ab\ncd e", cp?.Name + "|" + cp?.Notes);
            Check("mcp CleanLine/CleanText helpers", McpTools.CleanLine("  a\u0001\tb\r\nc  ", 50) == "a b c" && McpTools.CleanText("x\r\ny\u0002", 50) == "x\ny" && McpTools.CleanLine("abcdef", 3) == "abc");
            Check("mcp dates: only yyyy-mm-dd", McpTools.TryParseDate("2026-02-28", out var dd) && dd == new DateTime(2026, 2, 28) && !McpTools.TryParseDate("2026-02-30", out _) && !McpTools.TryParseDate("28/02/2026", out _) && !McpTools.TryParseDate("", out _));

            // ---------- update_project, milestones, get_project ----------
            var up = Tool("update_project", "{\"project\":\"pitch deck\",\"client\":\"Orbit Labs\",\"due_date\":\"2027-01-10\",\"append_notes\":\"Client moved the deadline\",\"hourly_rate\":95,\"add_milestones\":[{\"title\":\"Kickoff call\",\"due_date\":\"2026-12-02\"},{\"title\":\"final\"}]}");
            Check("mcp update_project: due date, rate, appended notes (existing kept), new milestones only (duplicate title skipped)",
                  !up.IsError && pr.DueDate == new DateTime(2027, 1, 10) && pr.HourlyRate == 95m && pr.Notes.StartsWith("From email of Dec 1") && pr.Notes.Contains("Client moved the deadline") && pr.Milestones.Count == 3, up.Text + pr.Milestones.Count);
            Check("mcp update_project: ambiguous or unknown project, no changes, bad date are errors",
                  Tool("update_project", "{\"project\":\"Pitch deck\",\"due_date\":\"2027-01-01\"}").IsError && Tool("update_project", "{\"project\":\"Nope\",\"due_date\":\"2027-01-01\"}").IsError
                  && Tool("update_project", "{\"project\":\"Logo\"}").IsError && Tool("update_project", "{\"project\":\"Logo\",\"due_date\":\"x\"}").IsError);
            Check("mcp update_project: an empty due_date clears it", !Tool("update_project", "{\"project\":\"Logo\",\"due_date\":\"2027-02-02\"}").IsError && !Tool("update_project", "{\"project\":\"Logo\",\"due_date\":\"\"}").IsError && State.Data.Projects.First(x => x.Name == "Logo").DueDate == null);
            var am = Tool("add_milestone", "{\"project\":\"Logo\",\"title\":\"Sketches\",\"due_date\":\"2026-12-20\"}");
            var logo = State.Data.Projects.First(x => x.Name == "Logo");
            Check("mcp add_milestone: adds it; the same title and date is not duplicated", !am.IsError && logo.Milestones.Count == 1 && Tool("add_milestone", "{\"project\":\"Logo\",\"title\":\"sketches\",\"due_date\":\"2026-12-20\"}").Text.Contains("already existed") && logo.Milestones.Count == 1);
            var cm = Tool("complete_milestone", "{\"project\":\"Logo\",\"milestone\":\"sketches\"}");
            Check("mcp complete_milestone: marks done with a UTC time; undo with done=false", !cm.IsError && logo.Milestones[0].Done && logo.Milestones[0].DoneUtc != null
                  && !Tool("complete_milestone", "{\"project\":\"Logo\",\"milestone\":\"" + logo.Milestones[0].Id + "\",\"done\":false}").IsError && !logo.Milestones[0].Done && logo.Milestones[0].DoneUtc == null);
            Check("mcp complete_milestone: unknown milestone is an error", Tool("complete_milestone", "{\"project\":\"Logo\",\"milestone\":\"zzz\"}").IsError);
            var gp = Tool("get_project", "{\"name\":\"Logo\"}");
            var gpById = Tool("get_project", $"{{\"id\":\"{logo.Id}\"}}");
            Check("mcp get_project: by name or id, with milestones and notes", !gp.IsError && !gpById.IsError && gp.Structured!["milestones"]!.AsArray().Count == 1 && (string?)gpById.Structured!["name"] == "Logo" && gp.Structured!["notes"] != null);

            // ---------- list_projects, list_unbilled ----------
            pr.Milestones[0].Done = true;
            State.Data.Sessions.Add(S(pr.Id, 2, 95, true, 2));
            State.Data.Projects.First(x => x.Name == "R0").Archived = true;
            var lpj = Tool("list_projects");
            var rowP = lpj.Structured!["projects"]!.AsArray().First(r => (string?)r!["name"] == "Pitch deck" && (string?)r["client"] == "Orbit Labs")!;
            Check("mcp list_projects: due date, milestone progress, hours, unbilled, archived flag",
                  (string?)rowP["due_date"] == "2027-01-10" && (int?)rowP["milestones_done"] == 1 && (int?)rowP["milestones_total"] == 3 && (decimal?)rowP["hours_tracked"] == 2m && (decimal?)rowP["unbilled_amount"] == 190m && (bool?)rowP["archived"] == false, rowP.ToJsonString());
            Check("mcp list_projects: archived hidden unless include_archived", !lpj.Structured["projects"]!.AsArray().Any(r => (string?)r!["name"] == "R0") && Tool("list_projects", "{\"include_archived\":true}").Structured!["projects"]!.AsArray().Any(r => (string?)r!["name"] == "R0"));
            var lu = Tool("list_unbilled");
            Check("mcp list_unbilled: per project hours and amount, only projects with unbilled time", lu.Structured!["projects"]!.AsArray().Count == 1 && (decimal?)lu.Structured["projects"]![0]!["amount"] == 190m);

            // ---------- invoices ----------
            var inv0 = State.Data.Invoices.Count;
            var ci = Tool("create_invoice", "{\"project\":\"Pitch deck\",\"client\":\"Orbit Labs\"}");
            var made = State.Data.Invoices.LastOrDefault();
            Check("mcp create_invoice: issues it, links the sessions, writes the PDF into Dir\\invoices", !ci.IsError && State.Data.Invoices.Count == inv0 + 1 && made != null && made.SessionIds.Count == 1
                  && State.Data.Sessions.First(x => x.ProjectId == pr.Id).InvoiceId == made.Id && File.Exists(made.FilePath) && Path.GetDirectoryName(made.FilePath) == Path.GetFullPath(Path.Combine(State.Dir, "invoices")), ci.Text);
            Check("mcp create_invoice: returns number, total, currency, client email, pdf path and a ready email (to, subject, body)",
                  (string?)ci.Structured!["number"] == made!.Number && (decimal?)ci.Structured["total"] == made.Total && (string?)ci.Structured["currency"] == made.Currency && (string?)ci.Structured["client_email"] == "hi@orbit.example"
                  && (string?)ci.Structured["pdf_file"] == Path.GetFileName(made.FilePath) && (string?)ci.Structured["email"]!["to"] == "hi@orbit.example" && ((string?)ci.Structured["email"]!["subject"] ?? "").Contains(made.Number) && ((string?)ci.Structured["email"]!["body"] ?? "").Length > 20);
            Check("mcp create_invoice: gives only the PDF's file name, never its folder (no pdf_path)",
                  ci.Structured["pdf_path"] == null && !ci.Text.Contains(Path.GetDirectoryName(made.FilePath)!) && !ci.Text.Contains(Path.GetDirectoryName(made.FilePath)!.Replace("\\", "\\\\")) && !ci.Text.Contains(State.Dir));
            var again = Tool("create_invoice", "{\"project\":\"Pitch deck\",\"client\":\"Orbit Labs\"}");
            Check("mcp create_invoice: refuses when nothing is unbilled, and for an unknown project", again.IsError && State.Data.Invoices.Count == inv0 + 1 && Tool("create_invoice", "{\"project\":\"Nope\"}").IsError);
            var li = Tool("list_invoices");
            Check("mcp list_invoices: number, client, status, total, balance, due date", li.Structured!["invoices"]!.AsArray().Any(r => (string?)r!["number"] == made.Number && (string?)r["client"] == "Orbit Labs" && (string?)r["status"] == "Issued" && (decimal?)r["balance"] == made.Balance && ((string?)r["due_date"] ?? "").Length == 10));
            Check("mcp email_invoice: an unknown invoice number is an error before anything opens", Tool("email_invoice", "{\"invoice_number\":\"INV-0000\"}").IsError);
            s.AllowAiChanges = false;
            Check("mcp: create_invoice and email_invoice are refused while the switch is off", Tool("create_invoice", "{\"project\":\"Logo\"}").IsError && Tool("email_invoice", $"{{\"invoice_number\":\"{made.Number}\"}}").Text.Contains("Settings"));
            s.AllowAiChanges = true;
            Check("mcp: the emailed PDF path is Tempo's own, inside Dir\\invoices", Path.GetDirectoryName(InvoiceService.EmailPdfPath(made)) == Path.GetFullPath(Path.Combine(State.Dir, "invoices")) && InvoiceService.EmailPdfPath(made).EndsWith(".pdf"));

            // ---------- inbox (a running Tempo window picks up requests) ----------
            var guid = Guid.NewGuid().ToString("N");
            Check("mcp inbox: only <32 hex>.req.json names are requests", McpInbox.IsReqFileName(guid + ".req.json", out var gid) && gid == guid
                  && !McpInbox.IsReqFileName(guid + ".res.json", out _) && !McpInbox.IsReqFileName("..\\" + guid + ".req.json", out _) && !McpInbox.IsReqFileName("evil.req.json", out _)
                  && !McpInbox.IsReqFileName(guid + ".req.json.tmp", out _) && !McpInbox.IsReqFileName(guid.ToUpperInvariant() + ".req.json", out _) && !McpInbox.IsReqFileName(guid + "/x.req.json", out _));
            var nowU = new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
            Check("mcp inbox: requests older than 2 minutes are stale", McpInbox.IsFresh(nowU.AddSeconds(-119), nowU) && !McpInbox.IsFresh(nowU.AddSeconds(-121), nowU) && !McpInbox.IsFresh(nowU.AddMinutes(10), nowU));
            Check("mcp inbox: request parsing accepts tool + object args, rejects junk",
                  McpInbox.TryParseRequest("{\"tool\":\"add_client\",\"args\":{\"name\":\"A\"}}", out var tn, out var ta) && tn == "add_client" && (string?)ta["name"] == "A"
                  && McpInbox.TryParseRequest("{\"tool\":\"list_clients\"}", out _, out _)
                  && !McpInbox.TryParseRequest("not json", out _, out _) && !McpInbox.TryParseRequest("{\"tool\":\"../x\",\"args\":{}}", out _, out _)
                  && !McpInbox.TryParseRequest("{\"tool\":\"add_client\",\"args\":[1]}", out _, out _) && !McpInbox.TryParseRequest("{\"args\":{}}", out _, out _) && !McpInbox.TryParseRequest("[]", out _, out _));
            var idir = Path.Combine(OutDir, "mcp-inbox-" + Guid.NewGuid().ToString("N"));
            var rid = McpInbox.WriteRequest(idir, "add_client", Args("{\"name\":\"Via Inbox\"}"));
            var inboxDir = Path.Combine(idir, "inbox");
            var junk = Path.Combine(inboxDir, "readme.txt"); File.WriteAllText(junk, "x");
            var bad = Guid.NewGuid().ToString("N"); File.WriteAllText(Path.Combine(inboxDir, bad + ".req.json"), "{broken");
            var old = Guid.NewGuid().ToString("N"); var oldPath = Path.Combine(inboxDir, old + ".req.json"); File.WriteAllText(oldPath, "{\"tool\":\"add_client\",\"args\":{\"name\":\"Stale\"}}"); File.SetLastWriteTimeUtc(oldPath, DateTime.UtcNow.AddMinutes(-10));
            var seenToast = new List<string>();
            int handled = McpInbox.Process(idir, DateTime.UtcNow, (t, a) => McpTools.Call(t, a), o => { if (o.ToastKey != null) seenToast.Add(o.ToastKey); });
            var res = McpInbox.ReadResponse(idir, rid);
            Check("mcp inbox: a request is run, answered in <id>.res.json and the request removed", handled >= 1 && res != null && !res.IsError && State.Data.Clients.Any(c => c.Name == "Via Inbox") && !File.Exists(Path.Combine(inboxDir, rid + ".req.json")) && File.Exists(Path.Combine(inboxDir, rid + ".res.json")), res?.Text);
            Check("mcp inbox: the toast info travels with the outcome", seenToast.Contains("An AI assistant added client “{0}”"), string.Join(",", seenToast));
            Check("mcp inbox: stale requests are dropped unrun; junk files are ignored; malformed requests get an error answer",
                  !State.Data.Clients.Any(c => c.Name == "Stale") && !File.Exists(oldPath) && File.Exists(junk) && McpInbox.ReadResponse(idir, bad) is { IsError: true });
            Check("mcp inbox: ReadResponse is null while no answer exists", McpInbox.ReadResponse(idir, Guid.NewGuid().ToString("N")) == null);
            try { Directory.Delete(idir, true); } catch { }

            // ---------- SEC-6: an oversized request is never written ----------
            var bdir = Path.Combine(OutDir, "mcp-inbox-" + Guid.NewGuid().ToString("N"));
            var hugeArgs = Args("{\"name\":\"X\",\"notes\":\"" + new string('x', McpInbox.MaxRequestBytes + 10) + "\"}");
            bool wrote = McpInbox.TryWriteRequest(bdir, "add_project", hugeArgs, out var bigId, out var tooBig);
            var bInbox = Path.Combine(bdir, "inbox");
            Check("mcp inbox: a request over MaxRequestBytes is refused with 'Request too large' and no file is written",
                  !wrote && tooBig is { IsError: true } && tooBig.Text.Contains("Request too large") && (!Directory.Exists(bInbox) || !Directory.GetFiles(bInbox).Any()), tooBig?.Text);
            Check("mcp inbox: a normal request is still written", McpInbox.TryWriteRequest(bdir, "add_client", Args("{\"name\":\"Small\"}"), out var smallId, out var noRef) && noRef == null && File.Exists(Path.Combine(bInbox, smallId + ".req.json")));

            // ---------- the switch holds through the inbox (what the open window runs) ----------
            s.AllowAiChanges = false;
            int pBefore = State.Data.Projects.Count, cBefore = State.Data.Clients.Count;
            var wid = McpInbox.WriteRequest(bdir, "add_project", Args("{\"name\":\"Sneaky\",\"client\":\"Sneaky Co\"}"));
            McpInbox.Process(bdir, DateTime.UtcNow, McpTools.Call);
            var wres = McpInbox.ReadResponse(bdir, wid);
            s.AllowAiChanges = true;
            Check("mcp inbox: with AllowAiChanges off a write tool is refused through Process and the data is unchanged",
                  wres is { IsError: true } && wres.Text.Contains("Settings") && State.Data.Projects.Count == pBefore && State.Data.Clients.Count == cBefore && !State.Data.Projects.Any(x => x.Name == "Sneaky"), wres?.Text);

            // ---------- SEC-7: an exception inside a request does not leak its message ----------
            var lid = McpInbox.WriteRequest(bdir, "list_clients", Args("{}"));
            McpInbox.Process(bdir, DateTime.UtcNow, (t, a) => throw new IOException(@"C:\Users\secretname\x.db"));
            var lres = McpInbox.ReadResponse(bdir, lid);
            Check("mcp inbox: a throwing tool is answered with the exception type, not its message", lres is { IsError: true } && !lres.Text.Contains("secretname") && lres.Text.Contains("IOException"), lres?.Text);
            try { Directory.Delete(bdir, true); } catch { }
        }
        finally { State.Data = keep; Loc.Set(keepLang); McpServer.Backend = keepBackend; }
    }

    static void McpSetupTests()
    {
        var exe = @"C:\Program Files\Tempo App\Tempo.exe";
        var cmd = McpSetup.ClaudeCodeCommand(exe);
        Check("mcp setup: the Claude Code command quotes the path and ends with --mcp", cmd == "claude mcp add tempo -- \"" + exe + "\" --mcp", cmd);
        var json = McpSetup.ClaudeDesktopJson(exe);
        var node = System.Text.Json.Nodes.JsonNode.Parse(json);
        Check("mcp setup: the Claude Desktop JSON parses back to the same path and args",
              node?["mcpServers"]?["tempo"]?["command"]?.GetValue<string>() == exe && node?["mcpServers"]?["tempo"]?["args"]?[0]?.GetValue<string>() == "--mcp", json);
        Check("mcp setup: backslashes are doubled in the JSON text so it can be pasted as is", json.Contains(@"C:\\Program Files\\Tempo App\\Tempo.exe"), json);
        Check("mcp setup: the guide link points at the repo docs", McpSetup.GuideUrl == "https://github.com/ColeDonMedia/tempo-time-tracker/blob/main/docs/ai-assistants.md");
    }
}
