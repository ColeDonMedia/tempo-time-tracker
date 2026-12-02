using System.Text.Json.Nodes;

namespace Tempo;

/// <summary>
/// Decides how a tool call reaches the data. No Tempo window open: this process takes the single-instance mutex, loads the file fresh,
/// runs the tool and saves. A window open: the call goes through the inbox so only that window writes. Used by <c>Tempo.exe --mcp</c>.
/// </summary>
public static class McpRouter
{
    public static int WaitMs = 10_000;

    public static ToolOutcome Run(string tool, JsonObject args)
    {
        using var mutex = new Mutex(false, App.MutexName(State.Dir));
        if (TryTake(mutex)) return RunDirect(mutex, tool, args);

        string id;
        try { if (!McpInbox.TryWriteRequest(State.Dir, tool, args, out id, out var refusal)) return refusal!; }
        catch (Exception ex) { return ToolOutcome.Fail("Tempo is running but its inbox could not be used. " + McpTools.SafeMessage(ex)); }
        try
        {
            var until = DateTime.UtcNow.AddMilliseconds(WaitMs);
            while (DateTime.UtcNow < until)
            {
                if (McpInbox.ReadResponse(State.Dir, id) is { } done) return done;
                if (TryTake(mutex))   // the window closed, or it was another --mcp process holding it: run it ourselves
                {
                    if (McpInbox.ReadResponse(State.Dir, id) is { } late) { mutex.ReleaseMutex(); return late; }
                    McpInbox.Cleanup(State.Dir, id);
                    return RunDirect(mutex, tool, args);
                }
                Thread.Sleep(100);
            }
            return ToolOutcome.Fail("Tempo is busy, try again in a moment.");
        }
        finally { McpInbox.Cleanup(State.Dir, id); }
    }

    static bool TryTake(Mutex m)
    {
        try { return m.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    static ToolOutcome RunDirect(Mutex mutex, string tool, JsonObject args)
    {
        try
        {
            State.Load();   // always the latest file: someone may have changed it since the last call
            Loc.Init();
            return McpTools.Call(tool, args);
        }
        finally { mutex.ReleaseMutex(); }
    }
}
