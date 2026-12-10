using System.Globalization;
using System.Windows;
using TaxPlanner.App.Converters;
using Xunit;

namespace TaxPlanner.Tests;

public sealed class NumberDisplayConverterTests
{
    [Theory]
    [InlineData(false, "0", "-1,234.5")]
    [InlineData(true, "0원", "-1,234.5원")]
    public void FormatsDecimalsInKoreanAndDistinguishesMissingFromZero(
        bool isCurrency,
        string expectedZero,
        string expectedNegativeAmount)
    {
        var converter = new NumberDisplayConverter { IsCurrency = isCurrency };
        var bindingCulture = CultureInfo.GetCultureInfo("fr-FR");

        Assert.Equal("미입력", converter.Convert(null!, typeof(string), null!, bindingCulture));
        Assert.Equal(expectedZero, converter.Convert(0m, typeof(string), null!, bindingCulture));
        Assert.Equal(
            expectedNegativeAmount,
            converter.Convert(-1234.5m, typeof(string), null!, bindingCulture));
    }

    [Fact]
    public void PreservesDecimalPrecision()
    {
        var converter = new NumberDisplayConverter();

        Assert.Equal(
            "0.0000000000000000000000000001",
            converter.Convert(0.0000000000000000000000000001m, typeof(string), null!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void DoesNotInterpretTextAsAnAmount()
    {
        var converter = new NumberDisplayConverter { IsCurrency = true };

        Assert.Same(
            DependencyProperty.UnsetValue,
            converter.Convert("1234", typeof(string), null!, CultureInfo.InvariantCulture));
    }
}
