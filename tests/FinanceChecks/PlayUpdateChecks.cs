using Goblin_Vault.Services;
using static Goblin_Vault.Services.PlayUpdateState;

internal static class PlayUpdateChecks
{
    public static void Run(Action<bool, string> check)
    {
        const long now = 100000;
        void Expect(PlayUpdateState state, PlayUpdateAction action, string reason, bool manual = false,
            int priority = 0, bool flexible = true, bool immediate = true, long last = 0) =>
            check(PlayUpdatePolicy.Decide(state, priority, flexible, immediate, manual, last, now) == action,
                "Play updates / " + reason);

        Expect(Current, PlayUpdateAction.None, "no automatic all-clear popup");
        Expect(Current, PlayUpdateAction.Current, "manual check confirms current version", manual: true);
        Expect(Unknown, PlayUpdateAction.None, "unknown availability leaves the vault accessible", priority: 5);
        Expect(Unknown, PlayUpdateAction.Unavailable, "failed check never claims latest", manual: true);
        Expect(Available, PlayUpdateAction.Flexible, "normal releases use Play consent", priority: 3);
        Expect(Available, PlayUpdateAction.None, "declining postpones for a day", last: now - 86399);
        Expect(Available, PlayUpdateAction.Flexible, "postponement expires", last: now - 86400);
        Expect(Available, PlayUpdateAction.Flexible, "manual check overrides later", manual: true, last: now);
        Expect(Available, PlayUpdateAction.Flexible, "clock rollback cannot suppress forever", last: now + 200);
        Expect(Available, PlayUpdateAction.None, "no forced fallback", flexible: false);
        Expect(Available, PlayUpdateAction.Immediate, "urgent overrides postponement", priority: 4, last: now);
        Expect(Available, PlayUpdateAction.Unavailable, "blocked urgent flow gives feedback", manual: true, priority: 5, immediate: false);
        Expect(Available, PlayUpdateAction.None, "avoid trapping users when Play cannot install", priority: 5, immediate: false);
        Expect(Resuming, PlayUpdateAction.Immediate, "resume interrupted install", last: now, immediate: false);
        Expect(Downloading, PlayUpdateAction.None, "avoid concurrent downloads");
        Expect(Downloading, PlayUpdateAction.Downloading, "show progress on request", manual: true);
        Expect(Downloaded, PlayUpdateAction.Restart, "ask before restarting");
        Expect(Downloaded, PlayUpdateAction.None, "respect restart deferral", last: now);
        Expect(Downloaded, PlayUpdateAction.Restart, "allow restart from settings", manual: true, last: now);
    }
}
