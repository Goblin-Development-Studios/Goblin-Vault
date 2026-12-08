using System.Diagnostics;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;
using Goblin_Vault.Services;

public static class LedgerPerformanceCheck
{
    public static string Run(string testDirectory)
    {
        var originalDirectory = FileSystem.AppDataDirectory;
        var originalUser = AccountData.UserId;
        try
        {
            FileSystem.AppDataDirectory = testDirectory;
            AccountData.Select("benchmark-" + Guid.NewGuid().ToString("N"));
            var repository = new JsonTransactionRepository();
            var first = new DateOnly(2024, 1, 1);
            var purchases = Enumerable.Range(0, 10_000).Select(i => new Transaction {
                Date = first.AddDays(i % 730), Merchant = "Test shop", Description = "Synthetic purchase",
                AmountChf = 1, ReviewStatus = ReviewStatus.Approved
            }).ToArray();
            repository.SaveTransactions(purchases);
            var edited = purchases[0];
            purchases[0] = new Transaction { Id = edited.Id, Date = edited.Date, Merchant = edited.Merchant,
                Description = edited.Description, AmountChf = 2, ReviewStatus = ReviewStatus.Approved };
            var clock = Stopwatch.StartNew();
            repository.SaveTransactions(purchases);
            if (repository.LastError.Length > 0) throw new IOException(repository.LastError);
            var saveMs = clock.ElapsedMilliseconds;
            clock.Restart();
            var loaded = repository.LoadTransactions([]) ?? throw new IOException(repository.LastError);
            var readMs = clock.ElapsedMilliseconds;
            clock.Restart();
            var profile = new FinanceProfile { MainAccount = new("Synthetic", 10000, first) };
            var lines = AccountActivity.Lines(profile, null, first.AddDays(730), loaded, new(), []);
            if (lines.Count != 10_001 || lines[^1].Balance != -1m || loaded.Single(r => r.Id == edited.Id).AmountChf != 2)
                throw new InvalidDataException("The edited expense failed to reconcile after reloading.");
            return $"10,000 synthetic purchases: edit and save {saveMs} ms, reopen {readMs} ms, statement {clock.ElapsedMilliseconds} ms";
        }
        finally
        {
            FileSystem.AppDataDirectory = originalDirectory;
            AccountData.Select(originalUser);
        }
    }
}
