namespace Tempo;

/// <summary>Where a job stands. Stored as the English name ("" = not set, how every older project reads); shown through Loc.</summary>
public static class JobStatuses
{
    public static readonly string[] All = { "Lead", "Scheduled", "In progress", "Done" };

    /// <summary>The canonical name for what was typed (any case, spaces, - or _), "" for blank, null when it is not a status.</summary>
    public static string? Parse(string? s)
    {
        var k = (s ?? "").Trim().Replace('_', ' ').Replace('-', ' ');
        while (k.Contains("  ")) k = k.Replace("  ", " ");
        if (k.Length == 0) return "";
        return All.FirstOrDefault(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase));
    }
}
