#if ANDROID
using AndroidX.Credentials;
using Xamarin.GoogleAndroid.Libraries.Identity.GoogleId;
using System.Security.Cryptography;
namespace Goblin_Vault.Services;

internal static class AndroidGoogleAccountSignIn
{
    public static async Task<string> GetIdTokenAsync()
    {
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException();
        var nonce = GoogleAccountSignIn.Base64Url(RandomNumberGenerator.GetBytes(32));
        using var option = new GetSignInWithGoogleOption.Builder(FirebaseClientConfiguration.Current.GoogleWebClientId).SetNonce(nonce).Build();
        using var request = new GetCredentialRequest.Builder().AddCredentialOption(option).Build();
        using var cancellation = new Android.OS.CancellationSignal();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var registration = timeout.Token.Register(cancellation.Cancel);
        using var callback = new CredentialCallback();
        var manager = CredentialManager.Create(activity);
        manager.GetCredentialAsync(activity, request, cancellation,
            AndroidX.Core.Content.ContextCompat.GetMainExecutor(activity)!, callback);
        var token = await callback.Result.Task.WaitAsync(timeout.Token);
        GoogleAccountSignIn.ValidateNonce(token, nonce);
        return token;
    }
    private sealed class CredentialCallback : Java.Lang.Object, ICredentialManagerCallback
    {
        public TaskCompletionSource<string> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnResult(Java.Lang.Object? result)
        {
            try
            {
                var response = result as GetCredentialResponse ?? throw new InvalidDataException();
                if (response.Credential is not CustomCredential custom) throw new InvalidDataException();
                using var google = GoogleIdTokenCredential.CreateFrom(custom.Data);
                Result.TrySetResult(google.IdToken);
            }
            catch { Result.TrySetException(new InvalidOperationException()); }
        }
        public void OnError(Java.Lang.Object error)
        {
            if (error.Class?.Name == "androidx.credentials.exceptions.GetCredentialCancellationException") Result.TrySetCanceled();
            else Result.TrySetException(new InvalidOperationException());
        }
    }
}
#endif
