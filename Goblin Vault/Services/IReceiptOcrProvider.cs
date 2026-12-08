using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface IReceiptOcrProvider
{
    string ProviderName { get; }
    string Status { get; }

    Task<ReceiptOcrExtractionResult> ExtractTextAsync(Receipt receipt);
}
