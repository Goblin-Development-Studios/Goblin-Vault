namespace Goblin_Vault.Views;

internal static class VaultCodeClipboard
{
    internal static async Task<bool> CopyAsync(string code)
    {
        try
        {
#if ANDROID || WINDOWS
            return await MainThread.InvokeOnMainThreadAsync(() => CopyOnDevice(code));
#else
            await Clipboard.Default.SetTextAsync(code);
            return true;
#endif
        }
        catch { return false; }
    }

#if ANDROID
    private static bool CopyOnDevice(string code)
    {
        var context = Android.App.Application.Context;
        if (context.GetSystemService(Android.Content.Context.ClipboardService) is not Android.Content.ClipboardManager clipboard) return false;
        using var clip = Android.Content.ClipData.NewPlainText("", code);
        if (clip is null) return false;
        if (OperatingSystem.IsAndroidVersionAtLeast(24) && clip.Description is { } description)
        {
            using var extras = new Android.OS.PersistableBundle();
            extras.PutBoolean("android.content.extra.IS_SENSITIVE", true);
            description.Extras = extras;
        }
        clipboard.PrimaryClip = clip;
        return true;
    }
#elif WINDOWS
    private static bool CopyOnDevice(string code)
    {
        var data = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
        data.SetText(code);
        return global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(data,
            new global::Windows.ApplicationModel.DataTransfer.ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
    }
#endif
}
