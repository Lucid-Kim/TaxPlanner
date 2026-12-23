using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using static TaxPlanner.Core.Models.SimpleAmount;

namespace TaxPlanner.Simple.ViewModels;

public sealed partial class MoneyEntry(SimpleAmount field, string label, string? hint = null) : ObservableObject
{
    public SimpleAmount Field { get; } = field;
    public string Label { get; } = label;
    public string? Hint { get; } = hint;

    [ObservableProperty] private string text = string.Empty;
    [ObservableProperty] private string? error;

    public bool TryRead(out decimal? amount)
    {
        amount = null;
        if (string.IsNullOrWhiteSpace(Text)) { return true; }
        var groups = Text.Trim().Split(',');
        if (groups.Any(group => group.Length == 0 || !group.All(char.IsAsciiDigit)) ||
            (groups.Length > 1 && (groups[0].Length > 3 || groups.Skip(1).Any(group => group.Length != 3))))
        {
            return false;
        }
        if (!decimal.TryParse(string.Concat(groups), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            return false;
        amount = parsed;
        return true;
    }
}

public sealed record EntryGroup(string Title, string Hint, IReadOnlyList<MoneyEntry> Fields);
public sealed record DetailLine(string Label, string Value);
public sealed record RentChoice(string Label, bool? MeetsRequirements);

public sealed partial class MainViewModel : ObservableObject
{
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private readonly SimpleSettlementCalculator calculator;
    private readonly IReadOnlyList<MoneyEntry> allFields;

    public MainViewModel(SimpleSettlementCalculator calculator)
    {
        this.calculator = calculator;
        AvailableYears = calculator.SupportedYears;
        taxYear = AvailableYears.FirstOrDefault();
        RequiredAmounts =
        [
            new(GrossSalary, "연간 총급여", "비과세를 뺀 금액. 근무지가 여러 곳이면 합계"),
            new(IncomeTaxPaid, "이미 낸 소득세", "현 근무지 기납부 국세와 종전 근무지 결정 국세의 합계"),
            new(LocalIncomeTaxPaid, "이미 낸 지방소득세", "현 근무지 기납부 지방세와 종전 근무지 결정 지방세의 합계"),
        ];
        OptionalGroups =
        [
            new("국민연금·사회보험", "급여에서 공제된 본인 부담액의 연간 합계입니다.",
            [new(NationalPension, "국민연금"), new(OtherPublicPension, "그 밖의 공적연금"), new(HealthInsurance, "건강보험"),
                new(LongTermCareInsurance, "장기요양보험"), new(EmploymentInsurance, "고용보험")]),
            new("카드·현금영수증", "일반 사용액에서 전통시장·대중교통·문화체육 금액을 빼고, 각각 한 번씩 입력합니다.",
            [new(CreditCard, "일반 신용카드"), new(DebitCard, "일반 체크·선불카드"), new(CashReceipt, "일반 현금영수증"),
                new(Market, "전통시장"), new(Transit, "대중교통"), new(CultureCredit, "문화·체육 · 신용카드"),
                new(CultureOther, "문화·체육 · 체크·현금 등")]),
            new("연금저축·IRP·보장성보험", "세액공제 대상인 본인 납입액입니다.",
            [new(PensionSavings, "연금저축"), new(RetirementPension, "IRP·퇴직연금 본인 부담액"), new(Insurance, "일반 보장성보험료")]),
            new("본인 의료비·교육비", "의료비는 보전 전 적격 지출액과 실손보험금 등 보전액을 따로 입력합니다.",
            [new(Medical, "본인 일반 의료비"), new(MedicalReimbursements, "실손보험금 등 보전액", "의료비를 입력했다면 해당 없을 때 0원"),
                new(Education, "본인 적격 교육비")]),
            new("기부금", "올해 본인 명의로 낸 기부금을 영수증 유형별로 입력합니다.",
            [new(GeneralDonation, "일반 기부금 · 종교 외"), new(ReligiousDonation, "일반 기부금 · 종교"), new(HometownDonation, "고향사랑기부금 · 일반")]),
        ];
        allFields = [.. RequiredAmounts, .. OptionalGroups.SelectMany(group => group.Fields), RentAmount];
        foreach (var entry in allFields) { entry.PropertyChanged += OnAmountChanged; }
    }

    public IReadOnlyList<int> AvailableYears { get; }
    public IReadOnlyList<MoneyEntry> RequiredAmounts { get; }
    public IReadOnlyList<EntryGroup> OptionalGroups { get; }
    public MoneyEntry RentAmount { get; } = new(Rent, "연간 적격 월세", "근로기간 중 적격 임차일수에 해당하는 실제 부담액");
    public IReadOnlyList<RentChoice> RentChoices { get; } = [new("선택해 주세요", null), new("요건을 모두 충족함", true), new("요건을 충족하지 않음", false)];
    public bool HasRent => RentAmount.TryRead(out var amount) && amount > 0m;
    public bool HasOptionalClaims => allFields.Skip(RequiredAmounts.Count).Any(entry => entry.TryRead(out var amount) && amount > 0m);

    [ObservableProperty] private int taxYear;
    [ObservableProperty] private bool basicScopeConfirmed;
    [ObservableProperty] private bool emptyClaimsAreOmitted;
    [ObservableProperty] private bool eligibleTotalsConfirmed;
    [ObservableProperty] private RentChoice? selectedRentChoice;
    [ObservableProperty] private bool rentExcludedFromCards;
    [ObservableProperty] private string resultTitle = "예상 정산 결과";
    [ObservableProperty] private string resultAmount = "—";
    [ObservableProperty] private string resultMessage = "필수 금액을 입력한 뒤 계산해 주세요.";
    [ObservableProperty] private IReadOnlyList<string> messages = [];
    [ObservableProperty] private IReadOnlyList<DetailLine> breakdown = [];
    [ObservableProperty] private IReadOnlyList<DetailLine> trace = [];
    [ObservableProperty] private bool showDetails;
    [ObservableProperty] private bool statementOpen;
    [ObservableProperty] private IReadOnlyList<StatementSection> statement = [];

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(TaxYear) or nameof(BasicScopeConfirmed) or nameof(EmptyClaimsAreOmitted)
            or nameof(EligibleTotalsConfirmed) or nameof(SelectedRentChoice) or nameof(RentExcludedFromCards))
        {
            ClearResult();
        }
    }

    private void OnAmountChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MoneyEntry.Text) || sender is not MoneyEntry entry) { return; }
        entry.Error = null;
        if (entry == RentAmount) { OnPropertyChanged(nameof(HasRent)); }
        OnPropertyChanged(nameof(HasOptionalClaims));
        if (entry.Field is Rent or CreditCard or DebitCard or CashReceipt or Market or Transit or CultureCredit or CultureOther)
        {
            RentExcludedFromCards = false;
        }
        ClearResult();
    }

    [RelayCommand]
    private void Calculate()
    {
        var input = new Dictionary<SimpleAmount, decimal?>();
        var errors = new List<string>();
        foreach (var entry in allFields)
        {
            entry.Error = null;
            if (!entry.TryRead(out var amount))
            {
                entry.Error = "0 이상의 정수 금액을 입력해 주세요.";
                errors.Add(entry.Label + " · " + entry.Error);
            }
            input[entry.Field] = amount;
        }
        if (errors.Count > 0)
        {
            ShowInputErrors(errors);
            return;
        }

        var outcome = calculator.Calculate(new(TaxYear, input)
        {
            BasicScopeConfirmed = BasicScopeConfirmed, EmptyClaimsAreOmitted = EmptyClaimsAreOmitted,
            EligibleTotalsConfirmed = EligibleTotalsConfirmed, RentRequirementsMet = SelectedRentChoice?.MeetsRequirements,
            RentExcludedFromCards = RentExcludedFromCards,
        });
        if (outcome.Settlement is not { } result)
        {
            foreach (var issue in outcome.Issues)
            {
                if (issue.Field is { } field && allFields.FirstOrDefault(entry => entry.Field == field) is { } entry)
                {
                    entry.Error = issue.Message;
                    errors.Add(entry.Label + " · " + issue.Message);
                }
                else { errors.Add(issue.Message); }
            }
            ShowInputErrors(errors);
            return;
        }

        var balance = result.Status == TaxCalculationStatus.Complete ? result.Balance.Total : null;
        ResultTitle = balance switch { > 0m => "예상 환급액", < 0m => "예상 추가 납부액", 0m => "환급·추가 납부 없음", _ => "계산 확인 필요" };
        ResultAmount = balance is decimal amountDue ? Format(Math.Abs(amountDue)) : "—";
        var selected = result.Selected ?? result.Options.FirstOrDefault();
        var path = result.Selected?.Choice switch
        {
            SettlementDeductionChoice.Standard => "표준세액공제 적용", SettlementDeductionChoice.Itemized => "개별공제 적용", _ => "공제 방법 확인 필요",
        };
        ResultMessage = $"{result.TaxYear}년 귀속 · {path} · {outcome.RuleVersion}";
        Breakdown = [new("소득세 정산", FormatBalance(result.Balance.IncomeTaxBalance)), new("지방소득세 정산", FormatBalance(result.Balance.LocalIncomeTaxBalance)),
            new("과세표준", Format(selected?.Income?.Tax.TaxBase)), new("소득세 결정세액", Format(result.IncomeTax)), new("지방소득세 결정세액", Format(result.LocalIncomeTax))];
        var steps = result.Selected is null ? selected?.Trace ?? result.Trace : result.Trace;
        Trace = steps.Select(step =>
            new DetailLine(step.Description, Format(step.Amount))).ToArray();
        var incomeWarnings = selected?.Income?.Items.Where(item => item.Eligibility == EligibilityStatus.Unknown).Select(item => item.Reason) ?? [];
        var exclusions = HasRent && SelectedRentChoice?.MeetsRequirements == false
            ? new[] { "요건 미충족으로 선택한 월세는 세액공제에서 제외했습니다." } : [];
        Messages = result.Warnings.Concat(incomeWarnings).Concat(exclusions).Distinct().ToArray();
        Statement = balance.HasValue ? BuildStatement(result) : [];
        ShowDetails = true;
    }

    [RelayCommand]
    private void Reset()
    {
        foreach (var entry in allFields) { entry.Text = string.Empty; entry.Error = null; }
        BasicScopeConfirmed = EmptyClaimsAreOmitted = EligibleTotalsConfirmed = RentExcludedFromCards = false;
        SelectedRentChoice = RentChoices[0];
        ClearResult();
    }

    private void ShowInputErrors(IReadOnlyList<string> errors)
    {
        ClearResult();
        ResultTitle = "입력 확인 필요";
        ResultMessage = "아래 항목을 확인한 뒤 다시 계산해 주세요.";
        Messages = errors;
    }

    private void ClearResult()
    {
        ResultTitle = "예상 정산 결과";
        ResultAmount = "—";
        ResultMessage = "필수 금액을 입력한 뒤 계산해 주세요.";
        Messages = [];
        Breakdown = [];
        Trace = [];
        StatementOpen = false;
        Statement = [];
        ShowDetails = false;
    }

    private static string Format(decimal? amount) => amount is decimal won ? won.ToString("#,0.##", Korean) + "원" : "—";
    private static string FormatBalance(decimal? balance) => balance switch
    {
        > 0m => "환급 " + Format(balance), < 0m => "추가 납부 " + Format(-balance), _ => Format(balance),
    };
}
