namespace JobPilot.Api.Domain;

public record QaEntry(string Key, string Value, bool Sensitive, bool Custom);

public static class QaVaultRules
{
    /// Standard keys; values for these are treated as sensitive by default.
    public static readonly Dictionary<string, bool> StandardKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["notice_period"] = false, ["work_authorization"] = true, ["expected_ctc"] = true,
        ["current_ctc"] = true, ["relocation"] = false, ["linkedin_url"] = false,
        ["github_url"] = false, ["portfolio_url"] = false,
    };

    public static List<string> Validate(IEnumerable<QaEntry>? entries)
    {
        var e = new List<string>();
        if (entries is null) return new() { "entries are required." };
        var list = entries.ToList();
        if (list.Any(x => string.IsNullOrWhiteSpace(x.Key))) e.Add("key is required.");
        if (list.Any(x => string.IsNullOrWhiteSpace(x.Value))) e.Add("value is required.");
        if (list.GroupBy(x => x.Key.Trim(), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) e.Add("duplicate keys.");
        return e;
    }

    public static string Mask(string value) => value.Length <= 2 ? "**" : $"{value[0]}{new string('*', Math.Min(value.Length - 2, 8))}{value[^1]}";
}
