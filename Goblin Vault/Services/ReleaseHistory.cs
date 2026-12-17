using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Goblin_Vault.Services;

// Keep release history available offline, including versions skipped during an upgrade.
// A Firebase post made with publish.js takes precedence over the bundled text.
internal sealed record ReleaseNote(Version Version, DateOnly Date, string Text)
{
    public string Id => "release-" + Version;
    public string PublishedId { get; } = Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes("release/" + Version)))[..32];

    public InboxMessage Message(bool read) => new(Id, "updates", "release",
        new DateTimeOffset(Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local)).ToUnixTimeMilliseconds(),
        read, Title: $"Goblin Vault {Version}", Body: L.T(Text));
}

internal static class ReleaseHistory
{
    public static readonly ReleaseNote[] Notes = Load();

    private static ReleaseNote[] Load()
    {
        using var resource = typeof(ReleaseHistory).Assembly.GetManifestResourceStream("Goblin_Vault.CHANGELOG.md");
        if (resource == null) return [];
        using var reader = new StreamReader(resource);
        return Parse(reader.ReadToEnd());
    }

    internal static ReleaseNote[] Parse(string markdown)
    {
        var notes = new List<ReleaseNote>();
        foreach (var section in markdown.ReplaceLineEndings("\n").Split("\n## ").Skip(1))
        {
            var lines = section.Split('\n');
            var fields = lines[0].Split('·', StringSplitOptions.TrimEntries);
            if (fields.Length < 3 || !Version.TryParse(fields[0], out var version) ||
                version < new Version(0, 9, 29) || !DateOnly.TryParseExact(fields[^1], "d MMMM yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            // Summarize the pilot changes without repeating obsolete installation instructions.
            var text = fields[0] switch
            {
                "0.9.29" => "The Firebase beta added automatic update status and a guide to signing in with your Google tester account. Your vault login stays separate.",
                "0.9.30" => "The Firebase beta now looks for a new version every time you open the app or return to it. The four-hour delay is gone.\n\nChoose Later to postpone an update until the next time you open Goblin Vault.",
                "0.9.31" => "Fixed a crash after a beta update finished downloading. Android can now show the installation prompt.\n\nAccount sharing now supports up to 30 approved testers. Joining the download group alone does not enable sharing.",
                _ => string.Join("\n\n", lines.Skip(1).Where(line => line.StartsWith("- ", StringComparison.Ordinal))
                    .Select(line => line[2..].Replace("**", "").Replace("`", "").Trim()))
            };
            if (text.Length > 0) notes.Add(new(version, date, text));
        }
        return notes.DistinctBy(n => n.Version).OrderByDescending(n => n.Version).Take(50).ToArray();
    }

    public static InboxMessage[] Merge(InboxMessage[] remote, IReadOnlySet<string> read)
    {
        var published = remote.Where(m => m.Category == "updates").Select(m => m.Id).ToHashSet();
        return remote.Concat(Notes.Where(n => !published.Contains(n.PublishedId))
                .Select(n => n.Message(read.Contains(n.Id))))
            .OrderByDescending(m => m.At).ToArray();
    }
}
