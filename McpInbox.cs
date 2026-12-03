using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Tempo;

/// <summary>
/// How an assistant's change reaches a Tempo window that is already open. While the window is open, only it may write the data file,
/// so <c>--mcp</c> drops a request into <c>inbox\</c>; the window runs it on its own live data, answers in a .res.json file and shows a toast.
/// </summary>
public static class McpInbox
{
    public const int MaxRequestBytes = 256 * 1024;
    const int MaxPerPass = 10;
    static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);
    static readonly Regex ReqName = new(@"^[0-9a-f]{32}\.req\.json\z", RegexOptions.Compiled);
    static readonly Regex ToolName = new(@"^[a-z_]{1,40}\z", RegexOptions.Compiled);

    /// <summary>One notice for everything a pass of the inbox did, or null when nothing needs telling.</summary>
    public static string? Summarize(IReadOnlyList<ToolOutcome> outcomes)
    {
        var said = outcomes.Where(o => !o.IsError && o.ToastKey != null).ToList();
        if (said.Count == 0) return null;
        if (said.Count == 1) return Loc.F(said[0].ToastKey!, said[0].ToastArg ?? "");
        const int Shown = 4;
        var parts = said.Take(Shown).Select(o => Loc.F(Fragment(o.ToastKey!), o.ToastArg ?? "")).ToList();
        if (said.Count > Shown) parts.Add(Loc.F("and {0} more", said.Count - Shown));
        return Loc.F("An AI assistant made {0} changes: {1}", said.Count, string.Join("; ", parts));
    }

    /// <summary>The short clause for a toast sentence ("An AI assistant created invoice X" -> "created invoice X").</summary>
    static string Fragment(string toastKey) => toastKey switch
    {
        McpTools.ToastProject => "added project “{0}”",
        McpTools.ToastClient => "added client “{0}”",
        McpTools.ToastUpdated => "updated project “{0}”",
        McpTools.ToastInvoice => "created invoice {0}",
        McpTools.ToastPayment => "recorded a payment on {0}",
        McpTools.ToastPaid => "marked {0} as paid",
        McpTools.ToastEmailSet => "set the email for {0}",
        McpTools.ToastProjectEmail => "added project “{0}” and set its client's email",
        _ => toastKey,
    };

    static string InboxDir(string stateDir) => Path.Combine(stateDir, "inbox");

    /// <summary>Only <c>&lt;32 lowercase hex&gt;.req.json</c> is a request; anything else in the folder is ignored.</summary>
    public static bool IsReqFileName(string fileName, out string id)
    {
        id = "";
        if (!ReqName.IsMatch(fileName)) return false;
        id = fileName[..32]; return true;
    }

    /// <summary>A request is only run for two minutes; a stale one (the caller gave up long ago) is dropped unrun.</summary>
    public static bool IsFresh(DateTime writtenUtc, DateTime nowUtc)
    {
        var age = nowUtc - writtenUtc;
        return age >= TimeSpan.FromSeconds(-60) && age <= MaxAge;
    }

    public static bool TryParseRequest(string json, out string tool, out JsonObject args)
    {
        tool = ""; args = new JsonObject();
        if (json.Length > MaxRequestBytes) return false;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o) return false;
            if (o["tool"] is not JsonValue tv || !tv.TryGetValue<string>(out var t) || !ToolName.IsMatch(t)) return false;
            JsonObject a;
            if (o.TryGetPropertyValue("args", out var an) && an != null) { if (an is not JsonObject ao) return false; a = (JsonObject)ao.DeepClone(); }
            else a = new JsonObject();
            tool = t; args = a; return true;
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    static void WriteAtomic(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    /// <summary>Like <see cref="WriteRequest"/>, but refuses (with an error result) a request bigger than <see cref="MaxRequestBytes"/>.</summary>
    public static bool TryWriteRequest(string stateDir, string tool, JsonObject args, out string id, out ToolOutcome? refusal)
    {
        var json = new JsonObject { ["tool"] = tool, ["args"] = args.DeepClone() }.ToJsonString();
        if (Encoding.UTF8.GetByteCount(json) > MaxRequestBytes) { id = ""; refusal = ToolOutcome.Fail("Request too large: Tempo accepts at most 256 KB per request."); return false; }
        refusal = null; id = WriteRequest(stateDir, tool, args); return true;
    }

    /// <summary>Writes a request for the open Tempo window and returns its id.</summary>
    public static string WriteRequest(string stateDir, string tool, JsonObject args)
    {
        var dir = InboxDir(stateDir);
        Directory.CreateDirectory(dir);
        var id = Guid.NewGuid().ToString("N");
        WriteAtomic(Path.Combine(dir, id + ".req.json"), new JsonObject { ["tool"] = tool, ["args"] = args.DeepClone() }.ToJsonString());
        return id;
    }

    static void WriteResponse(string dir, string id, ToolOutcome o)
    {
        var j = new JsonObject { ["text"] = o.Text, ["isError"] = o.IsError, ["structured"] = o.Structured?.DeepClone(), ["toastKey"] = o.ToastKey, ["toastArg"] = o.ToastArg };
        WriteAtomic(Path.Combine(dir, id + ".res.json"), j.ToJsonString());
    }

    /// <summary>The answer to a request, or null while there is none yet. Does not remove it: see <see cref="Cleanup"/>.</summary>
    public static ToolOutcome? ReadResponse(string stateDir, string id)
    {
        var path = Path.Combine(InboxDir(stateDir), id + ".res.json");
        try
        {
            if (!File.Exists(path)) return null;
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject o) return null;
            return new ToolOutcome
            {
                Text = (string?)o["text"] ?? "", IsError = (bool?)o["isError"] ?? false, Structured = o["structured"]?.DeepClone(),
                ToastKey = (string?)o["toastKey"], ToastArg = (string?)o["toastArg"]
            };
        }
        catch { return null; }
    }

    /// <summary>The caller removes its request (if it was never picked up) and the answer.</summary>
    public static void Cleanup(string stateDir, string id)
    {
        var dir = InboxDir(stateDir);
        foreach (var ext in new[] { ".req.json", ".res.json", ".req.json.tmp", ".res.json.tmp" })
            try { File.Delete(Path.Combine(dir, id + ext)); } catch { }
    }

    /// <summary>
    /// Runs the waiting requests (at most ten per call) with <paramref name="run"/>, which the window points at the live data.
    /// Returns how many were run or answered. Stale requests are deleted unrun and unknown files are left alone.
    /// </summary>
    public static int Process(string stateDir, DateTime nowUtc, Func<string, JsonObject, ToolOutcome> run, Action<ToolOutcome>? after = null)
    {
        var dir = InboxDir(stateDir);
        if (!Directory.Exists(dir)) return 0;
        int handled = 0;
        List<string> files;
        try { files = Directory.EnumerateFiles(dir).ToList(); } catch { return 0; }

        foreach (var f in files)   // answers nobody collected and half-written files, cleaned up once they are old
        {
            var n = Path.GetFileName(f);
            if (!(n.EndsWith(".res.json", StringComparison.Ordinal) || n.EndsWith(".json.tmp", StringComparison.Ordinal))) continue;
            if (!Regex.IsMatch(n, @"^[0-9a-f]{32}\.(res|req)\.json(\.tmp)?\z")) continue;
            try { if (!IsFresh(File.GetLastWriteTimeUtc(f), nowUtc)) File.Delete(f); } catch { }
        }

        foreach (var f in files.Where(f => IsReqFileName(Path.GetFileName(f), out _)).OrderBy(f => File.GetLastWriteTimeUtc(f)))
        {
            if (handled >= MaxPerPass) break;
            IsReqFileName(Path.GetFileName(f), out var id);
            try
            {
                var info = new FileInfo(f);
                if (!info.Exists) continue;
                if (!IsFresh(info.LastWriteTimeUtc, nowUtc)) { File.Delete(f); continue; }
                ToolOutcome outcome;
                if (info.Length > MaxRequestBytes) outcome = ToolOutcome.Fail("The request is too large.");
                else if (!TryParseRequest(File.ReadAllText(f), out var tool, out var args)) outcome = ToolOutcome.Fail("Tempo could not read the request.");
                else
                {
                    try { outcome = run(tool, args); }
                    catch (Exception ex) { outcome = ToolOutcome.Fail(McpTools.SafeMessage(ex)); }
                }
                WriteResponse(dir, id, outcome);
                try { File.Delete(f); } catch { }
                handled++;
                try { after?.Invoke(outcome); } catch { }
            }
            catch { /* one bad file must not stop the rest */ }
        }
        return handled;
    }
}
