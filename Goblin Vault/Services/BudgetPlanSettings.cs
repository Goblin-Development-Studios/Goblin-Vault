using System.Globalization;
using Goblin_Vault.Models;
using Goblin_Vault.Repositories;
using Microsoft.Maui.Storage;

namespace Goblin_Vault.Services;

public sealed class BudgetPlanSettings
{
    private const string MonthlyIncomeKey = "budgetPlan.monthlyIncomeChf";
    private const string FixedCostsKey = "budgetPlan.fixedCostsChf";
    private const string SavingsAllocationKey = "budgetPlan.savingsAllocationChf";
    private const string VariableSpendBudgetKey = "budgetPlan.variableSpendBudgetChf";
    private const string IsConfiguredKey = "budgetPlan.isConfigured";

    private readonly FirebaseBudgetPlanRepository _cloudRepository;

    public static BudgetPlanSettings Instance { get; } = new(
        FirebaseBudgetPlanRepository.Instance);

    public BudgetPlanSettings()
        : this(FirebaseBudgetPlanRepository.Instance)
    {
    }

    public BudgetPlanSettings(FirebaseBudgetPlanRepository cloudRepository)
    {
        _cloudRepository = cloudRepository;
    }

    public event EventHandler? PlanChanged;
    public string SyncStatus { get; private set; } = "Budget plan is saved locally.";

    public MonthlyBudgetPlan CurrentPlan => new()
    {
        MonthlyIncomeChf = GetMoney(MonthlyIncomeKey),
        FixedCostsChf = GetMoney(FixedCostsKey),
        SavingsAllocationChf = GetMoney(SavingsAllocationKey),
        VariableSpendBudgetChf = GetMoney(VariableSpendBudgetKey),
        IsConfigured = Preferences.Get(IsConfiguredKey, false)
    };

    public void SavePlan(
        decimal monthlyIncomeChf,
        decimal fixedCostsChf,
        decimal savingsAllocationChf,
        decimal variableSpendBudgetChf)
    {
        SavePlan(
            new MonthlyBudgetPlan
            {
                MonthlyIncomeChf = monthlyIncomeChf,
                FixedCostsChf = fixedCostsChf,
                SavingsAllocationChf = savingsAllocationChf,
                VariableSpendBudgetChf = variableSpendBudgetChf,
                IsConfigured = true
            });
    }

    public bool PushPlanToCloud()
    {
        _cloudRepository.SavePlan(CurrentPlan);

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        SyncStatus = "Budget plan pushed to Firebase.";
        return true;
    }

    public bool PullPlanFromCloud()
    {
        var cloudPlan = _cloudRepository.LoadPlan();

        if (!string.IsNullOrWhiteSpace(_cloudRepository.LastError))
        {
            SyncStatus = _cloudRepository.LastError;
            return false;
        }

        if (cloudPlan is null)
        {
            SyncStatus = "Firebase has no budget plan yet.";
            return false;
        }

        SavePlan(cloudPlan);
        SyncStatus = "Budget plan pulled from Firebase.";
        return true;
    }

    private void SavePlan(MonthlyBudgetPlan plan)
    {
        var monthlyIncomeChf = plan.MonthlyIncomeChf;
        var fixedCostsChf = plan.FixedCostsChf;
        var savingsAllocationChf = plan.SavingsAllocationChf;
        var variableSpendBudgetChf = plan.VariableSpendBudgetChf;
        SetMoney(MonthlyIncomeKey, monthlyIncomeChf);
        SetMoney(FixedCostsKey, fixedCostsChf);
        SetMoney(SavingsAllocationKey, savingsAllocationChf);
        SetMoney(VariableSpendBudgetKey, variableSpendBudgetChf);
        Preferences.Set(IsConfiguredKey, plan.IsConfigured);
        SyncStatus = "Budget plan is saved locally.";
        PlanChanged?.Invoke(this, EventArgs.Empty);
    }

    private static decimal GetMoney(string key)
    {
        var value = Preferences.Get(key, "0");
        return decimal.TryParse(
            value,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var parsed)
                ? parsed
                : 0m;
    }

    private static void SetMoney(string key, decimal value)
    {
        Preferences.Set(key, value.ToString(CultureInfo.InvariantCulture));
    }
}
