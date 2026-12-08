namespace Goblin_Vault.Services;

public sealed class TransactionReviewNavigationState
{
    public static TransactionReviewNavigationState Instance { get; } = new();

    private Guid? _pendingTransactionId;

    public void RequestFocus(Guid transactionId)
    {
        _pendingTransactionId = transactionId;
    }

    public Guid? ConsumeFocus()
    {
        var transactionId = _pendingTransactionId;
        _pendingTransactionId = null;
        return transactionId;
    }
}
