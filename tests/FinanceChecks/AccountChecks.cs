using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Services;
using Goblin_Vault.Repositories;
internal static class AccountChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        L.Apply(new());
        var original = JsonNode.Parse("""{"expense":{"Amount":10,"Name":"Lunch"},"income":1000}""")!;
        var local = original.DeepClone(); local["expense"]!["Name"] = "Dinner";
        var remote = original.DeepClone(); remote["income"] = 1200;
        var merged = AccountMerge.Merge(original, local, remote)!;
        check(merged["income"]!.GetValue<int>() == 1200 && merged["expense"]!["Name"]!.GetValue<string>() == "Dinner", "sync merges independent edits on two devices");
        remote["expense"]!["Name"] = "Cafe";
        try { AccountMerge.Merge(original, local, remote); check(false, "conflict detected"); }
        catch (AccountConflictException) { check(true, "sync retains both conflicting edits instead of guessing"); }
        local = original.DeepClone(); ((JsonObject)local).Remove("expense");
        check(AccountMerge.Merge(original, local, original)!["expense"] is null, "offline deletion does not resurrect an expense");
        remote = original.DeepClone(); remote["expense"]!["Amount"] = 20;
        try { AccountMerge.Merge(original, local, remote); check(false, "delete/edit conflict"); }
        catch (AccountConflictException) { check(true, "deletion versus edited expense requires review"); }
        check(JsonNode.DeepEquals(AccountMerge.Merge(original, original, remote), remote), "unchanged second device downloads account data");
        var items = JsonNode.Parse("""[{"Id":"a","Value":1}]""")!;
        var left = items.DeepClone().AsArray(); left.Add(JsonNode.Parse("""{"Id":"b","Value":2}"""));
        var right = items.DeepClone().AsArray(); right.Add(JsonNode.Parse("""{"Id":"c","Value":3}"""));
        check(AccountMerge.Merge(items, left, right)!.AsArray().Count == 3, "independent income items merge without losing either addition");
        check(AccountData.PathFor("user-a", "C:/data") != AccountData.PathFor("user-b", "C:/data"), "accounts get separate local directories");
        check(!AccountData.PathFor("../../outside", "C:/data").Contains(".."), "account identifiers cannot escape their storage directory");
        var handler = new AuthHandler();
        var auth = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, new HttpClient(handler));
        auth.ConfigureApiKey("test-public-client-id");
        check(!await auth.SignInEmailAsync("invalid", "123456", false) && handler.Calls == 0, "invalid email does not make an authentication request");
        handler.Body = """{"localId":"account-a","email":"person@example.com","idToken":"fake-id-token","refreshToken":"fake-refresh-token","expiresIn":"3600"}""";
        check(await auth.SignInEmailAsync("person@example.com", "correct-password", false) && auth.UserId == "account-a", "email login saves authenticated account identity");
        check(handler.LastPath.Contains("accounts:signInWithPassword"), "email login uses Firebase password endpoint");
        check(!Preferences.Values.Values.Any(v => v.ToString()!.Contains("fake-refresh-token")), "session tokens never go into plain preferences");
        var restored = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, new HttpClient(handler));
        await restored.RestoreAsync();
        check(restored.UserId == "account-a" && restored.IsSignedIn, "saved secure session restores after restart");
        var calls = handler.Calls; check(await restored.GetIdTokenAsync() == "fake-id-token" && handler.Calls == calls, "valid session does not require another login");
        restored.SignOut();
        var afterSignOut = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, new HttpClient(handler)); await afterSignOut.RestoreAsync();
        check(!afterSignOut.IsSignedIn, "sign-out removes the restorable session");
        handler.Status = HttpStatusCode.BadRequest; handler.Body = """{"error":{"message":"EMAIL_NOT_FOUND"}}""";
        check(await afterSignOut.ResetPasswordAsync("person@example.com"), "password reset does not reveal whether an email exists");
        handler.Body = """{"error":{"message":"INVALID_LOGIN_CREDENTIALS"}}""";
        check(!await afterSignOut.SignInEmailAsync("person@example.com", "wrong", false) && !afterSignOut.IsSignedIn, "failed login leaves financial screens gated");
        check(!afterSignOut.LastError.Contains("Firebase"), "auth errors use ordinary account language");
        handler.Status = HttpStatusCode.OK; handler.Body = """{"needConfirmation":true}""";
        check(!await afterSignOut.SignInGoogleAsync("fake-google-token") && !afterSignOut.IsSignedIn, "Google account collision cannot open a different account");
    }
    private sealed class AuthHandler : HttpMessageHandler
    {
        public string Body = "{}", LastPath = "";
        public HttpStatusCode Status = HttpStatusCode.OK;
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++; LastPath = request.RequestUri!.AbsolutePath;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
        }
    }
}
