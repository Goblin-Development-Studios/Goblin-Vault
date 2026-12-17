using Goblin_Vault.Services;
using static Goblin_Vault.Services.BetaUpdatePolicy;

internal static class BetaUpdateChecks
{
    public static void Run(Action<bool, string> check)
    {
        var session = new UpdateSession();
        check(session.Resume() && !session.Resume(), "Check once on launch without a manual action");
        session.Pause();
        check(!session.Resume(), "A permission dialog does not count as another launch");
        for (int i = 0; i < 2; ++i)
        {
            session.Pause();
            session.Background();
            check(session.Resume(), "Check on every foreground entry, even seconds apart");
        }
        session.ExternalFlow = true;
        session.Pause();
        session.Background();
        session.ExternalFlow = false;
        check(!session.Resume(), "No duplicate prompt returning from the tester login or installer");
        session.Pause();
        session.Background();
        check(session.Resume(), "The next real app opening still checks");
        check(OfferedVersion("AVAILABLE:0.9.29 (39)") == "0.9.29 (39)" &&
            OfferedVersion("AVAILABLE: ") == null && OfferedVersion(null) == null &&
            OfferedVersion("UPDATE_NOT_AVAILABLE") == null, "Only offer a reported newer Firebase build");
        check(Message("UPDATE_NOT_AVAILABLE", true) == null && Message("UPDATE_NOT_AVAILABLE", false) == null,
            "No up-to-date popup on launch or after sign-in");
        var history = ReleaseHistory.Notes;
        var versions = new[] { "0.9.33", "0.9.32", "0.9.31", "0.9.30", "0.9.29" };
        check(history.Where(n => versions.Contains(n.Version.ToString())).Select(n => n.Version.ToString()).SequenceEqual(versions),
            "Include consecutive beta releases in the offline history, latest first");
        check(history.Single(n => n.Version.ToString() == "0.9.31").PublishedId == "7a4558566d7e2bc5f90b39f7225ce71c",
            "Release IDs match the Firebase publisher's SHA-256 prefix");
        foreach (var language in new[] { "de", "it" })
        {
            var catalog = L.Catalog(language);
            check(history.Where(n => versions.Contains(n.Version.ToString())).All(n => catalog.ContainsKey(n.Text)) &&
                catalog.ContainsKey("About") && catalog.ContainsKey("Release notes") &&
                catalog["Version {0} · Build {1}"].Contains("{1}"),
                $"About and bundled release notes are localized in {language}");
        }
        var read = history.Skip(1).Select(n => n.Id).ToHashSet();
        var offline = ReleaseHistory.Merge([], read);
        check(offline.Length == history.Length && offline.Count(m => !m.Read) == 1 &&
            offline.All(m => m.IsReleaseNote && m.Category == "updates" && !string.IsNullOrWhiteSpace(m.Description)),
            "Offline Updates shows real release notes with one initial unread item");
        var first = history[0];
        read.Add(first.Id);
        var remote = new InboxMessage(first.PublishedId, "updates", "update", offline[0].At, Title:"Published", Pictures:2);
        var invite = new InboxMessage("invite", "invites", "invited", remote.At+1);
        var feed = ReleaseHistory.Merge([remote,invite], read);
        check(feed.Length == history.Length+1 && feed.First() == invite && feed[1] == remote &&
            feed.Where(m => m.IsReleaseNote).All(m => m.Read),
            "A published version replaces its bundled copy while preserving images, real unread state and invitations");
        check(ReleaseHistory.Merge([], read).All(m => m.Read), "Opening a local note persists across refreshes");
        var skipped = history.Skip(2).Select(n => n.Id).ToHashSet();
        check(ReleaseHistory.Merge([], skipped).Count(m => !m.Read) == 2,
            "Skipping a version keeps both new changelogs unread");
        var sample = ReleaseHistory.Parse("# Changelog\n## Unreleased\n- draft\n## 1.2.3 · Android beta · 2 January 2027\n\n- **Example** release.\n- Second change.\n## 0.9.28 · Android beta · 16 December 2026\n- Legacy");
        check(sample.Length == 1 && sample[0].Text == "Example release.\n\nSecond change." &&
            sample[0].Date == new DateOnly(2027,1,2), "Future dated releases appear automatically without raw markup or drafts");
        check(Message("AUTHENTICATION_CANCELED", true) == null &&
            Message("INSTALLATION_CANCELED", true) == null && Message("OK", true) == null,
            "Respect tester decisions without extra alerts");
        check(Message("AUTHENTICATION_FAILURE", true) == WrongAccount,
            "Help a tester return to the invited Google account");
        check(Message("INSTALLATION_FAILURE", true) == InstallFailed &&
            Message("DOWNLOAD_FAILURE", false) == InstallFailed, "Failed installs preserve the existing vault");
        check(Message("NETWORK_FAILURE", false) == null && Message("NETWORK_FAILURE", true) == Unavailable &&
            Message(null, true) == Unavailable, "Offline and failed checks never claim the APK is current");
    }
}
