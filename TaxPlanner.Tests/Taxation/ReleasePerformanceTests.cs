using System.Diagnostics;
using System.Text;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Core.Simulation;
using TaxPlanner.Infrastructure.Import;
using Xunit;

namespace TaxPlanner.Tests.Taxation;

public sealed class ReleasePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void ReportHouseholdSimulationAndLargeImportMedians()
    {
        var validator = new TaxRuleValidator();
        var package = validator.ReadBundled(validator.Catalog.Single(rule => rule.TaxYear == 2026));
        var people = Enumerable.Range(1, 4).Select(index =>
        {
            var primary = new DependentDeductionInput(Guid.NewGuid(), DeductionRelationship.Descendant)
            {
                BirthDate = new DateOnly(2010 + index, 3, 9), AnnualIncomeAmount = 0m, HasStatutoryDisability = false,
                MeetsSupportRequirement = true, ClaimedBySomeoneElse = false,
            };
            return new HouseholdDependent(Guid.NewGuid(), $"합성 부양가족 {index}", primary,
                primary with { PersonId = Guid.NewGuid(), ClaimedBySomeoneElse = true }, true);
        }).ToArray();

        var owner = Wages(56_000_000m, package, people.Select(row => row.Primary).ToArray());
        var spouse = Wages(89_000_000m, package, people.Select(row => row.Spouse).ToArray());
        var input = new HouseholdTaxInput(2026, DataKind.Actual, new(Guid.NewGuid(), "합성 본인", owner),
            new(Guid.NewGuid(), "합성 배우자", spouse), people);
        var household = new DeductionAllocationOptimizer(new(), new(), new());
        var analyzer = new SimulationService();
        var scenario = new SimulationInput([new SimulationChange(Guid.NewGuid(), SimulationChangeKind.PensionSavings)
            { Amount = 600_000m, PaidOn = new DateOnly(2026, 12, 1), Eligibility = EligibilityStatus.Eligible }]);
        var builder = new StringBuilder("자료 종류,귀속연도,지급일,증빙 키,금액,결제수단,특별 사용처,세부 유형\n");
        for (var index = 1; index <= 5_000; index++)
            builder.Append("카드,2026,2026-01-14,").Append(index).Append(",12000,신용카드,일반,일반 적격 지출\n");
        var csv = Encoding.UTF8.GetBytes(builder.ToString());
        var import = new CsvImportService();

        Measure("가구 16개 조합", () => Assert.Equal(16, household.Compare(input, TestContext.Current.CancellationToken).Verified.Count));
        Measure("연금 납입 시뮬레이션", () => Assert.NotNull(analyzer.Calculate(owner, scenario).After));
        Measure("CSV 5,000행 파싱", () => Assert.Equal(5_000, import.Read(csv).Count));
    }

    private void Measure(string name, Action run)
    {
        run();
        var elapsed = new double[7];
        for (var index = 0; index < elapsed.Length; index++)
        {
            var started = Stopwatch.GetTimestamp();
            run();
            elapsed[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        Array.Sort(elapsed);
        output.WriteLine(FormattableString.Invariant($"{name} | median {elapsed[3]:F2} ms | range {elapsed[0]:F2}–{elapsed[^1]:F2} ms"));
    }

    private static AnnualSettlementInput Wages(decimal gross, TaxRulePackage rules, IReadOnlyList<DependentDeductionInput> family) => new()
    {
        TaxYear = 2026, IsResident = true, RulePackage = rules, Choice = SettlementDeductionChoice.Itemized,
        Employments = [new(Guid.NewGuid(), new(gross, 0m), 4_000_000m, 400_000m) { StartedOn = new DateOnly(2026, 1, 1) }],
        IncomeDeductions = new()
        {
            Personal = new() { TaxpayerBirthDate = new DateOnly(1985, 4, 9), TaxpayerHasStatutoryDisability = false,
                IsWoman = false, HasLegalSpouse = true, IsHeadOfHousehold = true, Dependents = family },
            PublicPension = new(0m, 0m), SocialInsurance = new(0m, 0m, 0m),
            Housing = new() { SavingsDeposits = 0m, Rental = new(0m), Mortgage = new(0m) }, CardPurchases = [], Other = [],
        },
        Credits = TaxCreditDetails.None,
    };
}
