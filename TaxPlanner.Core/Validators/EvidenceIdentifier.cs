using System.Text;

namespace TaxPlanner.Core.Validators;

internal static class EvidenceIdentifier
{
    internal static string Normalize(string? identifier) =>
        identifier?.Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant() ?? string.Empty;
}
