using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace TaxPlanner.App.Views;

public partial class SettlementAnalyticsView : UserControl
{
    public SettlementAnalyticsView() => InitializeComponent();

    private void OpenOfficialSource(object sender, RequestNavigateEventArgs args) => NavigateOfficialSource(args);

    internal static void NavigateOfficialSource(RequestNavigateEventArgs args)
    {
        args.Handled = true;
        var uri = args.Uri;
        var host = uri.IsAbsoluteUri ? uri.IdnHost : "";
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0
            || !(host is "law.go.kr" or "nts.go.kr" || host.EndsWith(".law.go.kr", StringComparison.Ordinal)
                || host.EndsWith(".nts.go.kr", StringComparison.Ordinal)))
        {
            return;
        }

        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Win32Exception)
        {
            MessageBox.Show("기본 브라우저에서 공식 자료를 열 수 없습니다.", "TaxPlanner", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
