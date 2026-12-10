using System.Text.Json;
using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.App.Services;

public sealed record ResultTotals(decimal? Gross, decimal? EmploymentIncome, decimal? Base, decimal? Prepaid,
    decimal? Decided, decimal? IncomeDeductions, decimal? Credits, decimal? Balance)
{
    public static ResultTotals From(AnnualSettlementResult result)
    {
        var income = (result.Selected ?? result.Options.FirstOrDefault())?.Income;
        return new(income?.Tax.GrossSalary, income?.Tax.EmploymentIncomeAmount, income?.Tax.TaxBase,
            result.Balance.PrepaidIncomeTax + result.Balance.PrepaidLocalIncomeTax, result.IncomeTax + result.LocalIncomeTax,
            income?.DeductionAppliedToTaxBase, result.TaxCredits, result.Balance.Total);
    }

    public IEnumerable<(string Label, decimal? Value)> Lines()
    {
        yield return ("총급여", Gross);
        yield return ("근로소득금액", EmploymentIncome);
        yield return ("과세표준", Base);
        yield return ("기납부세액", Prepaid);
        yield return ("결정세액", Decided);
        yield return ("총 소득공제액", IncomeDeductions);
        yield return ("총 세액공제액", Credits);
        yield return ("환급·납부 차액", Balance);
    }

    public decimal? EffectiveTaxRate => Gross > 0m ? Decided / Gross : null;
}

public sealed record SavedSettlement(TaxCalculationResult Record, SettlementBasis? Basis, ResultTotals Totals,
    string? IncomeRuleVersion, string? CreditRuleVersion, AnnualSettlementResult? Detail,
    AnnualSettlementInput? Input = null, bool IsFiled = false, Guid? CorrectsId = null)
{
    public string Label => $"{Record.TaxYear}년 귀속 · {Record.CalculatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · {(IsFiled ? (CorrectsId.HasValue ? "실제 정산 정정" : "실제 정산") : Basis switch
    {
        SettlementBasis.Recorded => "현재 입력", SettlementBasis.Forecast => "연말 예상", _ => "기존 결과",
    })} · {Record.DataKind switch
    {
        TaxPlanner.Core.Enums.DataKind.Actual => "실제", TaxPlanner.Core.Enums.DataKind.Estimated => "예상", _ => "시뮬레이션",
    }}{(Detail is { Status: not TaxPlanner.Core.Enums.TaxCalculationStatus.Complete } ? " · 불완전" : "")}";
    public string? BaseVersion => (Detail?.Selected ?? Detail?.Options.FirstOrDefault())?.Income?.Tax.AppliedTaxRuleVersion ?? Record.TaxRuleVersion;
    public string Versions => $"기본 {BaseVersion ?? "—"}   ·   소득공제 {IncomeRuleVersion ?? "—"}   ·   세액공제 {CreditRuleVersion ?? "—"}";
}

public sealed record FiledSettlement(decimal Gross, decimal PrepaidIncome, decimal PrepaidLocal, decimal DecidedIncome,
    decimal DecidedLocal, decimal? IncomeDeductions, decimal? Credits, decimal? ActualBalance);

public sealed record SettlementDelta(string Label, decimal? Before, decimal? After)
{
    public decimal? Difference => After - Before;
}

public sealed class SettlementHistory(ITaxDataRepository repository)
{
    private const int Schema = 1;
    private sealed record Snapshot(int DashboardSchema, SettlementBasis? Basis, ResultTotals Totals, AnnualSettlementResult? Detail,
        AnnualSettlementInput? Input = null, FiledSettlement? Filed = null, Guid? CorrectsId = null);

    public Task SaveAsync(TaxYearScope scope, SettlementBasis basis, AnnualSettlementResult result, CancellationToken cancellationToken = default) =>
        SaveAsync(scope, basis, result, null, cancellationToken);

    public async Task SaveAsync(TaxYearScope scope, SettlementBasis basis, AnnualSettlementResult result, AnnualSettlementInput? input,
        CancellationToken cancellationToken = default)
    {
        if (scope.TaxYear != result.TaxYear)
        {
            throw new TaxDataException("현재 귀속연도의 계산 결과만 저장할 수 있습니다.");
        }

        var income = (result.Selected ?? result.Options.FirstOrDefault())?.Income;
        var baseVersion = income?.Tax.AppliedTaxRuleVersion;
        var snapshotVersion = baseVersion;
        if (input?.RulePackage is { } package)
        {
            var validator = new TaxRuleValidator();
            var rules = validator.Validate(package);
            if (input.TaxYear != scope.TaxYear || input.DataKind != result.DataKind || baseVersion != rules.Basic.Version)
                throw new TaxDataException("저장할 계산 결과와 사용한 입력·세법 버전이 일치하지 않습니다.");
            snapshotVersion = package.Version;
            await repository.SaveRuleSetAsync(new TaxRuleSet { TaxYear = scope.TaxYear, Version = package.Version,
                JsonContent = validator.Serialize(package), SourceReference = rules.Basic.ProgressiveTax.Sources.FirstOrDefault()?.Url }, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (baseVersion is not null)
        {
            var validator = new TaxRuleValidator();
            var bundled = validator.Catalog.Where(release => release.TaxYear == scope.TaxYear)
                .Select(release => validator.ReadBundled(release))
                .FirstOrDefault(candidate => validator.Validate(candidate).Basic.Version == baseVersion);
            if (bundled is null)
            {
                throw new TaxDataException("계산에 사용한 세법 버전이 변경되었습니다. 다시 계산해 주세요.");
            }
            var existing = await repository.GetRuleSetAsync(scope.TaxYear, baseVersion, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                await repository.SaveRuleSetAsync(new TaxRuleSet
                {
                    TaxYear = scope.TaxYear, Version = baseVersion, JsonContent = bundled.BaseJson,
                    SourceReference = validator.Validate(bundled).Basic.ProgressiveTax.Sources.FirstOrDefault()?.Url,
                }, cancellationToken).ConfigureAwait(false);
            }
            else if (TaxRuleValidator.Fingerprint(existing.JsonContent) != TaxRuleValidator.Fingerprint(bundled.BaseJson))
            {
                throw new TaxDataException("보관된 기본 세법과 계산에 사용한 세법이 일치하지 않습니다.");
            }
        }

        var totals = ResultTotals.From(result);
        await repository.AddAsync(scope, new TaxCalculationResult
        {
            UserId = scope.UserId, TaxYear = scope.TaxYear, DataKind = result.DataKind, TaxRuleVersion = snapshotVersion,
            TotalSalary = totals.Gross, TaxableIncome = totals.Base, AssessedIncomeTax = income?.Tax.CalculatedIncomeTax,
            DeterminedIncomeTax = result.IncomeTax, DeterminedLocalIncomeTax = result.LocalIncomeTax,
            WithheldIncomeTax = result.Balance.PrepaidIncomeTax, WithheldLocalIncomeTax = result.Balance.PrepaidLocalIncomeTax,
            SettlementBalance = totals.Balance, CalculationBasisJson = JsonSerializer.Serialize(new Snapshot(Schema, basis, totals, result,
                input?.RulePackage is not null ? input : null)),
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveFiledAsync(TaxYearScope scope, FiledSettlement input, Guid? correctsId = null, CancellationToken token = default)
    {
        if (input.Gross < 0m || input.PrepaidIncome < 0m || input.PrepaidLocal < 0m || input.DecidedIncome < 0m
            || input.DecidedLocal < 0m || input.IncomeDeductions < 0m || input.Credits < 0m)
            throw new TaxDataException("실제 정산 금액에 0원 이상의 값을 입력해 주세요.");
        if (correctsId is Guid id && (await repository.GetAsync<TaxCalculationResult>(scope, id, token).ConfigureAwait(false) is not { } original
            || !Read(original).IsFiled))
            throw new TaxDataException("같은 귀속연도의 실제 정산 기록을 선택해 주세요.");
        var totals = new ResultTotals(input.Gross, null, null, input.PrepaidIncome + input.PrepaidLocal,
            input.DecidedIncome + input.DecidedLocal, input.IncomeDeductions, input.Credits, input.ActualBalance);
        await repository.AddAsync(scope, new TaxCalculationResult { UserId = scope.UserId, TaxYear = scope.TaxYear, DataKind = DataKind.Actual,
            TotalSalary = input.Gross, WithheldIncomeTax = input.PrepaidIncome, WithheldLocalIncomeTax = input.PrepaidLocal,
            DeterminedIncomeTax = input.DecidedIncome, DeterminedLocalIncomeTax = input.DecidedLocal, SettlementBalance = input.ActualBalance,
            CalculationBasisJson = JsonSerializer.Serialize(new Snapshot(Schema, null, totals, null, Filed: input, CorrectsId: correctsId)) }, token)
            .ConfigureAwait(false);
    }

    public AnnualSettlementResult Replay(SavedSettlement saved) => saved.Input is { RulePackage: not null } input
        ? new FinalTaxCalculator().Calculate(input) : throw new TaxDataException("이 기록에는 계산 당시 입력과 세법 묶음이 보관되어 있지 않습니다.");

    public async Task<IReadOnlyList<SavedSettlement>> ListAsync(TaxYearScope scope, CancellationToken cancellationToken = default) =>
        (await repository.ListAsync<TaxCalculationResult>(scope, cancellationToken).ConfigureAwait(false))
            .OrderByDescending(row => row.CalculatedAtUtc).ThenBy(row => row.Id).Select(Read).ToArray();

    public static IReadOnlyList<SettlementDelta> Compare(ResultTotals before, ResultTotals after) =>
        before.Lines().Zip(after.Lines(), (left, right) => new SettlementDelta(left.Label, left.Value, right.Value)).ToArray();

    private static SavedSettlement Read(TaxCalculationResult row)
    {
        try
        {
            if (row.CalculationBasisJson is { } json && JsonSerializer.Deserialize<Snapshot>(json) is
                { DashboardSchema: Schema, Totals: { } totals } snapshot)
            {
                if (snapshot.Filed is not null && row.DataKind == DataKind.Actual)
                    return new(row, null, totals, null, null, null, IsFiled: true, CorrectsId: snapshot.CorrectsId);
                if (snapshot is { Detail: { } detail, Basis: { } basis } && detail.TaxYear == row.TaxYear && detail.DataKind == row.DataKind
                    && Enum.IsDefined(basis))
                    return new(row, basis, totals, (detail.Selected ?? detail.Options.FirstOrDefault())?.Income?.AppliedDeductionRuleVersion,
                        detail.CreditRuleVersion, detail, snapshot.Input is { } input && input.TaxYear == row.TaxYear && input.DataKind == row.DataKind
                            ? input : null);
            }
        }
        catch (JsonException)
        {
            // 이전 형식이나 손상된 상세에서도 정규화된 DB 금액은 조회할 수 있다.
        }

        return new(row, null, new(row.TotalSalary, null, row.TaxableIncome, row.WithheldIncomeTax + row.WithheldLocalIncomeTax,
            row.DeterminedIncomeTax + row.DeterminedLocalIncomeTax, null, null, row.SettlementBalance), null, null, null);
    }
}
