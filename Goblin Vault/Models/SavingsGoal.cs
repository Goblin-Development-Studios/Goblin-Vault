namespace Goblin_Vault.Models;

public sealed class SavingsGoal
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string GoalCode { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string GoalType { get; init; } = string.Empty;
    public decimal TargetChf { get; init; }
    public decimal? FundingBaselineChf { get; init; }
    public decimal? FundedChf { get; init; }
    public decimal? OpenChf { get; init; }
    public DateOnly? DueDate { get; init; }
    public SavingsGoalStatus Status { get; init; }
    public string? SourceRef { get; init; }
    public string? Notes { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;

    public double ProgressRatio
    {
        get
        {
            if (TargetChf <= 0 || FundedChf is null)
            {
                return 0d;
            }

            var ratio = FundedChf.Value / TargetChf;
            return (double)Math.Clamp(ratio, 0m, 1m);
        }
    }

    public string TargetDisplay => $"CHF {TargetChf:N2}";
    public string FundedDisplay => FundedChf.HasValue ? $"CHF {FundedChf.Value:N2}" : "Missing";
    public string OpenDisplay => OpenChf.HasValue ? $"CHF {OpenChf.Value:N2}" : "Missing";
    public string ProgressDisplay => $"{ProgressRatio:P0}";
    public string DueMonth => DueDate?.ToString("MMM yyyy") ?? "No due date";
    public string UpdatedDisplay => UpdatedAt.ToString("yyyy-MM-dd HH:mm");
    public string StatusDisplay => Status switch
    {
        SavingsGoalStatus.MissingOpenBalance => "Missing open balance",
        SavingsGoalStatus.InProgress => "In progress",
        SavingsGoalStatus.OpenPastDue => "Past due",
        SavingsGoalStatus.Funded => "Funded",
        SavingsGoalStatus.OverfundedReview => "Overfunded review",
        _ => Status.ToString()
    };
    public string ProgressDetail => $"{FundedDisplay} funded | {OpenDisplay} open";
}
