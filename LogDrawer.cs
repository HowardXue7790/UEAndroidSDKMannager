using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace UeAndroid;

public partial class MainWindow
{
    const int LogLimit = 500;
    bool followLog = true;
    bool scrollQueued;
    long lastPercent;

    void SetupDrawer()
    {
        Disk.Logged += OnDiskLog;
        Closed += (_, _) => Disk.Logged -= OnDiskLog;
        LogView.Document.Blocks.Clear();
        LogToggle.Click += (_, _) => ToggleDrawer();
        SizeChanged += (_, _) => LogDrawer.Height = Math.Clamp(ActualHeight * 0.27, 148, 325);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
            {
                ToggleDrawer();
                e.Handled = true;
            }
        };
        ClearLog.Click += (_, _) =>
        {
            LogView.Document.Blocks.Clear();
            LogCount.Text = "0";
            CopyLog.IsEnabled = false;
            SetFollow(true);
        };
        CopyLog.Click += async (_, _) =>
        {
            var doc = LogView.Document;
            var text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
            if (text.Length == 0) return;
            try
            {
                Clipboard.SetText(text);
                CopyLog.Content = "已复制";
                await Task.Delay(1200);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                CopyLog.Content = "剪贴板忙";
                await Task.Delay(1200);
            }
            finally { CopyLog.Content = "复制日志"; }
        };
        Follow.Click += (_, _) => SetFollow(!followLog);
        LogView.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (LogDrawer.IsVisible && e.VerticalChange < 0 && e.ExtentHeightChange == 0 &&
                e.ViewportHeightChange == 0 && e.VerticalOffset + e.ViewportHeight < e.ExtentHeight - 3)
                SetFollow(false);
        }));
        SetFollow(true);
    }

    void ToggleDrawer()
    {
        bool opening = LogDrawer.Visibility != Visibility.Visible;
        LogDrawer.Visibility = LogTools.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        Chevron.RenderTransform = new RotateTransform(opening ? 180 : 0);
        if (opening) ScrollToRecent();
    }

    void SetFollow(bool enabled)
    {
        followLog = enabled;
        SelectStyle(Follow, enabled);
        Follow.Content = enabled ? "跟随最新  ✓" : "跟随最新";
        if (enabled) ScrollToRecent();
    }

    void ScrollToRecent()
    {
        if (!followLog || !LogDrawer.IsVisible || scrollQueued) return;
        scrollQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            scrollQueued = false;
            if (followLog && LogDrawer.IsVisible) LogView.ScrollToEnd();
        }, DispatcherPriority.Loaded);
    }

    void OnDiskLog(string text)
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsLoaded) return;
                // Full exception stacks remain in history.log.
                var line = text.Split('\n', 2)[0].TrimEnd();
                if (line.Contains("Exception:") || line.Contains("   × ")) return;
                LogMessage("操作", line, Mint, job == null);
            });
    }

    internal void LogMessage(string kind, string message, Brush? tint = null, bool headline = true)
    {
        var color = tint ?? Blue;
        if (headline)
        {
            TaskStatus.Text = message.Split('\n', 2)[0].TrimEnd();
            TaskStatus.ToolTip = message;
            TaskStatus.Foreground = color;
        }
        // Keep the status live without filling the drawer with nearly identical samples.
        if (message.Contains('%'))
        {
            var now = Environment.TickCount64;
            if (lastPercent != 0 && now - lastPercent < 2000 && !message.Contains("100%")) return;
            lastPercent = now;
        }
        else lastPercent = 0;
        var entry = new Paragraph { Margin = new Thickness(0, 1, 0, 1) };
        entry.Inlines.Add(new Run(DateTime.Now.ToString("HH:mm:ss") + "   ") { Foreground = Gray });
        entry.Inlines.Add(new Run(kind + "   ") { Foreground = color, FontWeight = FontWeights.SemiBold });
        entry.Inlines.Add(new Run(message.Trim()) { Foreground = White });
        var blocks = LogView.Document.Blocks;
        blocks.Add(entry);
        while (blocks.Count > LogLimit) blocks.Remove(blocks.FirstBlock!);
        LogCount.Text = blocks.Count.ToString();
        CopyLog.IsEnabled = true;
        ScrollToRecent();
    }
}
