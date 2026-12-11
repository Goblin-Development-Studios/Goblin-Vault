#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
#endif
#if ANDROID
using Android.Runtime;
#endif

using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

public static class DeviceReceiptOcr
{
    public static async Task<string> ReadAsync(string path)
    {
#if ANDROID
        using var image = Xamarin.Google.MLKit.Vision.Common.InputImage.FromFilePath(
            Android.App.Application.Context, Android.Net.Uri.FromFile(new Java.IO.File(path))!);
        using var recognizer = Xamarin.Google.MLKit.Vision.Text.TextRecognition.GetClient(
            Xamarin.Google.MLKit.Vision.Text.Latin.TextRecognizerOptions.DefaultOptions);
        using var completion = new RecognitionCompletion();
        using var request = recognizer.Process(image);
        request.AddOnCompleteListener(completion);
        try
        {
            var original = string.Join("\n", (await completion.Result.Task).Select(b => b.Text));
            var parsed = ReceiptOcrParserService.Instance.BuildSuggestion(original, "");
            if (parsed.ItemsMatchTotal && parsed.Warnings.Count == 0) return original;
            // A screenshot can have white text on dark grey. Only retry a
            // failed read and bound the decoded bitmap even for large photos.
            using var inverted = await Task.Run(() => DarkReceipt(path));
            if (inverted == null) return original;
            var alternate = string.Join("\n", (await ReadFrameAsync(inverted, recognizer)).Select(b => b.Text));
            var retry = ReceiptOcrParserService.Instance.BuildSuggestion(alternate, "");
            return retry.ItemsMatchTotal && (!parsed.ItemsMatchTotal || retry.Warnings.Count < parsed.Warnings.Count)
                ? alternate : original;
        }
        finally { recognizer.Close(); }
#elif WINDOWS
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
            ?? Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
        if (engine is null) throw new InvalidOperationException(L.T("Install a Windows OCR language pack, or enter the receipt details manually."));
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenAsync(Windows.Storage.FileAccessMode.Read);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        var limit = Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        var ratio = Math.Min(1d, (double)limit / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        async Task<SoftwareBitmap> Decode(double stretch, BitmapBounds? bounds = null, double scale = 1)
        {
            var transform = new BitmapTransform {
                ScaledWidth = Math.Max(1, (uint)Math.Min(limit, decoder.PixelWidth * ratio * stretch * scale)),
                ScaledHeight = Math.Max(1, (uint)Math.Min(limit, decoder.PixelHeight * ratio * scale))
            };
            if (bounds.HasValue) transform.Bounds = bounds.Value;
            return await decoder.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        }

        string best = "";
        double bestScore = double.MinValue;
        BitmapBounds? table = null;
        string originalRows = "";
        string? merchantHeader = null;
        async Task Evaluate(SoftwareBitmap bitmap, bool findTable = false, bool cropped = false)
        {
            var result = await engine.RecognizeAsync(bitmap);
            var words = result.Lines.SelectMany(l => l.Words).Select(w => new ReceiptTextBox(w.Text, w.BoundingRect.X,
                w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height)).ToArray();
            if (findTable)
            {
                var header = words.FirstOrDefault(w => System.Text.RegularExpressions.Regex.IsMatch(w.Text, @"artikel|bezeich|descri", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                var footer = header is null ? null : words.FirstOrDefault(w => w.Top > header.Top + 2 * header.Height &&
                    System.Text.RegularExpressions.Regex.IsMatch(w.Text, @"^(?:total|visa|kreditkart)", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                if (header is not null && footer is not null)
                {
                    var region = words.Where(w => w.Top > header.Top - 55 && w.Top < footer.Top + footer.Height + 30).ToArray();
                    var x = (uint)Math.Max(0, region.Min(w => w.Left) - 50);
                    var y = (uint)Math.Max(0, header.Top - 70);
                    table = new BitmapBounds { X = x, Y = y,
                        Width = (uint)Math.Min(bitmap.PixelWidth - x, region.Max(w => w.Left + w.Width) + 50 - x),
                        Height = (uint)Math.Min(bitmap.PixelHeight - y, footer.Top + footer.Height + 45 - y) };
                }
            }
            // Thermal printers often skew the name and price columns across a row.
            foreach (var angle in new[] { 0, result.TextAngle ?? 0, -2, 2, -4, 4, -6, 6 }.Distinct())
            {
                var rows = ReceiptTextLayout.ReadRows(words, angle);
                merchantHeader ??= ReceiptOcrParserService.KnownMerchant(rows.Split('\n'));
                if (originalRows.Length > 0)
                {
                    var recovered = ReceiptLineParser.WithDiscountEvidence(originalRows, rows);
                    if (recovered is not null) { best = recovered; bestScore = 2000; return; }
                }
                if (cropped) continue;
                var draft = ReceiptOcrParserService.Instance.BuildSuggestion(rows, "");
                var missing = draft.Items.Count(i => !i.AmountChf.HasValue);
                // Keep an identifiable, unpriced line for review when a different
                // angle simply drops it and leaves part of the printed total unexplained.
                var incompleteLine = missing == 1 && draft.Items.Count > 1 &&
                    draft.Items.Sum(i => i.AmountChf ?? 0) + draft.RoundingChf + draft.Fees.Total < draft.AmountChf;
                var score = (draft.ItemsMatchTotal ? 1000 : 0) + (draft.AmountChf.HasValue ? 40 : 0)
                    + Math.Min(30, draft.Items.Count - missing) - 3 * missing + (incompleteLine ? 8 : 0)
                    - 2 * draft.Warnings.Count + (draft.Date.HasValue ? 1 : 0);
                if (score > bestScore) { best = rows; bestScore = score; }
            }
        }
        using var original = await Decode(1);
        if (DarkBackground(original))
        {
            var scale = Math.Clamp(Math.Ceiling(1600d / original.PixelWidth), 1, Math.Min(3, (double)limit / Math.Max(original.PixelHeight, original.PixelWidth)));
            using var scaled = await Decode(1, scale: scale);
            using var light = Inverted(scaled);
            await Evaluate(light);
        }
        if (bestScore < 1000) await Evaluate(original, findTable: true);
        originalRows = best;
        if (bestScore < 1000)
        {
            using var clearOriginal = await Task.Run(() => EnhancePaper(original));
            await Evaluate(clearOriginal);
        }
        if (bestScore < 1000)
        {
            using var wide = await Decode(1.55);
            using var clean = await Task.Run(() => EnhancePaper(wide));
            await Evaluate(clean);
            if (bestScore < 1000) await Evaluate(wide);
            if (bestScore < 1000 && table is { } region && original.PixelWidth <= decoder.PixelWidth && original.PixelHeight <= decoder.PixelHeight)
            {
                using var crop = await Decode(1, region);
                using var cleanTable = await Task.Run(() => EnhancePaper(crop));
                await Evaluate(cleanTable, cropped: true);
            }
        }
        return merchantHeader is not null && ReceiptOcrParserService.KnownMerchant(best.Split('\n')) is null
            ? merchantHeader + "\n" + best : best;
#else
        await Task.CompletedTask;
        throw new PlatformNotSupportedException(L.T("Automatic receipt reading is available on Android and Windows. Enter the details below."));
#endif
    }

#if WINDOWS
    private static bool DarkBackground(SoftwareBitmap source)
    {
        using var gray = SoftwareBitmap.Convert(source, BitmapPixelFormat.Gray8);
        var pixels = new byte[gray.PixelWidth * gray.PixelHeight];
        gray.CopyToBuffer(pixels.AsBuffer());
        var dark = 0;
        for (int i = 0; i < pixels.Length; i += 97)
            if (pixels[i] < 85) dark++;
        return dark * 97 > pixels.Length * .65;
    }

    private static SoftwareBitmap Inverted(SoftwareBitmap source)
    {
        using var gray = SoftwareBitmap.Convert(source, BitmapPixelFormat.Gray8);
        var pixels = new byte[gray.PixelWidth * gray.PixelHeight];
        gray.CopyToBuffer(pixels.AsBuffer());
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)Math.Clamp(300 - pixels[i] * 1.25, 0, 255);
        return SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Gray8, gray.PixelWidth, gray.PixelHeight);
    }

    // Remove local paper shadows before OCR on faint, narrow thermal print.
    private static SoftwareBitmap EnhancePaper(SoftwareBitmap source)
    {
        using var gray = SoftwareBitmap.Convert(source, BitmapPixelFormat.Gray8);
        int width = gray.PixelWidth, height = gray.PixelHeight;
        byte[] pixels = new byte[width * height], output = new byte[pixels.Length];
        gray.CopyToBuffer(pixels.AsBuffer());
        var columns = new int[width];
        int radius = Math.Clamp(width / 48, 12, 48);
        for (int y = 0; y < Math.Min(radius, height); y++)
            for (int x = 0; x < width; x++) columns[x] += pixels[y * width + x];
        for (int y = 0; y < height; y++)
        {
            var rows = Math.Min(height - 1, y + radius) - Math.Max(0, y - radius) + 1;
            for (int x = 0; x < width; x++)
            {
                if (y + radius < height) columns[x] += pixels[(y + radius) * width + x];
                if (y > radius) columns[x] -= pixels[(y - radius - 1) * width + x];
            }
            var sum = 0;
            for (int x = 0; x < Math.Min(width, radius); x++) sum += columns[x];
            for (int x = 0; x < width; x++)
            {
                if (x + radius < width) sum += columns[x + radius];
                if (x > radius) sum -= columns[x - radius - 1];
                var count = rows * (Math.Min(width - 1, x + radius) - Math.Max(0, x - radius) + 1);
                output[y * width + x] = (byte)Math.Clamp(243 + 5 * (pixels[y * width + x] - sum / count), 0, 255);
            }
        }
        // Estimate the common baseline slope from thin ink strokes. A level row
        // produces sharp peaks in the horizontal projection of the page.
        var bestSlope = 0d; var bestEnergy = 0d;
        for (var halfDegree = -16; halfDegree <= 16; halfDegree++)
        {
            var slope = Math.Tan(halfDegree * Math.PI / 360);
            var bins = new int[height + width];
            for (var x = width / 6; x < width * 5 / 6; x += 3)
            {
                int offset = width / 2 - (int)Math.Round((x - width / 2) * slope);
                for (var y = height / 8; y < height * 7 / 8; y++)
                    if (output[y * width + x] < 115) bins[y + offset]++;
            }
            double energy = 0;
            for (var i = 4; i < bins.Length; i++) energy += Math.Pow(bins[i] - bins[i - 4], 2);
            if (energy > bestEnergy) { bestEnergy = energy; bestSlope = slope; }
        }
        var level = new byte[output.Length]; Array.Fill(level, (byte)255);
        for (var x = 0; x < width; x++)
        {
            var shift = (int)Math.Round((x - width / 2) * bestSlope);
            for (var y = Math.Max(0, -shift); y < Math.Min(height, height - shift); y++)
                level[y * width + x] = output[(y + shift) * width + x];
        }
        return SoftwareBitmap.CreateCopyFromBuffer(level.AsBuffer(), BitmapPixelFormat.Gray8, width, height);
    }
#endif

#if ANDROID
    private static Android.Graphics.Bitmap? DarkReceipt(string path)
    {
        using var options = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
        Android.Graphics.BitmapFactory.DecodeFile(path, options)?.Dispose();
        options.InJustDecodeBounds = false;
        options.InSampleSize = 1;
        while (Math.Max(options.OutWidth, options.OutHeight) / options.InSampleSize > 2400)
            options.InSampleSize *= 2;
        using var source = Android.Graphics.BitmapFactory.DecodeFile(path, options);
        if (source == null) return null;
        int dark = 0;
        for (int i = 0; i < 10; i++)
        for (int j = 0; j < 10; j++)
        {
            var pixel = source.GetPixel((2*i + 1) * source.Width / 20, (2*j + 1) * source.Height / 20);
            if (((pixel >> 8) & 255) < 85) dark++;
        }
        if (dark < 65) return null;
        var bitmap = Android.Graphics.Bitmap.CreateBitmap(source.Width, source.Height, Android.Graphics.Bitmap.Config.Argb8888!);
        using var canvas = new Android.Graphics.Canvas(bitmap);
        using var paint = new Android.Graphics.Paint();
        using var filter = new Android.Graphics.ColorMatrixColorFilter(new float[] {
            -1.25f,0,0,0,300, 0,-1.25f,0,0,300, 0,0,-1.25f,0,300, 0,0,0,1,0 });
        paint.SetColorFilter(filter);
        canvas.DrawBitmap(source, 0f, 0f, paint);
        return bitmap;
    }

    internal static async Task<ReceiptTextBox[]> ReadFrameAsync(Android.Graphics.Bitmap frame, Xamarin.Google.MLKit.Vision.Text.ITextRecognizer recognizer)
    {
        using var image = Xamarin.Google.MLKit.Vision.Common.InputImage.FromBitmap(frame, 0);
        using var completion = new RecognitionCompletion();
        using var request = recognizer.Process(image);
        request.AddOnCompleteListener(completion);
        return await completion.Result.Task;
    }

    private sealed class RecognitionCompletion : Java.Lang.Object, Android.Gms.Tasks.IOnCompleteListener
    {
        public TaskCompletionSource<ReceiptTextBox[]> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnComplete(Android.Gms.Tasks.Task task)
        {
            try
            {
                if (task.IsSuccessful && task.Result is not null)
                {
                    using var text = task.Result.JavaCast<Xamarin.Google.MLKit.Vision.Text.Text>();
                    var words = new List<ReceiptTextBox>();
                    var angles = new List<double>();
                    foreach (var block in text!.TextBlocks)
                        foreach (var line in block.Lines)
                            foreach (var element in line.Elements)
                                if (element.BoundingBox is { } box)
                                {
                                    words.Add(new(element.Text, box.Left, box.Top, box.Width(), box.Height()));
                                    angles.Add(element.Angle);
                                }
                    angles.Sort();
                    if (words.Count == 0)
                    {
                        Result.TrySetResult(text.GetText().Split('\n', StringSplitOptions.RemoveEmptyEntries)
                            .Select(t => new ReceiptTextBox(t, 0, 0, 0, 0)).ToArray());
                        return;
                    }
                    var angle = angles[angles.Count / 2];
                    var lines = ReceiptTextLayout.ReadLayout(words, angle);
                    ReceiptOcrSuggestion Parse(ReceiptTextBox[] rows) => ReceiptOcrParserService.Instance.BuildSuggestion(string.Join("\n", rows.Select(r => r.Text)), "");
                    var first = Parse(lines);
                    if (!first.ItemsMatchTotal && (first.HasAmount || (first.Items.Count > 0 && lines.Any(l =>
                        l.Text.Contains("tot", StringComparison.OrdinalIgnoreCase) || l.Text.Contains("sum", StringComparison.OrdinalIgnoreCase)))))
                    {
                        foreach (var offset in new[] { -2, 2, -4, 4 })
                        {
                            var candidate = ReceiptTextLayout.ReadLayout(words, angle + offset);
                            var draft = Parse(candidate);
                            if ((!first.HasAmount || draft.AmountChf == first.AmountChf) && draft.ItemsMatchTotal && draft.Warnings.Count == 0)
                            { lines = candidate; break; }
                        }
                    }
                    Result.TrySetResult(lines);
                }
                else Result.TrySetException(new InvalidOperationException(task.Exception?.Message ?? L.T("Could not read the receipt.")));
            }
            catch (Exception ex) { Result.TrySetException(ex); }
        }
    }
#endif
}
