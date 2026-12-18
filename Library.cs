using System.IO.Compression;
using System.Net.Http;
using System.Xml.Linq;
namespace UeAndroid;

public record Package(string Key, string? External = null)
{
    public string Kind => Key.Split(';')[0];
    public string Version => Key.Split(';').Last();
    public string Relative => Kind == "jdk" ? @"jdk\" + Version : @"sdk\" + Key.Replace(';', '\\');
    public string At(string root) => External ?? Path.Combine(root, Relative);
    public bool Valid(string folder)
    {
        bool Has(string p) => File.Exists(Path.Combine(folder, p));
        string Field(string f, string name) => Has(f) ? Regex.Match(File.ReadAllText(Path.Combine(folder, f)), @"(?m)^\s*" + Regex.Escape(name) + @"\s*=\s*([^\r\n]+)").Groups[1].Value.Trim().Trim('"') : "";
        string revision = Field("source.properties", "Pkg.Revision");
        return Kind switch
        {
            "jdk" => Has(@"bin\java.exe") && Has(@"bin\javac.exe") && Field("release", "JAVA_VERSION").Replace("1.8.", "8.").Split('.')[0] == Version,
            "platform-tools" => Has("adb.exe"),
            "cmdline-tools" => Has(@"bin\android.exe") || (Has(@"bin\sdkmanager.bat") && Has(@"lib\sdkmanager-classpath.jar")),
            "platforms" => Has("android.jar") && Field("source.properties", "AndroidVersion.ApiLevel") == Version.Replace("android-", ""),
            "build-tools" => revision == Version && Has("aapt.exe") && Has("zipalign.exe") && Has("apksigner.bat"),
            "cmake" => Has(@"bin\cmake.exe") && (revision == Version || Field("source.properties", "Pkg.Path") == Key),
            "ndk" => revision == Version && Has("ndk-build.cmd") && Has(@"toolchains\llvm\prebuilt\windows-x86_64\bin\clang.exe"),
            _ => false
        };
    }
}
public record Installed(string Revision, string Digest, string Source);
public class LibraryData
{
    public string Format { get; set; } = "";
    public Dictionary<string, Installed> Items { get; set; } = new();
}
public sealed class Library
{
    public readonly string Root;
    public string Index => Path.Combine(Root, "library.json");
    public LibraryData Data;
    const string Magic = "UEAndroidSDKMannager/1";
    public Library(string folder)
    {
        Root = Path.Combine(Disk.Full(folder), "Toolchains");
        Disk.Plain(Root); Disk.Plain(Index);
        if (File.Exists(Index))
        {
            Data = Disk.Read<LibraryData>(Index);
            if (Data.Format != Magic || Data.Items.Keys.Any(k => !Regex.IsMatch(k, @"^(?:platform-tools|cmdline-tools;latest|platforms;android-\d+|(?:build-tools|cmake|ndk|jdk);\d+(?:\.\d+)*)$")))
                throw new InvalidDataException("无法识别组件库，请更改存放目录。");
        }
        else
        {
            if (Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any()) throw new IOException("Toolchains 目录非空，缺少组件库标识。为保护已有文件，请更改存放目录。");
            Data = new() { Format = Magic };
        }
    }
    public void Init()
    {
        Disk.Plain(Root);
        if (!File.Exists(Index))
        {
            if (Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any()) throw new IOException("组件库已更改，请刷新。");
            Disk.Save(Index, Data);
        }
    }
    public void Check(string path)
    {
        string full = Path.GetFullPath(path);
        if (!full.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase)) throw new IOException("目标不在组件库内");
        for (var p = new DirectoryInfo(full); p != null; p = p.Parent) { Disk.Plain(p.FullName); if (p.FullName.Equals(Root, StringComparison.OrdinalIgnoreCase)) break; }
    }
    public bool Ready(Package p) => (p.External != null || Data.Items.ContainsKey(p.Key)) && p.Valid(p.At(Root));
    public void Uninstall(string key, Preferences settings)
    {
        if (!Data.Items.ContainsKey(key) || Users(key, settings).Any()) throw new IOException("组件仍在使用，无法卸载。");
        var path = new Package(key).At(Root); Check(path);
        string target = Path.Combine(Root, "trash", Guid.NewGuid().ToString("N"));
        Check(target); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (Directory.Exists(path)) Directory.Move(path, target);
        Data.Items.Remove(key); Disk.Save(Index, Data);
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Disk.Log("卸载 " + key);
    }
    public IEnumerable<Binding> Users(string key, Preferences settings) => settings.Applied.Values.Where(b =>
        (b.Root.Equals(Root, StringComparison.OrdinalIgnoreCase) && b.Packages.Contains(key)) ||
        new[] { b.Spec.SdkPath, b.Spec.NdkPath, b.Spec.JavaPath }.Any(x => x != "" && new Package(key).At(Root).StartsWith(Disk.Full(x), StringComparison.OrdinalIgnoreCase)));
}
public class Plan
{
    public Engine Engine;
    public Choice Spec;
    public List<Package> Packages = [];
    public Library Library;
    public Patch Edit;
    public string Sdk;
    public bool Isolate;
    public string Paths => string.Join("\n", Values.Select(k => k.Key + "=" + k.Value));
    public Dictionary<string, string> Values = new();
    public IEnumerable<Package> Missing => Packages.Where(p => !Library.Ready(p));
    public Plan(Engine e, Choice c, Library lib)
    {
        c.Validate(); Engine = e; Spec = c; Library = lib;
        var baseSdk = c.SdkPath == "" ? Path.Combine(lib.Root, "sdk") : Disk.Full(c.SdkPath);
        void Add(string key) => Packages.Add(new(key, c.SdkPath == "" ? null : Path.Combine(baseSdk, key.Replace(';', '\\'))));
        Add("platforms;android-" + c.Api); Add("build-tools;" + c.Tools);
        var ndk = new Package("ndk;" + c.Ndk, c.NdkPath == "" ? null : Disk.Full(c.NdkPath));
        var java = new Package("jdk;" + c.Java, c.JavaPath == "" ? null : Disk.Full(c.JavaPath));
        Packages.AddRange([ndk, java]); Add("platform-tools");
        if (c.SdkPath == "") Add("cmdline-tools;latest");
        if (c.Cmake != "") Add("cmake;" + c.Cmake);
        bool pin = e.CanPin;
        if (!pin && c.SdkPath != "" && Directory.Exists(Path.Combine(baseSdk, "build-tools")) && Directory.GetDirectories(Path.Combine(baseSdk, "build-tools")).Any(x => System.Version.TryParse(Path.GetFileName(x), out var ver) && ver > System.Version.Parse(c.Tools))) throw new IOException("此引擎无法固定 Build Tools，外部 SDK 含更高版本。请使用组件库的隔离目录。");
        Isolate = !pin && c.SdkPath == "";
        Sdk = Isolate ? Path.Combine(lib.Root, "isolated", c.Api + "-" + c.Tools + "-" + c.Cmake) : baseSdk;
        string PathValue(string p) => "(Path=\"" + p.Replace('\\', '/') + "\")";
        Values["SDKPath"] = PathValue(Sdk);
        Values["NDKPath"] = PathValue(ndk.At(lib.Root));
        Values["JavaPath"] = PathValue(java.At(lib.Root));
        Values["SDKAPILevel"] = "android-" + c.Api;
        if (c.NdkApi != "") Values["NDKAPILevel"] = c.NdkApi;
        if (pin) Values["BuildToolsOverride"] = c.Tools;
        Edit = Patch.Make(e.Ini, Values);
    }
    public void Verify()
    {
        var bad = Missing.ToArray();
        if (bad.Length > 0) throw new IOException("组件未就绪\n" + string.Join("\n", bad.Select(p => p.At(Library.Root))));
        if (Isolate)
        {
            Library.Check(Sdk);
            foreach (var p in Packages.Where(p => p.Kind is not ("ndk" or "jdk")))
            {
                var dest = Path.Combine(Sdk, p.Key.Replace(';', '\\'));
                if (!p.Valid(dest)) CopyTree(p.At(Library.Root), dest);
                if (!p.Valid(dest)) throw new IOException("隔离 SDK 校验失败 " + p.Key);
            }
            var licenses = Path.Combine(Library.Root, "sdk", "licenses");
            if (Directory.Exists(licenses)) CopyTree(licenses, Path.Combine(Sdk, "licenses"));
        }
    }
    void CopyTree(string src, string dest)
    {
        Library.Check(src); Library.Check(dest); Directory.CreateDirectory(dest);
        foreach (var f in Directory.EnumerateFiles(src))
        {
            var d = Path.Combine(dest, Path.GetFileName(f)); Library.Check(f); Library.Check(d); File.Copy(f, d, true);
        }
        foreach (var dir in Directory.EnumerateDirectories(src)) CopyTree(dir, Path.Combine(dest, Path.GetFileName(dir)));
    }
    public Binding Bind() => new(Engine.PathName, Library.Root, Spec, Packages.Where(p => p.External == null).Select(p => p.Key).ToArray(), Edit.Digest);
}
