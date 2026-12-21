using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO.Compression;

namespace UeAndroid;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        bool testing = args.Contains("--self-test");
        try
        {
            if (testing) return Tests.Run(args.Contains("--catalog"), args.Contains("--release"));
            if (args is ["--apply-portable", var pid, var target, var originalHash])
                return AppUpdates.ApplyPortable(int.Parse(pid), target, originalHash);
            using var gate = new Mutex(true, @"Local\UEAndroidSDKMannager.application", out bool first);
            if (!first) { AppDialog.Alert(null, "UEAndroidSDKMannager", "管理器已经启动，请查看任务栏或系统托盘。"); return 0; }
            try { AppUpdates.CleanCache(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var prefs = File.Exists(Disk.Settings) ? Disk.Read<Preferences>(Disk.Settings) : new();
            var app = new Application();
            app.DispatcherUnhandledException += (_, e) =>
            {
                e.Handled = true;
                var owner = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app.MainWindow;
                if (app.MainWindow is MainWindow main) main.LogMessage("错误", e.Exception.Message, Brushes.SandyBrown);
                AppDialog.Alert(owner, "操作未完成", e.Exception.Message);
            };
            return app.Run(new MainWindow(prefs));
        }
        catch (Exception ex)
        {
            if (testing) File.WriteAllText("test-result.txt", ex.ToString());
            else AppDialog.Alert(null, "UEAndroidSDKMannager 启动失败", ex.ToString());
            return 1;
        }
    }
}

internal static class Tests
{
    public static int Run(bool online, bool verifyRelease)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ue-sdk-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Disk.Home = Path.Combine(dir, "state"); Disk.UserIni = Path.Combine(dir, "global", "UserEngine.ini");
        var report = new List<string>();
        void Test(bool ok, string name) { if (!ok) throw new Exception("FAILED " + name); report.Add("OK  " + name); }
        CheckUpdates(dir, Test);
        JdkDownloadTests.Run(dir, Test).GetAwaiter().GetResult();
        if (verifyRelease)
        {
            var latest = AppUpdates.Latest(default).GetAwaiter().GetResult();
            Test(latest.Version == AppUpdates.Current, $"GitHub latest release v{latest.Version} matches application");
            Test(!string.IsNullOrWhiteSpace(latest.Notes), "published release includes update notes");
            foreach (var installed in new[] { false, true })
            {
                string file = Path.Combine(AppContext.BaseDirectory, installed ? AppUpdates.Installer : AppUpdates.Portable);
                using var input = File.OpenRead(file);
                var package = latest.Package(installed);
                Test(input.Length == package.Size && Convert.ToHexString(SHA256.HashData(input)).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase),
                    $"published digest matches {Path.GetFileName(file)}");
            }
        }
        void Write(string path, string s) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, s); }
        var prefs = new Preferences { Folder = dir };
        var warnings = new List<string>();
        var all = Engine.Scan(prefs, warnings);
        report.Add($"Detected {all.Count} engines, {warnings.Count} invalid");
        var lib = new Library(dir);
        foreach (var item in all)
        {
            var r = Rule.Get(item);
            if (r.Recommended != null)
            {
                var example = new Plan(item, r.Recommended, lib);
                report.Add($"{item.Name} {item.Version} API {example.Spec.Api} build {example.Spec.Tools} NDK {example.Spec.Ndk} isolated {example.Isolate}");
            }
        }
        var root = Path.Combine(dir, "模拟引擎 5.6");
        var ini = Path.Combine(root, @"Engine\Config\BaseEngine.ini");
        Write(Path.Combine(root, @"Engine\Build\Build.version"), "{\"MajorVersion\":5,\"MinorVersion\":6,\"PatchVersion\":1}");
        string text = "; header\r\n[" + Patch.Sdk + "]\r\nSDKAPILevel=latest ; keep\r\nNDKAPILevel=android-27\r\n[Other]\r\nSDKPath=stay\r\n[" + Patch.Runtime + "]\r\nBuildToolsOverride=\r\n";
        Write(ini, text); File.WriteAllText(ini, text, Encoding.UTF8);
        var e = Engine.Inspect(root, "test");
        var c = Rule.Get(e).Recommended!;
        var plan = new Plan(e, c, lib);
        Test(plan.Missing.Count() == 7 && !Directory.Exists(lib.Root), "clean plan");
        lib.Init();
        foreach (var part in plan.Packages)
        {
            var path = part.At(lib.Root);
            var files = part.Kind switch
            {
                "cmdline-tools" => new[] { @"lib\sdkmanager-classpath.jar", @"bin\sdkmanager.bat" },
                "platform-tools" => ["adb.exe"],
                "platforms" => ["android.jar"],
                "ndk" => ["ndk-build.cmd", @"toolchains\llvm\prebuilt\windows-x86_64\bin\clang.exe"],
                "jdk" => [@"bin\java.exe", @"bin\javac.exe"],
                "cmake" => [@"bin\cmake.exe"],
                _ => ["aapt.exe", "apksigner.bat", "zipalign.exe"]
            };
            foreach (var f in files) Write(Path.Combine(path, f), "fixture");
            if (part.Kind == "cmdline-tools")
            {
                string cli = Path.Combine(dir, "newcli");
                Write(Path.Combine(cli, @"bin\android.exe"), "fixture");
                Test(part.Valid(cli), "native Android CLI");
            }
            Write(Path.Combine(path, "release"), "JAVA_VERSION=\"21.0.3\"");
            Write(Path.Combine(path, "source.properties"), "AndroidVersion.ApiLevel=34\nPkg.Revision=" + part.Version);
            lib.Data.Items[part.Key] = new(part.Version, "", "test");
        }
        Disk.Save(lib.Index, lib.Data);
        plan.Verify();
        Backup.Apply(e, plan.Edit, prefs, plan.Bind());
        var updated = File.ReadAllText(ini);
        Test(updated.Contains("SDKAPILevel=android-34 ; keep") && updated.Contains("NDKAPILevel=android-27") && updated.Contains("SDKPath=stay") && updated.Contains("BuildToolsOverride=35.0.1"), "targeted INI edits");
        var again = new Plan(e, c, new Library(dir));
        Test(!again.Missing.Any() && !again.Edit.Changed, "offline repeat");
        Backup.Apply(e, again.Edit, prefs, again.Bind());
        Test(Backup.List(e).Count() == 1, "idempotent backup");
        var newer = new Plan(e, c with { Api = "35" }, lib);
        Test(newer.Missing.Single().Key == "platforms;android-35", "only add API 35");
        Test(lib.Users("ndk;" + c.Ndk, prefs).Count() == 1, "shared reference");
        var back = Disk.Read<Backup>(Backup.List(e).Single());
        back.Restore(e, prefs);
        Test(File.ReadAllBytes(ini).SequenceEqual(plan.Edit.Original), "byte-exact rollback");
        bool rejected = false; try { newer.Edit.Commit(); } catch (IOException) { rejected = true; }
        Test(rejected, "concurrent changes blocked");
        var user = "[" + Patch.Sdk + "]\r\nJavaPath=(Path=\"X:/java\")\r\nOther=yes\r\n";
        Write(Disk.UserIni, user);
        File.SetAttributes(Disk.UserIni, FileAttributes.ReadOnly);
        using (var protection = new Protection())
        {
            string InitialAcl() => new FileInfo(Disk.UserIni).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
            string baseline = InitialAcl();
            protection.SetLevel(ProtectionLevel.ReadOnly, Patch.Global());
            Test(protection.Status() == "只读" && InitialAcl() == baseline, "read-only tier leaves ACL unchanged");
            protection.SetLevel(ProtectionLevel.Persistent, Patch.Global());
            Test(protection.Status() == "持久" && InitialAcl() != baseline && !protection.Writable() && File.ReadAllText(Disk.UserIni).Contains("Other=yes") && !Patch.Global().Changed, "isolated ACL and global cleanup");
            protection.SetLevel(ProtectionLevel.Strict, Patch.Global());
            Test(protection.Strict && protection.Status() == "严格", "strict lock");
            protection.SetLevel(ProtectionLevel.Persistent, Patch.Global());
            Test(!protection.Strict && protection.Status() == "持久", "strict downgrade retains persistent ACL");
            protection.SetLevel(ProtectionLevel.ReadOnly, Patch.Global());
            Test(!protection.Strict && protection.Status() == "只读" && InitialAcl() == baseline, "downgrade restores original ACL");
            protection.SetLevel(ProtectionLevel.Strict, Patch.Global());
            protection.Disable(true);
            Test(File.ReadAllText(Disk.UserIni) == user && new FileInfo(Disk.UserIni).IsReadOnly, "restore user file and attributes");
        }
        File.SetAttributes(Disk.UserIni, FileAttributes.Normal);
        using (var protection = new Protection())
        {
            protection.SetLevel(ProtectionLevel.Strict, Patch.Global());
            protection.Disable(false);
            Test(protection.Writable() && !protection.Managed && !Patch.Global().Changed, "direct strict activation and unlock retaining cleaned content");
        }
        var cacheDir = Path.Combine(dir, "cache-test");
        var fakeLib = new Library(cacheDir); fakeLib.Init();
        Directory.CreateDirectory(Path.Combine(fakeLib.Root, "cache"));
        string zip = Path.Combine(dir, "fake.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("platform-tools/adb.exe");
        var bytes = File.ReadAllBytes(zip);
        string digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        File.Move(zip, Path.Combine(fakeLib.Root, "cache", digest + ".zip"));
        var artifact = new Artifact(new("platform-tools"), "invalid:test", digest, bytes.Length, "1");
        Downloads.Install(fakeLib, [artifact], new Progress<string>(), default).GetAwaiter().GetResult();
        Test(fakeLib.Ready(artifact.Part), "verified archive cache installation");
        if (online)
        {
            var packages = all.Select(Rule.Get).Where(x => x.Recommended != null).SelectMany(x => new Plan(e, x.Recommended!, lib).Packages).Concat(plan.Packages);
            var details = Downloads.Resolve(packages, default).GetAwaiter().GetResult();
            foreach (var a in details) report.Add($"catalog {a.Part.Key}  {a.Revision}  {a.Size}  {a.LicenseHash}");
            Test(details.Count >= 7, "remote catalog without installing");
        }
        var app = new Application();

        // Drive the actual window through a pending job with two isolated mock engines.
        Write(Disk.UserIni, "");
        var other = Path.Combine(dir, "模拟引擎 B");
        Write(Path.Combine(other, @"Engine\Build\Build.version"), File.ReadAllText(Path.Combine(root, @"Engine\Build\Build.version")));
        var otherIni = Path.Combine(other, @"Engine\Config\BaseEngine.ini");
        Write(otherIni, text);
        foreach (var (key, revision) in new Dictionary<string, string>
        {
            ["jdk;8"]="jdk8u514-b01", ["platforms;android-35"]="2", ["platforms;android-34"]="3",
            ["platform-tools"]="37.0.3", ["jdk;21"]="jdk-21.0.13.1+2", ["cmdline-tools;latest"]="24.0"
        }) lib.Data.Items[key] = new(revision, "", "test");
        var groups = MainWindow.LibraryGroups(lib);
        Test(groups.Count == 7 && groups[0].Packages.Select(p => p.Version).SequenceEqual(new[] {"android-35","android-34"}) &&
             groups.Single(g => g.Label=="JDK").Packages.First().Version == "21", "group library and sort versions numerically");
        var sdk35 = new Package("platforms;android-35").At(lib.Root);
        Write(Path.Combine(sdk35, "android.jar"), "fixture");
        Write(Path.Combine(sdk35, "source.properties"), "AndroidVersion.ApiLevel=35");
        Disk.Save(lib.Index, lib.Data);
        prefs.Manual.AddRange([root, other]);
        var win = new MainWindow(prefs, checkForUpdates: false);
        win.Show(); win.UpdateLayout();
        void Click(string control) => ((System.Windows.Controls.Button)win.FindName(control)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        static void Capture(Window window, string name)
        {
            window.UpdateLayout();
            var map = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            map.Render(window);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(map));
            Directory.CreateDirectory("obj");
            using var file = File.Create(Path.Combine("obj", name + ".png"));
            png.Save(file);
        }
        async Task CheckJob()
        {
            Test(!win.LogDrawer.IsVisible && win.LogView.Document.Blocks.Count > 0, "collapsed drawer retains startup scan");
            var opened = new List<string>();
            foreach (var action in new[] { "cancel", "close", "confirm" })
            {
                var inspect = win.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = win.OwnedWindows.OfType<AppDialog>().Single();
                    try
                    {
                        if (action == "cancel") Capture(dialog, "feedback");
                        return dialog.Message.Text.Contains("AI Agent") && dialog.Message.Text.Contains("每天早上") &&
                               dialog.Message.Text.Contains("问题修复和代码审查") && dialog.Message.Text.Contains("GitHub 提交 Issue");
                    }
                    finally
                    {
                        if (action == "close") dialog.Close();
                        else Press(action == "confirm" ? dialog.Primary : dialog.Dismiss);
                    }
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                win.ShowFeedback(opened.Add);
                Test(await inspect && (action == "confirm"
                    ? opened.SequenceEqual(["https://github.com/HowardXue7790/UEAndroidSDKMannager/issues/new/choose"])
                    : opened.Count == 0), "feedback dialog and GitHub form chooser on " + action);
            }
            var width = win.Width;
            win.Width = win.MinWidth;
            win.UpdateButton.Content = "更新 v1.10.0";
            await win.Dispatcher.InvokeAsync(() => Capture(win, "feedback-narrow"), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Test(win.FeedbackButton.ActualWidth >= 50 && win.UpdateButton.ActualWidth >= 90 &&
                 win.FeedbackButton.TranslatePoint(new Point(), win).X >= win.HistoryTab.TranslatePoint(new Point(win.HistoryTab.ActualWidth, 0), win).X,
                 "feedback and update buttons fit at minimum width");
            win.Width = width;
            win.UpdateButton.Content = "检查更新";
            var package = new UpdatePackage(72_000_000, new string('a', 64));
            var preview = new AppRelease(new Version(1, 10, 0), package, package, "- 优化组件下载。\n- 支持查看更新内容。");
            var update = win.UpdateDialog(preview, false);
            update.ContentRendered += (_, _) =>
            {
                try { Capture(update, "update"); }
                finally { update.DialogResult = false; }
            };
            Test(update.ShowDialog() == false && update.Message.Text.ReplaceLineEndings("\n").Contains(preview.Notes!) &&
                 update.Message.Text.Contains("便携版 EXE") && update.Primary.Content.Equals("下载更新"), "update dialog shows notes before download");
            Click("LibTab");
            Capture(win, "groups");
            var panel = (System.Windows.Controls.StackPanel)((System.Windows.Controls.Border)win.Other.Children[1]).Child;
            var groupButton = (System.Windows.Controls.Button)panel.Children[1];
            void Press(System.Windows.Controls.Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Press(groupButton);
            Test(panel.Children[2].Visibility == Visibility.Collapsed && panel.Children[4].Visibility == Visibility.Visible, "independent group collapse");
            Press(groupButton);
            Test(panel.Children[2].Visibility == Visibility.Visible, "expand library group");
            Click("ConfigTab");
            void Choose(string id, bool accept, bool capture = false)
            {
                var picker = win.ProtectionOptions();
                picker.ContentRendered += (_, _) =>
                {
                    if (capture) Capture(picker, "protection");
                    picker.Dispatcher.InvokeAsync(() =>
                    {
                        var confirm = picker.OwnedWindows.OfType<AppDialog>().FirstOrDefault();
                        if (confirm != null) Press(accept ? confirm.Primary : confirm.Dismiss);
                    });
                    Press((System.Windows.Controls.Button)picker.FindName(id));
                    if (picker.IsVisible) picker.DialogResult = false;
                };
                Test(picker.ShowDialog() == accept, "protection dialog " + id + (accept ? " accepted" : " cancelled"));
            }
            Choose("SetPersistent", false, true);
            Test(!new Protection().Managed && !new FileInfo(Disk.UserIni).IsReadOnly, "cancel makes no changes");
            Choose("SetReadOnly", true);
            Choose("SetPersistent", true);
            Choose("SetStrict", true);
            Choose("SetReadOnly", false);
            Choose("SetPersistent", true);
            Choose("ReleaseRestore", false);
            Choose("ReleaseOnly", true);
            Choose("SetReadOnly", true);
            Choose("ReleaseRestore", true);
            Test(!new Protection().Managed && !new FileInfo(Disk.UserIni).IsReadOnly, "confirmed changes restored initial permissions");
            Click("LogToggle");
            win.UpdateLayout();
            Test(win.LogDrawer.IsVisible && win.LogTools.IsVisible, "expand log drawer");
            var modal = new AppDialog(win, "确认安装与配置", "将更新以下引擎，写入前自动备份。\n\nUE_5.6    ·    Android API 34\n\n[/Script/AndroidPlatformEditor.AndroidSDKSettings]\nSDKAPILevel=android-34\n\n[/Script/AndroidRuntimeSettings.AndroidRuntimeSettings]\nBuildToolsOverride=35.0.1", "确认应用", "查看详情");
            modal.ContentRendered += (_, _) => {
                try { Capture(modal, "dialog"); }
                finally { modal.DialogResult = false; }
            };
            Test(modal.ShowDialog() == false && !modal.Alternate, "themed modal cancel");
            var confirm = new AppDialog(win, "确认操作", "测试确认回调", "确认");
            confirm.ContentRendered += (_, _) => confirm.Primary.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Test(confirm.ShowDialog() == true, "themed modal confirm");
            var alt = new AppDialog(win, "查看详情", "测试备用按钮", null, "更多");
            alt.ContentRendered += (_, _) => alt.Secondary.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Test(alt.ShowDialog() == false && alt.Alternate, "themed alternate action");
            win.Search.Text = "模拟引擎 5.6";
            var batch = new List<Plan> { new(e, c, lib) };
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var run = win.RunJob(batch, async (progress, token) =>
            {
                progress.Report("模拟下载中");
                await ready.Task.WaitAsync(token);
                return await win.ApplyPlans(batch, progress, token);
            });
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            Test(!run.IsCompleted && win.Engines.IsEnabled && win.Search.IsEnabled &&
                 win.TaskStatus.Text.Contains("模拟下载中") && win.Stop.IsVisible, "responsive list and progress during install");
            win.Search.Text = "模拟引擎 B";
            Test(win.Header.Text.Contains("模拟引擎 B") && win.Check.IsEnabled && win.Review.IsEnabled &&
                 !win.Apply.IsEnabled && !win.Change.IsEnabled && !win.UpdateButton.IsEnabled, "engine switching and write guards");
            bool entered = false;
            await win.RunJob(batch, (_, _) => { entered = true; return Task.FromResult(""); });
            Test(!entered, "duplicate job blocked");
            Click("LibTab"); win.UpdateLayout();
            Test(win.OtherView.IsVisible && win.LibTab.IsEnabled && !win.Reset.IsEnabled, "library navigation while active");
            Test(win.LogDrawer.IsVisible && win.LogTools.IsVisible && win.CopyLog.IsEnabled, "drawer retained on library tab");
            Click("HistoryTab"); win.UpdateLayout();
            Test(win.OtherView.IsVisible && win.HistoryTab.IsEnabled, "history navigation while active");
            Click("ConfigTab"); Click("Custom"); win.UpdateLayout();
            Test(!win.Apply.IsEnabled && win.Engines.IsEnabled && win.Custom.IsEnabled, "drafts while active");
            ready.SetResult();
            await run;
            Test(File.ReadAllText(otherIni) == text && File.ReadAllText(ini).Contains("SDKAPILevel=android-34") &&
                 win.Header.Text.Contains("模拟引擎 B") && win.Apply.IsEnabled && win.Change.IsEnabled, "job target is independent of selection");
            win.Search.Clear();
            Click("Official");
            Capture(win, "drawer");
            string DrawerText() => new System.Windows.Documents.TextRange(win.LogView.Document.ContentStart, win.LogView.Document.ContentEnd).Text;
            Test(DrawerText().Contains("模拟下载中") && DrawerText().Contains("已校验并应用"), "progress and results in log");
            Click("LogToggle");
            Test(!win.LogDrawer.IsVisible && win.TaskStatus.IsVisible, "collapse leaves summary");
            var cancel = win.RunJob(batch, async (_, token) => { await Task.Delay(Timeout.Infinite, token); return ""; });
            Click("LibTab"); Click("Stop"); await cancel;
            Test(!win.Stop.IsVisible && win.TaskStatus.Text.Contains("已取消") && win.Change.IsEnabled && win.UpdateButton.IsEnabled, "cancel from library and recover");
            Click("ConfigTab");
            await win.RunJob(batch, (_, _) => Task.FromException<string>(new IOException("模拟异常")));
            Test(win.Apply.IsEnabled && win.Engines.IsEnabled && win.TaskStatus.Text.Contains("模拟异常"), "error recovery");
            Click("LogToggle");
            Test(DrawerText().Contains("任务已取消") && DrawerText().Contains("模拟异常"), "hidden drawer captures cancellation and errors");
            var persisted = File.ReadAllText(Path.Combine(Disk.Home, "history.log"));
            Click("ClearLog");
            Test(win.LogCount.Text == "0" && !win.CopyLog.IsEnabled && File.ReadAllText(Path.Combine(Disk.Home, "history.log")) == persisted, "clear only the current log view");
            Click("LogToggle");
            Click("Official");
        }
        var frame = new System.Windows.Threading.DispatcherFrame();
        var test = win.Dispatcher.InvokeAsync(CheckJob).Task.Unwrap();
        _ = test.ContinueWith(_ => win.Dispatcher.InvokeAsync(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        test.GetAwaiter().GetResult();
        win.UpdateLayout();
        var map = new RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        map.Render(win);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(map));
        Directory.CreateDirectory("obj");
        using (var file = File.Create(Path.Combine("obj", "smoke.png"))) png.Save(file);
        if (all.Count > 0)
        {
            foreach (var button in new[] { "Custom", "Official", "LibTab", "HistoryTab", "ConfigTab" }) { Click(button); win.UpdateLayout(); }
            Test(true, "tabs and custom fields");
        }
        win.Close();
        Test(map.PixelWidth > 800, "WPF render");
        File.WriteAllLines("test-result.txt", report);
        if (Directory.GetParent(dir)!.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(Path.GetFileName(dir), "^ue-sdk-test-[a-f0-9]{32}$")) Directory.Delete(dir, true);
        return 0;
    }

    static void CheckUpdates(string dir, Action<bool, string> test)
    {
        var data = "portable fixture"u8.ToArray();
        var exe = new UpdatePackage(data.Length, Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant());
        var msi = new UpdatePackage(42, new string('A', 64));
        var json = JsonSerializer.Serialize(new { version = "1.10.0", exe, msi });
        var release = AppUpdates.Parse(json);
        test(release.Notes == null && MainWindow.UpdateNotes(release).Contains("发行说明"), "legacy manifest without notes");
        const string notes = "第一项\n第二项";
        var annotated = AppUpdates.Parse(JsonSerializer.Serialize(new { version = "1.10.0", exe, msi, notes }));
        test(annotated.Notes == notes && MainWindow.UpdateNotes(annotated).Contains(notes), "multiline Chinese release notes");
        test(release.Version > new Version(1, 9, 9) && AppUpdates.Current.Revision == -1, "numeric update version comparison");
        test(release.Package(true) == msi && release.Package(false) == exe &&
             release.DownloadUrl(true).EndsWith("/v1.10.0/" + AppUpdates.Installer) &&
             release.DownloadUrl(false).EndsWith("/v1.10.0/" + AppUpdates.Portable), "pin MSI and portable assets to release tag");
        foreach (string invalid in new[] { "{}", json.Replace(exe.Sha256, "bad"), json.Replace("1.10.0", "1.10.0-beta"), json.Replace("1.10.0", "1.10.0.1") })
        {
            bool blocked = false;
            try { AppUpdates.Parse(invalid); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { blocked = true; }
            test(blocked, "reject malformed update manifest");
        }
        string target = Path.Combine(dir, "模拟 便携版.exe"), file = Path.Combine(dir, "update.exe");
        void Save(UpdatePackage package, CancellationToken token = default) =>
            AppUpdates.SaveVerified(new MemoryStream(data), file, package, new Progress<string>(), token).GetAwaiter().GetResult();
        foreach (var bad in new[] { exe with { Sha256 = msi.Sha256 }, exe with { Size = data.Length - 1 }, exe with { Size = data.Length + 1 } })
        {
            try { Save(bad); }
            catch (InvalidDataException) { }
            test(!File.Exists(file), "reject corrupt or incorrectly sized download");
        }
        try { Save(exe, new CancellationToken(true)); }
        catch (OperationCanceledException) { }
        test(!File.Exists(file), "cancel update and clean partial file");
        Save(exe);
        File.WriteAllText(target, "old");
        try { AppUpdates.ReplacePortable(file, target, () => throw new IOException("simulated launch failure")); }
        catch (IOException) { }
        test(File.ReadAllText(target) == "old", "rollback on restart failure");
        AppUpdates.ReplacePortable(file, target, () => { });
        test(File.ReadAllBytes(target).SequenceEqual(data) && Directory.GetFiles(dir).Length == 2, "replace portable executable and remove backup");
    }
}
