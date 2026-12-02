using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tempo;

/// <summary>The text Settings shows so a user can connect an assistant. UI-free so it can be tested.</summary>
public static class McpSetup
{
    public const string GuideUrl = "https://github.com/ColeDonMedia/tempo-time-tracker/blob/main/docs/ai-assistants.md";

    public static string ClaudeCodeCommand(string exePath) => "claude mcp add tempo -- \"" + exePath + "\" --mcp";

    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The block for claude_desktop_config.json. Backslashes in the path come out doubled, as JSON requires.</summary>
    public static string ClaudeDesktopJson(string exePath) =>
        new JsonObject { ["mcpServers"] = new JsonObject { ["tempo"] = new JsonObject { ["command"] = exePath, ["args"] = new JsonArray("--mcp") } } }.ToJsonString(Pretty);
}
