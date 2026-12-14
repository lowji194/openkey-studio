using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace OpenKeyStudio;

public partial class SetupGuideWindow : Window
{
    private readonly App _app;

    public SetupGuideWindow(App app)
    {
        _app = app;
        InitializeComponent();
    }

    private async void InstallIme_Click(object sender, RoutedEventArgs e)
    {
        BtnGuideInstallIme.IsEnabled = false;
        TxtGuideStatus.Text = "Đang tìm giả lập và cài đặt bàn phím...";
        TxtGuideStatus.Foreground = new SolidColorBrush(Color.FromRgb(29, 78, 216));

        var (ok, msg) = await _app.LdConn.InstallAndEnableImeAsync();
        TxtGuideStatus.Text = msg;
        TxtGuideStatus.Foreground = new SolidColorBrush(ok
            ? Color.FromRgb(4, 120, 87)
            : Color.FromRgb(185, 28, 28));
        BtnGuideInstallIme.IsEnabled = true;
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        for (var cur = e.OriginalSource as DependencyObject; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is System.Windows.Controls.Primitives.ButtonBase) return;
        }
        DragMove();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
