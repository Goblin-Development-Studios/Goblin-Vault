using Goblin_Vault.Models;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Services;

public sealed class ReceiptAttachmentStorageService : IReceiptAttachmentStorageService
{
    public static IReceiptAttachmentStorageService Instance => Goblin_Vault.Services.AccountData.Get<IReceiptAttachmentStorageService>(() => new ReceiptAttachmentStorageService());

    public ReceiptAttachmentStorageService()
    {
        AttachmentDirectory = Path.Combine(Goblin_Vault.Services.AccountData.DirectoryPath, "receipt-attachments");
    }

    public string AttachmentDirectory { get; }

    public async Task<ReceiptAttachmentImport?> CopyIntoAppStorageAsync(FileResult file, string sourceLabel)
    {
        if (file is null)
        {
            return null;
        }

        Directory.CreateDirectory(AttachmentDirectory);

        var originalFileName = string.IsNullOrWhiteSpace(file.FileName)
            ? "receipt"
            : file.FileName;
        var contentType = string.IsNullOrWhiteSpace(file.ContentType)
            ? InferContentType(originalFileName)
            : file.ContentType;
        var extension = Path.GetExtension(originalFileName);

        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = InferExtension(contentType);
        }

        var baseName = Path.GetFileNameWithoutExtension(originalFileName);
        var safeBaseName = SanitizeFileName(string.IsNullOrWhiteSpace(baseName) ? "receipt" : baseName);
        var storedFileName = $"{safeBaseName}-{DateTimeOffset.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}{extension}";
        var storedPath = Path.Combine(AttachmentDirectory, storedFileName);

        using var source = await file.OpenReadAsync();
        using var target = File.Create(storedPath);
        await source.CopyToAsync(target);

        return new ReceiptAttachmentImport
        {
            OriginalFileName = originalFileName,
            FileName = storedFileName,
            StoredPath = storedPath,
            ContentType = contentType,
            SourceRef = string.IsNullOrWhiteSpace(sourceLabel)
                ? originalFileName
                : $"{sourceLabel}: {originalFileName}"
        };
    }

    public bool TryDeleteStoredAttachment(string storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return false;
        }

        try
        {
            var root = Path.GetFullPath(AttachmentDirectory);
            var candidate = Path.GetFullPath(storedPath);
            var rootedPrefix = root.EndsWith(Path.DirectorySeparatorChar)
                ? root
                : root + Path.DirectorySeparatorChar;

            if (!candidate.StartsWith(rootedPrefix, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(candidate))
            {
                return false;
            }

            File.Delete(candidate);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string SanitizeFileName(string fileName)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        return string.Concat(fileName.Select(character =>
            invalidChars.Contains(character) ? '_' : character));
    }

    private static string InferContentType(string fileName)
    {
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".heic" => "image/heic",
            ".pdf" => "application/pdf",
            _ => string.Empty
        };
    }

    private static string InferExtension(string contentType)
    {
        return contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/heic" => ".heic",
            "application/pdf" => ".pdf",
            _ => ".bin"
        };
    }
}

