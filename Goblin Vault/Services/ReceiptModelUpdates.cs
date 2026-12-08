using System.Diagnostics;

namespace Goblin_Vault.Services;

internal sealed class ReceiptModelUpdates
{
    internal const string Url = "https://goblin-vault-receipts.web.app/" + ReceiptLineModel.FileName;
    private readonly string cacheFile;
    private readonly string lastCheckFile;
    private readonly HttpClient client;
    private readonly SemaphoreSlim gate = new(1);
    private DateTime retryAfter;
    private volatile ReceiptLineModel current;
    internal ReceiptLineModel Current => current;

    internal ReceiptModelUpdates(string directory, HttpClient client)
    {
        this.client = client;
        cacheFile = Path.Combine(directory, ReceiptLineModel.FileName);
        lastCheckFile = cacheFile + ".checked";
        current = ReceiptLineModel.Bundled;
        try
        {
            var file = new FileInfo(cacheFile);
            if (file.Exists && file.Length <= ReceiptLineModel.MaxBytes)
            {
                var saved = ReceiptLineModel.Read(File.ReadAllBytes(cacheFile));
                if (saved.Revision > current.Revision) current = saved;
            }
            if (File.Exists(lastCheckFile))
                retryAfter = File.GetLastWriteTimeUtc(lastCheckFile).AddDays(1);
        }
        catch (Exception ex) when (Recoverable(ex)) { Debug.WriteLine(ex.Message); }
    }

    internal async Task RefreshAsync()
    {
        if (!await gate.WaitAsync(0).ConfigureAwait(false)) return;
        try
        {
            var now = DateTime.UtcNow;
            if (retryAfter > now && retryAfter <= now.AddDays(1)) return;
            retryAfter = now.AddHours(1);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var response = await client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > ReceiptLineModel.MaxBytes) return;
            using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var bytes = new byte[ReceiptLineModel.MaxBytes + 1];
            int count = await source.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken: timeout.Token).ConfigureAwait(false);
            var candidate = ReceiptLineModel.Read(bytes.AsMemory(0, count));
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            if (candidate.Revision > current.Revision)
            {
                var temp = cacheFile + ".tmp";
                await File.WriteAllBytesAsync(temp, bytes.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                File.Move(temp, cacheFile, overwrite: true);
                current = candidate;
            }
            File.WriteAllBytes(lastCheckFile, []);
            retryAfter = now.AddDays(1);
        }
        catch (Exception ex) when (Recoverable(ex)) { Debug.WriteLine(ex.Message); }
        finally { gate.Release(); }
    }

    private static bool Recoverable(Exception ex) => ex is IOException or UnauthorizedAccessException or
        HttpRequestException or OperationCanceledException or InvalidDataException or System.Text.Json.JsonException or
        KeyNotFoundException or InvalidOperationException or FormatException or OverflowException;
}
