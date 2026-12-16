namespace Goblin_Vault.Services;

internal enum PlayUpdateState { Unknown, Current, Available, Resuming, Downloading, Downloaded }
internal enum PlayUpdateAction { None, Current, Unavailable, Flexible, Immediate, Downloading, Restart }

internal static class PlayUpdatePolicy
{
    // Only a release explicitly marked urgent in Google Play can interrupt access.
    public const int RequiredPriority = 4;

    public static PlayUpdateAction Decide(PlayUpdateState state, int priority, bool flexibleAllowed,
        bool immediateAllowed, bool manual)
    {
        var unavailable = manual ? PlayUpdateAction.Unavailable : PlayUpdateAction.None;
        return state switch
        {
            PlayUpdateState.Resuming => PlayUpdateAction.Immediate,
            PlayUpdateState.Downloaded => PlayUpdateAction.Restart,
            PlayUpdateState.Downloading => manual ? PlayUpdateAction.Downloading : PlayUpdateAction.None,
            PlayUpdateState.Current => manual ? PlayUpdateAction.Current : PlayUpdateAction.None,
            PlayUpdateState.Available when priority >= RequiredPriority =>
                immediateAllowed ? PlayUpdateAction.Immediate : unavailable,
            PlayUpdateState.Available when flexibleAllowed => PlayUpdateAction.Flexible,
            _ => unavailable
        };
    }
}
