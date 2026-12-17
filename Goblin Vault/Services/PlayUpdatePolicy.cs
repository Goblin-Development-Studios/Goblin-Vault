namespace Goblin_Vault.Services;

internal enum PlayUpdateState { Unknown, Current, Available, Resuming, Downloading, Downloaded }
internal enum PlayUpdateAction { None, Unavailable, Flexible, Immediate, Restart }

internal static class PlayUpdatePolicy
{
    // Only a release explicitly marked urgent in Google Play can interrupt access.
    public const int RequiredPriority = 4;

    public static PlayUpdateAction Decide(PlayUpdateState state, int priority, bool flexibleAllowed,
        bool immediateAllowed, bool retryRequiredUpdate)
    {
        var unavailable = retryRequiredUpdate ? PlayUpdateAction.Unavailable : PlayUpdateAction.None;
        return state switch
        {
            PlayUpdateState.Resuming => PlayUpdateAction.Immediate,
            PlayUpdateState.Downloaded => PlayUpdateAction.Restart,
            PlayUpdateState.Downloading or PlayUpdateState.Current => PlayUpdateAction.None,
            PlayUpdateState.Available when priority >= RequiredPriority =>
                immediateAllowed ? PlayUpdateAction.Immediate : unavailable,
            PlayUpdateState.Available when flexibleAllowed => PlayUpdateAction.Flexible,
            _ => unavailable
        };
    }
}
