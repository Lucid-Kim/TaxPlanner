using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using TaxPlanner.App.ViewModels;

namespace TaxPlanner.App.Converters;

public sealed class ActiveSectionMatchConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is EntrySection choice && values[1] is EntrySection active && choice.Key == active.Key;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class GridMoneyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is decimal amount ? FieldEditor.Format(amount) : string.Empty;

    public object? ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        FieldEditor.TryMoney(value?.ToString(), out var amount) ? amount : DependencyProperty.UnsetValue;
}

public sealed class GridMoneyValidation : ValidationRule
{
    public override ValidationResult Validate(object value, CultureInfo cultureInfo) =>
        FieldEditor.TryMoney(value?.ToString(), out _) ? ValidationResult.ValidResult
            : new ValidationResult(false, "0원 이상의 금액을 입력해 주세요.");
}
