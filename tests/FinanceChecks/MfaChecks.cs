using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;

internal static class MfaChecks
{
    internal static async Task Run(Action<bool, string> check)
    {
        const string email = "mfa@example.invalid", uid = "synthetic-mfa-user";
        var handler = new Handler();
        var auth = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, new HttpClient(handler));
        auth.SignOut(); auth.ConfigureApiKey("fixture");
        var session = new { localId = uid, email, idToken = "id", refreshToken = "refresh", expiresIn = "3600" };
        var factor = new { displayName = "My phone", mfaEnrollmentId = "phone-key", totpInfo = new { } };
        var pending = new { mfaPendingCredential = "pending", mfaInfo = new[] { factor } };
        var account = new { users = new[] { new { localId = uid, email, emailVerified = true, mfaInfo = new[] { factor } } } };
        handler.Next("accounts:signInWithPassword", pending);
        check(!await auth.SignInEmailAsync(email, "fixture-password", false) && !auth.IsSignedIn && auth.ChallengeFactors.Count == 1, "primary sign-in pauses before session creation");
        check(!await auth.FinishChallengeAsync("phone-key", "abc") && !await auth.FinishChallengeAsync("other", "123456"), "invalid authenticator input stays local");
        handler.Next("mfaSignIn:finalize", new { error = new { message = "INVALID_VERIFICATION_CODE" } }, HttpStatusCode.BadRequest);
        check(!await auth.FinishChallengeAsync("phone-key", "000000") && !auth.IsSignedIn, "failed OTP cannot establish a session");
        handler.Next("mfaSignIn:finalize", session); handler.Next("accounts:lookup", account);
        check(await auth.FinishChallengeAsync("phone-key", "123456") && auth.UserId == uid && !auth.NeedsEnrollment, "verified OTP and lookup establish the session");
        check(!await auth.FinishChallengeAsync("phone-key", "123456"), "completed MFA challenge cannot be reused");
        handler.Next("accounts:lookup", account);
        check(!await auth.RemoveFactorAsync("phone-key"), "last independent authenticator is retained");
        handler.Next("token", new { user_id = uid, id_token = "fresh", refresh_token = "refresh", expires_in = "3600" });
        handler.Next("mfaEnrollment:start", new { totpSessionInfo = new { sharedSecretKey = "JBSWY3DPEHPK3PXP", sessionInfo = "setup", hashingAlgorithm = "SHA1", periodSec = 30, verificationCodeLength = 6 } });
        var enrollment = await auth.StartEnrollmentAsync();
        check(enrollment?.Uri.StartsWith("otpauth://totp/") == true && enrollment.Uri.Contains("period=30"), "authenticator enrollment produces a local provisioning URI");
        handler.Next("mfaEnrollment:finalize", session);
        check(await auth.FinishEnrollmentAsync(enrollment!, "123456", "Spare"), "verified enrollment stores refreshed session");
        auth.SignOut();
        handler.Next("accounts:signInWithIdp", pending);
        check(!await auth.SignInGoogleAsync("fixture") && auth.ChallengeFactors.Count == 1, "Google sign-in uses the same MFA challenge");
        auth.ClearChallenge();
        check(!await auth.FinishChallengeAsync("phone-key", "123456"), "cancelling invalidates the local challenge");
        check(!await auth.SendRecoveryEmailAsync(email), "untrusted device cannot start built-in device recovery");
        const string deviceName = "Goblin Vault recovery · Work PC · fixture";
        var slot = "goblin-vault.recovery." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email.ToUpperInvariant())));
        await SecureStorage.Default.SetAsync(slot, JsonSerializer.Serialize(new { Uid = uid, Name = deviceName, Secret = "JBSWY3DPEHPK3PXP" }));
        handler.Next("accounts:sendOobCode", new { email });
        check(await auth.SendRecoveryEmailAsync(email) && handler.Last?["requestType"]?.ToString() == "EMAIL_SIGNIN", "trusted recovery uses a native Firebase sign-in email");
        const string link = "https://goblin-vault.firebaseapp.com/__/auth/action?mode=signIn&apiKey=fixture&oobCode=fixture";
        check(!await auth.RecoverOnDeviceAsync(email, link.Replace("firebaseapp.com", "example.org")), "rejects a recovery URL from another host");
        handler.Next("accounts:signInWithEmailLink", session);
        check(!await auth.RecoverOnDeviceAsync(email, link) && !auth.IsSignedIn, "email alone cannot authorize device recovery");
        var devicePending = new { mfaPendingCredential = "email-proof", mfaInfo = new[] { new { displayName = deviceName, mfaEnrollmentId = "device", totpInfo = new { } } } };
        handler.Next("accounts:signInWithEmailLink", devicePending); handler.Next("mfaSignIn:finalize", session);
        handler.Next("accounts:lookup", new { users = new[] { new { localId = "different-user", email } } });
        check(!await auth.RecoverOnDeviceAsync(email, link) && !auth.IsSignedIn, "device recovery never switches into a different account");
        handler.Next("accounts:signInWithEmailLink", devicePending); handler.Next("mfaSignIn:finalize", session); handler.Next("accounts:lookup", account);
        check(await auth.RecoverOnDeviceAsync(email, link) && auth.UserId == uid, "email proof plus separately enrolled local factor restores the correct session");
        check(handler.Remaining == 0, "all expected authentication requests completed");
        SecureStorage.Default.Remove(slot); auth.SignOut();
    }

    private sealed class Handler : HttpMessageHandler
    {
        private readonly Queue<(string Path, object Body, HttpStatusCode Status)> replies = new();
        public int Remaining => replies.Count;
        public JsonNode? Last { get; private set; }
        public void Next(string path, object body, HttpStatusCode status = HttpStatusCode.OK) => replies.Enqueue((path, body, status));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var reply = replies.Dequeue();
            if (!request.RequestUri!.AbsolutePath.EndsWith("/" + reply.Path, StringComparison.Ordinal)) throw new InvalidOperationException("Unexpected endpoint");
            if (request.Content?.Headers.ContentType?.MediaType == "application/json") Last = JsonNode.Parse(await request.Content.ReadAsStringAsync(token));
            return new(reply.Status) { Content = JsonContent.Create(reply.Body) };
        }
    }
}
