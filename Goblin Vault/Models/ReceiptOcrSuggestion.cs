namespace Goblin_Vault.Models;

public sealed record ReceiptProductSuggestion
{
    public string ProductName { get; init; } = "";
    public decimal? AmountChf { get; init; }
    public IReadOnlyList<int> SourceRows { get; init; } = [];
    public string SourceText { get; init; } = "";
}

public sealed class ReceiptOcrSuggestion
{
    public string Merchant { get; init; } = string.Empty;
    public DateOnly? Date { get; init; }
    public decimal? AmountChf { get; init; }
    public bool HasRounding { get; init; }
    public decimal RoundingChf { get; init; }
    public OrderFees Fees { get; init; }
    public bool HasFeeLines { get; init; }
    public decimal Confidence { get; init; }
    public string Summary { get; init; } = string.Empty;
    public IReadOnlyList<string> Signals { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ReceiptProductSuggestion> Items { get; init; } = Array.Empty<ReceiptProductSuggestion>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    internal ReceiptProductSuggestion? SummaryCandidate { get; init; }
    public bool ItemsMatchTotal => AmountChf.HasValue && Items.Count > 0 && Items.All(i => i.AmountChf.HasValue)
        && Items.Sum(i => i.AmountChf!.Value) + RoundingChf + Fees.Total == AmountChf.Value;

    public bool HasMerchant => !string.IsNullOrWhiteSpace(Merchant);
    public bool HasDate => Date.HasValue;
    public bool HasAmount => AmountChf.HasValue;
    public string MerchantDisplay => HasMerchant ? Merchant : "Merchant pending";
    public string DateDisplay => Date?.ToString("yyyy-MM-dd") ?? "Date pending";
    public string AmountDisplay => AmountChf.HasValue ? $"CHF {AmountChf.Value:N2}" : "Amount pending";
    public string ConfidenceDisplay => Confidence.ToString("0.00");
    public string SignalDisplay => Signals.Count == 0 ? "No parser signals" : string.Join(" | ", Signals);
}
