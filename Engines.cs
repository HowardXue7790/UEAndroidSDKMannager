global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
global using System.Text;
global using System.Text.Json;
global using System.Text.RegularExpressions;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Security.Cryptography;
using Microsoft.Win32;

namespace UeAndroid;

public static class Disk
{
    public static string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UEAndroidSDKMannager");
    public static string UserIni = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Unreal Engine\Engine\Config\UserEngine.ini");
    public static string Settings => Path.Combine(Home, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip };
    // A reader may briefly overlap an atomic replacement while the user changes tabs.
    public static byte[] Bytes(string file)
    {
        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        return copy.ToArray();
    }
    public static string ReadText(string file)
    {
        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(source);
        return reader.ReadToEnd();
    }
    public static T Read<T>(string file) => JsonSerializer.Deserialize<T>(ReadText(file), Json) ?? throw new InvalidDataException(file);
    public static void Save<T>(string file, T data) => Atomic(file, JsonSerializer.SerializeToUtf8Bytes(data, Json));
    public static void Atomic(string file, byte[] bytes, byte[]? expected = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            if (expected != null && !File.ReadAllBytes(file).SequenceEqual(expected)) throw new IOException("文件已被外部修改，请重新预览。");
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static string Full(string p)
    {
        p = p.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(p) || p.IndexOfAny(['\r', '\n', '"']) >= 0) throw new ArgumentException("需要绝对路径 " + p);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
    }
    public static string Id(string p) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Full(p).ToUpperInvariant())))[..24];
    public static void Plain(string p)
    {
        if ((File.Exists(p) || Directory.Exists(p)) && File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("拒绝修改重解析点 " + p);
    }
    public static event Action<string>? Logged;
    public static void Log(string line)
    {
        Directory.CreateDirectory(Home);
        File.AppendAllText(Path.Combine(Home, "history.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}\r\n");
        Logged?.Invoke(line);
    }
}
public record Choice(string Api, string Tools, string Ndk, string Java, string Cmake, string NdkApi = "", string SdkPath = "", string NdkPath = "", string JavaPath = "", bool Custom = false)
{
    public void Validate()
    {
        if (!Regex.IsMatch(Api, @"^\d{2,3}$") || !Regex.IsMatch(Tools, @"^\d+\.\d+\.\d+$") ||
           !Regex.IsMatch(Ndk, @"^\d+\.\d+\.\d+$") || !Regex.IsMatch(Java, @"^(8|1[1-9]|2\d)$") ||
           !Regex.IsMatch(Cmake, @"^(\d+\.\d+\.\d+(\.\d+)?)?$") ||
           !Regex.IsMatch(NdkApi, @"^(android-\d{2,3}|latest)?$"))
            throw new ArgumentException("请检查版本号。编译 API 填数字，NDK 填完整包号，JDK 填主版本，NDK API 可留空。");
        foreach (var path in new[] { SdkPath, NdkPath, JavaPath }) if (path != "") Disk.Full(path);
    }
}
public record Binding(string Engine, string Root, Choice Spec, string[] Packages, string IniDigest);
public class Preferences
{
    public string? Folder { get; set; }
    public List<string> Manual { get; set; } = [];
    public Dictionary<string, Binding> Applied { get; set; } = new();
    public string Root => Folder ?? Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    public void Save() => Disk.Save(Disk.Settings, this);
}
public record Engine(string PathName, Version Version, string Origin)
{
    public string Id => Disk.Id(PathName);
    public string Name => Path.GetFileName(PathName);
    public string Ini => Path.Combine(PathName, "Engine", "Config", "BaseEngine.ini");
    public string Series => Version.ToString(2);
    public string JsonPath => Path.Combine(PathName, @"Engine\Config\Android\Android_SDK.json");
    public bool CanPin => Version >= new Version(5, 3) && (Disk.ReadText(Ini).Contains("BuildToolsOverride", StringComparison.OrdinalIgnoreCase) ||
        new[] { "UEDeployAndroid", "AndroidToolChain" }.Any(f => { var p = Path.Combine(PathName, @"Engine\Source\Programs\UnrealBuildTool\Platform\Android", f + ".cs"); return File.Exists(p) && File.ReadAllText(p).Contains("BuildToolsOverride"); }));
    public bool Running()
    {
        foreach (var n in new[] { "UE4Editor", "UnrealEditor", "UnrealEditor-Cmd", "UE4Editor-Cmd", "UnrealBuildTool" })
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName(n))
                using (proc) { try { if (proc.MainModule?.FileName?.StartsWith(PathName + "\\", StringComparison.OrdinalIgnoreCase) == true) return true; } catch (System.ComponentModel.Win32Exception) { } }
        return false;
    }
    public static Engine Inspect(string root, string source)
    {
        var p = Disk.Full(root);
        if (Path.GetFileName(p).Equals("Engine", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(p, "Build", "Build.version")))
            p = Directory.GetParent(p)!.FullName;
        var build = Disk.Read<JsonElement>(Path.Combine(p, @"Engine\Build\Build.version"));
        var e = new Engine(p, new Version(build.GetProperty("MajorVersion").GetInt32(), build.GetProperty("MinorVersion").GetInt32(), build.GetProperty("PatchVersion").GetInt32()), source);
        if (!File.Exists(e.Ini)) throw new FileNotFoundException("缺少 BaseEngine.ini", e.Ini);
        return e;
    }
    public static List<Engine> Scan(Preferences prefs, List<string> warnings)
    {
        var found = new Dictionary<string, Engine>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p, string origin)
        {
            if (string.IsNullOrWhiteSpace(p) || !seen.Add(p.Replace('/', '\\').TrimEnd('\\'))) return;
            try { var e = Inspect(p, origin); found.TryAdd(e.Id, e); } catch (Exception ex) { warnings.Add($"{p} · {ex.Message}"); }
        }
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                try
                {
                    using var key = RegistryKey.OpenBaseKey(hive, view);
                    bool user = hive == RegistryHive.CurrentUser;
                    using var sub = key.OpenSubKey(user ? @"SOFTWARE\Epic Games\Unreal Engine\Builds" : @"SOFTWARE\EpicGames\Unreal Engine");
                    if (sub == null) continue;
                    if (user) foreach (var k in sub.GetValueNames()) Add(sub.GetValue(k) as string, "注册表 · " + k);
                    else foreach (var k in sub.GetSubKeyNames()) { using var entry = sub.OpenSubKey(k); Add(entry?.GetValue("InstalledDirectory") as string, "注册表 · " + k); }
                }
                catch (Exception ex) { warnings.Add(ex.Message); }
        var dat = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\UnrealEngineLauncher\LauncherInstalled.dat");
        if (File.Exists(dat)) try
            {
                foreach (var item in Disk.Read<JsonElement>(dat).GetProperty("InstallationList").EnumerateArray())
                    if (item.GetProperty("AppName").GetString()?.StartsWith("UE_") == true) Add(item.GetProperty("InstallLocation").GetString(), "Epic Launcher");
            }
            catch (Exception ex) { warnings.Add(ex.Message); }
        foreach (var p in prefs.Manual) Add(p, "手动添加");
        return found.Values.OrderByDescending(x => x.Version).ThenBy(x => x.Name).ToList();
    }
}
public record Rule(Choice? Recommended, string Details, string Link, int MinApi)
{
    public static Rule Get(Engine e)
    {
        const string docs = "https://dev.epicgames.com/documentation/en-us/unreal-engine/";
        string url = docs + "android-development-requirements-for-unreal-engine?application_version=" + e.Series;
        if (e.Series is "5.9" or "5.5" or "4.27") url = docs + "unreal-engine-" + (e.Series == "4.27" ? e.Series : e.Series.Replace('.', '-')) + "-release-notes";
        var note = new StringBuilder("Epic UE " + e.Version + "  ·  编译 SDK 与项目 Target SDK 分开设置。");
        var local = new Dictionary<string, string>();
        if (File.Exists(e.JsonPath)) try
            {
                foreach (var prop in Disk.Read<JsonElement>(e.JsonPath).EnumerateObject()) local[prop.Name] = prop.Value.ToString();
                note.AppendLine().Append("引擎 Android_SDK.json  " + string.Join("   ", local.Where(x => new[] { "platforms", "build-tools", "ndk", "cmake" }.Contains(x.Key)).Select(x => x.Key + " " + x.Value)));
            }
            catch (Exception ex) { note.AppendLine().Append(ex.Message); }
        var bat = Path.Combine(e.PathName, @"Engine\Extras\Android\SetupAndroid.bat");
        string script = File.Exists(bat) ? File.ReadAllText(bat) : "";
        string Read(string key, string pattern, string fallback)
        {
            if (local.TryGetValue(key, out var v)) return v;
            var m = Regex.Match(script, pattern, RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : fallback;
        }
        var build = Read("build-tools", @"(?:BUILDTOOLS_VERSION=|build-tools;)([\d.]+)", "30.0.3");
        var platform = Read("platforms", @"(?:PLATFORMS_VERSION=|platforms;)(android-\d+)", "android-30").Replace("android-", "");
        const string r21 = "21.4.7075529", r25 = "25.1.8937393", r27 = "27.2.12479018", cm = "3.22.1", old = "3.10.2.4988404";
        Choice? c = e.Series switch
        {
            "4.27" => new("28", "28.0.3", r21, "8", old),
            "5.0" => new(platform, build, r21, "8", old),
            "5.1" or "5.2" => new("32", build, r25, "8", old),
            "5.3" => new("33", "33.0.1", r25, "17", old),
            "5.4" when e.Version.Build < 4 => new("33", build, r25, "17", cm),
            "5.4" => new("34", "34.0.0", r25, "17", cm),
            "5.5" => new("34", "34.0.0", r25, "21", cm),
            "5.6" => new("34", "35.0.1", r27, "21", cm),
            "5.7" or "5.8" => new("35", "35.0.1", r27, "21", cm),
            "5.9" => new("36", "36.0.0", r27, "21", cm),
            _ => null
        };
        if (c == null) return new(null, "此版本尚无官方预设，请自定义并确认版本。", url, 0);
        if (e.Series is "5.0" or "5.1" or "5.2") note.AppendLine().Append("早期版本缺项参考 SetupAndroid.bat，未指定时暂用平台 30 和 Build Tools 30.0.3，请核对。");
        var src = Path.Combine(e.PathName, @"Engine\Source\Programs\UnrealBuildTool\Platform\Android\UEDeployAndroid.cs");
        int min = 0;
        if (File.Exists(src)) int.TryParse(Regex.Match(File.ReadAllText(src), @"(?m)^\s*(?:\w+\s+)*int\s+MinimumSDKLevel\s*=\s*(\d+)").Groups[1].Value, out min);
        if (min > int.Parse(c.Api))
        {
            note.AppendLine().Append($"推荐平台 {c.Api} 低于本机 UBT 编译下限 {min}，已按引擎约束调整。");
            c = c with { Api = min.ToString(), Tools = local.GetValueOrDefault("build-tools", c.Tools) };
        }
        if (e.Series == "5.8" && platform == "36" && min == 0) c = c with { Api = "36", Tools = build };
        return new(c, note.ToString(), url, min);
    }
}
