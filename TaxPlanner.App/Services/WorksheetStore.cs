using System.Globalization;
using System.Text.Json;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;

namespace TaxPlanner.App.Services;

public sealed record OpenWorksheet(SettlementWorksheet? Record, WorksheetDocument Document);

public sealed class WorksheetStore(ITaxDataRepository repository)
{
    public async Task<OpenWorksheet> LoadAsync(TaxYearScope scope, DataKind kind)
    {
        var records = await repository.ListAsync<SettlementWorksheet>(scope);
        var record = records.SingleOrDefault(item => item.DataKind == kind);
        if (record is not null)
        {
            try
            {
                var doc = JsonSerializer.Deserialize<WorksheetDocument>(record.Document);
                if (doc is { Version: 1, Sections: not null, Reviewed: not null, AnnualByJob: not null }
                    && doc.Sections.Values.All(entries => entries is not null && entries.All(entry => entry is { Values: not null })))
                {
                    return new(record, doc);
                }
            }
            catch (JsonException)
            {
                // 손상된 문서를 빈 데이터로 교체하지 않는다.
            }

            throw new TaxDataException("저장된 공제 자료의 형식을 읽을 수 없습니다. 원본은 보존되어 있습니다.");
        }

        var card = repository.ListAsync<CardExpense>(scope);
        var insurance = repository.ListAsync<InsuranceExpense>(scope);
        var medical = repository.ListAsync<MedicalExpense>(scope);
        var education = repository.ListAsync<EducationExpense>(scope);
        var housing = repository.ListAsync<HousingExpense>(scope);
        var pension = repository.ListAsync<PensionContribution>(scope);
        var donation = repository.ListAsync<DonationExpense>(scope);
        var reduction = repository.ListAsync<TaxReductionRecord>(scope);
        await Task.WhenAll(card, insurance, medical, education, housing, pension, donation, reduction);

        var document = new WorksheetDocument();
        Import("card", card.Result, row => Values(row.Id, ("receipt", row.EvidenceKey), ("date", row.PaidOn),
            ("amount", row.Amount), ("family", row.FamilyMemberId), ("method", row.PaymentMethod), ("category", row.SpendingCategory),
            ("legacy", row.MerchantName)));
        Import("insurance", insurance.Result, row => Expense(row, ("legacy", row.ProductType ?? row.InsurerName)));
        Import("medical", medical.Result, row => Expense(row, ("legacy", row.ProviderName), ("indemnity", row.IndemnityInsurancePayment),
            ("reimbursement", row.OtherReimbursementAmount)));
        Import("education", education.Result, row => Expense(row, ("legacy", row.InstitutionName)));
        Import("donations", donation.Result, row => Expense(row, ("legacy", row.DonationCategory ?? row.OrganizationName), ("year", row.PaidOn?.Year)));
        // 기존 자유입력 분류를 세법 항목에 임의 매핑하지 않고 확인 자료로 노출한다.
        Import("legacyHousing", housing.Result, row => Expense(row, ("legacy", row.ExpenseCategory)));
        Import("legacyPension", pension.Result, row => Expense(row, ("legacy", row.AccountType)));
        document.Sections["legacyReduction"] = reduction.Result.Where(row => row.DataKind == kind)
            .Select(row => Values(row.Id, ("legacy", row.DeductionCode), ("amount", row.Amount))).ToList();
        return new(null, document);

        void Import<T>(string key, IReadOnlyList<T> source, Func<T, EntryData> map) where T : IDeductionExpense
        {
            var rows = source.Where(row => row.DataKind == kind).Select(map).ToList();
            if (rows.Count > 0) { document.Sections.Add(key, rows); }
        }
    }

    public async Task<SettlementWorksheet> SaveAsync(TaxYearScope scope, DataKind kind, SettlementWorksheet? existing,
        WorksheetDocument document)
    {
        var json = JsonSerializer.Serialize(document);
        var row = new SettlementWorksheet
        {
            Id = existing?.Id ?? Guid.NewGuid(), UserId = scope.UserId, TaxYear = scope.TaxYear,
            DataKind = kind, Document = json, Revision = existing?.Revision ?? Guid.NewGuid(),
        };
        if (existing is null)
        {
            await repository.AddAsync(scope, row);
            return row;
        }

        if (!await repository.UpdateAsync(scope, row)
            || await repository.GetAsync<SettlementWorksheet>(scope, row.Id) is not { } saved
            || saved.Document != json)
        {
            throw new TaxDataException("공제 자료가 다른 창에서 변경되었습니다. 다시 열어 내용을 확인해 주세요.");
        }

        return saved;
    }

    public static EntryData Values(Guid id, params (string Key, object? Value)[] values)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in values)
        {
            var text = value switch
            {
                null => null,
                DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IFormattable format => format.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString(),
            };
            if (!string.IsNullOrEmpty(text)) { fields[key] = text; }
        }

        return new(id, fields);
    }

    private static EntryData Expense(IDeductionExpense row, params (string Key, object? Value)[] extra) => Values(row.Id,
        [("receipt", row.EvidenceKey), ("date", row.PaidOn), ("amount", row.Amount), ("family", row.FamilyMemberId),
            ("eligible", row.EvidenceStatus == EvidenceStatus.Provided ? row.Eligibility : EligibilityStatus.Unknown), .. extra]);
}
