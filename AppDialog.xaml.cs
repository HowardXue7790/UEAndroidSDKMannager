using System.Windows;
using System.Windows.Input;

namespace UeAndroid;

public partial class AppDialog : Window
{
    public bool Alternate { get; private set; }

    public AppDialog(Window? owner, string title, string text, string? yes = null, string? alt = null)
    {
        InitializeComponent();
        Title = title;
        Message.Text = text;
        if (owner is { IsVisible: true }) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var width = Math.Min(SystemParameters.WorkArea.Width - 24, Owner?.ActualWidth - 36 ?? 860);
        var height = Math.Min(SystemParameters.WorkArea.Height - 36, Owner?.ActualHeight - 32 ?? 730);
        MinWidth = Math.Min(width, 510);
        MinHeight = Math.Min(height, 245);
        Width = Math.Min(width, text.Length < 200 && alt == null ? 580 : 816);
        int lines = text.Split('\n').Sum(s => Math.Max(1,(int)Math.Ceiling(s.Length * 12 / (Width - 80))));
        Height = Math.Min(height, Math.Clamp(189 + 23 * lines, 245, 720));

        Dismiss.Click += (_, _) => DialogResult = false;
        if (yes != null)
        {
            Primary.Content = yes;
            Primary.Visibility = Visibility.Visible;
            Primary.Click += (_, _) => DialogResult = true;
        }
        else
        {
            Dismiss.Content = "关闭";
            Dismiss.Background = (System.Windows.Media.Brush)FindResource("AccentBrush");
            Dismiss.Foreground = Background;
        }
        if (alt != null)
        {
            Secondary.Content = alt;
            Secondary.Visibility = Visibility.Visible;
            Secondary.Click += (_, _) => { Alternate = true; DialogResult = false; };
        }
    }

    void MoveDialog(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    internal static void Alert(Window? owner, string title, string text)
    {
        try { new AppDialog(owner, title, text).ShowDialog(); }
        catch { MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
