using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Services;

public interface IReceiptAttachmentStorageService
{
    string AttachmentDirectory { get; }

    Task<ReceiptAttachmentImport?> CopyIntoAppStorageAsync(FileResult file, string sourceLabel);
    bool TryDeleteStoredAttachment(string storedPath);
}
