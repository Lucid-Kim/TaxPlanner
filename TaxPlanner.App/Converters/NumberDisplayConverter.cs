using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace TaxPlanner.App.Converters;

[ValueConversion(typeof(decimal), typeof(string))]
public sealed class NumberDisplayConverter : IValueConverter
{
    private static readonly CultureInfo KoreanCulture = CultureInfo.GetCultureInfo("ko-KR");

    // decimal의 소수 자릿수를 보존해 표시 단계에서 반올림하지 않는다.
    private static readonly string NumberFormat = "#,0." + new string('#', 28);

    public bool IsCurrency { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null)
        {
            return "미입력";
        }

        if (value is not decimal number)
        {
            return DependencyProperty.UnsetValue;
        }

        string formatted = number.ToString(NumberFormat, KoreanCulture);
        return IsCurrency ? formatted + "원" : formatted;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }
}
