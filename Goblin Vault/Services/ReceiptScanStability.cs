using Goblin_Vault.Models;

namespace Goblin_Vault.Services;

internal sealed class ReceiptScanStability
{
    private ReceiptOcrSuggestion? _previous;
    private int _frames;

    public int Observe(ReceiptOcrSuggestion frame)
    {
        if (!frame.ItemsMatchTotal || frame.Warnings.Count > 0) { _previous = null; return _frames = 0; }
        var same = _previous is { } last && last.AmountChf == frame.AmountChf && last.RoundingChf == frame.RoundingChf && last.Fees == frame.Fees
            && last.Items.Select(i => (i.ProductName, i.AmountChf)).SequenceEqual(frame.Items.Select(i => (i.ProductName, i.AmountChf)));
        _previous = frame;
        return _frames = same ? _frames + 1 : 1;
    }
}
