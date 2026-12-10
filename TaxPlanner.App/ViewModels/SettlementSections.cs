using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.App.ViewModels;

public static class SettlementSections
{
    private static readonly FieldOption[] YesNo = [new("", "미확인"), new("True", "예"), new("False", "아니요")];
    private static readonly FieldOption[] Eligibility = Options<EligibilityStatus>("미확인", "공제 가능", "공제 제외");

    public static IReadOnlyList<EntrySection> ForPage(string page) => page switch
    {
        "기본정보" => [Person, Year, Family, FamilyFacts, Taxpayer, Work, PriorEmployer],
        "소득공제" => [Card, PublicPension, Housing, Rental, Mortgage, OtherIncome],
        "세액공제" => [Insurance, Medical, Education, Rent, Pension, Donation, Sme, OtherReduction],
        _ => [],
    };

    public static readonly EntrySection Person = Single("person", "기본 인적사항", "주민등록번호 없이 표시 이름과 생년월일만 관리합니다.",
        T("name", "표시 이름", required: true), D("birth", "생년월일"),
        Y("married", "법률혼 여부"), D("marriageDate", "혼인신고일", "혼인신고를 한 날짜입니다.", "married", "True"));
    public static readonly EntrySection Year = Single("year", "귀속연도 정보", "소득이 발생한 연도를 기준으로 기록합니다.",
        Y("resident", "한국 세법상 거주자"), Y("head", "연말 세대주"), Y("noHome", "연말 무주택"),
        E<EmploymentType>("employmentType", "근무 형태", "미확인", "상용", "기간제", "시간제", "일용", "기타"),
        E<TaxFilingStatus>("filing", "연말정산 상태", "시작 전", "진행 중", "완료"));
    public static readonly EntrySection Family = List("family", "부양가족 관리", "가족을 먼저 추가한 뒤 가족 공제 확인에서 자격과 신고 정보를 입력합니다.",
        T("name", "표시 이름", required: true),
        E<FamilyRelationship>("relationship", "관계", "미확인", "배우자", "자녀", "부모", "배우자의 부모", "형제자매", "조부모", "손자녀", "기타"),
        D("birth", "생년월일"), M("income", "연간 소득금액", "총급여와 다른 값입니다. 소득금액이 없으면 0을 입력합니다."),
        M("gross", "근로소득만 있는 경우 총급여"), Y("disabled", "세법상 장애인"),
        Y("claimed", "다른 가족이 기본공제 적용"), Q());
    public static readonly EntrySection FamilyFacts = List("familyFacts", "가족 공제 확인", "같은 가족의 확인 정보는 한 건으로 작성합니다.",
        F("family", "가족", true), Y("supported", "생계 요건 충족"), Y("onlyWages", "근로소득만 있음"),
        E<DeductionRelationship>("relationship", "기본공제 관계 보정", "미확인", "배우자", "직계존속", "직계비속",
            "입양자", "형제자매", "수급자", "위탁아동", "장애인 직계비속의 배우자", "기타"),
        Y("special", "입양·위탁 등 별도 관계 증빙 확인"), D("died", "사망일"),
        Y("birthClaim", "올해 출산·입양 신고한 자녀"), D("eventDate", "출산·입양 신고일", "", "birthClaim", "True"),
        N("order", "출산·입양 순서", "첫째는 1, 둘째는 2를 입력합니다.", "birthClaim", "True"));
    public static readonly EntrySection Taxpayer = Single("taxpayer", "본인 공제 확인", "인적공제와 혼인공제에 사용하는 확인 정보입니다.",
        Y("woman", "부녀자 공제 성별 요건 충족"), Y("disabled", "세법상 장애인"),
        Y("spouse", "해당 귀속연도 말 법률혼 배우자 있음"),
        Y("marriageUsed", "혼인 세액공제를 이전에 적용함"), Y("familyReviewed", "기본공제 가족 목록과 자격 확인 완료"));
    public static readonly EntrySection Work = List("work", "근무지 관리", "근로기간은 보험료·의료비·교육비의 지급일 확인에 사용합니다.",
        T("name", "회사명", required: true), D("start", "입사일"), D("end", "퇴사일"),
        E<EmploymentRole>("role", "근무지 구분", "미확인", "현 주근무지", "종전근무지", "기타"));
    public static readonly EntrySection PriorEmployer = List("priorTax", "종전근무지 기납부세액", "종전근무지 원천징수영수증의 결정세액을 옮깁니다. 같은 근무지 원천징수액과 중복 합산하지 않습니다.",
        J("job", "종전근무지"), M("national", "결정소득세"), M("local", "결정지방소득세"));

    public static readonly EntrySection Card = Reviewed("card", "신용카드·체크카드", "결제수단과 사용처를 각각 선택합니다. 현금영수증도 이곳에 입력합니다.",
        T("receipt", "거래·증빙 키", "같은 거래에는 같은 식별자를 사용합니다."), D("date", "사용일"),
        M("amount", "사용액"), F("family", "사용 가족 (비우면 본인)"), Y("householdUser", "가족이 실제 카드 사용자임을 확인 (부부 분석)"),
        E<CardPaymentMethod>("method", "결제수단", "미확인", "신용카드", "체크카드", "현금영수증"),
        E<CardSpendingCategory>("category", "사용처", "미확인", "일반", "전통시장", "대중교통", "문화체육"),
        E<CardPurchaseKind>("kind", "지출 유형", "미확인", "일반 적격 지출", "의료비", "적격 교육비·교복", "중고차", "국외",
            "사업 관련", "보험·연금", "등록금", "세금·공과금", "기부금", "신차·등록 재산", "상품권", "기타 공제 제외"),
        M("sports", "지정 체육시설 이용분"));
    public static readonly EntrySection Housing = Single("housing", "주택·청약 공통 요건", "주택 청약과 주택자금의 자격에 공통으로 적용됩니다.",
        Y("period", "근로기간 내 납부액만 입력함"), Y("head", "연말 세대주"), Y("spouse", "연말 세대주의 배우자"),
        Y("headClaim", "세대주가 주택 관련 공제 적용"), Y("allYearNoHome", "해당 연도 내내 무주택"),
        N("count", "연말 세대 주택 수"), M("savings", "주택청약 납입액"), Y("proof", "청약 계좌와 증빙 요건 충족"));
    public static readonly EntrySection Rental = Single("rental", "임차차입금 원리금", "전세·임차 차입금에 상환한 원금과 이자입니다.",
        M("amount", "원리금 상환액"), E<RentalLenderKind>("lender", "대출 기관", "미확인", "금융기관", "대부업이 아닌 거주자"),
        D("borrowed", "차입일"), D("lease", "적격 임대차 기준일"), Y("size", "주택 규모·부속토지 요건 충족"),
        Y("proof", "실제 차입자와 상환 증빙 확인"), Y("direct", "임대인 직접 입금 또는 적격 대환"),
        M("rate", "약정금리(%)", "연 금리가 3.5%이면 3.5를 입력합니다."));
    public static readonly EntrySection Mortgage = Single("mortgage", "장기주택저당차입금 이자", "해당 연도에 직접 부담한 이자와 취득 시점 자료를 입력합니다.",
        M("amount", "본인 부담 이자"), D("borrowed", "차입일"), D("registered", "소유권 이전·보존 등기일"),
        M("value", "취득 당시 기준시가"), N("term", "차입기간(년)"), Y("fixed", "법정 고정금리 요건 충족"),
        Y("amortized", "법정 비거치식 분할상환 요건 충족"), Y("owner", "채무자와 주택 소유자가 동일함"),
        Y("proof", "적격 담보대출과 증빙 확인"), Y("resides", "해당 주택 실거주"), Y("special", "대환·승계 등 특례 적용"));
    public static readonly EntrySection OtherIncome = Reviewed("otherIncome", "기타 소득공제", "일반 항목은 개별 자격과 한도까지 확인한 공제액을 입력합니다.",
        C("code", "소득공제 항목", [
            new("", "선택"), new("ventureInvestment", "벤처투자"), new("smallBusinessMutualAid", "소기업·소상공인 공제부금"),
            new("employeeStockOwnership", "우리사주조합 출자"), new("longTermCollectiveInvestment", "장기집합투자증권저축"),
            new("personalPension", "구 개인연금저축"), new("youthLongTermInvestment", "청년형 장기집합투자증권저축"),
            new("excludedVentureInvestment", "종합한도 제외 벤처기업 출자"), new("employmentMaintenance", "고용유지중소기업 근로자"),
            new("nationalGrowthFund", "국민성장집합투자증권저축")], true),
        M("amount", "확인 금액"), Q(),
        D("birth", "가입자 생년월일", "", "code", "nationalGrowthFund"),
        D("subscribed", "가입일", "", "code", "nationalGrowthFund"),
        Y("priorWages", "직전연도 과세 근로소득 있음", "code", "nationalGrowthFund"),
        N("years", "투자 약정 기간(년)", "", "code", "nationalGrowthFund"),
        Y("qualified", "적격 계좌와 신규 투자 확인", "code", "nationalGrowthFund"),
        Y("proof", "귀속연도 증빙 확인", "code", "nationalGrowthFund"));
    public static readonly EntrySection PublicPension = Single("publicPension", "기타 공적연금", "국민연금은 급여 화면에서 관리합니다.",
        M("amount", "국민연금 외 공적연금 본인 부담액"));

    public static readonly EntrySection Insurance = Reviewed("insurance", "보장성보험료", "사회보험료는 급여 화면에서 관리합니다.",
        T("receipt", "증빙 키"), D("date", "납입일"), M("amount", "보험료"), Y("special", "장애인전용 보장성보험"), Q(),
        F("family", "피보험 가족 (비우면 본인)"), Y("householdPayer", "이 프로필의 근로자가 실제 납부자 (부부 분석)"));
    public static readonly EntrySection Medical = Reviewed("medical", "의료비", "실손보험금과 그 밖에 보전받은 금액을 각각 입력합니다. 보전금이 없으면 각각 0입니다.",
        T("receipt", "증빙 키"), D("date", "지급일"), F("family", "수진 가족 (비우면 본인)"),
        E<MedicalCreditKind>("kind", "의료비 종류", "일반", "한도 없는 대상자", "미숙아·선천성이상아", "난임시술", "안경", "산후조리원"),
        M("amount", "본인 부담 의료비"), M("indemnity", "실손보험금"), M("reimbursement", "기타 보전금"), Q(),
        Y("householdPayer", "이 프로필의 근로자가 실제 납부자 (부부 분석)"),
        T("birthKey", "출산 식별명", "같은 출산에는 같은 식별명을 입력합니다.", dependsOn: "kind", show: "PostnatalCenter"),
        Y("uncapped", "안경·조리원 대상자가 한도 없는 대상", "kind", "Glasses|PostnatalCenter"));
    public static readonly EntrySection Education = Reviewed("education", "교육비", "장학금·지원금 등을 제외한 확인 금액을 입력합니다.",
        T("receipt", "증빙 키"), D("date", "납부일"), F("family", "학생 (비우면 본인)"),
        E<EducationCreditKind>("kind", "교육비 종류", "본인", "취학 전·초중고", "대학교", "장애인 특수교육", "초등 예체능"),
        M("amount", "적격 실납부액"), Q(), Y("householdPayer", "이 프로필의 근로자가 실제 납부자 (부부 분석)"),
        N("grade", "예체능 학생의 연말 학년", dependsOn: "kind", show: "PrimaryArtsOrSports"));
    public static readonly EntrySection Rent = Single("rent", "월세 세액공제", "실제 월세 중 근로·거주 요건을 충족하는 기간으로 안분한 금액을 입력합니다.",
        M("amount", "적격 월세 지급액"), Q(), Y("noHome", "연말 무주택 세대"), Y("head", "세대주·세대원 또는 배우자 요건 충족"),
        Y("address", "적격 계약자이며 계약 주소와 주민등록 주소 일치"), Y("size", "면적 또는 기준시가 요건 충족"),
        Y("card", "동일 월세 현금영수증이 카드 공제에 포함"), T("receipts", "같은 월세의 카드 거래 키", "여러 키는 쉼표로 나눕니다."),
        Y("separate", "분리 거주 배우자 특례 적용"), M("spouse", "배우자가 사용한 월세 한도"));
    public static readonly EntrySection Pension = Single("pension", "연금저축·IRP·ISA", "본인의 적격 납입액만 입력합니다. ISA 전환액은 별도 칸에 입력합니다.",
        M("savings", "연금저축 납입액"), M("irp", "IRP·퇴직연금 본인 납입액"), M("isa", "ISA 만기 전환액"),
        Y("within", "ISA 만기 전환기한 충족", "isa", "positive"),
        Y("savingsAccount", "ISA 전환 계좌가 연금저축", "isa", "positive"),
        Y("split", "ISA 전환을 두 귀속연도에 나눠 납입", "isa", "positive"),
        M("prior", "직전연도에 사용한 ISA 추가한도", dependsOn: "split", show: "True"));
    public static readonly EntrySection Donation = Reviewed("donations", "기부금", "이월분은 원래 기부한 연도와 사용하지 않은 원금을 입력합니다.",
        T("receipt", "증빙·이월 키"),
        E<DonationCreditKind>("kind", "기부금 유형", "정치자금", "고향사랑", "특별재난지역 고향사랑",
            "특례", "우리사주조합", "일반(종교 외)", "일반(종교)"),
        N("year", "최초 기부연도"), M("amount", "기부금 또는 남은 이월원금"), F("family", "기부 가족 (비우면 본인)"), Q());
    public static readonly EntrySection Sme = Reviewed("sme", "중소기업 취업자 감면", "감면기간과 해당 기간에 받은 확인된 총급여를 근무지별로 입력합니다.",
        J("job", "감면 근무지"), E<SmeReductionKind>("kind", "감면 유형", "청년", "60세 이상", "장애인", "경력단절"),
        M("amount", "감면대상 총급여"), Q(), D("start", "감면 적용 취업일"), D("end", "해당 급여의 감면 종료일"),
        Y("military", "병역 복귀기간 특례 사용"));
    public static readonly EntrySection OtherReduction = Reviewed("otherReduction", "기타 세액감면", "협정 또는 상호주의 자격이 확인된 근로소득금액을 입력합니다.",
        E<OtherWageReductionKind>("kind", "감면 유형", "정부 간 협정", "외국항행 상호주의"), M("amount", "감면 근로소득금액"), Q());

    private static EntrySection Single(string key, string label, string hint, params EntryField[] fields) => new(key, label, hint, fields, Single: true);
    private static EntrySection List(string key, string label, string hint, params EntryField[] fields) => new(key, label, hint, fields);
    private static EntrySection Reviewed(string key, string label, string hint, params EntryField[] fields) => new(key, label, hint, fields, NeedsReview: true);
    private static EntryField T(string key, string name, string hint = "", bool required = false, string? dependsOn = null, string? show = null) =>
        new(key, name, FieldKind.Text, hint, required, DependsOn: dependsOn, ShowWhen: show);
    private static EntryField M(string key, string name, string hint = "", string? dependsOn = null, string? show = null) =>
        new(key, name, FieldKind.Money, hint, DependsOn: dependsOn, ShowWhen: show);
    private static EntryField D(string key, string name, string hint = "", string? dependsOn = null, string? show = null) =>
        new(key, name, FieldKind.Date, hint, DependsOn: dependsOn, ShowWhen: show);
    private static EntryField N(string key, string name, string hint = "", string? dependsOn = null, string? show = null) =>
        new(key, name, FieldKind.Number, hint, DependsOn: dependsOn, ShowWhen: show);
    private static EntryField Y(string key, string name, string? dependsOn = null, string? show = null) =>
        new(key, name, FieldKind.Choice, Choices: YesNo, DependsOn: dependsOn, ShowWhen: show);
    private static EntryField F(string key, string name, bool required = false) => new(key, name, FieldKind.Family, Required: required);
    private static EntryField J(string key, string name) => new(key, name, FieldKind.Job, Required: true);
    private static EntryField Q() => C("eligible", "공제 자격과 증빙 확인", Eligibility);
    private static EntryField E<T>(string key, string name, params string[] labels) where T : struct, Enum =>
        C(key, name, [new("", "선택·미입력"), .. Options<T>(labels)]);
    private static EntryField C(string key, string name, IReadOnlyList<FieldOption> values, bool required = false) =>
        new(key, name, FieldKind.Choice, Required: required, Choices: values);
    private static FieldOption[] Options<T>(params string[] labels) where T : struct, Enum =>
        Enum.GetValues<T>().Select((value, index) => new FieldOption(value.ToString(), labels[index])).ToArray();
}
