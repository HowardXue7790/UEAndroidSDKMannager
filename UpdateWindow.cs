using System.Diagnostics;

namespace UeAndroid;

public partial class MainWindow
{
    bool checkingUpdates;

    void SetupUpdates(bool automatic)
    {
        Title += $"   v{AppUpdates.Current}";
        UpdateButton.ToolTip = $"当前版本 v{AppUpdates.Current}  ·  检查 GitHub 正式版";
        UpdateButton.Click += async (_, _) => await CheckUpdates(true);
        FeedbackButton.Click += (_, _) => ShowFeedback(OpenPage);
        if (automatic) ContentRendered += async (_, _) => await CheckUpdates(false);
    }

    internal void ShowFeedback(Action<string> openPage)
    {
        const string message = "本项目由 AI Agent 维护。每天早上，Agent 会进行一轮问题修复和代码审查。"
            + "\n\n你可以在 GitHub 提交 Issue。请先选择合适的表单，填写问题或建议。"
            + "\n\n提交前，请隐去日志和截图中的个人信息、密钥和项目机密。";
        if (Dialog("问题反馈与建议", message, "前往 GitHub 选择表单"))
            openPage(AppUpdates.Feedback);
    }

    void OpenPage(string page)
    {
        try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        {
            Dialog("无法打开浏览器", "请复制以下链接到浏览器打开。\n\n" + page);
        }
    }

    internal static string UpdateNotes(AppRelease release) =>
        string.IsNullOrWhiteSpace(release.Notes)
            ? "本次更新内容请查看 GitHub 发行说明。"
            : $"本次更新\n{release.Notes.Trim()}";

    async Task CheckUpdates(bool manual)
    {
        if (checkingUpdates || job != null) return;
        checkingUpdates = true;
        UpdateButton.IsEnabled = false;
        if (manual) UpdateButton.Content = "检查中…";
        AppRelease release;
        try
        {
            release = await AppUpdates.Latest(CancellationToken.None);
        }
        catch (Exception ex)
        {
            if (!IsLoaded) return;
            UpdateButton.Content = "检查更新";
            string reason = ex is OperationCanceledException ? "连接 GitHub 超时。" : ex.Message;
            LogMessage("更新", "检查更新失败  ·  " + reason, Amber, manual && job == null);
            if (manual) Dialog("检查更新失败", reason + "\n\n可稍后重试或前往 GitHub 手动下载。", null,
                "打开发行页", () => OpenPage(AppUpdates.Releases + "/latest"));
            return;
        }
        finally
        {
            checkingUpdates = false;
            UpdateButton.IsEnabled = job == null;
        }

        if (!IsLoaded) return;
        if (release.Version <= AppUpdates.Current)
        {
            UpdateButton.Content = "检查更新";
            if (manual)
            {
                var notes = release.Version == AppUpdates.Current ? "\n\n" + UpdateNotes(release) : "";
                Dialog("检查更新", $"当前版本 v{AppUpdates.Current}，没有更新的正式版。{notes}", null,
                    "发行说明", () => OpenPage(release.Page));
            }
            return;
        }
        UpdateButton.Content = $"更新 v{release.Version}";
        UpdateButton.Foreground = Mint;
        UpdateButton.Background = Color("#1B3636");
        LogMessage("更新", $"发现新版本 v{release.Version}，点击顶部更新按钮查看详情。", Mint, false);
        if (!manual || job != null) return;
        if (guard.Strict)
        {
            Dialog("更新前请停止严格保护", $"v{release.Version}  ·  {UpdateNotes(release)}\n\n"
                + "更新需要退出管理器。请先在「管理保护」中切换到「二级 · 持久保护」，保留文件拒写权限。更新后可重新启用严格保护。",
                null, "发行说明", () => OpenPage(release.Page));
            return;
        }
        bool installed = AppUpdates.Installed;
        var dialog = UpdateDialog(release, installed);
        if (dialog.ShowDialog() == true) await DownloadUpdate(release, installed);
        else if (dialog.Alternate) OpenPage(release.Page);
    }

    internal AppDialog UpdateDialog(AppRelease release, bool installed)
    {
        string type = installed ? "安装版 MSI" : "便携版 EXE";
        var package = release.Package(installed);
        string details = $"v{AppUpdates.Current}  →  v{release.Version}    ·    {type}    ·    {package.Size / 1048576.0:F1} MiB"
            + "\n\n" + UpdateNotes(release)
            + "\n\n从 GitHub 下载并校验 SHA-256，完成后再确认是否退出更新。工具链、配置和备份会保留。";
        return new AppDialog(this, "发现新版本", details, "下载更新", "发行说明");
    }

    async Task DownloadUpdate(AppRelease release, bool installed)
    {
        if (job != null || guard.Strict) return;
        using var current = new CancellationTokenSource();
        var progress = new Progress<string>(s =>
        {
            if (job == current && !current.IsCancellationRequested) LogMessage("更新", s);
        });
        job = current;
        string? file = null;
        bool launched = false;
        try
        {
            RefreshJobControls();
            ShowTab(tab);
            LogMessage("更新", $"正在连接 GitHub，下载 v{release.Version}…");
            file = await Task.Run(() => AppUpdates.Download(release, installed, progress, current.Token), current.Token);
            current.Token.ThrowIfCancellationRequested();
            LogMessage("更新", "更新包已通过 SHA-256 校验。", Mint);
            string next = installed ? "退出管理器并打开安装向导，请按提示完成升级。" : "退出管理器，替换当前 EXE 并自动重启。";
            if (!Dialog("更新已就绪", $"v{release.Version} 已通过校验。{next}\n\n未应用的配置草稿不会保留。", installed ? "退出并安装" : "更新并重启"))
                throw new OperationCanceledException();
            current.Token.ThrowIfCancellationRequested();
            AppUpdates.Launch(file, release, installed);
            launched = true;
        }
        catch (OperationCanceledException)
        {
            LogMessage("更新", current.IsCancellationRequested || file != null ? "已取消更新" : "下载更新超时，请重试。", Amber);
        }
        catch (Exception ex)
        {
            LogMessage("更新", "更新失败  ·  " + ex.Message, Amber);
            Dialog("更新失败", ex.Message, null, "打开发行页", () => OpenPage(release.Page));
        }
        finally
        {
            job = null;
            if (!launched)
            {
                if (file != null) AppUpdates.TryDelete(file);
                RefreshJobControls();
                ShowTab(tab);
            }
        }
        if (launched) Close();
    }
}
