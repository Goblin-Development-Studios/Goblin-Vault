using Goblin_Vault.Models;

// The linked payment service only needs this narrow storage/workspace boundary.
// The actual calculations and JSON serialization are the production implementations.
internal static class FileSystem
{
    public static string AppDataDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "goblin-vault-finance-checks");
}

namespace Goblin_Vault.Services
{
    internal sealed class FakeProfileRemote : IProfileRemote
    {
        public FinanceProfile? Profile { get; set; }
        public int Version { get; set; }
        public bool Offline { get; set; }
        public bool Race { get; set; }
        public Task<RemoteProfile> ReadAsync()
        {
            if (Offline) throw new IOException("Offline");
            return Task.FromResult(new RemoteProfile(Profile, Version.ToString()));
        }
        public Task<string> WriteAsync(FinanceProfile profile, string expectedETag)
        {
            if (Race) Version++;
            if (Offline || expectedETag != Version.ToString()) throw new IOException("Conditional write rejected");
            Profile = profile; Version++; return Task.FromResult(Version.ToString());
        }
    }
    public interface IFinanceWorkspaceService
    {
        IReadOnlyList<Transaction> Transactions { get; }
        IReadOnlyList<Category> Categories { get; }
        int AddImportedTransactions(IEnumerable<Transaction> rows);
    }
    internal sealed class FakeWorkspace : IFinanceWorkspaceService
    {
        public List<Transaction> Rows { get; } = [];
        public IReadOnlyList<Transaction> Transactions => Rows;
        public IReadOnlyList<Category> Categories { get; } = [new Category { Name = "Sonstiges" }];
        public int AddImportedTransactions(IEnumerable<Transaction> rows) { var batch = rows.ToArray(); Rows.AddRange(batch); return batch.Length; }
    }
}
