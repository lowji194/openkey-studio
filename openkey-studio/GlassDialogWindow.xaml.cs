using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace OpenKeyStudio;

public enum GlassDialogKind
{
    Info,
    Success,
    Warning,
    Question
}

public partial class GlassDialogWindow : Window
{
    public bool Confirmed { get; private set; }

    public GlassDialogWindow(string title, string message, GlassDialogKind kind, bool isConfirm, string yesText, string noText)
    {
        InitializeComponent();
        Title = title;
        TxtTitle.Text = title;
        TxtMessage.Text = message;
        TxtYesLabel.Text = yesText;
        TxtNoLabel.Text = noText;
        BtnNo.Visibility = isConfirm ? Visibility.Visible : Visibility.Collapsed;

        ApplyKindVisuals(kind);
    }

    private void ApplyKindVisuals(GlassDialogKind kind)
    {
        switch (kind)
        {
            case GlassDialogKind.Success:
                IconCircle.Fill = new SolidColorBrush(Color.FromRgb(236, 253, 245));
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(4, 120, 87));
                IconPath.Data = Geometry.Parse("M 3 8.5 L 6.5 12 L 13 4.5");
                break;
            case GlassDialogKind.Warning:
                IconCircle.Fill = new SolidColorBrush(Color.FromRgb(255, 251, 235));
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                IconPath.Data = Geometry.Parse("M 8 3 L 8 9 M 8 11.8 L 8 12.2");
                break;
            case GlassDialogKind.Question:
                IconCircle.Fill = new SolidColorBrush(Color.FromRgb(239, 246, 255));
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(29, 78, 216));
                IconPath.Data = Geometry.Parse("M 5.5 5.4 A 2.5 2.5 0 1 1 8.8 7.8 C 8.1 8.3 8 8.7 8 9.6 M 8 12.2 L 8 12.6");
                break;
            default:
                IconCircle.Fill = new SolidColorBrush(Color.FromRgb(239, 246, 255));
                IconPath.Stroke = new SolidColorBrush(Color.FromRgb(11, 99, 206));
                IconPath.Data = Geometry.Parse("M 8 4 L 8 4.4 M 8 6.8 L 8 12");
                break;
        }
    }

    public static void ShowInfo(Window? owner, string title, string message, string okText = "Đã hiểu")
        => ShowCore(owner, title, message, GlassDialogKind.Info, isConfirm: false, okText, "");

    public static void ShowSuccess(Window? owner, string title, string message, string okText = "Hoàn tất")
        => ShowCore(owner, title, message, GlassDialogKind.Success, isConfirm: false, okText, "");

    public static void ShowWarning(Window? owner, string title, string message, string okText = "Đóng")
        => ShowCore(owner, title, message, GlassDialogKind.Warning, isConfirm: false, okText, "");

    public static bool ShowConfirm(Window? owner, string title, string message, string yesText = "Đồng ý", string noText = "Hủy bỏ")
        => ShowCore(owner, title, message, GlassDialogKind.Question, isConfirm: true, yesText, noText);

    private static bool ShowCore(Window? owner, string title, string message, GlassDialogKind kind, bool isConfirm, string yesText, string noText)
    {
        var dlg = new GlassDialogWindow(title, message, kind, isConfirm, yesText, noText);
        if (owner != null && owner.IsVisible)
        {
            dlg.Owner = owner;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        dlg.ShowDialog();
        return dlg.Confirmed;
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Yes_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close();
    }

    private void No_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = false;
        Close();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            No_Click(sender, e);
        }
        else if (e.Key == Key.Enter)
        {
            Yes_Click(sender, e);
        }
    }
}
