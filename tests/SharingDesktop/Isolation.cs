#if !DEBUG || !WINDOWS || !SHARING_DESKTOP_TEST
#error This file is only for the isolated desktop sharing fixture.
#endif
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Goblin_Vault.Services;

namespace Goblin_Vault
{
    // These adapters take precedence over the MAUI storage imports in this build only.
    internal static class FileSystem
    {
        public static string AppDataDirectory => DesktopPair.Folder;
        public static string CacheDirectory => DesktopPair.Folder;
    }

    internal static class Preferences
    {
        private static readonly ConcurrentDictionary<string,object> Data = new();
        public static T Get<T>(string key,T fallback) => Data.TryGetValue(key,out var v) && v is T item ? item : fallback;
        public static void Set<T>(string key,T value) => Data[key] = value!;
        public static bool ContainsKey(string key) => Data.ContainsKey(key);
        public static bool Remove(string key) => Data.TryRemove(key,out _);
    }

    internal sealed class SecureStorage
    {
        public static readonly SecureStorage Default = new();
        private readonly ConcurrentDictionary<string,string> secrets = new();
        public Task<string?> GetAsync(string key) => Task.FromResult(secrets.GetValueOrDefault(key));
        public Task SetAsync(string key,string value) { secrets[key] = value; return Task.CompletedTask; }
        public bool Remove(string key) => secrets.TryRemove(key,out _);
    }

    internal static class DesktopPair
    {
        internal static string Env(string name) => Environment.GetEnvironmentVariable("GV_PAIR_" + name)
            ?? throw new InvalidOperationException("Start both desktop users with the test launcher.");
        internal static readonly string Name = Env("USER") switch {
            "Alice" => "Alice", "Bob" => "Bob", _ => throw new InvalidDataException()
        };
        internal static readonly string Folder = Directory.CreateDirectory(Path.Combine(Env("RUN"),Name)).FullName;
        internal static readonly string Endpoint = "http://127.0.0.1:" + ushort.Parse(Env("PORT")) + "/";
        internal static bool Offline;
        internal static int FetchCount;
        internal sealed class Transport : DelegatingHandler
        {
            public Transport() : base(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                if (Offline) throw new HttpRequestException("Test connection offline");
                if (request.Content != null)
                {
                    using var json = System.Text.Json.JsonDocument.Parse(await request.Content.ReadAsByteArrayAsync(token));
                    if (json.RootElement.TryGetProperty("op",out var op) && op.GetString() == "fetch")
                        Interlocked.Increment(ref FetchCount);
                }
                return await base.SendAsync(request,token);
            }
        }
        private static readonly CngKey TestKey = CngKey.Create(CngAlgorithm.ECDsaP256);
        internal static CngKey OpenEphemeralKey()
        {
            using var handle = TestKey.Handle;
            return CngKey.Open(handle,CngKeyHandleOpenOptions.EphemeralKey);
        }
        internal static string Result(string name,string? person = null) =>
            Path.Combine(Env("RUN"),(person ?? Name) + "." + name);
        internal static void Record(string marker,string value = "ok")
        {
            var path = Result(marker);
            File.WriteAllText(path + ".tmp",value);
            File.Move(path + ".tmp",path,true);
        }
    }
}

namespace Goblin_Vault.Services
{
    public sealed partial class FirebaseAuthService
    {
        internal void UseSyntheticSession()
        {
            _restored = true;
            _session = new(DesktopPair.Name + "@example.invalid",DesktopPair.Env("UID"),
                DesktopPair.Env("TOKEN"),"",DateTimeOffset.MaxValue);
        }
    }

    public sealed partial class AccountSync
    {
        private sealed class Offline : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
                => throw new InvalidOperationException("Private sync is disabled in the desktop fixture.");
        }

        internal static async Task<AccountSync> LocalVault()
        {
            var sync = new AccountSync(new HttpClient(new Offline()));
            sync._profile.Changed -= sync.LocalChanged;
            sync._receiptNames.Changed -= sync.LocalChanged;
            PaymentPlanService.Instance.Changed -= sync.LocalChanged;
            RecurringExpenseStore.Current.Changed -= sync.LocalChanged;
            FinanceWorkspaceService.Instance.TransactionsChanged -= sync.LocalChanged;
            SavingsGoalService.Instance.GoalsChanged -= sync.LocalChanged;
            await sync.StoreVaultKey(RandomNumberGenerator.GetBytes(32),true);
            sync.Access = VaultAccess.Ready;
            sync.Status = "Local sharing test · " + DesktopPair.Name;
            return sync;
        }

        internal void SaveLocalBaseline()
        {
            if (HasPendingChanges) { WriteFile(StatePath,ReadLocal()); ContentRevision++; }
        }
    }
}
