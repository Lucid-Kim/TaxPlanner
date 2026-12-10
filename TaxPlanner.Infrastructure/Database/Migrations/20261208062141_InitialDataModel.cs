using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxPlanner.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class InitialDataModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TaxRuleSets",
                columns: table => new
                {
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    Version = table.Column<string>(type: "TEXT", nullable: false),
                    JsonContent = table.Column<string>(type: "TEXT", nullable: false),
                    SourceReference = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxRuleSets", x => new { x.TaxYear, x.Version });
                    table.CheckConstraint("CK_TaxRuleSets_TaxYear", "\"TaxYear\" BETWEEN 1 AND 9999");
                    table.CheckConstraint("CK_TaxRuleSets_Version", "length(trim(\"Version\")) > 0");
                });

            migrationBuilder.CreateTable(
                name: "UserProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", nullable: false),
                    BirthDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    IsMarried = table.Column<bool>(type: "INTEGER", nullable: true),
                    MarriageRegisteredOn = table.Column<DateOnly>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserProfiles", x => x.Id);
                    table.CheckConstraint("CK_UserProfiles_DisplayName", "length(trim(\"DisplayName\")) > 0");
                });

            migrationBuilder.CreateTable(
                name: "TaxYearProfiles",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    IsHeadOfHousehold = table.Column<bool>(type: "INTEGER", nullable: true),
                    IsWithoutHomeOwnership = table.Column<bool>(type: "INTEGER", nullable: true),
                    EmploymentType = table.Column<int>(type: "INTEGER", nullable: false),
                    IsResident = table.Column<bool>(type: "INTEGER", nullable: true),
                    TaxRuleVersion = table.Column<string>(type: "TEXT", nullable: true),
                    FilingStatus = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxYearProfiles", x => new { x.UserId, x.TaxYear });
                    table.CheckConstraint("CK_TaxYearProfiles_EmploymentType", "\"EmploymentType\" IN (0, 1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_TaxYearProfiles_FilingStatus", "\"FilingStatus\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_TaxYearProfiles_TaxYear", "\"TaxYear\" BETWEEN 1 AND 9999");
                    table.ForeignKey(
                        name: "FK_TaxYearProfiles_TaxRuleSets_TaxYear_TaxRuleVersion",
                        columns: x => new { x.TaxYear, x.TaxRuleVersion },
                        principalTable: "TaxRuleSets",
                        principalColumns: new[] { "TaxYear", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TaxYearProfiles_UserProfiles_UserId",
                        column: x => x.UserId,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AnnualIncomeSummaries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amounts_BasicPay = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_Bonus = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_EmploymentInsurance = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_HealthInsurance = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_LongTermCareInsurance = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_NationalPension = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_NonTaxablePay = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_OtherTaxablePay = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_WithheldIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_WithheldLocalIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnnualIncomeSummaries", x => x.Id);
                    table.CheckConstraint("CK_AnnualIncomeSummaries_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_AnnualIncomeSummaries_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EmploymentRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    CompanyName = table.Column<string>(type: "TEXT", nullable: false),
                    HiredOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    LeftOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Role = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmploymentRecords", x => x.Id);
                    table.UniqueConstraint("AK_EmploymentRecords_UserId_TaxYear_Id", x => new { x.UserId, x.TaxYear, x.Id });
                    table.CheckConstraint("CK_EmploymentRecords_CompanyName", "length(trim(\"CompanyName\")) > 0");
                    table.CheckConstraint("CK_EmploymentRecords_Dates", "\"HiredOn\" IS NULL OR \"LeftOn\" IS NULL OR \"HiredOn\" <= \"LeftOn\"");
                    table.CheckConstraint("CK_EmploymentRecords_Role", "\"Role\" IN (0, 1, 2, 3)");
                    table.ForeignKey(
                        name: "FK_EmploymentRecords_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Households",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Households", x => x.Id);
                    table.UniqueConstraint("AK_Households_UserId_TaxYear_Id", x => new { x.UserId, x.TaxYear, x.Id });
                    table.ForeignKey(
                        name: "FK_Households_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ImportHistories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    ImportedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    SourceType = table.Column<string>(type: "TEXT", nullable: true),
                    ContentHash = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    RecordCount = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportHistories", x => x.Id);
                    table.CheckConstraint("CK_ImportHistories_RecordCount", "\"RecordCount\" IS NULL OR \"RecordCount\" >= 0");
                    table.CheckConstraint("CK_ImportHistories_Status", "\"Status\" IN (0, 1, 2, 3)");
                    table.ForeignKey(
                        name: "FK_ImportHistories_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SimulationScenarios",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", nullable: false),
                    AssumptionsJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SimulationScenarios", x => x.Id);
                    table.UniqueConstraint("AK_SimulationScenarios_UserId_TaxYear_Id", x => new { x.UserId, x.TaxYear, x.Id });
                    table.ForeignKey(
                        name: "FK_SimulationScenarios_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TaxReductionRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    DeductionCode = table.Column<string>(type: "TEXT", nullable: false),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: true),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceStatus = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxReductionRecords", x => x.Id);
                    table.CheckConstraint("CK_TaxReductionRecords_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_TaxReductionRecords_DeductionCode", "length(trim(\"DeductionCode\")) > 0");
                    table.CheckConstraint("CK_TaxReductionRecords_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_TaxReductionRecords_EvidenceStatus", "\"EvidenceStatus\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_TaxReductionRecords_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MonthlySalaries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    EmploymentRecordId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Month = table.Column<int>(type: "INTEGER", nullable: false),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Amounts_BasicPay = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_Bonus = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_EmploymentInsurance = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_HealthInsurance = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_LongTermCareInsurance = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_NationalPension = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_NonTaxablePay = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_OtherTaxablePay = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_WithheldIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true),
                    Amounts_WithheldLocalIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonthlySalaries", x => x.Id);
                    table.CheckConstraint("CK_MonthlySalaries_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_MonthlySalaries_Month", "\"Month\" BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_MonthlySalaries_EmploymentRecords_UserId_TaxYear_EmploymentRecordId",
                        columns: x => new { x.UserId, x.TaxYear, x.EmploymentRecordId },
                        principalTable: "EmploymentRecords",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MonthlySalaries_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FamilyMembers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    PersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                    HouseholdId = table.Column<Guid>(type: "TEXT", nullable: true),
                    DisplayName = table.Column<string>(type: "TEXT", nullable: false),
                    NormalizedDisplayName = table.Column<string>(type: "TEXT", nullable: false),
                    Relationship = table.Column<int>(type: "INTEGER", nullable: false),
                    BirthDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    IncomeAmount = table.Column<decimal>(type: "TEXT", nullable: true),
                    GrossSalaryIfOnlyEmploymentIncome = table.Column<decimal>(type: "TEXT", nullable: true),
                    HasDisability = table.Column<bool>(type: "INTEGER", nullable: true),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    IsClaimedByAnotherFamilyMember = table.Column<bool>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FamilyMembers", x => x.Id);
                    table.UniqueConstraint("AK_FamilyMembers_UserId_TaxYear_Id", x => new { x.UserId, x.TaxYear, x.Id });
                    table.CheckConstraint("CK_FamilyMembers_DisplayName", "length(trim(\"NormalizedDisplayName\")) > 0");
                    table.CheckConstraint("CK_FamilyMembers_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_FamilyMembers_PersonId", "\"PersonId\" <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_FamilyMembers_Relationship", "\"Relationship\" IN (0, 1, 2, 3, 4, 5, 6, 7, 8)");
                    table.ForeignKey(
                        name: "FK_FamilyMembers_Households_UserId_TaxYear_HouseholdId",
                        columns: x => new { x.UserId, x.TaxYear, x.HouseholdId },
                        principalTable: "Households",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FamilyMembers_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TaxCalculationResults",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    SimulationScenarioId = table.Column<Guid>(type: "TEXT", nullable: true),
                    TaxRuleVersion = table.Column<string>(type: "TEXT", nullable: true),
                    CalculatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    TotalSalary = table.Column<decimal>(type: "TEXT", nullable: true),
                    TaxableIncome = table.Column<decimal>(type: "TEXT", nullable: true),
                    AssessedIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true),
                    DeterminedIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true),
                    DeterminedLocalIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true),
                    WithheldIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true),
                    WithheldLocalIncomeTax = table.Column<decimal>(type: "TEXT", nullable: true),
                    SettlementBalance = table.Column<decimal>(type: "TEXT", nullable: true),
                    CalculationBasisJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxCalculationResults", x => x.Id);
                    table.CheckConstraint("CK_TaxCalculationResults_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_TaxCalculationResults_SimulationScenarios_UserId_TaxYear_SimulationScenarioId",
                        columns: x => new { x.UserId, x.TaxYear, x.SimulationScenarioId },
                        principalTable: "SimulationScenarios",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TaxCalculationResults_TaxRuleSets_TaxYear_TaxRuleVersion",
                        columns: x => new { x.TaxYear, x.TaxRuleVersion },
                        principalTable: "TaxRuleSets",
                        principalColumns: new[] { "TaxYear", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TaxCalculationResults_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CardExpenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    FamilyMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: true),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceKey = table.Column<string>(type: "TEXT", nullable: true),
                    PaymentMethod = table.Column<int>(type: "INTEGER", nullable: false),
                    SpendingCategory = table.Column<int>(type: "INTEGER", nullable: false),
                    UserKind = table.Column<int>(type: "INTEGER", nullable: false),
                    MerchantName = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardExpenses", x => x.Id);
                    table.CheckConstraint("CK_CardExpenses_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_CardExpenses_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_CardExpenses_EvidenceKey", "\"EvidenceKey\" IS NULL OR length(trim(\"EvidenceKey\")) > 0");
                    table.CheckConstraint("CK_CardExpenses_EvidenceStatus", "\"EvidenceStatus\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_CardExpenses_FamilyUser", "\"UserKind\" <> 2 OR \"FamilyMemberId\" IS NOT NULL");
                    table.CheckConstraint("CK_CardExpenses_PaymentMethod", "\"PaymentMethod\" IN (0, 1, 2, 3)");
                    table.CheckConstraint("CK_CardExpenses_SpendingCategory", "\"SpendingCategory\" IN (0, 1, 2, 3, 4)");
                    table.CheckConstraint("CK_CardExpenses_UserKind", "\"UserKind\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_CardExpenses_FamilyMembers_UserId_TaxYear_FamilyMemberId",
                        columns: x => new { x.UserId, x.TaxYear, x.FamilyMemberId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CardExpenses_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DonationExpenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    FamilyMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: true),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceKey = table.Column<string>(type: "TEXT", nullable: true),
                    DonationCategory = table.Column<string>(type: "TEXT", nullable: true),
                    OrganizationName = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DonationExpenses", x => x.Id);
                    table.CheckConstraint("CK_DonationExpenses_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_DonationExpenses_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_DonationExpenses_EvidenceKey", "\"EvidenceKey\" IS NULL OR length(trim(\"EvidenceKey\")) > 0");
                    table.CheckConstraint("CK_DonationExpenses_EvidenceStatus", "\"EvidenceStatus\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_DonationExpenses_FamilyMembers_UserId_TaxYear_FamilyMemberId",
                        columns: x => new { x.UserId, x.TaxYear, x.FamilyMemberId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DonationExpenses_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EducationExpenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    FamilyMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: true),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceKey = table.Column<string>(type: "TEXT", nullable: true),
                    InstitutionName = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EducationExpenses", x => x.Id);
                    table.CheckConstraint("CK_EducationExpenses_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_EducationExpenses_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_EducationExpenses_EvidenceKey", "\"EvidenceKey\" IS NULL OR length(trim(\"EvidenceKey\")) > 0");
                    table.CheckConstraint("CK_EducationExpenses_EvidenceStatus", "\"EvidenceStatus\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_EducationExpenses_FamilyMembers_UserId_TaxYear_FamilyMemberId",
                        columns: x => new { x.UserId, x.TaxYear, x.FamilyMemberId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EducationExpenses_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HousingExpenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    FamilyMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: true),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceKey = table.Column<string>(type: "TEXT", nullable: true),
                    ExpenseCategory = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HousingExpenses", x => x.Id);
                    table.CheckConstraint("CK_HousingExpenses_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_HousingExpenses_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_HousingExpenses_EvidenceKey", "\"EvidenceKey\" IS NULL OR length(trim(\"EvidenceKey\")) > 0");
                    table.CheckConstraint("CK_HousingExpenses_EvidenceStatus", "\"EvidenceStatus\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_HousingExpenses_FamilyMembers_UserId_TaxYear_FamilyMemberId",
                        columns: x => new { x.UserId, x.TaxYear, x.FamilyMemberId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HousingExpenses_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InsuranceExpenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    FamilyMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: true),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceKey = table.Column<string>(type: "TEXT", nullable: true),
                    InsurerName = table.Column<string>(type: "TEXT", nullable: true),
                    ProductType = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InsuranceExpenses", x => x.Id);
                    table.CheckConstraint("CK_InsuranceExpenses_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_InsuranceExpenses_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_InsuranceExpenses_EvidenceKey", "\"EvidenceKey\" IS NULL OR length(trim(\"EvidenceKey\")) > 0");
                    table.CheckConstraint("CK_InsuranceExpenses_EvidenceStatus", "\"EvidenceStatus\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_InsuranceExpenses_FamilyMembers_UserId_TaxYear_FamilyMemberId",
                        columns: x => new { x.UserId, x.TaxYear, x.FamilyMemberId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InsuranceExpenses_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MedicalExpenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    FamilyMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: true),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceKey = table.Column<string>(type: "TEXT", nullable: true),
                    IndemnityInsurancePayment = table.Column<decimal>(type: "TEXT", nullable: true),
                    OtherReimbursementAmount = table.Column<decimal>(type: "TEXT", nullable: true),
                    ProviderName = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedicalExpenses", x => x.Id);
                    table.CheckConstraint("CK_MedicalExpenses_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_MedicalExpenses_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_MedicalExpenses_EvidenceKey", "\"EvidenceKey\" IS NULL OR length(trim(\"EvidenceKey\")) > 0");
                    table.CheckConstraint("CK_MedicalExpenses_EvidenceStatus", "\"EvidenceStatus\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_MedicalExpenses_FamilyMembers_UserId_TaxYear_FamilyMemberId",
                        columns: x => new { x.UserId, x.TaxYear, x.FamilyMemberId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MedicalExpenses_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PensionContributions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    FamilyMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Amount = table.Column<decimal>(type: "TEXT", nullable: true),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Eligibility = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    EvidenceKey = table.Column<string>(type: "TEXT", nullable: true),
                    AccountType = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PensionContributions", x => x.Id);
                    table.CheckConstraint("CK_PensionContributions_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_PensionContributions_Eligibility", "\"Eligibility\" IN (0, 1, 2)");
                    table.CheckConstraint("CK_PensionContributions_EvidenceKey", "\"EvidenceKey\" IS NULL OR length(trim(\"EvidenceKey\")) > 0");
                    table.CheckConstraint("CK_PensionContributions_EvidenceStatus", "\"EvidenceStatus\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_PensionContributions_FamilyMembers_UserId_TaxYear_FamilyMemberId",
                        columns: x => new { x.UserId, x.TaxYear, x.FamilyMemberId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PensionContributions_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnnualIncomeSummaries_UserId_TaxYear_DataKind",
                table: "AnnualIncomeSummaries",
                columns: new[] { "UserId", "TaxYear", "DataKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CardExpenses_UserId_TaxYear_DataKind_EvidenceKey",
                table: "CardExpenses",
                columns: new[] { "UserId", "TaxYear", "DataKind", "EvidenceKey" },
                unique: true,
                filter: "\"EvidenceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CardExpenses_UserId_TaxYear_FamilyMemberId",
                table: "CardExpenses",
                columns: new[] { "UserId", "TaxYear", "FamilyMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_DonationExpenses_UserId_TaxYear_DataKind_EvidenceKey",
                table: "DonationExpenses",
                columns: new[] { "UserId", "TaxYear", "DataKind", "EvidenceKey" },
                unique: true,
                filter: "\"EvidenceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DonationExpenses_UserId_TaxYear_FamilyMemberId",
                table: "DonationExpenses",
                columns: new[] { "UserId", "TaxYear", "FamilyMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_EducationExpenses_UserId_TaxYear_DataKind_EvidenceKey",
                table: "EducationExpenses",
                columns: new[] { "UserId", "TaxYear", "DataKind", "EvidenceKey" },
                unique: true,
                filter: "\"EvidenceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EducationExpenses_UserId_TaxYear_FamilyMemberId",
                table: "EducationExpenses",
                columns: new[] { "UserId", "TaxYear", "FamilyMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_FamilyMembers_UserId_TaxYear_HouseholdId",
                table: "FamilyMembers",
                columns: new[] { "UserId", "TaxYear", "HouseholdId" });

            migrationBuilder.CreateIndex(
                name: "IX_FamilyMembers_UserId_TaxYear_PersonId",
                table: "FamilyMembers",
                columns: new[] { "UserId", "TaxYear", "PersonId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FamilyMembers_UserId_TaxYear_Relationship_NormalizedDisplayName_BirthDate",
                table: "FamilyMembers",
                columns: new[] { "UserId", "TaxYear", "Relationship", "NormalizedDisplayName", "BirthDate" },
                unique: true,
                filter: "\"BirthDate\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_HousingExpenses_UserId_TaxYear_DataKind_EvidenceKey",
                table: "HousingExpenses",
                columns: new[] { "UserId", "TaxYear", "DataKind", "EvidenceKey" },
                unique: true,
                filter: "\"EvidenceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_HousingExpenses_UserId_TaxYear_FamilyMemberId",
                table: "HousingExpenses",
                columns: new[] { "UserId", "TaxYear", "FamilyMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_ImportHistories_UserId_TaxYear",
                table: "ImportHistories",
                columns: new[] { "UserId", "TaxYear" });

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceExpenses_UserId_TaxYear_DataKind_EvidenceKey",
                table: "InsuranceExpenses",
                columns: new[] { "UserId", "TaxYear", "DataKind", "EvidenceKey" },
                unique: true,
                filter: "\"EvidenceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceExpenses_UserId_TaxYear_FamilyMemberId",
                table: "InsuranceExpenses",
                columns: new[] { "UserId", "TaxYear", "FamilyMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_MedicalExpenses_UserId_TaxYear_DataKind_EvidenceKey",
                table: "MedicalExpenses",
                columns: new[] { "UserId", "TaxYear", "DataKind", "EvidenceKey" },
                unique: true,
                filter: "\"EvidenceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MedicalExpenses_UserId_TaxYear_FamilyMemberId",
                table: "MedicalExpenses",
                columns: new[] { "UserId", "TaxYear", "FamilyMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_MonthlySalaries_UserId_TaxYear_EmploymentRecordId_Month_DataKind",
                table: "MonthlySalaries",
                columns: new[] { "UserId", "TaxYear", "EmploymentRecordId", "Month", "DataKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PensionContributions_UserId_TaxYear_DataKind_EvidenceKey",
                table: "PensionContributions",
                columns: new[] { "UserId", "TaxYear", "DataKind", "EvidenceKey" },
                unique: true,
                filter: "\"EvidenceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PensionContributions_UserId_TaxYear_FamilyMemberId",
                table: "PensionContributions",
                columns: new[] { "UserId", "TaxYear", "FamilyMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxCalculationResults_TaxYear_TaxRuleVersion",
                table: "TaxCalculationResults",
                columns: new[] { "TaxYear", "TaxRuleVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxCalculationResults_UserId_TaxYear_SimulationScenarioId",
                table: "TaxCalculationResults",
                columns: new[] { "UserId", "TaxYear", "SimulationScenarioId" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxReductionRecords_UserId_TaxYear_DeductionCode_DataKind",
                table: "TaxReductionRecords",
                columns: new[] { "UserId", "TaxYear", "DeductionCode", "DataKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TaxYearProfiles_TaxYear_TaxRuleVersion",
                table: "TaxYearProfiles",
                columns: new[] { "TaxYear", "TaxRuleVersion" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AnnualIncomeSummaries");

            migrationBuilder.DropTable(
                name: "CardExpenses");

            migrationBuilder.DropTable(
                name: "DonationExpenses");

            migrationBuilder.DropTable(
                name: "EducationExpenses");

            migrationBuilder.DropTable(
                name: "HousingExpenses");

            migrationBuilder.DropTable(
                name: "ImportHistories");

            migrationBuilder.DropTable(
                name: "InsuranceExpenses");

            migrationBuilder.DropTable(
                name: "MedicalExpenses");

            migrationBuilder.DropTable(
                name: "MonthlySalaries");

            migrationBuilder.DropTable(
                name: "PensionContributions");

            migrationBuilder.DropTable(
                name: "TaxCalculationResults");

            migrationBuilder.DropTable(
                name: "TaxReductionRecords");

            migrationBuilder.DropTable(
                name: "EmploymentRecords");

            migrationBuilder.DropTable(
                name: "FamilyMembers");

            migrationBuilder.DropTable(
                name: "SimulationScenarios");

            migrationBuilder.DropTable(
                name: "Households");

            migrationBuilder.DropTable(
                name: "TaxYearProfiles");

            migrationBuilder.DropTable(
                name: "TaxRuleSets");

            migrationBuilder.DropTable(
                name: "UserProfiles");
        }
    }
}
