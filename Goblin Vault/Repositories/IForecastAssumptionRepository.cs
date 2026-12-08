using Goblin_Vault.Models;

namespace Goblin_Vault.Repositories;

public interface IForecastAssumptionRepository
{
    string StorePath { get; }
    string LastError { get; }
    bool StoreExists { get; }

    IReadOnlyList<ForecastAssumption> LoadAssumptions();
    void SaveAssumptions(IEnumerable<ForecastAssumption> assumptions);
}
