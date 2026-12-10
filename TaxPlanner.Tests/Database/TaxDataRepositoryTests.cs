using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using Xunit;

namespace TaxPlanner.Tests.Database;

public sealed class TaxDataRepositoryTests
{
    [Fact]
    public async Task ManagesUserYearAndAnnualRecordThroughCrud()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var ct = TestContext.Current.CancellationToken;

        var user = Assert.IsType<UserProfile>(await repository.GetUserAsync(scope.UserId, ct));
        user.DisplayName = "수정된 테스트 사용자";
        await repository.SaveUserAsync(user, ct);
        Assert.Equal(user.DisplayName, Assert.Single(await repository.ListUsersAsync(ct)).DisplayName);

        var year = Assert.IsType<TaxYearProfile>(await repository.GetYearAsync(scope, ct));
        year.IsHeadOfHousehold = true;
        await repository.SaveYearAsync(scope, year, ct);
        Assert.True(Assert.Single(await repository.ListYearsAsync(scope.UserId, ct)).IsHeadOfHousehold);

        var employment = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        employment.CompanyName = "수정된 테스트 근무지";
        Assert.True(await repository.UpdateAsync(scope, employment, ct));
        Assert.Equal(employment.CompanyName,
            (await repository.GetAsync<EmploymentRecord>(scope, employment.Id, ct))?.CompanyName);

        Assert.True(await repository.DeleteAsync<EmploymentRecord>(scope, employment.Id, ct));
        Assert.Null(await repository.GetAsync<EmploymentRecord>(scope, employment.Id, ct));
        Assert.True(await repository.DeleteYearAsync(scope, ct));
        Assert.Null(await repository.GetYearAsync(scope, ct));
        Assert.True(await repository.DeleteUserAsync(scope.UserId, ct));
        Assert.Null(await repository.GetUserAsync(scope.UserId, ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CannotReadUpdateOrDeleteRecordsOutsideTheRequestedScope(bool otherUser)
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var owner = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var other = otherUser
            ? await SqliteTestDatabase.CreateTaxYearAsync(repository)
            : await SqliteTestDatabase.CreateTaxYearAsync(repository, owner.TaxYear - 1, owner.UserId);

        var record = await SqliteTestDatabase.CreateEmploymentAsync(repository, owner);
        var spoofedRecord = new EmploymentRecord
        {
            Id = record.Id,
            UserId = other.UserId,
            TaxYear = other.TaxYear,
            CompanyName = "다른 범위의 변경",
            HiredOn = new DateOnly(other.TaxYear, 1, 1),
            Role = EmploymentRole.Primary,
        };

        Assert.Empty(await repository.ListAsync<EmploymentRecord>(other, ct));
        Assert.Null(await repository.GetAsync<EmploymentRecord>(other, record.Id, ct));
        await Assert.ThrowsAsync<TaxDataException>(() => repository.AddAsync(other, record, ct));
        Assert.False(await repository.UpdateAsync(other, spoofedRecord, ct));
        Assert.False(await repository.DeleteAsync<EmploymentRecord>(other, record.Id, ct));
        Assert.Equal(record.CompanyName,
            (await repository.GetAsync<EmploymentRecord>(owner, record.Id, ct))?.CompanyName);
    }

    [Fact]
    public async Task RejectsDuplicateFamilyAndDeductionEntriesWithinTheSameScope()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var personId = Guid.NewGuid();
        var member = SqliteTestDatabase.NewFamilyMember(scope, personId);
        await repository.AddAsync(scope, member, ct);

        await Assert.ThrowsAsync<TaxDataException>(
            () => repository.AddAsync(scope, SqliteTestDatabase.NewFamilyMember(scope, personId), ct));
        await Assert.ThrowsAsync<TaxDataException>(
            () => repository.AddAsync(scope, SqliteTestDatabase.NewFamilyMember(scope, Guid.NewGuid()), ct));
        Assert.Single(await repository.ListAsync<FamilyMember>(scope, ct));

        var healthVisit = NewMedicalExpense(scope, member.Id);
        await repository.AddAsync(scope, healthVisit, ct);
        await Assert.ThrowsAsync<TaxDataException>(
            () => repository.AddAsync(scope, NewMedicalExpense(scope, member.Id), ct));

        var savedVisit = Assert.Single(await repository.ListAsync<MedicalExpense>(scope, ct));
        Assert.Equal(75_000m, savedVisit.Amount);
        Assert.Equal(20_000m, savedVisit.IndemnityInsurancePayment);
        Assert.Equal(5_000m, savedVisit.OtherReimbursementAmount);
        Assert.Equal(EligibilityStatus.Unknown, savedVisit.Eligibility);
        Assert.Equal(EvidenceStatus.Provided, savedVisit.EvidenceStatus);

        var other = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var otherMember = SqliteTestDatabase.NewFamilyMember(other, personId);
        await repository.AddAsync(other, otherMember, ct);
        await repository.AddAsync(other, NewMedicalExpense(other, otherMember.Id), ct);
        Assert.Single(await repository.ListAsync<MedicalExpense>(other, ct));
    }

    [Fact]
    public async Task ProtectsRecordsWhenDeletingAParentWithExistingData()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var employment = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);

        await Assert.ThrowsAsync<TaxDataException>(() => repository.DeleteYearAsync(scope, ct));
        await Assert.ThrowsAsync<TaxDataException>(() => repository.DeleteUserAsync(scope.UserId, ct));

        Assert.NotNull(await repository.GetUserAsync(scope.UserId, ct));
        Assert.NotNull(await repository.GetYearAsync(scope, ct));
        Assert.NotNull(await repository.GetAsync<EmploymentRecord>(scope, employment.Id, ct));
    }

    [Fact]
    public async Task StoresCardPaymentMethodSeparatelyFromSpecialSpendingAndActualUser()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var member = SqliteTestDatabase.NewFamilyMember(scope, Guid.NewGuid());
        await repository.AddAsync(scope, member, ct);
        var card = new CardExpense
        {
            UserId = scope.UserId,
            TaxYear = scope.TaxYear,
            FamilyMemberId = member.Id,
            Amount = 32_100m,
            PaymentMethod = CardPaymentMethod.CreditCard,
            SpendingCategory = CardSpendingCategory.TraditionalMarket,
            UserKind = CardUserKind.FamilyMember,
            MerchantName = "테스트 가맹점",
        };
        await repository.AddAsync(scope, card, ct);

        var saved = Assert.Single(await repository.ListAsync<CardExpense>(scope, ct));
        Assert.Equal(CardPaymentMethod.CreditCard, saved.PaymentMethod);
        Assert.Equal(CardSpendingCategory.TraditionalMarket, saved.SpendingCategory);
        Assert.Equal(CardUserKind.FamilyMember, saved.UserKind);
        Assert.Equal(member.Id, saved.FamilyMemberId);
        Assert.Equal(card.MerchantName, saved.MerchantName);
    }

    [Fact]
    public async Task RejectsEquivalentDeductionCodesAndSeparatesDataKinds()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);

        await repository.AddAsync(scope, Reduction("credit-test", DataKind.Actual), ct);
        await Assert.ThrowsAsync<TaxDataException>(
            () => repository.AddAsync(scope, Reduction(" CREDIT-TEST ", DataKind.Actual), ct));
        await repository.AddAsync(scope, Reduction("credit-test", DataKind.Estimated), ct);
        var saved = await repository.ListAsync<TaxReductionRecord>(scope, ct);
        Assert.All(saved, record => Assert.Equal("CREDIT-TEST", record.DeductionCode));
        Assert.Contains(saved, record => record.DataKind == DataKind.Actual);
        Assert.Contains(saved, record => record.DataKind == DataKind.Estimated);

        TaxReductionRecord Reduction(string deductionCode, DataKind kind) => new()
        {
            UserId = scope.UserId,
            TaxYear = scope.TaxYear,
            DataKind = kind,
            DeductionCode = deductionCode,
        };
    }

    [Fact]
    public async Task LinkedRuleSetsMustMatchTheYearAndPreserveTheOriginalVersion()
    {
        const string version = "synthetic-v1";
        const string original = """{"fixture":"original"}""";
        const string revised = """{"fixture":"revised"}""";
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        await repository.SaveRuleSetAsync(new TaxRuleSet
        {
            TaxYear = scope.TaxYear - 1,
            Version = version,
            JsonContent = original,
        }, ct);
        var year = new TaxYearProfile
        {
            UserId = scope.UserId,
            TaxYear = scope.TaxYear,
            TaxRuleVersion = version,
        };

        await Assert.ThrowsAsync<TaxDataException>(() => repository.SaveYearAsync(scope, year, ct));
        var rule = new TaxRuleSet { TaxYear = scope.TaxYear, Version = version, JsonContent = original };
        await repository.SaveRuleSetAsync(rule, ct);
        await repository.SaveYearAsync(scope, year, ct);
        await Assert.ThrowsAsync<TaxDataException>(() => repository.DeleteRuleSetAsync(scope.TaxYear, version, ct));

        rule.JsonContent = revised;
        await Assert.ThrowsAsync<TaxDataException>(() => repository.SaveRuleSetAsync(rule, ct));
        var saved = Assert.IsType<TaxRuleSet>(await repository.GetRuleSetAsync(scope.TaxYear, version, ct));
        Assert.Equal(original, saved.JsonContent);

        saved.SourceReference = "synthetic-document-reference";
        await repository.SaveRuleSetAsync(saved, ct);
        var updated = Assert.Single(await repository.ListRuleSetsAsync(scope.TaxYear, ct));
        Assert.Equal(saved.SourceReference, updated.SourceReference);
        await repository.SaveRuleSetAsync(new TaxRuleSet
        {
            TaxYear = scope.TaxYear,
            Version = "synthetic-v2",
            JsonContent = revised,
        }, ct);
        Assert.Equal(version, (await repository.GetYearAsync(scope, ct))?.TaxRuleVersion);
    }

    private static MedicalExpense NewMedicalExpense(TaxYearScope scope, Guid familyMemberId) => new()
    {
        UserId = scope.UserId,
        TaxYear = scope.TaxYear,
        FamilyMemberId = familyMemberId,
        EvidenceKey = "receipt-test-01",
        EvidenceStatus = EvidenceStatus.Provided,
        Amount = 75_000m,
        IndemnityInsurancePayment = 20_000m,
        OtherReimbursementAmount = 5_000m,
    };
}
