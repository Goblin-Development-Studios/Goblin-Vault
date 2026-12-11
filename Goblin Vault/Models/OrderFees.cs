using System.Text.Json.Serialization;

namespace Goblin_Vault.Models;

public readonly record struct OrderFees(decimal Service, decimal Delivery)
{
    [JsonIgnore]
    public decimal Total => Service + Delivery;
}
