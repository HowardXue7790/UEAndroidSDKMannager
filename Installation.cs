using System.Windows;
using System.Windows.Controls;

namespace UeAndroid;

public partial class MainWindow
{
    // Keep the running operation independent of the current view and editable drafts.
    CancellationTokenSource? job;
    string resultDetails = "";
    HashSet<string> targets = [];

    void CancelJob()
    {
        if (job == null) return;
        Stop.IsEnabled = false;
        LogMessage("取消", targets.Count == 0 ? "正在取消更新…" : "正在取消，已完成的组件将保留…", Amber);
        job.Cancel();
    }

    void RefreshJobControls()
    {
        bool idle = job == null;
        Change.IsEnabled = Protect.IsEnabled = idle;
        UpdateButton.IsEnabled = idle && !checkingUpdates;
        Reset.IsEnabled = idle && prefs.Folder != null;
        Stop.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        Stop.IsEnabled = job is { IsCancellationRequested: false };
        Results.Visibility = idle && resultDetails.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    Button WriteButton(string text, Action action)
    {
        var button = Btn(text, () => { if (job == null) action(); });
        button.IsEnabled = job == null;
        return button;
    }

    async Task Install()
    {
        if (job != null || !Apply.IsEnabled) return;
        var plans = Plans();
        if (plans.Count == 0) return;
        await RunJob(plans, async (progress, token) =>
        {
            var lib = plans[0].Library;
            var remote = await Task.Run(async () =>
            {
                if (plans.All(p => p.Engine.Running())) throw new IOException("所选引擎正在运行，请关闭编辑器或构建任务后再应用。");
                if (Patch.Global().Changed) throw new IOException("全局 UserEngine.ini 正在覆盖设置，请先通过「管理保护」备份并清除冲突键。");
                return await Downloads.Resolve(plans.SelectMany(x => x.Missing), token);
            }, token);
            token.ThrowIfCancellationRequested();
            string notice = string.Join("\n", remote.Select(a => $"{a.Part.Key}   {a.Revision}   {a.Size / 1048576.0:F1} MiB"));
            string licenses = string.Join("\n\n", remote.Where(x => x.License != null).Select(a => a.LicenseName + "\n" + a.License).Distinct());
            string prompt = $"目标库  {lib.Root}\n包总量 {remote.Sum(x => x.Size) / 1048576.0:F1} MiB（缓存校验通过后跳过下载）\n{notice}\n\n将更新以下引擎，写入前自动备份。运行中的引擎将跳过写入。\n\n{Diff(plans)}\n\n{licenses}";
            if (!Dialog("确认安装与配置", prompt, licenses.Length > 0 ? "同意所列 Android 许可并应用" : "确认应用"))
                throw new OperationCanceledException(token);
            LogMessage("安装", $"本次需要准备 {remote.Count} 个组件，目标库 {lib.Root}");
            await Task.Run(() => Downloads.Install(lib, remote, progress, token), token);
            return await ApplyPlans(plans, progress, token);
        });
    }

    internal async Task<string> ApplyPlans(List<Plan> plans, IProgress<string> progress, CancellationToken token)
    {
        var results = new List<string>();
        foreach (var plan in plans)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                progress.Report("校验组件  ·  " + plan.Engine.Name);
                await Task.Run(plan.Verify, token);
                token.ThrowIfCancellationRequested();
                // Only block edits to settings.json for the short, atomic commit.
                Add.IsEnabled = Manual.IsEnabled = false;
                var snapshot = new Preferences
                {
                    Folder = prefs.Folder, Manual = [..prefs.Manual], Applied = new(prefs.Applied)
                };
                try
                {
                    progress.Report("写入配置  ·  " + plan.Engine.Name);
                    await Task.Run(() =>
                    {
                        if (Patch.Global().Changed) throw new IOException("发现全局覆盖");
                        Backup.Apply(plan.Engine, plan.Edit, snapshot, plan.Bind());
                    }, token);
                }
                finally
                {
                    prefs.Applied = snapshot.Applied;
                    Add.IsEnabled = Manual.IsEnabled = true;
                }
                results.Add(plan.Engine.Name + "   ✓ 已校验并应用");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                results.Add(plan.Engine.Name + "   × " + ex.Message);
                Disk.Log(results.Last());
            }
        }
        return string.Join("\n", results);
    }

    internal async Task RunJob(List<Plan> plans, Func<IProgress<string>, CancellationToken, Task<string>> run)
    {
        if (job != null || plans.Count == 0) return;
        using var current = new CancellationTokenSource();
        string title = plans.Count == 1 ? plans[0].Engine.Name : $"{plans.Count} 套引擎";
        var progress = new Progress<string>(s =>
        {
            if (job == current && !current.IsCancellationRequested) LogMessage("进度", $"{title}    ·    {s}");
        });
        targets = plans.Select(p => p.Engine.Id).ToHashSet();
        job = current;
        resultDetails = "";
        LogMessage("任务", title + "    ·    正在检查组件清单…");
        TaskStatus.ToolTip = string.Join("\n", plans.Select(p => p.Engine.PathName));
        try
        {
            RefreshJobControls();
            Filter();
            resultDetails = await run(progress, current.Token);
            var failed = resultDetails.Contains("   × ");
            foreach (var line in resultDetails.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                LogMessage("结果", line, line.Contains("   × ") ? Amber : Mint, false);
            LogMessage(failed ? "警告" : "完成", title + (failed ? "    ·    部分操作未完成，请查看结果" : "    ·    任务完成，重启对应引擎后生效"), failed ? Amber : Mint);
        }
        catch (OperationCanceledException)
        {
            LogMessage("取消", current.IsCancellationRequested ? "任务已取消" : "未执行或请求超时", Amber);
            resultDetails = "已完成的组件和配置将保留。可在操作记录中查看详情。";
        }
        catch (Exception ex)
        {
            LogMessage("错误", title + "    ·    任务中止    ·    " + ex.Message + "\n" + ex.InnerException?.Message, Amber);
            resultDetails = ex.Message + "\n" + ex.InnerException?.Message;
            Disk.Log(ex.ToString());
        }
        finally
        {
            job = null;
            targets.Clear();
            TaskStatus.ToolTip = resultDetails;
            RefreshJobControls();
            Filter();
            if (tab != 0) ShowTab(tab);
        }
    }
}
