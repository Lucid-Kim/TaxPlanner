using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using TaxPlanner.Simple.ViewModels;

namespace TaxPlanner.Simple;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        BrandIcon.Source = Icon is BitmapFrame frame ? frame.Decoder.Frames.MaxBy(image => image.PixelWidth) : Icon;
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width));
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height));
    }

    private void FormatMoney(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: MoneyEntry entry } && entry.TryRead(out var amount) && amount is decimal won)
        {
            entry.Text = won.ToString("N0", CultureInfo.GetCultureInfo("ko-KR"));
        }
    }
}
