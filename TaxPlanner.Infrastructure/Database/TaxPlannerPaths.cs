namespace TaxPlanner.Infrastructure.Database;

public sealed class TaxPlannerPaths(string root)
{
    public string Data => Path.Combine(root, "Data");
    public string Backups => Path.Combine(root, "Backups");
    public string Logs => Path.Combine(root, "Logs");
    public string Settings => Path.Combine(root, "Settings");
    public string TaxRules => Path.Combine(root, "TaxRules");
    public string Database => Path.Combine(Data, "TaxPlanner.db");

    public static TaxPlannerPaths ForCurrentUser()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) { throw new Core.Models.TaxDataException("Windows 로컬 데이터 폴더를 확인할 수 없습니다."); }
        return new(Path.Combine(local, "TaxPlanner"));
    }

    public void InitializeDirectories()
    {
        foreach (var path in new[] { Data, Backups, Logs, Settings, TaxRules }) { Directory.CreateDirectory(path); }
    }
}
