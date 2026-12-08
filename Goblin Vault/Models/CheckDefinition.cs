namespace Goblin_Vault.Models;

public sealed class CheckDefinition
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public CheckSeverity Severity { get; init; }
    public CheckBlockingLevel BlockingLevel { get; init; }
    public string FixHint { get; init; } = string.Empty;
    public bool IsActive { get; init; } = true;
}
