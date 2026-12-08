using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;

internal static class VaultEmulatorChecks
{
    private const string Project = "demo-goblin-vault";

    public static async Task Run()
    {
        var host = Environment.GetEnvironmentVariable("FIREBASE_DATABASE_EMULATOR_HOST");
        if (!Uri.TryCreate("http://" + host, UriKind.Absolute, out var local) || local.Host != "127.0.0.1")
            throw new InvalidOperationException("A loopback database emulator is required.");
        var uid = "vault-check-" + Guid.NewGuid().ToString("N");
        var path = "/users/" + uid + "/goblin-vault";
        var ns = "?ns=" + Project + "-default-rtdb";
        using var admin = new HttpClient { BaseAddress = local };
        admin.DefaultRequestHeaders.Authorization = new("Bearer", "owner");
        async Task Seed(string target, string json)
        {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await admin.PutAsync(target + ".json" + ns, content);
            response.EnsureSuccessStatusCode();
        }
        await Seed("/vaultCapabilities/v2", "true");
        await Seed("/vaultCapabilities/treeSyncEnabled", "false");
        await Seed("/vaultCapabilities/recordSyncEnabled", "false");
        await Seed(path + "/v1/importedNotes", "\"synthetic legacy note\"");
        var token = Token(uid);
        using var client = new HttpClient(new Loopback(local, uid, token));
        var auth = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, client);
        auth.ConfigureApiKey("test-client");
        if (!await auth.SignInEmailAsync("test@example.invalid", "test-only", false)) throw new Exception("Test sign-in failed");
        AccountData.Select(uid);
        var folder = AccountData.DirectoryPath;
        var originalDirectory = FileSystem.AppDataDirectory;
        var requests = new List<string>();
        AccountSync Start(bool failBackupReadback = false) => new(new HttpClient(new Loopback(local, uid, token, failBackupReadback, requests)), auth);
        var sync = Start();
        var recovery = VaultEncryption.NewCode();
        try
        {
            ReceiptProductMemory.Current.Confirm("Test shop", [("M1lk", "Test milk")]);
            if (!await sync.EnrollAsync(recovery)) throw new Exception("Migration failed: " + sync.Status);
            var wire = JsonNode.Parse(await admin.GetStringAsync(path + ".json" + ns))!.AsObject();
            if (wire.Count != 1 || wire["v2"] is null || wire.ToJsonString().Contains("Test milk")) throw new Exception("Expected ciphertext only");
            var plain = JsonNode.Parse(VaultEncryption.Open(wire["v2"]!, VaultEncryption.ReadCode(recovery, 32), uid, "account"));
            if ((string?)plain?["v1"]?["importedNotes"] != "synthetic legacy note") throw new Exception("Lost legacy records");
            var link = await sync.CreateLinkAsync() ?? throw new Exception("Link creation failed");
            await sync.StopAsync();
            Directory.Delete(folder, true);
            SecureStorage.Default.Remove("goblin-vault.v2." + uid);
            AccountData.Select(uid);
            sync = Start();
            if (await sync.RefreshAsync() || sync.Access != VaultAccess.Locked || !await sync.UnlockAsync(link) ||
                ReceiptProductMemory.Current.Suggest("Test shop", "M1lk") != "Test milk" || await sync.UnlockAsync(link))
                throw new Exception("Cross-device restore failed");
            Console.WriteLine("Verified client migration, encrypted Firebase contents and single-use device restore against the emulator.");
            const string backupPassword = "a long synthetic vault password";
            if (!await sync.BackupAsync(backupPassword, create: true)) throw new Exception("Existing account backup failed: " + sync.Status);
            await sync.StopAsync();
            SecureStorage.Default.Remove("goblin-vault.v2." + uid);
            sync = Start();
            if (await sync.RefreshAsync() || sync.Access != VaultAccess.Locked) throw new Exception("Expected a locked second device");
            using var request = await sync.RequestDeviceAsync("Synthetic phone") ?? throw new Exception("Request failed");
            if (await sync.ReceiveDeviceAsync(request)) throw new Exception("Opened before approval");
            if (await sync.BackupAsync("incorrect password", create: false)) throw new Exception("Accepted wrong backup password");
            if (!await sync.BackupAsync(backupPassword, create: false)) throw new Exception("Backup restore failed");
            var pending = (await sync.PendingDevicesAsync()).Single();
            if (pending.Fingerprint != request.Request.Fingerprint || !await sync.ApproveDeviceAsync(pending)) throw new Exception("Approval failed");
            await sync.StopAsync();
            SecureStorage.Default.Remove("goblin-vault.v2." + uid);
            sync = Start();
            if (!await sync.ReceiveDeviceAsync(request) || sync.Access != VaultAccess.Ready) throw new Exception("Trusted transfer failed");
            Console.WriteLine("Verified password recovery and two-device approval against the emulator.");

            // Simulate a separate legacy account setup without a recoverable device key.
            await sync.StopAsync();
            SecureStorage.Default.Remove("goblin-vault.v2." + uid);
            await Seed(path, """{"v1":{"importedNotes":"migration fixture"}}""");
            await Seed("/vaultKeyBackups/" + uid, "null");
            sync = Start(failBackupReadback: true);
            if (await sync.RefreshAsync() || sync.Access != VaultAccess.Setup) throw new Exception("Expected setup");
            if (await sync.BackupAsync("short", true)) throw new Exception("Accepted a short backup password");
            if (await sync.BackupAsync(backupPassword, true)) throw new Exception("Migration continued without verifying the online backup");
            if (!(await admin.GetStringAsync(path + ".json" + ns)).Contains("migration fixture")) throw new Exception("Premature migration");
            await sync.StopAsync(); sync = Start(); await sync.RefreshAsync();
            if (!await sync.BackupAsync(backupPassword, true)) throw new Exception("Setup migration failed: " + sync.Status);
            var converted = JsonNode.Parse(await admin.GetStringAsync(path + ".json" + ns))!.AsObject();
            if (converted.Count != 1 || converted["v2"] is null || converted.ToJsonString().Contains("migration fixture")) throw new Exception("Expected v2 only");
            await sync.StopAsync();
            SecureStorage.Default.Remove("goblin-vault.v2." + uid);
            sync = Start();
            if (await sync.RefreshAsync() || !await sync.BackupAsync(backupPassword, false)) throw new Exception("New device could not recover migrated vault");
            var key = Convert.FromBase64String((await SecureStorage.Default.GetAsync("goblin-vault.v2." + uid))![2..]);
            var restored = JsonNode.Parse(VaultEncryption.Open(converted["v2"]!, key, uid, "account"));
            if ((string?)restored?["v1"]?["importedNotes"] != "migration fixture") throw new Exception("Migration lost data");
            Console.WriteLine("Verified automatic setup migration and recovery of the original records.");
            // This account never received an individual pilot flag. The same running client picks up rollout.
            await Seed("/vaultCapabilities/recordSyncEnabled", "true");
            if (!await sync.RefreshAsync() || await admin.GetStringAsync(path + "/v3/head.json" + ns) != "1"
                || await admin.GetStringAsync(path + "/v2.json" + ns) != "null")
                throw new Exception("Global rollout did not migrate the encrypted account: " + sync.Status);
            Console.WriteLine("Verified automatic per-record migration with the release flag and no per-user setup.");
            await Seed("/vaultCapabilities/treeSyncEnabled", "true");
            if (!await sync.RefreshAsync()) throw new Exception("v3 to v4 migration failed: " + sync.Status);
            var tree = JsonNode.Parse(await admin.GetStringAsync(path + ".json" + ns))!.AsObject();
            var firstCategory = tree["v4"]!["financeProfile"]!["Categories"] is JsonArray list ? list[0] : tree["v4"]!["financeProfile"]!["Categories"]!["0"];
            if (tree.Count != 1 || firstCategory!["Name"]!.GetValue<string>() == "Food" ||
                (string?)new TreeVault(key, uid).ReadFull(tree["v4"]!.AsObject())["v1"]?["importedNotes"] != "migration fixture")
                throw new Exception("Migration lost content or exposed a category");
            var secondDirectory = Path.Combine(originalDirectory, "second-device-" + uid);
            try
            {
                await sync.StopAsync();
                FileSystem.AppDataDirectory = secondDirectory;
                AccountData.Select(uid);
                sync = Start();
                if (!await sync.RefreshAsync()) throw new Exception("Fresh v4 restore failed: " + sync.Status);
                var category = PersonalFinances.Instance.Profile.Categories.First();
                PersonalFinances.Instance.SaveCategory(category.Id, "Second device food");
                if (!await sync.RefreshAsync()) throw new Exception("Phone category rename failed: " + sync.Status);
                for (var i = 0; i < 35; i++)
                {
                    PersonalFinances.Instance.SaveName("Offline catch-up " + i);
                    if (!await sync.RefreshAsync()) throw new Exception("Phone could not publish the change: " + sync.Status);
                }
                await sync.StopAsync();
                FileSystem.AppDataDirectory = originalDirectory;
                AccountData.Select(uid);
                sync = Start();
                requests.Clear();
                if (!await sync.RefreshAsync() || PersonalFinances.Instance.Profile.Categories.First().Name != "Second device food"
                    || PersonalFinances.Instance.Profile.DisplayName != "Offline catch-up 34"
                    || requests.Count(p => p == path + "/v4/financeProfile/DisplayName.json") != 1
                    || !requests.Contains(path + "/v4/financeProfile/Categories/0/Name.json") || requests.Contains(path + "/v4.json")
                    || requests.Any(p => p.Contains("/transactions")))
                    throw new Exception("PC did not receive the rename incrementally: " + sync.Status + " " + string.Join(" ", requests));
                requests.Clear();
                if (!await sync.RefreshAsync() || !requests.SequenceEqual([path + "/v4/_sync/state.json"]))
                    throw new Exception("An idle v4 device downloaded other data");
                Console.WriteLine("Verified v3 to v4 migration, fresh-device restore, incremental catch-up after 36 edits and one small idle check.");

                var requestId = Guid.NewGuid().ToString("N");
                var photos = Directory.CreateDirectory(Path.Combine(folder, "receipt-attachments"));
                File.WriteAllText(Path.Combine(photos.FullName, "fixture.txt"), "synthetic private receipt");
                var otherAccount = AccountData.PathFor("unaffected", originalDirectory);
                Directory.CreateDirectory(otherAccount);
                File.WriteAllText(Path.Combine(otherAccount, "fixture.txt"), "untouched");
                await Seed(path + "/v4/_sync/resetRequest", JsonSerializer.Serialize(requestId));
                sync.CheckResetOnOpen();
                if (!await sync.RefreshAsync() || !sync.ReopenAfterReset || !auth.IsSignedIn)
                    throw new Exception("Signed-in reset failed: " + sync.Status);
                var cleared = JsonNode.Parse(await admin.GetStringAsync(path + "/v4.json" + ns))!.AsObject();
                var fresh = new TreeVault(key,uid).ReadFull(cleared)["v1"]!;
                if ((string?)cleared["_sync"]?["state"]?["generation"] != requestId || cleared["_sync"]?["index"] != null ||
                    fresh["importedNotes"] != null || fresh["receiptProductNames"]!.AsObject().Count != 0 ||
                    (string?)fresh["financeProfile"]?["DisplayName"] != "" || fresh["transactions"]!.AsObject().Count != 0)
                    throw new Exception("Old encrypted data survived reset");
                await sync.StopAsync();
                AccountData.Select(uid);
                if (Directory.Exists(folder) || !File.Exists(Path.Combine(otherAccount, "fixture.txt"))) throw new Exception("Reset folder scope");
                sync = Start();
                if (!await sync.RefreshAsync() || sync.ReopenAfterReset) throw new Exception("Reset should apply only once per device");
                PersonalFinances.Instance.SaveName("After reset");
                if (!await sync.RefreshAsync()) throw new Exception("Fresh account cannot save: " + sync.Status);
                await sync.StopAsync();
                FileSystem.AppDataDirectory = secondDirectory;
                AccountData.Select(uid);
                // This device still has the previous vault and an edit made while offline.
                PersonalFinances.Instance.SaveName("Stale offline edit");
                sync = Start();
                if (!await sync.RefreshAsync() || !sync.ReopenAfterReset) throw new Exception("Returning device merged stale data");
                await sync.StopAsync();
                AccountData.Select(uid);
                sync = Start();
                if (!await sync.RefreshAsync() || sync.ReopenAfterReset || !auth.IsSignedIn ||
                    PersonalFinances.Instance.Profile.DisplayName != "After reset" ||
                    ReceiptProductMemory.Current.Suggest("Test shop","M1lk") == "Test milk")
                    throw new Exception("Returning device failed to restore only post-reset records");
                Console.WriteLine("Verified signed-in reset, receipt cleanup, second-device offline edits, account isolation and post-reset sync.");
            }
            finally { FileSystem.AppDataDirectory = originalDirectory; }
            foreach (var version in new[] { "v1", "v2" })
            {
                var legacyUid = "tree-" + version + "-" + Guid.NewGuid().ToString("N");
                var legacyToken = Token(legacyUid);
                var legacyPath = "/users/" + legacyUid + "/goblin-vault";
                var legacyRoot = JsonNode.Parse("""{"v1":{"importedNotes":"preserve this fixture","financeProfile":{"DisplayName":"Fixture","Categories":[{"Id":"af07b935-fba7-4184-a83f-f67f1e28f88e","Name":"Food","IsActive":true,"SortOrder":1,"CreatedAt":"2025-02-01T12:00:00+00:00","UpdatedAt":"2025-02-01T12:00:00+00:00","LegacyColor":"gold"}]}}}""")!.AsObject();
                var legacyCode = VaultEncryption.NewCode();
                var legacyKey = VaultEncryption.ReadCode(legacyCode, 32);
                await Seed(legacyPath, version == "v1" ? legacyRoot.ToJsonString() : new JsonObject {
                    ["v2"] = VaultEncryption.Seal(Encoding.UTF8.GetBytes(legacyRoot.ToJsonString()), legacyKey, legacyUid, "account")
                }.ToJsonString());
                await sync.StopAsync();
                FileSystem.AppDataDirectory = secondDirectory;
                AccountData.Select(legacyUid);
                using var login = new HttpClient(new Loopback(local, legacyUid, legacyToken));
                var legacyAuth = new FirebaseAuthService(FirebaseRealtimeDatabaseSettings.Instance, login);
                legacyAuth.ConfigureApiKey("test-client");
                if (!await legacyAuth.SignInEmailAsync("test@example.invalid", "test-only", false)) throw new Exception("Fixture login failed");
                sync = new AccountSync(new HttpClient(new Loopback(local, legacyUid, legacyToken)), legacyAuth);
                var ok = version == "v1" ? await sync.EnrollAsync(legacyCode) : await sync.UnlockAsync(legacyCode);
                var final = JsonNode.Parse(await admin.GetStringAsync(legacyPath + ".json" + ns))!.AsObject();
                if (!ok || final.Count != 1 || final["v4"] is not JsonObject value ||
                    (string?)new TreeVault(legacyKey, legacyUid).ReadFull(value)["v1"]!["importedNotes"] != "preserve this fixture")
                    throw new Exception(version + " direct migration failed: " + sync.Status);
                var imported = PersonalFinances.Instance.Profile.Categories.Single(c => c.Name == "Food");
                PersonalFinances.Instance.SaveCategory(imported.Id, "Food shopping");
                if (!await sync.RefreshAsync()) throw new Exception("Sparse migrated profile edit failed: " + sync.Status);
                var editedWire = JsonNode.Parse(await admin.GetStringAsync(legacyPath + "/v4.json" + ns))!.AsObject();
                var editedProfile = new TreeVault(legacyKey, legacyUid).ReadFull(editedWire)["v1"]!["financeProfile"]!;
                if ((string?)editedProfile["Categories"]![0]!["LegacyColor"] != "gold"
                    || (string?)editedProfile["Categories"]![0]!["Name"] != "Food shopping" || editedProfile.AsObject().ContainsKey("Shops"))
                    throw new Exception("Category rename discarded legacy values or inserted unrelated defaults");
                Console.WriteLine("Verified direct " + version + " to v4 conversion and editing a sparse legacy profile.");
            }
        }
        finally
        {
            await sync.StopAsync();
            FileSystem.AppDataDirectory = originalDirectory;
            AccountData.Select("");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    internal static string Token(string uid)
    {
        static string Part(object data) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(data)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Part(new { alg = "none", typ = "JWT" }) + "." + Part(new { sub = uid, user_id = uid, aud = Project,
            iss = "https://securetoken.google.com/" + Project, iat = now, auth_time = now, exp = now + 3600,
            email_verified = true, firebase = new { sign_in_provider = "password", sign_in_second_factor = "totp" } }) + ".";
    }

    internal class Loopback(Uri local, string uid, string token, bool failBackupReadback = false, List<string>? requests = null) : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false })
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host == "identitytoolkit.googleapis.com")
            {
                var session = new { localId = uid, email = "test@example.invalid", idToken = token, refreshToken = "test-refresh", expiresIn = "3600" };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(session)) };
            }
            var source = request.RequestUri;
            if (requests is not null) lock (requests) requests.Add(source.AbsolutePath);
            if (failBackupReadback && source.AbsolutePath.StartsWith("/vaultKeyBackups/") && request.Method == HttpMethod.Get &&
                !request.Headers.Contains("X-Firebase-ETag")) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            request.RequestUri = new Uri(local, source.PathAndQuery + "&ns=" + Project + "-default-rtdb");
            var response = await base.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) Console.WriteLine($"Emulator {request.Method} {source.AbsolutePath} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");
            return response;
        }
    }
}
