namespace TaxPlanner.Core.Rules;

internal static class TaxRuleFiles
{
    public static Stream Open(string name, string? explicitDirectory = null)
    {
        if (explicitDirectory is not null) { return File.OpenRead(Path.Combine(explicitDirectory, name)); }
        return typeof(TaxRuleFiles).Assembly.GetManifestResourceStream("TaxPlanner.BundledRules." + name)
            ?? throw new FileNotFoundException("해당 귀속연도의 배포 세법 파일을 찾을 수 없습니다.");
    }
}
