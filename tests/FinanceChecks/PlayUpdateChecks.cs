using Goblin_Vault.Services;
using static Goblin_Vault.Services.PlayUpdateState;

internal static class PlayUpdateChecks
{
    public static void Run(Action<bool, string> check)
    {
        void Expect(PlayUpdateState state, PlayUpdateAction action, string reason, bool manual = false,
            int priority = 0, bool flexible = true, bool immediate = true) =>
            check(PlayUpdatePolicy.Decide(state, priority, flexible, immediate, manual) == action,
                "Play updates / " + reason);

        Expect(Current, PlayUpdateAction.None, "no automatic all-clear popup");
        Expect(Current, PlayUpdateAction.Current, "manual check confirms current version", manual: true);
        Expect(Unknown, PlayUpdateAction.None, "unknown availability leaves the vault accessible", priority: 5);
        Expect(Unknown, PlayUpdateAction.Unavailable, "failed check never claims latest", manual: true);
        Expect(Available, PlayUpdateAction.Flexible, "normal releases use Play consent", priority: 3);
        Expect(Available, PlayUpdateAction.Flexible, "offer again on the next opening");
        Expect(Available, PlayUpdateAction.Flexible, "manual check after Later", manual: true);
        Expect(Available, PlayUpdateAction.None, "no forced fallback", flexible: false);
        Expect(Available, PlayUpdateAction.Immediate, "urgent update uses Play immediate flow", priority: 4);
        Expect(Available, PlayUpdateAction.Unavailable, "blocked urgent flow gives feedback", manual: true, priority: 5, immediate: false);
        Expect(Available, PlayUpdateAction.None, "avoid trapping users when Play cannot install", priority: 5, immediate: false);
        Expect(Resuming, PlayUpdateAction.Immediate, "resume interrupted install", immediate: false);
        Expect(Downloading, PlayUpdateAction.None, "avoid concurrent downloads");
        Expect(Downloading, PlayUpdateAction.Downloading, "show progress on request", manual: true);
        Expect(Downloaded, PlayUpdateAction.Restart, "ask before restarting");
        Expect(Downloaded, PlayUpdateAction.Restart, "allow restart from Updates", manual: true);
    }
}
