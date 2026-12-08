namespace Goblin_Vault.Models;

public sealed class Account
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = string.Empty;
    public string Currency { get; init; } = "CHF";
    public bool IsActive { get; init; } = true;
}
