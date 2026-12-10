namespace TaxPlanner.Core.Enums;

public enum EligibilityStatus
{
    Unknown = 0,
    Eligible = 1,
    Ineligible = 2,
}

public enum EvidenceStatus
{
    Unknown = 0,
    Missing = 1,
    Provided = 2,
}

public enum CardPaymentMethod
{
    Unknown = 0,
    CreditCard = 1,
    DebitCard = 2,
    CashReceipt = 3,
}

public enum CardSpendingCategory
{
    Unknown = 0,
    General = 1,
    TraditionalMarket = 2,
    PublicTransport = 3,
    CulturalExpense = 4,
}

public enum CardUserKind
{
    Unknown = 0,
    User = 1,
    FamilyMember = 2,
}
