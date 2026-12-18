using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace UeAndroid;

public partial class MainWindow
{
    static readonly (string Kind, string Label)[] Categories =
    [
        ("platforms", "SDK 平台"), ("build-tools", "Build Tools"), ("ndk", "NDK"),
        ("jdk", "JDK"), ("cmake", "CMake"), ("platform-tools", "Platform Tools"),
        ("cmdline-tools", "命令行工具")
    ];
    readonly HashSet<string> collapsedKinds = [];

    static Version VersionSort(string value)
    {
        var digits = Regex.Match(value, @"\d+(?:\.\d+){0,3}").Value;
        return Version.TryParse(digits.Contains('.') ? digits : digits + ".0", out var v) ? v : new Version();
    }

    internal static List<(string Label, Package[] Packages)> LibraryGroups(Library lib)
    {
        var packages = lib.Data.Items.Keys.Select(k => new Package(k)).ToLookup(p => p.Kind);
        return Categories.Where(c => packages.Contains(c.Kind)).Select(c =>
            (c.Label, packages[c.Kind]
                .OrderByDescending(p => VersionSort(p.Version))
                .ThenByDescending(p => VersionSort(lib.Data.Items[p.Key].Revision))
                .ToArray())).ToList();
    }

    void ShowLibrary()
    {
        var lib = new Library(prefs.Root);
        var groups = LibraryGroups(lib);
        bool allClosed = groups.All(g => collapsedKinds.Contains(g.Packages[0].Kind));
        var toggle = Btn(allClosed ? "全部展开" : "全部折叠", () =>
        {
            collapsedKinds.Clear();
            if (!allClosed) foreach (var group in groups) collapsedKinds.Add(group.Packages[0].Kind);
            ShowTab(1);
        });
        if (groups.Count == 0) toggle.Visibility = Visibility.Collapsed;
        var card = Card(Other, $"共享组件库    ·    {groups.Count} 类    {lib.Data.Items.Count} 个版本",
            toggle, Btn("重新校验", () => ShowTab(1)), Btn("安装组件", () => ShowTab(0)));
        card.Children.Add(Text(lib.Root, Gray));
        if (job != null) card.Children.Add(Text("正在处理组件。点击「重新校验」刷新列表，任务结束后可卸载和清理缓存。", Blue));
        else if (lib.Data.Items.Count == 0) card.Children.Add(Text("组件库为空。选择一套引擎并点击「安装并应用」即可建立组件库。", Gray));
        if (groups.Count > 0)
        {
            var list = new StackPanel();
            Other.Children.Add(new Border
            {
                Background = Color("#181F28"), BorderBrush = Color("#2C3744"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Child = list, Padding = new Thickness(12, 6, 12, 8),
                Margin = new Thickness(0, 0, 0, 12)
            });
            var titles = Line(("组件版本", 3, Gray), ("发行版本", 2.6, Gray), ("完整性", 1.65, Gray), ("引用引擎", 1.6, Gray));
            titles.Margin = new Thickness(38, 6, 128, 8);
            list.Children.Add(titles);
            foreach (var (label, packages) in groups)
            {
                var kind = packages[0].Kind;
                var versions = new StackPanel();
                int broken = 0;
                foreach (var p in packages)
                {
                    var item = lib.Data.Items[p.Key];
                    var users = lib.Users(p.Key, prefs).ToList();
                    var ok = lib.Ready(p);
                    if (!ok) broken++;
                    var uninstall = WriteButton("卸载", () =>
                    {
                        if (!Dialog("卸载组件", p.At(lib.Root) + "\n将移除这个受管组件。归档仍保留。", "确认卸载")) return;
                        lib.Uninstall(p.Key, prefs);
                        ShowTab(1);
                    });
                    uninstall.IsEnabled = job == null && users.Count == 0;
                    var detail = Btn("详情", () => Dialog(p.Key, p.At(lib.Root) + "\n\n" + item.Source + "\n" + item.Digest +
                        "\n\n绑定引擎\n" + (users.Count == 0 ? "暂无" : string.Join("\n", users.Select(x => x.Engine)))));
                    var version = p.Kind switch
                    {
                        "jdk" => "JDK " + p.Version,
                        "platform-tools" => "稳定版",
                        "cmdline-tools" => "latest",
                        _ => p.Version
                    };
                    var cells = Line((version, 3, White), (item.Revision, 2.6, Gray),
                        (ok ? "✓ 已验证" : "需要修复", 1.65, ok ? Mint : Amber), ($"{users.Count} 套", 1.6, Blue));
                    var row = Row(cells, detail, uninstall);
                    row.Margin = new Thickness(38, 3, 10, 3);
                    versions.Children.Add(row);
                }
                var heading = new StackPanel { Orientation = Orientation.Horizontal };
                var arrow = Text("", Mint, 12);
                arrow.FontFamily = new FontFamily("Segoe MDL2 Assets");
                arrow.Width = 24;
                heading.Children.Add(arrow);
                heading.Children.Add(Text(label, White, 15, true));
                heading.Children.Add(Text($"     {packages.Length} 个版本", Gray, 13));
                var header = new Button
                {
                    Tag = kind, Background = Color("#202C39"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(14, 8, 12, 8), Margin = new Thickness(0, 3, 0, 2),
                    Content = Row(heading, Text(broken > 0 ? $"{broken} 个需修复" : "", Amber, 13))
                };
                void Expand(bool open)
                {
                    versions.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    arrow.Text = open ? "\uE70D" : "\uE76C";
                }
                Expand(!collapsedKinds.Contains(kind));
                header.Click += (_, _) =>
                {
                    if (!collapsedKinds.Remove(kind)) collapsedKinds.Add(kind);
                    Expand(!collapsedKinds.Contains(kind));
                    allClosed = groups.All(g => collapsedKinds.Contains(g.Packages[0].Kind));
                    toggle.Content = allClosed ? "全部展开" : "全部折叠";
                };
                list.Children.Add(header);
                list.Children.Add(versions);
            }
        }
        ShowCache(lib);
    }
}
