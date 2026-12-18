using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace UeAndroid;

public partial class MainWindow
{
    void ProtectionDialog()
    {
        if (job != null) return;
        try { ProtectionOptions().ShowDialog(); }
        finally { ShowTab(tab); }
    }

    internal AppDialog ProtectionOptions()
    {
        var picker = new AppDialog(this, "UserEngine.ini 写入保护", "")
        {
            Width = Math.Min(810, ActualWidth - 40),
            Height = Math.Min(578, ActualHeight - 30)
        };
        picker.MinWidth = Math.Min(640, picker.Width);
        picker.Dismiss.Content = "关闭";
        var stack = new StackPanel();
        picker.BodyHost.Child = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = stack
        };
        var state = guard.Status();
        var current = state == "需检查" ? ProtectionLevel.None : guard.Level;
        var badge = Text("当前状态   ·   " + state + (guard.Managed ? "保护" : "（未托管）"), Mint, 15, true);
        if (state == "需检查") { badge.Text = "当前状态   ·   需检查文件和权限"; badge.Foreground = Amber; }
        stack.Children.Add(badge);
        var path = Text(Disk.UserIni, Gray, 13);
        path.Margin = new Thickness(0, 5, 0, 10);
        stack.Children.Add(path);

        void Option(string id, string title, string explanation, string action, ProtectionLevel level,
            bool restore = false, bool recommended = false)
        {
            bool remove = level == ProtectionLevel.None;
            bool selected = !remove && level == current;
            var button = Btn(selected ? "当前等级" : action, () =>
            {
                var patch = remove ? null : Patch.Global();
                var impact = remove
                    ? "将恢复首次启用前的文件属性和权限。原本只读的文件仍会只读。"
                    : "此操作影响所有 UE 版本对该文件的写入。启用前会备份原始内容和权限。";
                if (guard.Strict && level != ProtectionLevel.Strict) impact += "\n将释放严格保护的文件句柄并关闭托盘图标。";
                if (patch?.Changed == true)
                    impact += "\n\n为避免覆盖各引擎配置，将清理以下全局 SDK 项，保留其他内容。\n" + patch.Diff;
                if (restore) impact += "\n\n还原原文件内容可能重新引入全局 SDK 路径并覆盖引擎设置。";
                string prompt = Disk.UserIni + "\n\n" + explanation + "\n\n" + impact;
                var confirm = new AppDialog(picker, "确认" + action, prompt, "确认" + action);
                if (confirm.ShowDialog() != true) return;
                try
                {
                    if (remove) guard.Disable(restore);
                    else guard.SetLevel(level, patch!);
                    picker.DialogResult = true;
                }
                catch (Exception ex)
                {
                    AppDialog.Alert(picker, "未能更改保护等级", ex.Message);
                }
                finally { SyncProtectionTray(); }
            });
            picker.RegisterName(id, button);
            button.Width = 146;
            button.Padding = new Thickness(8, 9, 8, 9);
            button.VerticalAlignment = VerticalAlignment.Center;
            button.IsEnabled = remove ? guard.Managed : !selected;
            if (selected || recommended)
            {
                button.Background = Color("#20443E");
                button.Foreground = Mint;
            }
            if (remove) button.Foreground = restore ? Amber : White;
            var description = new StackPanel();
            description.Children.Add(Text(title, selected ? Mint : White, 15, true));
            var body = Text(explanation, Gray, 13);
            body.Margin = new Thickness(0, 4, 12, 0);
            description.Children.Add(body);
            stack.Children.Add(new Border
            {
                Child = Row(description, button), CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1), BorderBrush = Color(selected ? "#3E8676" : "#2C3744"),
                Background = Color(selected ? "#17352F" : "#101720"),
                Padding = new Thickness(14, 11, 12, 11), Margin = new Thickness(0, 0, 4, 7)
            });
        }

        Option("SetReadOnly", "一级  ·  只读保护", "仅设置文件只读属性，退出管理器后仍生效。其他程序可以清除此属性。", "启用只读", ProtectionLevel.ReadOnly);
        Option("SetPersistent", "二级  ·  持久保护", "设置只读属性，并通过文件权限拒绝当前用户写入和删除。无需驻留。", "启用持久保护", ProtectionLevel.Persistent, recommended: true);
        Option("SetStrict", "三级  ·  严格保护", "在持久保护上加锁，阻止替换文件。关闭窗口后驻留托盘，退出程序后回到持久保护。", "启用严格保护", ProtectionLevel.Strict);
        Option("ReleaseOnly", "解除保护", "恢复原始权限和属性，保留文件当前内容。", "解除保护", ProtectionLevel.None);
        Option("ReleaseRestore", "解除并还原内容", "恢复原始权限、属性和首次备份的文件内容。此后对文件的修改将被替换。", "解除并还原内容", ProtectionLevel.None, restore: true);
        return picker;
    }

    void SyncProtectionTray()
    {
        if (!guard.Strict)
        {
            tray?.Dispose();
            tray = null;
            return;
        }
        if (tray != null) return;
        tray = new Forms.NotifyIcon { Text = "UEAndroidSDKMannager · 严格保护", Icon = System.Drawing.SystemIcons.Shield, Visible = true };
        void ShowManager() { Show(); WindowState = WindowState.Normal; Activate(); }
        tray.DoubleClick += (_, _) => ShowManager();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("显示管理器", null, (_, _) => ShowManager());
        menu.Items.Add("退出并释放严格保护", null, (_, _) =>
        {
            ShowManager();
            if (!IsEnabled || job != null) return;
            guard.Dispose();
            SyncProtectionTray();
            Close();
        });
        tray.ContextMenuStrip = menu;
    }
}
