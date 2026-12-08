using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public interface IReceiptOcrParserService
{
    ReceiptOcrSuggestion BuildSuggestion(string ocrText, string fileName);
}
