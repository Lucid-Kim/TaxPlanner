using TaxPlanner.App.Services;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Simulation;

namespace TaxPlanner.App.ViewModels;

public sealed record SimulationKindOption(SimulationChangeKind Kind, string Label);

internal static class SimulationEditor
{
    internal static IReadOnlyList<SimulationKindOption> Kinds { get; } =
    [
        new(SimulationChangeKind.CreditCard, "신용카드 추가 사용"),
        new(SimulationChangeKind.DebitCard, "체크카드 추가 사용"),
        new(SimulationChangeKind.CashReceipt, "현금영수증 추가 사용"),
        new(SimulationChangeKind.CreditToDebit, "예상 신용카드 → 체크카드"),
        new(SimulationChangeKind.TraditionalMarket, "전통시장 추가 사용"),
        new(SimulationChangeKind.PublicTransport, "대중교통 추가 사용"),
        new(SimulationChangeKind.PensionSavings, "연금저축 추가 납입"),
        new(SimulationChangeKind.RetirementPension, "IRP 추가 납입"),
        new(SimulationChangeKind.HousingSavings, "주택청약저축 추가 납입"),
        new(SimulationChangeKind.Rent, "월세 변경"),
        new(SimulationChangeKind.Medical, "의료비 추가 발생"),
        new(SimulationChangeKind.Donation, "기부금 추가 납입"),
        new(SimulationChangeKind.Bonus, "상여금 변경"),
        new(SimulationChangeKind.AnnualBasePay, "연봉 변경 · 기본급"),
        new(SimulationChangeKind.Dependent, "부양가족 공제 변경"),
    ];

    private static readonly FieldOption[] YesNo = [new("", "미확인"), new("True", "예"), new("False", "아니요")];
    private static readonly FieldOption[] Eligibility =
    [
        new("Unknown", "미확인"), new("Eligible", "공제 자격 확인"), new("Ineligible", "공제 대상 아님"),
    ];

    internal static IReadOnlyList<FieldEditor> Create(SimulationChange change, SimulationBaseline baseline, IReadOnlyList<SimulationLine> rows)
    {
        var old = WorksheetStore.Values(change.Id, ("amount", change.Amount), ("date", change.PaidOn), ("eligible", change.Eligibility),
            ("payment", change.PaymentMethod), ("key", change.TransactionKey), ("donation", change.DonationKind),
            ("medical", change.MedicalKind), ("reimbursement", change.Reimbursed), ("medicalRef", change.MedicalReference),
            ("medicalPerson", change.MedicalBeneficiaryPersonId), ("uncapped", change.HasUncappedBeneficiary),
            ("job", change.EmploymentId), ("prepaid", change.PrepaidIncomeTax),
            ("local", change.PrepaidLocalIncomeTax), ("sme", change.QualifiedSmeGrossAfter),
            ("person", change.Dependent?.PersonId), ("claim", change.IncludeDependent), ("single", change.ConfirmSingleClaim),
            ("paidBefore", change.Rent?.PriorActualPaid), ("paidAfter", change.Rent?.NewActualPaid),
            ("rentProof", change.Rent?.ConfirmStatutoryConditions), ("overlap", change.Rent?.IncludedInCardDeduction),
            ("spouseSeparate", change.Rent?.UsesSeparateResidenceSpouseRule), ("spouseUsed", change.Rent?.SpouseLimitUsed));
        IReadOnlyList<EntryField> fields = change.Kind switch
        {
            SimulationChangeKind.CreditCard or SimulationChangeKind.DebitCard or SimulationChangeKind.CashReceipt =>
                [Money("amount", "추가 사용액", true), Date(), Eligible("카드 공제 지출 자격")],
            SimulationChangeKind.TraditionalMarket or SimulationChangeKind.PublicTransport =>
                [Money("amount", "추가 사용액", true), Date(), Choose("payment", "결제수단", [
                    new("CreditCard", "신용카드"), new("DebitCard", "체크카드"), new("CashReceipt", "현금영수증")], true),
                    Eligible("해당 사용처와 공제 자격")],
            SimulationChangeKind.CreditToDebit =>
                [Choose("key", "전환할 예상 신용카드 거래", CardChoices(change, baseline, rows), true),
                    Money("amount", "체크카드 전환액", true, "이미 예상한 지출을 옮깁니다. 총지출은 그대로입니다.")],
            SimulationChangeKind.PensionSavings or SimulationChangeKind.RetirementPension =>
                [Money("amount", "추가 본인 납입액", true), Eligible("세액공제 대상 본인 납입금")],
            SimulationChangeKind.HousingSavings =>
                [Money("amount", "추가 청약 납입액", true), Eligible("적격 계좌의 추가 납입",
                    "무주택·세대 등 세법상 주택청약 자격은 기준 자료를 사용합니다.")],
            SimulationChangeKind.Rent =>
                [Money("amount", "변경 후 적격 월세액", true, "근로·거주요건을 충족하는 기간으로 안분한 금액입니다."),
                    Money("paidBefore", "기준 실제 월세 총액"), Money("paidAfter", "변경 실제 월세 총액"),
                    Eligible("변경 월세의 공제 자격"), Yes("rentProof", "세대·무주택·계약·전입·주택 요건 전체 확인"),
                    Yes("overlap", "같은 월세를 카드 공제에 포함"), Yes("spouseSeparate", "분리거주 배우자 특례"), Money("spouseUsed", "배우자가 사용한 월세 한도")],
            SimulationChangeKind.Medical =>
                [Money("amount", "추가로 지급할 의료비", true), Money("reimbursement", "예상 실손보험금·기타 보전액",
                    hint: "보전액이 없으면 0원입니다."), Date(),
                    Choose("medical", "의료비 유형", Options<MedicalCreditKind>("일반", "한도 없는 대상", "미숙아·선천성이상아", "난임시술", "안경", "산후조리원"), true),
                    Choose("medicalPerson", "수진자 (비우면 본인)", [new("", "본인"),
                        .. baseline.People.Select(person => new FieldOption(person.Input.PersonId.ToString(), person.Label))]),
                    Eligible("의료비 지급과 공제 자격"), new("medicalRef", "산후조리원 출산 식별명", FieldKind.Text,
                        DependsOn: "medical", ShowWhen: "PostnatalCenter"),
                    Yes("uncapped", "안경·조리원 대상자가 한도 없는 대상", "medical", "Glasses|PostnatalCenter")],
            SimulationChangeKind.Donation =>
                [Money("amount", "올해 추가 납입 기부금", true),
                    Choose("donation", "기부금 유형", Options<DonationCreditKind>("정치자금", "고향사랑", "특별재난지역 고향사랑",
                        "특례", "우리사주조합", "일반(종교 외)", "일반(종교)"), true), Eligible("본인 기부 자격·증빙")],
            SimulationChangeKind.Bonus or SimulationChangeKind.AnnualBasePay =>
                [Choose("job", "급여를 바꿀 근무지", baseline.Jobs.Select(job => new FieldOption(job.Id.ToString(), job.Label)).ToArray(), true),
                    Money("amount", change.Kind == SimulationChangeKind.Bonus ? "변경 후 연간 상여금" : "변경 후 연간 기본급", true),
                    Money("prepaid", "변경 후 기납부 소득세", hint: "비우면 기준 금액을 사용합니다."),
                    Money("local", "변경 후 기납부 지방소득세", hint: "비우면 기준 금액을 사용합니다."),
                    Money("sme", "변경 후 중소기업 감면대상 총급여", hint: "감면 대상 근무지인 경우 확인한 연간 총급여를 입력합니다.")],
            SimulationChangeKind.Dependent =>
                [Choose("person", "부양가족", baseline.People.Select(person => new FieldOption(person.Input.PersonId.ToString(), person.Label)).ToArray(), true),
                    Choose("claim", "이 사용자의 가족 기본·연계 공제", [new("True", "신청"), new("False", "신청 제외")], true),
                    Yes("single", "가상 배분에서 다른 사람이 중복 신청하지 않음", "claim", "True")],
            _ => [],
        };
        return fields.Select(field => new FieldEditor(field, old.Text(field.Key), null)).ToArray();
    }

    internal static SimulationChange ToChange(Guid id, SimulationChangeKind kind, EntryData entry, SimulationBaseline baseline)
    {
        var person = baseline.People.FirstOrDefault(item => item.Input.PersonId == entry.Reference("person"));
        return new(id, kind)
        {
            Amount = entry.Money("amount"), PaidOn = entry.Date("date"), Eligibility = entry.Choice<EligibilityStatus>("eligible") ?? EligibilityStatus.Unknown,
            PaymentMethod = entry.Choice<CardPaymentMethod>("payment"), TransactionKey = entry.Text("key"),
            DonationKind = entry.Choice<DonationCreditKind>("donation"), MedicalKind = entry.Choice<MedicalCreditKind>("medical"),
            Reimbursed = entry.Money("reimbursement"), MedicalReference = entry.Text("medicalRef"), HasUncappedBeneficiary = entry.Flag("uncapped"),
            MedicalBeneficiaryPersonId = entry.Reference("medicalPerson"),
            EmploymentId = entry.Reference("job"), PrepaidIncomeTax = entry.Money("prepaid"), PrepaidLocalIncomeTax = entry.Money("local"),
            QualifiedSmeGrossAfter = entry.Money("sme"), Dependent = person?.Input, ChildEvent = person?.Child,
            IncludeDependent = entry.Flag("claim"), ConfirmSingleClaim = entry.Flag("single"),
            Rent = kind == SimulationChangeKind.Rent ? new(entry.Money("paidBefore"), entry.Money("paidAfter"))
            {
                ConfirmStatutoryConditions = entry.Flag("rentProof"), IncludedInCardDeduction = entry.Flag("overlap"),
                UsesSeparateResidenceSpouseRule = entry.Flag("spouseSeparate"), SpouseLimitUsed = entry.Money("spouseUsed"),
            } : null,
        };
    }

    internal static string Label(SimulationChangeKind kind) => Kinds.Single(item => item.Kind == kind).Label;

    internal static bool CreatesCreditCard(SimulationChange item) => item.Kind == SimulationChangeKind.CreditCard
        || item.Kind is SimulationChangeKind.TraditionalMarket or SimulationChangeKind.PublicTransport
        && item.PaymentMethod == CardPaymentMethod.CreditCard;

    private static FieldOption[] CardChoices(SimulationChange selected, SimulationBaseline baseline, IReadOnlyList<SimulationLine> rows)
    {
        var allowed = baseline.Income.DataKind == DataKind.Actual ? [] : (baseline.Income.IncomeDeductions?.CardPurchases ?? [])
            .Where(item => item.PaymentMethod == CardPaymentMethod.CreditCard)
            .Select(item => new FieldOption(item.TransactionKey, $"{item.PaidOn:MM-dd} · {WorkspaceViewModel.Money(item.Amount)} · {item.TransactionKey}")).ToArray();
        return [.. allowed, .. rows.TakeWhile(row => row.Change.Id != selected.Id)
            .Where(row => CreatesCreditCard(row.Change))
            .Select(row => new FieldOption($"simulation:{row.Change.Id:N}", $"시나리오 추가 · {row.Label} · {row.Value}"))];
    }

    private static EntryField Date() => new("date", "예상 지급·사용일", FieldKind.Date, Required: true);
    private static EntryField Money(string key, string label, bool required = false, string hint = "") => new(key, label, FieldKind.Money, hint, required);
    private static EntryField Eligible(string label, string hint = "") => new("eligible", label, FieldKind.Choice,
        hint, Choices: Eligibility);
    private static EntryField Choose(string key, string label, IReadOnlyList<FieldOption> choices, bool required = false) =>
        new(key, label, FieldKind.Choice, Required: required, Choices: choices);
    private static EntryField Yes(string key, string label, string? dependsOn = null, string? show = null) =>
        new(key, label, FieldKind.Choice, Choices: YesNo, DependsOn: dependsOn, ShowWhen: show);
    private static FieldOption[] Options<T>(params string[] labels) where T : struct, Enum =>
        Enum.GetValues<T>().Select((value, index) => new FieldOption(value.ToString(), labels[index])).ToArray();
}

public sealed partial class SimulationLine(SimulationChange change) : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private SimulationChange item = change;
    public SimulationChange Change
    {
        get => item;
        set
        {
            if (SetProperty(ref item, value))
            {
                OnPropertyChanged(nameof(Label));
                OnPropertyChanged(nameof(Value));
            }
        }
    }
    public string Label => SimulationEditor.Label(Change.Kind);
    public string Value => Change.Kind == SimulationChangeKind.Dependent
        ? Change.IncludeDependent is bool enabled ? enabled ? "공제 신청" : "신청 제외" : "—"
        : WorkspaceViewModel.Money(Change.Amount);
}
