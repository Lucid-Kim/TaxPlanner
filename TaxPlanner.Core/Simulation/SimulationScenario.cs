using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Simulation;

public sealed class SimulationScenario : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public string Title { get; set; } = string.Empty;
    public string? AssumptionsJson { get; set; }
}
