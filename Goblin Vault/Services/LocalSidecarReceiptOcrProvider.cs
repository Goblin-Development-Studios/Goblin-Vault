using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public sealed class LocalSidecarReceiptOcrProvider : IReceiptOcrProvider
{
    public static IReceiptOcrProvider Instance { get; } = new LocalSidecarReceiptOcrProvider();

    public string ProviderName => "Local sidecar text";
    public string Status => "Looks for .txt OCR text next to the stored receipt attachment.";

    public async Task<ReceiptOcrExtractionResult> ExtractTextAsync(Receipt receipt)
    {
        if (receipt is null)
        {
            return Failed("No receipt was selected.");
        }

        if (string.IsNullOrWhiteSpace(receipt.ImagePath))
        {
            return Failed("Save or import an attachment before extracting OCR text.");
        }

        if (!File.Exists(receipt.ImagePath))
        {
            return Failed("The stored receipt attachment is missing.");
        }

        var candidatePaths = BuildCandidatePaths(receipt.ImagePath).ToArray();
        var sidecarPath = candidatePaths.FirstOrDefault(File.Exists);

        if (sidecarPath is null)
        {
            return Failed($"No OCR sidecar found. Expected one of: {string.Join(", ", candidatePaths.Select(Path.GetFileName))}");
        }

        try
        {
            var text = await File.ReadAllTextAsync(sidecarPath);

            if (string.IsNullOrWhiteSpace(text))
            {
                return Failed($"{Path.GetFileName(sidecarPath)} is empty.");
            }

            return new ReceiptOcrExtractionResult
            {
                Succeeded = true,
                ProviderName = ProviderName,
                ExtractedText = text.Trim(),
                Message = $"Extracted OCR text from {Path.GetFileName(sidecarPath)}.",
                SourceRef = sidecarPath,
                Confidence = 0.85m
            };
        }
        catch (Exception ex)
        {
            return Failed($"Could not read OCR sidecar: {ex.Message}");
        }
    }

    private static IEnumerable<string> BuildCandidatePaths(string attachmentPath)
    {
        var directory = Path.GetDirectoryName(attachmentPath);
        var fileName = Path.GetFileName(attachmentPath);
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(attachmentPath);

        if (string.IsNullOrWhiteSpace(directory))
        {
            yield break;
        }

        if (Path.GetExtension(attachmentPath).Equals(".txt", StringComparison.OrdinalIgnoreCase))
        {
            yield return attachmentPath;
        }

        yield return Path.Combine(directory, $"{fileName}.txt");
        yield return Path.Combine(directory, $"{fileNameWithoutExtension}.txt");
        yield return Path.Combine(directory, $"{fileNameWithoutExtension}.ocr.txt");
    }

    private ReceiptOcrExtractionResult Failed(string message)
    {
        return new ReceiptOcrExtractionResult
        {
            Succeeded = false,
            ProviderName = ProviderName,
            Message = message
        };
    }
}
