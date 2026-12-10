using System.Text.Json;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Simulation;

namespace TaxPlanner.App.Services;

public sealed record SimulationPerson(string Label, DependentDeductionInput Input, ChildCreditInput? Child);
public sealed record SimulationJob(Guid Id, string Label);
public sealed record SimulationBaseline(AnnualSettlementInput Income, string Label, string RuleVersions,
    IReadOnlyList<SimulationPerson> People, IReadOnlyList<SimulationJob> Jobs)
{
    public static string Versions(AnnualSettlementResult result)
    {
        var income = (result.Selected ?? result.Options.FirstOrDefault())?.Income;
        return $"기본 {income?.Tax.AppliedTaxRuleVersion ?? "—"} · 소득공제 {income?.AppliedDeductionRuleVersion ?? "—"} · 세액공제 {result.CreditRuleVersion ?? "—"}";
    }
}

public sealed record SavedScenario(SimulationScenario Record, SimulationBaseline? Baseline, SimulationInput? Input)
{
    public string Label => Baseline is null ? $"{Record.Title} · 이전 형식" : Record.Title;
}

public sealed class SimulationStore(ITaxDataRepository repository)
{
    private const int Schema = 1;
    private sealed record ScenarioDocument(int SimulationSchema, SimulationBaseline Baseline, SimulationInput Input);

    public async Task<IReadOnlyList<SavedScenario>> ListAsync(TaxYearScope scope, CancellationToken token = default) =>
        (await repository.ListAsync<SimulationScenario>(scope, token).ConfigureAwait(false))
            .OrderBy(item => item.Title, StringComparer.CurrentCulture).ThenBy(item => item.Id).Select(Read).ToArray();

    public async Task<SavedScenario> SaveAsync(TaxYearScope scope, Guid? scenarioId, string name,
        SimulationBaseline baseline, SimulationInput input, CancellationToken token = default)
    {
        var title = name.Trim();
        if (title.Length is < 1 or > 100 || baseline.Income.TaxYear != scope.TaxYear)
        {
            throw new TaxDataException("현재 귀속연도에서 1~100자의 이름으로 시나리오를 저장해 주세요.");
        }

        var saved = new SimulationScenario
        {
            Id = scenarioId ?? Guid.NewGuid(), UserId = scope.UserId, TaxYear = scope.TaxYear, Title = title,
            AssumptionsJson = JsonSerializer.Serialize(new ScenarioDocument(Schema, baseline, input)),
        };
        if (scenarioId is null)
        {
            await repository.AddAsync(scope, saved, token).ConfigureAwait(false);
        }
        else if (!await repository.UpdateAsync(scope, saved, token).ConfigureAwait(false))
        {
            throw new TaxDataException("저장할 시나리오를 현재 범위에서 찾을 수 없습니다.");
        }

        return new(saved, baseline, input);
    }

    public Task<bool> DeleteAsync(TaxYearScope scope, Guid id, CancellationToken token = default) =>
        repository.DeleteAsync<SimulationScenario>(scope, id, token);

    public static string BaselineKey(SimulationBaseline baseline) =>
        JsonSerializer.Serialize(baseline.Income);

    private static SavedScenario Read(SimulationScenario row)
    {
        try
        {
            if (row.AssumptionsJson is { } json && JsonSerializer.Deserialize<ScenarioDocument>(json) is
                { SimulationSchema: Schema, Baseline: { Income: { }, People: not null, Jobs: not null } baseline,
                    Input: { Changes: not null } input }
                && baseline.Income.TaxYear == row.TaxYear && input.Changes.All(change => change is not null))
            {
                return new(row, baseline, input);
            }
        }
        catch (JsonException)
        {
            // 기존 시나리오 기록을 보존하고 현재 형식으로 읽을 수 없음을 알린다.
        }

        return new(row, null, null);
    }
}
