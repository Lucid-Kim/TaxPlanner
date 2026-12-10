using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Simulation;

public sealed class SimulationService
{
    private readonly FinalTaxCalculator calculator = new();
    private readonly TaxComparisonService comparisons = new();
    private readonly DeductionOpportunityAnalyzer opportunities = new();

    public SimulationResult Calculate(AnnualSettlementInput baseline, SimulationInput input)
    {
        TaxYearRules tax;
        IncomeDeductionRules deductions;
        TaxCreditRules credits;
        try
        {
            if (baseline.RulePackage is { } package)
            {
                var rules = new TaxRuleValidator().Validate(package);
                tax = rules.Basic;
                if (rules.Release.Status != TaxRuleStatus.Verified || rules.Deductions is null || rules.Credits is null)
                    return Failed(calculator.Calculate(baseline), "이 규칙 버전은 전체 가상 비교에 필요한 검증이 완료되지 않았습니다.");
                deductions = rules.Deductions;
                credits = rules.Credits;
            }
            else
            {
                tax = new TaxRuleProvider().LoadBundled(baseline.TaxYear);
                deductions = new IncomeDeductionRuleProvider().LoadBundled(baseline.TaxYear);
                credits = new TaxCreditRuleProvider().LoadBundled(baseline.TaxYear);
            }
        }
        catch (Exception error) when (error is TaxRuleValidationException or IOException or UnauthorizedAccessException)
        {
            var initial = calculator.Calculate(Copy(baseline));
            return Failed(initial, "이 귀속연도의 검증된 세법 설정을 확인해 주세요.");
        }

        return Calculate(baseline, input, tax, deductions, credits);
    }

    public SimulationResult Calculate(AnnualSettlementInput baseline, SimulationInput input, TaxYearRules tax,
        IncomeDeductionRules deductions, TaxCreditRules credits)
    {
        var original = Copy(baseline);
        var before = calculator.Calculate(original, tax, deductions, credits);
        if (before.Status == TaxCalculationStatus.Invalid)
        {
            return Failed(before, "기준 자료의 오류를 확인해 주세요.");
        }

        try
        {
            if (input.Changes.Select(change => change.Id).Distinct().Count() != input.Changes.Count
                || input.Changes.Any(change => change.Id == Guid.Empty || !Enum.IsDefined(change.Kind)
                    || !Enum.IsDefined(change.Eligibility)))
            {
                throw new TaxDataException("중복 없는 변경 항목을 선택해 주세요.");
            }

            var state = new ScenarioChanges(Copy(original) with { DataKind = DataKind.Simulated }, original.DataKind);
            foreach (var change in input.Changes) { state.Apply(change); }
            state.ReconcileSmeWages();

            var after = calculator.Calculate(state.Input, tax, deductions, credits);
            var flow = new SimulationCashFlow(state.Spending, state.Deposits);
            var comparison = comparisons.Compare(before, after, flow);
            var warnings = before.CalculationMessages("기준").Concat(after.CalculationMessages("변경"))
                .Concat(state.Notes).Distinct().ToArray();
            return new(before, after, comparison, opportunities.Analyze(state.Input, after), warnings)
            {
                BeforeOpportunities = opportunities.Analyze(original, before),
            };
        }
        catch (TaxDataException error)
        {
            return Failed(before, error.Message);
        }
        catch (OverflowException)
        {
            return Failed(before, "합산 금액이 처리 범위를 초과합니다. 입력값을 확인해 주세요.");
        }
    }

    private SimulationResult Failed(AnnualSettlementResult before, string message) =>
        new(before, null, comparisons.Compare(before, null, null), [], [.. before.CalculationMessages("기준"), message]);

    public static AnnualSettlementInput Copy(AnnualSettlementInput input)
    {
        var income = input.IncomeDeductions;
        var personal = income?.Personal;
        var housing = income?.Housing;
        var credits = input.Credits;
        var rent = credits?.Rent;
        return input with
        {
            Employments = input.Employments?.Select(job => job with { Income = job.Income with { } }).ToArray(),
            IncomeDeductions = income is null ? null : income with
            {
                Personal = personal is null ? null : personal with { Dependents = personal.Dependents?.Select(item => item with { }).ToArray() },
                PublicPension = income.PublicPension is { } publicPension ? publicPension with { } : null,
                SocialInsurance = income.SocialInsurance is { } insurance ? insurance with { } : null,
                Housing = housing is null ? null : housing with
                {
                    Rental = housing.Rental is { } rental ? rental with { } : null,
                    Mortgage = housing.Mortgage is { } mortgage ? mortgage with { } : null,
                },
                CardPurchases = income.CardPurchases?.Select(item => item with { }).ToArray(),
                Other = income.Other?.Select(item => item with { GrowthFund = item.GrowthFund is { } fund ? fund with { } : null }).ToArray(),
            },
            Credits = credits is null ? null : credits with
            {
                Children = credits.Children?.Select(item => item with { }).ToArray(),
                Marriage = credits.Marriage is { } marriage ? marriage with { } : null,
                Pension = credits.Pension is { } pension ? pension with { } : null,
                Insurance = credits.Insurance?.Select(item => item with { }).ToArray(),
                Medical = credits.Medical?.Select(item => item with { }).ToArray(),
                Education = credits.Education?.Select(item => item with { }).ToArray(),
                Rent = rent is null ? null : rent with { CardReceiptIds = rent.CardReceiptIds.ToArray() },
                Donations = credits.Donations?.Select(item => item with { }).ToArray(),
                SmeReductions = credits.SmeReductions?.Select(item => item with { }).ToArray(),
                OtherReductions = credits.OtherReductions?.Select(item => item with { }).ToArray(),
            },
        };
    }

    private sealed class ScenarioChanges(AnnualSettlementInput initial, DataKind originalKind)
    {
        private readonly HashSet<string> addedCards = new(StringComparer.Ordinal);
        private readonly HashSet<(SimulationChangeKind Kind, Guid Target)> replacements = [];
        private readonly HashSet<Guid> changedWages = [];
        private readonly Dictionary<Guid, decimal> qualifiedSmeWages = [];
        public AnnualSettlementInput Input { get; private set; } = initial;
        public decimal? Spending { get; private set; } = 0m;
        public decimal Deposits { get; private set; }
        public List<string> Notes { get; } = [];

        private IncomeDeductionDetails Income => Input.IncomeDeductions ?? throw Missing("소득공제");
        private TaxCreditDetails Credits => Input.Credits ?? throw Missing("세액공제");

        public void Apply(SimulationChange change)
        {
            switch (change.Kind)
            {
                case SimulationChangeKind.CreditCard: AddCard(change, CardPaymentMethod.CreditCard, CardSpendingCategory.General); break;
                case SimulationChangeKind.DebitCard: AddCard(change, CardPaymentMethod.DebitCard, CardSpendingCategory.General); break;
                case SimulationChangeKind.CashReceipt: AddCard(change, CardPaymentMethod.CashReceipt, CardSpendingCategory.General); break;
                case SimulationChangeKind.TraditionalMarket: AddCard(change, ReadPayment(change), CardSpendingCategory.TraditionalMarket); break;
                case SimulationChangeKind.PublicTransport: AddCard(change, ReadPayment(change), CardSpendingCategory.PublicTransport); break;
                case SimulationChangeKind.CreditToDebit: SwitchCard(change); break;
                case SimulationChangeKind.PensionSavings: AddPension(change, false); break;
                case SimulationChangeKind.RetirementPension: AddPension(change, true); break;
                case SimulationChangeKind.HousingSavings: AddHousing(change); break;
                case SimulationChangeKind.Rent: SetRent(change); break;
                case SimulationChangeKind.Medical: AddMedical(change); break;
                case SimulationChangeKind.Donation: AddDonation(change); break;
                case SimulationChangeKind.Bonus: SetWage(change, true); break;
                case SimulationChangeKind.AnnualBasePay: SetWage(change, false); break;
                case SimulationChangeKind.Dependent: SetDependent(change); break;
                default: throw new TaxDataException("지원하는 시뮬레이션 항목을 선택해 주세요.");
            }
        }

        private void AddCard(SimulationChange change, CardPaymentMethod payment, CardSpendingCategory category)
        {
            var cards = Income.CardPurchases ?? throw Missing("카드 사용액");
            var amount = ReadAmount(change, true);
            var date = ReadDate(change);
            var key = NewCardKey(change, cards);
            var kind = change.Eligibility switch
            {
                EligibilityStatus.Eligible => CardPurchaseKind.OrdinaryEligible,
                EligibilityStatus.Ineligible => CardPurchaseKind.OtherStatutorilyExcluded,
                _ => CardPurchaseKind.Unknown,
            };
            var purchase = new CardPurchaseInput(key, date, amount, payment, category, kind)
            {
                IsInEmploymentPeriod = InEmployment(date),
            };
            Input = Input with { IncomeDeductions = Income with { CardPurchases = [.. cards, purchase] } };
            Spending += amount;
        }

        private void SwitchCard(SimulationChange change)
        {
            var cards = Income.CardPurchases ?? throw Missing("카드 사용액");
            var matching = cards.Where(item => string.Equals(item.TransactionKey, change.TransactionKey, StringComparison.Ordinal)).ToArray();
            if (matching.Length != 1 || matching[0].PaymentMethod != CardPaymentMethod.CreditCard
                || originalKind == DataKind.Actual && !addedCards.Contains(matching[0].TransactionKey)
                || matching[0].PaidOn.Year != Input.TaxYear)
            {
                throw new TaxDataException("예상 또는 시나리오에 추가한 신용카드 거래를 선택해 주세요.");
            }

            var source = matching[0];
            var changeAmount = ReadAmount(change, true);
            if (source.Amount is not decimal prior || changeAmount > prior
                || changeAmount < prior && source.QualifiedSportsAmount is > 0m)
            {
                throw new TaxDataException("전환액은 원래 예상 결제액 이하여야 합니다. 체육시설 혼합 거래는 전체 금액을 전환해 주세요.");
            }

            var adjusted = source with
            {
                Amount = changeAmount,
                PaymentMethod = CardPaymentMethod.DebitCard,
                TransactionKey = changeAmount == prior ? source.TransactionKey : NewCardKey(change, cards),
            };
            var list = cards.Where(item => item.TransactionKey != source.TransactionKey).ToList();
            if (changeAmount < prior) { list.Add(source with { Amount = prior - changeAmount }); }
            list.Add(adjusted);
            Input = Input with { IncomeDeductions = Income with { CardPurchases = list.AsReadOnly() } };
        }

        private void AddPension(SimulationChange change, bool retirement)
        {
            var pension = Credits.Pension ?? throw Missing("연금계좌 납입액");
            var amount = ReadAmount(change, true);
            if (change.Eligibility == EligibilityStatus.Ineligible)
            {
                Notes.Add("공제 대상에서 제외한 연금계좌 추가 납입액은 자금 유출에 반영했습니다.");
                Deposits += amount;
                return;
            }

            if (change.Eligibility == EligibilityStatus.Unknown)
            {
                Notes.Add("연금계좌 추가액의 본인 납입·공제 자격이 확인되지 않아 결정세액을 확정할 수 없습니다.");
                pension = retirement ? pension with { Retirement = null } : pension with { Savings = null };
            }
            else if (retirement) { pension = pension with { Retirement = AddKnown(pension.Retirement, amount, "IRP 납입액") }; }
            else { pension = pension with { Savings = AddKnown(pension.Savings, amount, "연금저축 납입액") }; }
            Input = Input with { Credits = Credits with { Pension = pension } };
            Deposits += amount;
        }

        private void AddHousing(SimulationChange change)
        {
            var housing = Income.Housing ?? throw Missing("주택청약 납입액");
            var amount = ReadAmount(change, true);
            if (change.Eligibility == EligibilityStatus.Ineligible)
            {
                Notes.Add("공제 대상에서 제외한 주택청약 추가 납입액은 자금 유출에 반영했습니다.");
                Deposits += amount;
                return;
            }

            var proof = change.Eligibility switch
            {
                EligibilityStatus.Eligible => housing.SavingsProofAndAccountQualified,
                _ => null,
            };
            Input = Input with
            {
                IncomeDeductions = Income with
                {
                    Housing = housing with
                    {
                        SavingsDeposits = AddKnown(housing.SavingsDeposits, amount, "주택청약 납입액"),
                        SavingsProofAndAccountQualified = proof,
                    },
                },
            };
            Deposits += amount;
        }

        private void SetRent(SimulationChange change)
        {
            RequireOnce(change.Kind, Guid.Empty);
            var amount = ReadAmount(change);
            var prior = Credits.Rent ?? throw Missing("월세 지급액");
            var terms = change.Rent;
            var passed = terms?.ConfirmStatutoryConditions == true ? true : (bool?)null;
            if (terms?.PriorActualPaid is < 0m || terms?.NewActualPaid < amount || terms?.SpouseLimitUsed is < 0m
                || (terms?.PriorActualPaid is decimal priorCash && prior.EligiblePaid > priorCash))
            {
                throw new TaxDataException("실제 월세는 적격 월세 이상이어야 합니다. 이전과 변경 총액을 확인해 주세요.");
            }

            var evidence = change.Eligibility == EligibilityStatus.Unknown && amount == prior.EligiblePaid
                ? prior.Evidence : change.Eligibility;
            if (terms?.ConfirmStatutoryConditions == false && evidence == EligibilityStatus.Eligible)
            {
                evidence = EligibilityStatus.Unknown;
            }
            Input = Input with
            {
                Credits = Credits with
                {
                    Rent = prior with
                    {
                        EligiblePaid = amount, Evidence = evidence,
                        HouseholdRentsWithoutOwningAtYearEnd = passed ?? prior.HouseholdRentsWithoutOwningAtYearEnd,
                        IsHeadOrQualifiedMember = passed ?? prior.IsHeadOrQualifiedMember,
                        TenantAndRegisteredAddressMatch = passed ?? prior.TenantAndRegisteredAddressMatch,
                        MeetsHomeSizeOrValue = passed ?? prior.MeetsHomeSizeOrValue,
                        IncludedInCardDeduction = prior.IncludedInCardDeduction == true ? true
                            : terms?.IncludedInCardDeduction ?? prior.IncludedInCardDeduction,
                        UsesSeparateResidenceSpouseRule = terms?.UsesSeparateResidenceSpouseRule ?? prior.UsesSeparateResidenceSpouseRule,
                        RelatedSpouseLimitUsed = terms?.SpouseLimitUsed ?? prior.RelatedSpouseLimitUsed,
                    },
                },
            };
            Spending += terms?.NewActualPaid - terms?.PriorActualPaid;
            if (!Spending.HasValue) { Notes.Add("변경 전후의 실제 월세 총액을 입력하면 지출 차이를 계산할 수 있습니다."); }
        }

        private void AddMedical(SimulationChange change)
        {
            var medical = Credits.Medical ?? throw Missing("의료비 목록");
            var amount = ReadAmount(change, true);
            var date = ReadDate(change);
            if (change.MedicalKind is not { } kind || !Enum.IsDefined(kind)
                || change.Reimbursed is < 0m || change.Reimbursed > amount)
            {
                throw new TaxDataException("의료비 유형과 지급액 이내의 보전액을 확인해 주세요.");
            }

            var key = SyntheticKey(change.Id);
            if (medical.Any(item => item.ReceiptId == key)) { throw Missing("의료비 증빙 구분"); }
            var entry = new MedicalCreditInput(key, kind == MedicalCreditKind.PostnatalCenter
                ? change.MedicalReference ?? "" : change.MedicalBeneficiaryPersonId?.ToString("N") ?? "self",
                kind, amount, change.Reimbursed, change.Eligibility, date)
            {
                HasUncappedBeneficiary = kind is MedicalCreditKind.Glasses or MedicalCreditKind.PostnatalCenter
                    ? change.HasUncappedBeneficiary : null,
            };
            Input = Input with { Credits = Credits with { Medical = [.. medical, entry] } };
            Spending += amount - change.Reimbursed;
        }

        private void AddDonation(SimulationChange change)
        {
            var donations = Credits.Donations ?? throw Missing("기부금 목록");
            var key = SyntheticKey(change.Id);
            if (change.DonationKind is not { } kind || !Enum.IsDefined(kind) || donations.Any(item => item.RecordId == key))
            {
                throw new TaxDataException("기부금 유형과 증빙 구분을 확인해 주세요.");
            }

            var amount = ReadAmount(change, true);
            Input = Input with
            {
                Credits = Credits with { Donations = [.. donations, new(key, kind, Input.TaxYear, amount, change.Eligibility)] },
            };
            Spending += amount;
        }

        private void SetWage(SimulationChange change, bool bonus)
        {
            var employments = Input.Employments ?? throw Missing("근무지 급여");
            var employer = employments.SingleOrDefault(job => job.EmploymentId == change.EmploymentId)
                ?? throw new TaxDataException("급여를 변경할 근무지를 선택해 주세요.");
            RequireOnce(change.Kind, employer.EmploymentId);
            var oldAmount = bonus ? employer.TaxableBonus : employer.BasicPay;
            var changed = ReadAmount(change);
            var total = employer.Income.TotalIncome + changed - oldAmount;
            if (total is null || employer.Income.TaxExemptIncome is not decimal taxExempt || total < taxExempt
                || oldAmount < 0m || change.PrepaidIncomeTax is < 0m || change.PrepaidLocalIncomeTax is < 0m
                || change.QualifiedSmeGrossAfter is < 0m)
            {
                throw new TaxDataException("기준 기본급·상여금·비과세액과 변경 후의 기납부세액을 확인해 주세요.");
            }

            var jobAfter = employer with
            {
                Income = employer.Income with { TotalIncome = total },
                BasicPay = bonus ? employer.BasicPay : changed,
                TaxableBonus = bonus ? changed : employer.TaxableBonus,
                PrepaidIncomeTax = change.PrepaidIncomeTax ?? employer.PrepaidIncomeTax,
                PrepaidLocalIncomeTax = change.PrepaidLocalIncomeTax ?? employer.PrepaidLocalIncomeTax,
            };
            Input = Input with { Employments = employments.Select(job => job.EmploymentId == employer.EmploymentId ? jobAfter : job).ToArray() };
            if (total != employer.Income.TotalIncome) { changedWages.Add(employer.EmploymentId); }
            if (change.QualifiedSmeGrossAfter is decimal qualified)
            {
                if (qualifiedSmeWages.TryGetValue(employer.EmploymentId, out var previous) && previous != qualified)
                {
                    throw new TaxDataException("같은 근무지의 변경 후 감면대상 총급여를 같은 값으로 입력해 주세요.");
                }

                qualifiedSmeWages[employer.EmploymentId] = qualified;
            }
        }

        public void ReconcileSmeWages()
        {
            if (Input.Credits is not { SmeReductions: { } claims } credits || changedWages.Count == 0 && qualifiedSmeWages.Count == 0)
            {
                return;
            }

            var adjusted = claims.Select(claim =>
            {
                if (claim.Eligibility != EligibilityStatus.Eligible || claim.QualifiedGrossSalary is not > 0m)
                {
                    return claim;
                }

                if (qualifiedSmeWages.TryGetValue(claim.EmploymentId, out var amount))
                {
                    return claim with { QualifiedGrossSalary = amount };
                }

                if (!changedWages.Contains(claim.EmploymentId)) { return claim; }
                Notes.Add("급여 변경 후 중소기업 감면대상 총급여를 확인해 주세요.");
                return claim with { QualifiedGrossSalary = null };
            }).ToArray();
            Input = Input with { Credits = credits with { SmeReductions = adjusted } };
        }

        private void SetDependent(SimulationChange change)
        {
            var person = change.Dependent;
            var personal = Income.Personal;
            if (person is null || person.PersonId == Guid.Empty || personal?.Dependents is not { } family
                || change.IncludeDependent is not bool include || !Enum.IsDefined(person.Relationship))
            {
                throw Missing("부양가족과 공제 적용 여부");
            }

            RequireOnce(change.Kind, person.PersonId);
            var original = family.FirstOrDefault(item => item.PersonId == person.PersonId);
            var edited = (original ?? person) with
            {
                ClaimedBySomeoneElse = change.ConfirmSingleClaim == true ? false : (original ?? person).ClaimedBySomeoneElse,
            };
            var people = family.Where(item => item.PersonId != person.PersonId).ToList();
            if (include) { people.Add(edited); }
            Input = Input with { IncomeDeductions = Income with { Personal = personal with { Dependents = people.AsReadOnly() } } };
            if (Input.Credits is not { } credits) { return; }
            var children = credits.Children?.Where(item => item.PersonId != person.PersonId).ToList();
            var child = credits.Children?.FirstOrDefault(item => item.PersonId == person.PersonId) ?? change.ChildEvent;
            if (include && child?.PersonId == person.PersonId) { children?.Add(child); }
            var donations = credits.Donations;
            if (!include && original is not null && donations is not null)
            {
                donations = donations.Select(gift =>
                    gift.FamilyMemberPersonId == person.PersonId && gift.OriginYear == Input.TaxYear
                        ? gift with { Eligibility = EligibilityStatus.Ineligible } : gift).ToArray();
            }

            Input = Input with { Credits = credits with { Children = children?.AsReadOnly(), Donations = donations } };
        }

        private static CardPaymentMethod ReadPayment(SimulationChange change) => change.PaymentMethod switch
        {
            CardPaymentMethod.CreditCard or CardPaymentMethod.DebitCard or CardPaymentMethod.CashReceipt => change.PaymentMethod.Value,
            _ => throw new TaxDataException("사용할 결제수단을 선택해 주세요."),
        };

        private static decimal ReadAmount(SimulationChange change, bool positive = false) =>
            change.Amount is decimal amount && amount >= 0m && (!positive || amount > 0m) ? amount
                : throw new TaxDataException(positive ? "추가 또는 전환 금액은 0원보다 커야 합니다." : "변경 금액은 0원 이상이어야 합니다.");
        private DateOnly ReadDate(SimulationChange change) => change.PaidOn is DateOnly date && date.Year == Input.TaxYear
            ? date : throw new TaxDataException("귀속연도에 속하는 예상 지급일을 입력해 주세요.");
        private bool? InEmployment(DateOnly date) => Input.Employments?.Any(job => job.StartedOn <= date && !(job.EndedOn < date)) == true
            ? true : Input.Employments?.Any(job => job.StartedOn is null) != false ? null : false;
        private static decimal AddKnown(decimal? before, decimal amount, string label) => before is >= 0m ? before.Value + amount : throw Missing(label);
        private static TaxDataException Missing(string label) => new($"기준 자료에서 {label}을 확인해 주세요. 해당 내역이 없으면 0원 또는 확인 완료로 기록합니다.");
        private static string SyntheticKey(Guid id) => $"simulation:{id:N}";

        private string NewCardKey(SimulationChange change, IReadOnlyList<CardPurchaseInput> cards)
        {
            var key = SyntheticKey(change.Id);
            if (cards.Any(card => card.TransactionKey == key)) { throw Missing("카드 거래 구분"); }
            addedCards.Add(key);
            return key;
        }

        private void RequireOnce(SimulationChangeKind kind, Guid target)
        {
            if (!replacements.Add((kind, target)))
            {
                throw new TaxDataException("같은 대상의 금액·공제 여부 변경은 한 번만 지정할 수 있습니다.");
            }
        }
    }
}

internal static class SettlementMessages
{
    public static IEnumerable<string> CalculationMessages(this AnnualSettlementResult result, string prefix) =>
        result.Warnings.Concat(result.Options.SelectMany(option => option.Income?.Items
            .Where(item => item.Eligibility == EligibilityStatus.Unknown).Select(item => $"{item.Label} · {item.Reason}") ?? []))
            .Distinct().Select(message => $"{prefix} · {message}");
}
