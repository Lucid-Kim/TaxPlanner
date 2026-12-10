using System.IO;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Tests.Taxation;

internal static class TaxRuleFixtures
{
    internal const int TaxYear = 2026;

    internal static string ConfigurationPath =>
        Path.Combine(AppContext.BaseDirectory, "data", "TaxRules", "2026.json");

    internal static TaxYearRules LoadRules() =>
        new TaxRuleProvider().LoadBundled(TaxYear);
}
