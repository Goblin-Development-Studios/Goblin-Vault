using Goblin_Vault.Data;

namespace Goblin_Vault.Models;

public sealed class MonthlyBudgetPlan
{
    public decimal MonthlyIncomeChf { get; init; }
    public decimal FixedCostsChf { get; init; }
    public decimal SavingsAllocationChf { get; init; }
    public decimal VariableSpendBudgetChf { get; init; }
    public bool IsConfigured { get; init; }

    public decimal EffectiveVariableBudgetChf
    {
        get
        {
            if (!IsConfigured)
            {
                return WorkbookBaseline.MonthlySpendBaselineChf;
            }

            if (VariableSpendBudgetChf > 0)
            {
                return VariableSpendBudgetChf;
            }

            return MonthlyIncomeChf - FixedCostsChf - SavingsAllocationChf;
        }
    }

    public string EffectiveVariableBudgetDisplay => $"CHF {EffectiveVariableBudgetChf:N2}";

    public string PlanSource
    {
        get
        {
            if (!IsConfigured)
            {
                return "Workbook baseline seed";
            }

            return VariableSpendBudgetChf > 0
                ? "Manual variable budget"
                : "Income minus fixed costs and savings";
        }
    }
}
