namespace TaxPlanner.Core.Enums;

public enum EmploymentType
{
    Unknown = 0,
    Regular = 1,
    FixedTerm = 2,
    PartTime = 3,
    Daily = 4,
    Other = 5,
}

public enum EmploymentRole
{
    Unknown = 0,
    Primary = 1,
    Former = 2,
    Other = 3,
}

public enum TaxFilingStatus
{
    NotStarted = 0,
    InProgress = 1,
    Completed = 2,
}

public enum FamilyRelationship
{
    Unknown = 0,
    Spouse = 1,
    Child = 2,
    Parent = 3,
    ParentInLaw = 4,
    Sibling = 5,
    Grandparent = 6,
    Grandchild = 7,
    Other = 8,
}
