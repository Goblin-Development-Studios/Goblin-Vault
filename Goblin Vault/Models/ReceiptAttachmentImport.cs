namespace Goblin_Vault.Models;

public sealed class ReceiptAttachmentImport
{
    public string OriginalFileName { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string StoredPath { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public string SourceRef { get; init; } = string.Empty;
}
