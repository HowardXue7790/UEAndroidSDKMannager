using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
namespace UeAndroid;

public partial class MainWindow : Window
{
    static readonly Brush Gray = Color("#A1B1C0"), Mint = Color("#68E6C1"), Blue = Color("#94C6FF"), White = Color("#E6EDF6"), Amber = Color("#FFBD75");
    static Brush Color(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    readonly Preferences prefs;
    readonly Protection guard = new();
    readonly Dictionary<string, Choice> drafts = new();
    readonly Dictionary<string, Choice> customDrafts = new();
    readonly List<string> warnings = [];
    List<Engine> all = [];
    Forms.NotifyIcon? tray;
    int tab;
    bool filtering;
    List<Engine> Selection => Engines.SelectedItems.Cast<ListBoxItem>().Select(x => (Engine)x.Tag).ToList();

    public MainWindow(Preferences settings, bool checkForUpdates = true)
    {
        prefs = settings; InitializeComponent(); SetupDrawer();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 30); Height = Math.Min(Height, SystemParameters.WorkArea.Height - 30);
        MinWidth = Math.Min(MinWidth, Width); MinHeight = Math.Min(MinHeight, Height);
        ConfigTab.Click += (_, _) => ShowTab(0); LibTab.Click += (_, _) => ShowTab(1); HistoryTab.Click += (_, _) => ShowTab(2);
        Add.Click += (_, _) => AddEngine(); Manual.Click += (_, _) => Manage();
        Search.TextChanged += (_, _) => Filter(); Rescan.Click += (_, _) => Scan();
        Engines.SelectionChanged += (_, _) => { if (!filtering) Render(); };
        Change.Click += (_, _) => { var p = Pick("选择 SDK 存放根目录"); if (p != null) ChangeRoot(p); };
        Reset.Click += (_, _) => ChangeRoot(null);
        Invalid.Click += (_, _) => Dialog("扫描详情", string.Join("\n\n", warnings));
        Official.Click += (_, _) => Mode(false); Custom.Click += (_, _) => Mode(true);
        Protect.Click += (_, _) => ProtectionDialog();
        Stop.Click += (_, _) => CancelJob();
        Results.Click += (_, _) => Dialog("任务结果", resultDetails);
        Apply.Click += async (_, _) => await Install();
        Review.Click += (_, _) => Dialog("配置差异", Diff(Plans()));
        Check.Click += (_, _) => Dialog("验证环境 · 不执行构建", string.Join("\n\n", Plans().Select(p => p.Engine.Name + "\n" + string.Join("\n", p.Packages.Select(x => (p.Library.Ready(x) ? "✓  " : "缺失或版本不符  ") + x.At(p.Library.Root))) + "\n" + (p.Edit.Changed ? "INI 与方案不同" : "INI 已匹配") + (p.Engine.Running() ? "  ·  编辑器正在运行" : ""))));
        Closing += (_, e) => { if (job != null) { CancelJob(); e.Cancel = true; return; } if (guard.Strict) { e.Cancel = true; Hide(); } };
        Closed += (_, _) => { guard.Dispose(); tray?.Dispose(); };
        SetupUpdates(checkForUpdates);
        Scan();
    }
    static TextBlock Text(string s, Brush? color = null, double size = 14, bool bold = false) => new()
    {
        Text = s,
        Foreground = color ?? White,
        FontSize = size,
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap
    };
    static Button Btn(string caption, Action action)
    {
        var b = new Button { Content = caption, Margin = new Thickness(5, 0, 0, 0), Padding = new Thickness(12, 7, 12, 7) };
        b.Click += (_, _) => action(); return b;
    }
    static DockPanel Row(UIElement title, params UIElement[] right)
    {
        var panel = new DockPanel();
        foreach (var child in right.Reverse()) { DockPanel.SetDock(child, Dock.Right); panel.Children.Add(child); }
        panel.Children.Add(title); return panel;
    }
    static StackPanel Card(Panel parent, string title, params UIElement[] actions)
    {
        var inner = new StackPanel();
        var head = Row(Text(title, White, 16, true), actions); head.Margin = new Thickness(0, 0, 0, 9);
        inner.Children.Add(head);
        parent.Children.Add(new Border
        {
            Background = Color("#181F28"),
            BorderBrush = Color("#2C3744"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = inner,
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 0, 12)
        });
        return inner;
    }
    static Grid Line(params (string s, double w, Brush b)[] cols)
    {
        var grid = new Grid { Margin = new Thickness(1, 8, 1, 8) };
        foreach (var (s, w, b) in cols)
        {
            var t = Text(s, b); t.ToolTip = s; t.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(t, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) }); grid.Children.Add(t);
        }
        return grid;
    }
    bool Dialog(string title, string text, string? yes = null, string? alt = null, Action? action = null)
    {
        var dialog = new AppDialog(this, title, text, yes, alt);
        bool accepted = dialog.ShowDialog() == true;
        if (dialog.Alternate) action?.Invoke();
        return accepted;
    }
    string? Pick(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
    }
    void ChangeRoot(string? p)
    {
        var lib = new Library(p ?? AppContext.BaseDirectory);
        if (!Dialog("切换组件存放目录", lib.Root + "\n\n只更改后续安装和应用的位置。原有绑定保留，重新应用后才切换引擎路径。", "切换目录")) return;
        prefs.Folder = p; prefs.Save(); ShowTab(tab);
        LogMessage("目录", "已切换组件库  " + lib.Root, Mint);
    }
    void Scan(string? select = null)
    {
        warnings.Clear(); all = Engine.Scan(prefs, warnings);
        Invalid.Content = "扫描异常   " + warnings.Count + "   ›"; Invalid.IsEnabled = warnings.Count > 0;
        Filter(select); ShowTab(tab);
        LogMessage("扫描", $"已识别 {all.Count} 套引擎    ·    {warnings.Count} 条异常    ·    Ctrl / Shift 多选", Gray, job == null);
        foreach (var warning in warnings) LogMessage("警告", warning, Amber, false);
    }
    void Filter(string? select = null)
    {
        var ids = Selection.Select(x => x.Id).ToHashSet();
        filtering = true; Engines.Items.Clear();
        foreach (var e in all.Where(x => (x.PathName + " " + x.Version + " " + x.Origin).Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            var b = prefs.Applied.GetValueOrDefault(e.Id);
            string state = b == null ? "未绑定" : "已应用";
            if (b != null) try { if (Convert.ToHexString(SHA256.HashData(Disk.Bytes(e.Ini))) != b.IniDigest) state = "已变化"; } catch { state = "待检查"; }
            if (targets.Contains(e.Id)) state = "任务中";
            var name = Text(e.Name); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
            var item = new ListBoxItem { Content = Row(name, Text("  ● " + state, targets.Contains(e.Id) ? Blue : b == null ? Gray : state == "已应用" ? Mint : Amber, 12)), Tag = e, ToolTip = e.PathName + "\n" + e.Version + " · " + e.Origin };
            Engines.Items.Add(item);
            if (select == null ? ids.Contains(e.Id) : select == e.Id) item.IsSelected = true;
        }
        if (Engines.SelectedIndex < 0 && Engines.Items.Count > 0) Engines.SelectedIndex = 0;
        Count.Text = "本机引擎    " + Engines.Items.Count; filtering = false; Render();
    }
    void AddEngine()
    {
        var folder = Pick("选择引擎根目录或 Engine 子目录"); if (folder == null) return;
        var e = Engine.Inspect(folder, "手动添加");
        if (!all.Any(x => x.Id == e.Id)) { prefs.Manual.Add(e.PathName); prefs.Save(); }
        Search.Clear(); tab = 0; Scan(e.Id);
    }
    void Manage()
    {
        if (prefs.Manual.Count == 0) { Dialog("手动记录", "暂未添加手动引擎。"); return; }
        foreach (var p in prefs.Manual.ToArray()) if (Dialog("管理手动记录", p + "\n仅移除列表记录，保留引擎文件和配置。", "移除此记录")) { prefs.Manual.Remove(p); prefs.Save(); Scan(); break; }
    }
    static void SelectStyle(Button b, bool active)
    {
        b.Foreground = active ? Mint : Gray; b.Background = active ? Color("#20403D") : Color("#18202A");
    }
    void ShowTab(int page)
    {
        tab = page; RootPath.Text = prefs.Root; RefreshJobControls();
        Protect.Content = "UserEngine.ini   ·   " + guard.Status() + "    管理保护";
        SelectStyle(ConfigTab, page == 0); SelectStyle(LibTab, page == 1); SelectStyle(HistoryTab, page == 2);
        ConfigView.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        OtherView.Visibility = page == 0 ? Visibility.Collapsed : Visibility.Visible;
        Other.Children.Clear();
        if (page == 0) Render(); else if (page == 1) ShowLibrary(); else History();
    }
    Choice Value(Engine e) => drafts.GetValueOrDefault(e.Id) ?? prefs.Applied.GetValueOrDefault(e.Id)?.Spec ?? Rule.Get(e).Recommended ?? new("", "", "", "", "", Custom: true);
    void Mode(bool custom)
    {
        foreach (var e in Selection)
        {
            var v = Value(e); if (v.Custom) customDrafts[e.Id] = v;
            drafts[e.Id] = custom ? customDrafts.GetValueOrDefault(e.Id) ?? v with { Custom = true } : Rule.Get(e).Recommended ?? throw new IOException("没有适用的官方预设，请使用自定义模式。");
        }
        Render();
    }
    List<Plan> Plans()
    {
        var lib = new Library(prefs.Root);
        return Selection.Select(e => new Plan(e, Value(e), lib)).ToList();
    }
    static string Diff(IEnumerable<Plan> plans) => string.Join("\n\n", plans.Select(p => p.Engine.Ini + "\n" + (p.Edit.Changed ? p.Edit.Diff : "配置一致，无需写入")));
    void Render()
    {
        if (tab != 0) return;
        var engines = Selection; var e = engines.FirstOrDefault();
        Body.Children.Clear(); Apply.IsEnabled = Check.IsEnabled = Review.IsEnabled = false; Apply.Content = "安装并应用"; Summary.Text = "";
        Official.IsEnabled = e != null; Custom.IsEnabled = engines.Count == 1;
        Header.Text = e == null ? "未选择引擎" : engines.Count > 1 ? "批量配置   ·   " + engines.Count + " 套引擎" : e.Name + "    " + e.Version;
        Location.Text = e == null ? "请添加引擎或更改搜索条件" : engines.Count > 1 ? string.Join("   /   ", engines.Select(x => x.Name)) : e.PathName;
        if (e == null) return;
        var rule = Rule.Get(e); var c = Value(e);
        SelectStyle(Custom, c.Custom); SelectStyle(Official, !c.Custom);
        if (engines.Count == 1 && c.Custom) Fields(e, c);
        try
        {
            var plans = Plans(); var p = plans[0];
            var missing = plans.SelectMany(x => x.Missing).Distinct().ToList();
            bool blocked = missing.Any(x => x.External != null);
            foreach (var plan in plans) if (int.Parse(plan.Spec.Api) < Rule.Get(plan.Engine).MinApi) throw new IOException(plan.Engine.Name + " 低于本机编译 SDK 下限，请提高 API。");
            if (!c.Custom || engines.Count > 1)
            {
                var a = Card(Body, engines.Count > 1 ? "独立配置 · 合并下载" : "工具链方案", Btn("版本依据", () => Dialog("版本依据", string.Join("\n\n", plans.Select(x => Rule.Get(x.Engine).Details)) + "\n\n" + rule.Link, null, "打开手册", () => Process.Start(new ProcessStartInfo(rule.Link) { UseShellExecute = true }))));
                if (engines.Count > 1)
                {
                    foreach (var v in plans) a.Children.Add(Line((v.Engine.Name, 4, White), ("API " + v.Spec.Api, 1.6, Gray), (v.Spec.Ndk, 2.4, Gray), ("JDK " + v.Spec.Java, 1.4, Mint)));
                }
                else
                {
                    a.Children.Add(Line(("组件", 2, Gray), ("版本", 2, Gray), ("安装位置", 3.6, Gray), ("状态", 1.4, Gray)));
                    foreach (var pkg in p.Packages)
                    {
                        bool ok = p.Library.Ready(pkg);
                        a.Children.Add(Line((pkg.Kind, 2, White), (pkg.Kind == "platform-tools" ? "稳定版" : pkg.Version, 2, White), (pkg.External ?? pkg.Relative, 3.6, Gray), (ok ? "已就绪" : "待下载", 1.4, ok ? Mint : Blue)));
                    }
                    if (p.Isolate) a.Children.Add(Text("此版本使用隔离 SDK，避免 Build Tools 自动升级。", Amber));
                    if (rule.Details.Contains("低于")) a.Children.Add(Text(rule.Details, Amber));
                }
            }
            var box = Card(Body, "写入预览  ·  BaseEngine.ini", Btn("配置差异", () => Dialog("配置差异", Diff(plans))));
            var code = Text(string.Join("\n\n", plans.Select(x => (plans.Count > 1 ? x.Engine.Name + "\n" : "") + x.Paths)), Blue, 14);
            code.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"); box.Children.Add(code);
            if (Patch.Global().Changed) box.Children.Add(Text("UserEngine.ini 存在全局覆盖，请查看「管理保护」。", Amber));
            if (prefs.Applied.TryGetValue(e.Id, out var prev) && !prev.Root.Equals(p.Library.Root, StringComparison.OrdinalIgnoreCase))
                box.Children.Add(Text("已切换组件库，原绑定为 " + prev.Root, Amber));
            Summary.Text = blocked ? "外部路径或版本不符" : missing.Count > 0 ? $"需下载或修复 {missing.Count} 项" : "组件就绪 · 无需下载";
            Apply.Content = missing.Count > 0 ? "安装并应用" : plans.Count > 1 ? "批量应用" : "应用到当前引擎";
            Check.IsEnabled = Review.IsEnabled = true; Apply.IsEnabled = job == null && !blocked;
            if (job != null) Apply.Content = "任务进行中";
        }
        catch (Exception ex) { Body.Children.Add(Text(ex.Message, Amber)); Summary.Text = "请检查配置"; }
    }
    void Fields(Engine e, Choice c)
    {
        var panel = Card(Body, "自定义组件", Btn("复制方案", () =>
        {
            var options = all.Where(x => x.Id != e.Id && prefs.Applied.ContainsKey(x.Id)).ToArray();
            if (options.Length == 0) { Dialog("复制方案", "暂无其他已应用的引擎。"); return; }
            foreach (var other in options) if (Dialog("复制方案", other.PathName + "\n将复制为当前引擎的独立草稿。", "复制")) { drafts[e.Id] = Value(other) with { Custom = true }; Render(); break; }
        }), Btn("更新预览", Render));
        void Field(string title, string initial, Func<Choice, string, Choice> set, bool browse = false)
        {
            var label = Text(title, Gray); label.Width = 148;
            var box = new TextBox { Text = initial, Margin = new Thickness(0, 2, 0, 2) };
            box.TextChanged += (_, _) =>
            {
                drafts[e.Id] = set(Value(e), box.Text.Trim());
                Summary.Text = "点击「更新预览」检查修改"; Apply.IsEnabled = Review.IsEnabled = Check.IsEnabled = false;
            };
            var line = new DockPanel(); line.Children.Add(label);
            if (browse)
            {
                var btn = Btn("浏览", () => { var p = Pick(title); if (p != null) { box.Text = p; Render(); } });
                DockPanel.SetDock(btn, Dock.Right); line.Children.Add(btn);
            }
            else
            {
                string[] choices = title switch
                {
                    "编译 API" => ["28", "29", "30", "31", "32", "33", "34", "35", "36"],
                    "Build Tools" => ["28.0.3", "29.0.3", "30.0.3", "33.0.1", "34.0.0", "35.0.1", "36.0.0"],
                    "NDK 完整版本" => ["21.4.7075529", "25.1.8937393", "26.2.11394342", "27.2.12479018", "28.2.13676358"],
                    "Java 主版本" => ["8", "11", "17", "21", "25"],
                    "CMake（可留空）" => ["", "3.10.2.4988404", "3.22.1"],
                    _ => ["", "android-21", "android-24", "android-26", "android-27", "android-28", "latest"]
                };
                var menu = new ContextMenu { Style = (Style)FindResource("MenuDark") };
                foreach (var choice in choices)
                {
                    var item = new MenuItem { Header = choice == "" ? "留空" : choice };
                    item.Click += (_, _) => { box.Text = choice; Render(); };
                    menu.Items.Add(item);
                }
                var pick = Btn("选择", () => { menu.PlacementTarget = box; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; });
                DockPanel.SetDock(pick, Dock.Right); line.Children.Add(pick);
            }
            line.Children.Add(box); panel.Children.Add(line);
        }
        Field("编译 API", c.Api, (v, s) => v with { Api = s });
        Field("Build Tools", c.Tools, (v, s) => v with { Tools = s });
        Field("NDK 完整版本", c.Ndk, (v, s) => v with { Ndk = s });
        Field("Java 主版本", c.Java, (v, s) => v with { Java = s });
        Field("CMake（可留空）", c.Cmake, (v, s) => v with { Cmake = s });
        Field("NDK API（可留空）", c.NdkApi, (v, s) => v with { NdkApi = s });
        panel.Children.Add(Text("外部路径留空时使用共享库。选择外部 SDK 时请确认编译平台、Build Tools 和 CMake 均在其中。", Gray, 13));
        Field("SDK 根目录", c.SdkPath, (v, s) => v with { SdkPath = s }, true);
        Field("NDK 根目录", c.NdkPath, (v, s) => v with { NdkPath = s }, true);
        Field("JDK 根目录", c.JavaPath, (v, s) => v with { JavaPath = s }, true);
        if (Rule.Get(e).Recommended is { } r) panel.Children.Add(Text($"推荐   API {r.Api}    Build Tools {r.Tools}    NDK {r.Ndk}    JDK {r.Java}", Blue));
    }
    void ShowLibrary()
    {
        var lib = new Library(prefs.Root);
        var card = Card(Other, "共享组件库   ·   " + lib.Root, Btn("重新校验", () => ShowTab(1)), Btn("安装组件", () => ShowTab(0)));
        if (job != null) card.Children.Add(Text("正在处理组件。点击「重新校验」刷新列表，任务结束后可卸载和清理缓存。", Blue));
        else if (lib.Data.Items.Count == 0) card.Children.Add(Text("组件库为空。选择一套引擎并点击「安装并应用」即可建立组件库。", Gray));
        foreach (var (key, item) in lib.Data.Items.OrderBy(x => x.Key))
        {
            var p = new Package(key); var users = lib.Users(key, prefs).ToList();
            var ok = lib.Ready(p);
            var uninstall = WriteButton("卸载", () =>
            {
                if (Dialog("卸载组件", p.At(lib.Root) + "\n将移除这个受管组件。归档仍保留。", "确认卸载"))
                {
                    lib.Uninstall(key, prefs); ShowTab(1);
                }
            });
            uninstall.IsEnabled = job == null && users.Count == 0;
            var row = Row(Line((key, 3, White), (item.Revision, 2, Gray), (ok ? "✓ 已验证" : "需要修复", 1.5, ok ? Mint : Amber), ($"{users.Count} 套引擎", 1, Blue)),
                Btn("详情", () => Dialog(key, p.At(lib.Root) + "\n\n" + item.Source + "\n" + item.Digest + "\n\n绑定引擎\n" + string.Join("\n", users.Select(x => x.Engine)))), uninstall);
            row.Margin = new Thickness(0, 5, 0, 5); card.Children.Add(row);
        }
        var cache = Path.Combine(lib.Root, "cache"); lib.Check(cache);
        var files = Directory.Exists(cache) ? Directory.GetFiles(cache, "*.zip").Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(?:[0-9a-f]{40}|[0-9a-f]{64})\.zip$")).ToArray() : [];
        Card(Other, $"下载缓存   ·   {files.Sum(x => new FileInfo(x).Length) / 1048576.0:F1} MiB", WriteButton("清理缓存", () =>
        {
            if (files.Length > 0 && Dialog("清理缓存", "仅移除本库已下载的压缩包。修复时可能需要重新下载。", "清理"))
            {
                foreach (var f in files) { lib.Check(f); File.Delete(f); }
                LogMessage("清理", $"已清理 {files.Length} 个缓存包", Mint);
                ShowTab(1);
            }
        }));
    }
    static IEnumerable<string> RecentLog(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        var recent = new Queue<string>();
        while (reader.ReadLine() is { } line)
        {
            recent.Enqueue(line);
            if (recent.Count > 150) recent.Dequeue();
        }
        return recent.Reverse();
    }
    void History()
    {
        var card = Card(Other, "引擎配置备份");
        foreach (var e in all)
        {
            if (!Directory.Exists(Backup.Folder(e))) continue;
            var hash = Convert.ToHexString(SHA256.HashData(Disk.Bytes(e.Ini)));
            var file = Backup.List(e).FirstOrDefault(f => Disk.Read<Backup>(f).After == hash);
            if (file == null) continue;
            card.Children.Add(Row(Text(e.Name + "    " + File.GetLastWriteTime(file)), WriteButton("恢复上一版", () =>
            {
                if (Dialog("恢复备份", e.Ini + "\n\n仅在配置自写入后没有变化时恢复。\n" + file, "恢复"))
                {
                    Disk.Read<Backup>(file).Restore(e, prefs); Scan();
                }
            })));
        }
        if (card.Children.Count == 1) card.Children.Add(Text("暂无与当前配置匹配的备份。", Gray));
        var path = Path.Combine(Disk.Home, "history.log");
        var logs = Card(Other, "最近操作", Btn("打开备份目录", () => { Directory.CreateDirectory(Disk.Home); Process.Start(new ProcessStartInfo(Disk.Home) { UseShellExecute = true }); }));
        logs.Children.Add(Text(File.Exists(path) ? string.Join("\n", RecentLog(path)) : "暂无记录", Gray));
    }
    void ProtectionDialog()
    {
        string intro = Disk.UserIni + "\n\n当前状态   " + guard.Status() + "\n保护影响该文件所有设置。只读和拒写用于持久保护。严格保护还将持有文件句柄，关闭窗口后驻留托盘，退出程序时释放。\n\n";
        if (guard.Managed)
        {
            if (Dialog("管理全局保护", intro + "解除保护时恢复原访问权限与文件属性。", "解除持久保护", guard.Strict ? "停止严格保护" : "启用严格保护", () =>
            {
                if (guard.Strict) { guard.Dispose(); tray?.Dispose(); tray = null; }
                else
                {
                    guard.Hold();
                    tray = new Forms.NotifyIcon { Text = "UEAndroidSDKMannager · 严格保护", Icon = System.Drawing.SystemIcons.Shield, Visible = true };
                    tray.DoubleClick += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
                    var menu = new Forms.ContextMenuStrip();
                    menu.Items.Add("显示管理器", null, (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); });
                    menu.Items.Add("退出并释放严格保护", null, (_, _) => { guard.Dispose(); Show(); Close(); });
                    tray.ContextMenuStrip = menu;
                }
            }))
            {
                bool restore = Dialog("恢复原内容", "是否同时恢复启用保护前的文件内容？恢复后可能再次覆盖所有引擎的 SDK 设置。点击取消只解除保护。", "同时恢复原内容");
                guard.Disable(restore); tray?.Dispose(); tray = null;
            }
        }
        else
        {
            var patch = Patch.Global();
            if (Dialog("保护全局 UserEngine.ini", intro + "将备份原内容、访问权限及属性，仅拒绝当前用户修改此文件。" + (patch.Changed ? "以下全局覆盖键将被清除\n" + patch.Diff : "没有发现全局 SDK 覆盖键。"), "备份并启用保护")) guard.Enable(patch);
        }
        ShowTab(tab);
    }
}
