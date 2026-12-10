using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Export;
using TaxPlanner.Infrastructure.Import;

namespace TaxPlanner.App.ViewModels;

public sealed partial class ImportPreviewRow(ImportDraft source) : ObservableObject
{
    private string category = source.Category;
    private readonly Dictionary<string, string> values = new(source.Values, StringComparer.Ordinal);
    [ObservableProperty] private bool include = !source.RequiresReview;
    [ObservableProperty] private bool sourceConfirmed;
    [ObservableProperty] private string state = "비교 필요";
    [ObservableProperty] private string reason = "";
    [ObservableProperty] private string existing = "";

    public ImportOrigin Origin => source.Origin;
    public string CategoryLabel => ImportLayout.Find(category)?.Label ?? "종류 확인";
    public bool RequiresReview => source.RequiresReview;
    public bool HasSourceValues => source.SourceValues is { Count: > 0 };
    public string SourceValues => string.Join(Environment.NewLine, (source.SourceValues ?? []).Select(item => $"{item.Label} · {item.Value}"));
    public string Category => category;
    public string Summary => string.Join(" · ", values.Where(pair => pair.Key is not "user" && !string.IsNullOrWhiteSpace(pair.Value))
        .Select(pair => pair.Value).Take(7));
    public string Read(string key) => values.GetValueOrDefault(key) ?? "";

    public void ChangeCategory(string value)
    {
        if (category == value) { return; }
        category = value;
        OnPropertyChanged(nameof(CategoryLabel));
    }

    public void ChangeValue(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) { values.Remove(key); }
        else { values[key] = key is "user" or "job" or "family" or "receipt" or "receipts" or "birthKey" or "code"
            ? PdfImportService.RedactNationalNumber(value) : value; }
        OnPropertyChanged(nameof(Summary));
    }

    public ImportSelection Snapshot() => new(source with { Category = category, Values = new Dictionary<string, string>(values) }, Include, SourceConfirmed);
}

public sealed partial class ImportEditorField(ImportColumn column, string initial, IReadOnlyList<string> options) : ObservableObject
{
    public string Key => column.Key;
    public string Label => column.Label;
    public IReadOnlyList<string> Options => options;
    [ObservableProperty] private string value = initial;
}

public sealed record ImportHistoryRow(ImportHistoryEntry Item)
{
    public string Format => Item.Format?.ToString() ?? "기존 이력";
    public string Date => Item.ImportedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string Status => Item.ReversedAtUtc.HasValue ? "취소됨" : Item.Status switch
    {
        ImportStatus.Succeeded => "적용됨", ImportStatus.PartiallySucceeded => "일부 적용", ImportStatus.Failed => "실패", _ => "확인 필요",
    };
    public string Sources => string.Join(Environment.NewLine, Item.Origins.Select(origin => origin.Location));
}

public sealed partial class ImportWorkspaceViewModel(FileImportService files, ImportValidationService validation,
    ImportHistoryService history, ExcelImportService templates, ExcelSettlementExport export) : ObservableObject
{
    private TaxYearScope? scope;
    private DataKind kind;
    private IReadOnlyList<EmploymentRecord> jobs = [];
    private IReadOnlyList<FamilyMember> family = [];
    private FileImportDocument? document;
    private ImportApplyPlan? plan;
    private CancellationTokenSource? cancellable;

    public Func<Task>? ReloadWorkspace { private get; set; }
    public IReadOnlyList<ImportTable> Categories => ImportLayout.Tables;

    [ObservableProperty] private bool busy;
    [ObservableProperty] private string status = "불러올 파일을 선택해 주세요.";
    [ObservableProperty] private string scopeLabel = "";
    [ObservableProperty] private string fileLabel = "";
    [ObservableProperty] private IReadOnlyList<string> notices = [];
    [ObservableProperty] private IReadOnlyList<ImportPreviewRow> rows = [];
    [ObservableProperty] private IReadOnlyList<ImportPdfPage> pdfPages = [];
    [ObservableProperty] private ImportPdfPage? selectedPage;
    [ObservableProperty] private ImportPreviewRow? selectedRow;
    [ObservableProperty] private ImportTable? selectedCategory;
    [ObservableProperty] private IReadOnlyList<ImportEditorField> fields = [];
    [ObservableProperty] private IReadOnlyList<ImportHistoryRow> historyRows = [];
    [ObservableProperty] private ImportHistoryRow? selectedHistory;

    public bool CanEdit => !Busy && scope is not null;
    public bool HasFile => document is not null;
    public bool HasPdf => document?.Format == ImportFileFormat.Pdf;
    public bool CanApply => CanEdit && plan is not null;
    public bool CanUndo => CanEdit && SelectedHistory?.Item.CanUndo == true;
    public string SelectedPageText => SelectedPage is { } page ? string.Join(Environment.NewLine, page.Lines) : "";

    public async Task SetContextAsync(TaxYearScope? value, DataKind dataKind, string label,
        IReadOnlyList<EmploymentRecord> employments, IReadOnlyList<FamilyMember> relatives)
    {
        if (scope != value || kind != dataKind) { Reset(); }
        scope = value;
        kind = dataKind;
        jobs = employments;
        family = relatives;
        ScopeLabel = label;
        OnPropertyChanged(nameof(CanEdit));
        if (scope is { } selected)
        {
            try { await ReloadHistoryAsync(selected); }
            catch (Exception) { Status = "이력을 읽지 못했습니다. 저장 상태를 확인해 주세요."; }
        }
        else { HistoryRows = []; SelectedHistory = null; }
    }

    public Task AnalyzeAsync(string path) => RunAsync(async (selected, token) =>
    {
        Reset();
        Status = "파일을 로컬에서 분석 중입니다.";
        document = await files.ReadAsync(path, token);
        FileLabel = $"{document.Format} · {document.Rows.Count}개 추출 행";
        var years = document.Rows.Select(row => row.Values.GetValueOrDefault("year")).OfType<string>().Distinct().Take(8).ToArray();
        if (years.Length > 0) { FileLabel += $" · 감지된 귀속연도 {string.Join(", ", years)}"; }
        Notices = document.Notices;
        PdfPages = document.PdfPages ?? [];
        SelectedPage = PdfPages.FirstOrDefault();
        Rows = document.Rows.Select(row => Observe(new(row))).ToArray();
        SelectedRow = Rows.FirstOrDefault();
        OnPropertyChanged(nameof(HasFile));
        OnPropertyChanged(nameof(HasPdf));
        if (Rows.Count > 0) { await ReviewCoreAsync(selected, token); }
        else { Status = "원문을 보며 추가할 항목을 입력할 수 있습니다."; }
    }, canCancel: true);

    [RelayCommand]
    private Task ReviewAsync() => RunAsync(ReviewCoreAsync, canCancel: true);

    private async Task ReviewCoreAsync(TaxYearScope selected, CancellationToken token)
    {
        if (document is not { } file || Rows.Count == 0) { Status = "비교할 행을 먼저 추가해 주세요."; return; }
        Invalidate();
        var snapshot = Rows.Select(row => row.Snapshot()).ToArray();
        var report = await Task.Run(() => validation.ReviewAsync(selected, kind, file, snapshot, token), token);
        for (var index = 0; index < Rows.Count; index++)
        {
            var row = Rows[index];
            var review = report.Rows[index];
            row.State = review.State switch
            {
                ImportRowState.Ready => "적용 가능", ImportRowState.Duplicate => "중복 건너뜀", ImportRowState.Conflict => "기존 값 충돌",
                ImportRowState.Invalid => "입력 확인", _ => "원본 확인",
            };
            row.Reason = review.Reason;
            row.Existing = review.Existing;
        }
        plan = report.Plan;
        Status = report.DuplicateFile ? "이미 적용한 파일입니다. 해당 이력을 취소한 뒤 다시 불러올 수 있습니다."
            : plan is { } prepared ? $"검토 완료 · {prepared.RecordCount}개 적용 가능 · {prepared.SelectedCount - prepared.RecordCount}개 중복 건너뜀"
            : "체크한 행의 누락·충돌을 수정하거나 해당 행의 선택을 해제하고 다시 비교하세요.";
        OnPropertyChanged(nameof(CanApply));
    }

    public Task ApplyConfirmedAsync() => RunAsync(async (selected, token) =>
    {
        if (plan is not { } prepared) { return; }
        Invalidate();
        await history.ApplyAsync(prepared, token);
        Reset();
        Status = $"{prepared.RecordCount}개 행을 저장했습니다.";
        await RefreshAfterSaveAsync(selected);
    });

    public Task UndoConfirmedAsync() => RunAsync(async (selected, token) =>
    {
        if (SelectedHistory?.Item is not { CanUndo: true } item) { return; }
        Invalidate();
        await history.UndoAsync(selected, kind, item.Id, token);
        Status = "선택한 가져오기를 취소하고 이전 값을 복구했습니다.";
        await RefreshAfterSaveAsync(selected);
    });

    private async Task RefreshAfterSaveAsync(TaxYearScope selected)
    {
        try
        {
            if (ReloadWorkspace is not null) { await ReloadWorkspace(); }
            await ReloadHistoryAsync(selected);
        }
        catch (Exception) { Status += " 화면을 새로 열어 최신 자료를 확인해 주세요."; }
    }

    public Task WriteTemplateAsync(string path) => RunAsync(async (selected, _) =>
    {
        await WriteExcelAsync(path, stream => templates.WriteTemplate(stream, selected.TaxYear));
        Status = "연말정산 입력용 엑셀 템플릿을 저장했습니다.";
    });

    public Task WriteResultAsync(string path, AnnualSettlementResult? result, string basis) => RunAsync(async (selected, _) =>
    {
        if (result is null || result.TaxYear != selected.TaxYear || result.DataKind != kind)
            throw new TaxDataException("현재 귀속연도의 계산 결과를 먼저 열어 주세요.");
        await WriteExcelAsync(path, stream => export.Write(stream, result, basis));
        Status = "현재 계산 결과를 엑셀로 저장했습니다.";
    });

    [RelayCommand]
    private void AddRow()
    {
        if (!CanEdit || document is null || Rows.Count >= ImportLayout.MaximumRows) { return; }
        var page = SelectedPage?.Number;
        var row = new ImportPreviewRow(new("", new Dictionary<string, string>(),
            new(page.HasValue ? $"PDF {page}쪽 · 직접 지정" : "직접 추가", page), document.Format == ImportFileFormat.Pdf));
        Rows = [.. Rows, Observe(row)];
        SelectedRow = row;
        Invalidate();
    }

    [RelayCommand]
    private void CancelOperation() => cancellable?.Cancel();

    [RelayCommand]
    private void Discard()
    {
        if (CanEdit) { Reset(); }
    }

    private ImportPreviewRow Observe(ImportPreviewRow row)
    {
        row.PropertyChanged += PreviewChanged;
        return row;
    }

    partial void OnBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanUndo));
    }

    partial void OnSelectedHistoryChanged(ImportHistoryRow? value) => OnPropertyChanged(nameof(CanUndo));
    partial void OnSelectedPageChanged(ImportPdfPage? value) => OnPropertyChanged(nameof(SelectedPageText));

    partial void OnSelectedRowChanged(ImportPreviewRow? value)
    {
        SelectedCategory = ImportLayout.Find(value?.Category);
        RefreshFields();
        if (value?.Origin.PdfPage is int page) { SelectedPage = PdfPages.FirstOrDefault(item => item.Number == page); }
    }

    partial void OnSelectedCategoryChanged(ImportTable? value)
    {
        if (SelectedRow is { } row && value is not null && row.Category != value.Category)
        {
            row.ChangeCategory(value.Category);
            Invalidate();
        }
        RefreshFields();
    }

    private void RefreshFields()
    {
        foreach (var field in Fields) { field.PropertyChanged -= FieldChanged; }
        if (SelectedRow is not { } row || SelectedCategory is not { } table) { Fields = []; return; }
        var specs = ImportMappingService.Section(table.Category)?.Fields;
        Fields = ImportMappingService.EditableColumns(table).Select(column => new ImportEditorField(column, row.Read(column.Key), column.Key switch
        {
            "job" => jobs.Select(job => job.CompanyName).Distinct().ToArray(),
            "family" => family.Select(member => member.DisplayName).Distinct().ToArray(),
            _ => specs?.FirstOrDefault(field => ImportMappingService.ImportKey(field.Key, table.Category) == column.Key)
                ?.Choices?.Select(option => option.Label).ToArray() ?? [],
        })).ToArray();
        foreach (var field in Fields) { field.PropertyChanged += FieldChanged; }
    }

    private void FieldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is ImportEditorField field && args.PropertyName == nameof(ImportEditorField.Value))
            SelectedRow?.ChangeValue(field.Key, field.Value);
    }

    private void PreviewChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ImportPreviewRow.Include) or nameof(ImportPreviewRow.SourceConfirmed) or nameof(ImportPreviewRow.Summary))
            Invalidate();
    }

    private void Invalidate()
    {
        if (plan is null) { return; }
        plan = null;
        Status = "변경된 선택과 값을 다시 비교해 주세요.";
        OnPropertyChanged(nameof(CanApply));
    }

    private void Reset()
    {
        foreach (var row in Rows) { row.PropertyChanged -= PreviewChanged; }
        Rows = [];
        document = null;
        plan = null;
        SelectedRow = null;
        FileLabel = "";
        Notices = [];
        PdfPages = [];
        SelectedPage = null;
        Status = "불러올 파일을 선택해 주세요.";
        OnPropertyChanged(nameof(HasFile));
        OnPropertyChanged(nameof(HasPdf));
        OnPropertyChanged(nameof(CanApply));
    }

    private async Task ReloadHistoryAsync(TaxYearScope selected) =>
        HistoryRows = (await history.ListAsync(selected, kind)).Select(item => new ImportHistoryRow(item)).ToArray();

    private async Task RunAsync(Func<TaxYearScope, CancellationToken, Task> action, bool canCancel = false)
    {
        if (!CanEdit || scope is not { } selected) { return; }
        Busy = true;
        using var cancellation = canCancel ? new CancellationTokenSource() : null;
        cancellable = cancellation;
        try { await action(selected, cancellation?.Token ?? CancellationToken.None); }
        catch (TaxDataException error) { Status = error.Message; }
        catch (OperationCanceledException) { Status = "파일 분석 또는 비교를 취소했습니다."; }
        catch (Exception) { Status = "파일 또는 저장 자료를 처리하지 못했습니다. 상태를 확인해 주세요."; }
        finally { cancellable = null; Busy = false; }
    }

    private static Task WriteExcelAsync(string path, Action<Stream> write) => Task.Run(() =>
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temporary = Path.Combine(directory, $".taxplanner-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { write(stream); }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) { File.Delete(temporary); } }
    });
}
