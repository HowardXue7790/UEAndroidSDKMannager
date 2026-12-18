using System.Security.AccessControl;
using System.Security.Principal;

namespace UeAndroid;

public record Patch(string FileName, byte[] Original, byte[] Updated, string Diff)
{
    public const string Sdk = "/Script/AndroidPlatformEditor.AndroidSDKSettings";
    public const string Runtime = "/Script/AndroidRuntimeSettings.AndroidRuntimeSettings";
    public bool Changed => !Original.SequenceEqual(Updated);
    public string Digest => Convert.ToHexString(SHA256.HashData(Updated));
    public static Patch Make(string path, Dictionary<string, string> keys, bool clear = false)
    {
        byte[] original = File.Exists(path) ? Disk.Bytes(path) : [];
        Encoding enc = new UTF8Encoding(false, true);
        foreach (var e in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
            if (original.AsSpan().StartsWith(e.GetPreamble())) { enc = e; break; }
        var pre = enc.GetPreamble();
        string input = enc.GetString(original, pre.Length, original.Length - pre.Length);
        if (input.Contains('\0')) throw new InvalidDataException("无法识别配置文件编码");
        string nl = input.Contains("\r\n") ? "\r\n" : "\n";
        var rows = Regex.Split(input, "(?<=\n)").ToList();
        var diff = new StringBuilder();
        foreach (var group in keys.GroupBy(x => x.Key == "BuildToolsOverride" ? Runtime : Sdk))
        {
            string section = "[" + group.Key + "]";
            var edits = new List<string>();
            foreach (var (key, value) in group)
            {
                bool inside = false; int end = -1, found = -1;
                for (int i = 0; i < rows.Count; i++)
                {
                    var t = rows[i].Trim();
                    if (t.StartsWith('[')) inside = t.Split(']')[0].TrimStart('[').Equals(group.Key, StringComparison.OrdinalIgnoreCase);
                    if (!inside) continue;
                    end = i + 1;
                    if (!Regex.IsMatch(t, "^" + key + @"\s*=", RegexOptions.IgnoreCase)) continue;
                    if (found >= 0 && !clear) throw new InvalidDataException("发现重复配置键 " + key + "，请先整理 " + path);
                    if (clear)
                    {
                        edits.Add("− " + t);
                        rows.RemoveAt(i--);
                    }
                    else found = i;
                }
                if (clear) continue;
                string line = key + "=" + value;
                if (found >= 0)
                {
                    string old = rows[found];
                    var m = Regex.Match(old, @"^([ \t]*[^=]+=[ \t]*)(.*?)([ \t]+[;#].*?|[ \t]*)(\r?\n)?$");
                    if (!m.Success) throw new InvalidDataException("无法解析 " + key);
                    if (m.Groups[2].Value == value) continue;
                    rows[found] = m.Groups[1].Value + value + m.Groups[3].Value + m.Groups[4].Value;
                    edits.Add("− " + old.Trim());
                }
                else
                {
                    if (end < 0)
                    {
                        if (rows.Count > 0 && !rows[^1].EndsWith('\n')) rows.Add(nl);
                        rows.Add(section + nl); end = rows.Count;
                    }
                    while (end > 0 && rows[end - 1].Trim() == "") end--;
                    if (end > 0 && !rows[end - 1].EndsWith('\n')) rows[end - 1] += nl;
                    rows.Insert(end, line + nl);
                }
                edits.Add("+ " + line);
            }
            if (edits.Count > 0) diff.AppendLine(section).AppendLine(string.Join("\n", edits));
        }
        return new(path, original, pre.Concat(enc.GetBytes(string.Concat(rows))).ToArray(), diff.ToString());
    }
    public static Patch Global() => Make(Disk.UserIni, new[] { "SDKPath", "NDKPath", "JavaPath", "JDKPath", "NDKAPILevel", "SDKAPILevel", "BuildToolsOverride" }.ToDictionary(x => x, x => ""), true);
    public void Commit()
    {
        Disk.Plain(FileName);
        if (!File.Exists(FileName) || !File.ReadAllBytes(FileName).SequenceEqual(Original)) throw new IOException("配置已变更，请重新预览。");
        if (!Changed) return;
        Disk.Atomic(FileName, Updated, Original);
        if (!File.ReadAllBytes(FileName).SequenceEqual(Updated)) throw new IOException("回读不一致，请检查外部修改和备份。");
    }
}
public record Backup(string EnginePath, byte[] Before, string After, Binding? Previous)
{
    public static string Folder(Engine e) => Path.Combine(Disk.Home, "backups", e.Id);
    public static IEnumerable<string> List(Engine e) => Directory.Exists(Folder(e)) ? Directory.EnumerateFiles(Folder(e), "*.json").OrderDescending() : [];
    public static void Apply(Engine e, Patch patch, Preferences prefs, Binding next)
    {
        if (e.Running()) throw new IOException("请先关闭该引擎的编辑器或构建任务。");
        var prior = prefs.Applied.GetValueOrDefault(e.Id);
        if (patch.Changed || prior == null || prior.Root != next.Root || prior.Spec != next.Spec)
        {
            var b = new Backup(e.PathName, patch.Original, patch.Digest, prior);
            Disk.Save(Path.Combine(Folder(e), DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff") + ".json"), b);
        }
        patch.Commit();
        prefs.Applied[e.Id] = next;
        try { prefs.Save(); }
        catch
        {
            if (prior == null) prefs.Applied.Remove(e.Id); else prefs.Applied[e.Id] = prior;
            if (patch.Changed) Disk.Atomic(e.Ini, patch.Original, patch.Updated);
            throw;
        }
        Disk.Log($"应用 {e.PathName}  API {next.Spec.Api}  NDK {next.Spec.Ndk}  JDK {next.Spec.Java}");
    }
    public void Restore(Engine e, Preferences prefs)
    {
        if (e.Running() || e.PathName != EnginePath) throw new IOException("请关闭引擎并确认路径。");
        var current = File.ReadAllBytes(e.Ini);
        if (Convert.ToHexString(SHA256.HashData(current)) != After) throw new IOException("此后文件已变化，已阻止覆盖。请手动比对备份。");
        Disk.Plain(e.Ini);
        var prior = prefs.Applied.GetValueOrDefault(e.Id);
        Disk.Atomic(e.Ini, Before, current);
        if (Previous == null) prefs.Applied.Remove(e.Id); else prefs.Applied[e.Id] = Previous;
        try { prefs.Save(); }
        catch
        {
            Disk.Atomic(e.Ini, current, Before);
            if (prior != null) prefs.Applied[e.Id] = prior;
            throw;
        }
        Disk.Log("恢复 " + e.PathName);
    }
}
public enum ProtectionLevel { None, ReadOnly, Persistent, Strict }

public sealed class Protection : IDisposable
{
    // Records created before the level selector always represented a persistent ACL.
    public record Original(byte[] Data, FileAttributes Attr, string Acl, string Sid, string? Locked = null, bool ReadOnlyOnly = false);
    static string Record => Path.Combine(Disk.Home, "protection.json");
    static FileInfo Target => new(Disk.UserIni);
    static string Dacl(FileSecurity sec) => sec.GetSecurityDescriptorSddlForm(AccessControlSections.Access);
    public bool Managed => File.Exists(Record);
    FileStream? held;
    public bool Strict => held != null;
    public ProtectionLevel Level => Strict ? ProtectionLevel.Strict : !Managed ? ProtectionLevel.None :
        Disk.Read<Original>(Record).ReadOnlyOnly ? ProtectionLevel.ReadOnly : ProtectionLevel.Persistent;

    public bool Writable()
    {
        try { using var f = File.Open(Disk.UserIni, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); return true; }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return false; }
    }

    public string Status()
    {
        if (!Target.Exists) return Managed ? "需检查" : "缺失";
        if (!Managed) return Target.IsReadOnly ? "只读" : "未保护";
        try
        {
            var state = Disk.Read<Original>(Record);
            if (!Target.IsReadOnly || Dacl(Target.GetAccessControl()) != state.Locked || Writable()) return "需检查";
            return Strict ? "严格" : state.ReadOnlyOnly ? "只读" : "持久";
        }
        catch { return "需检查"; }
    }

    static void CheckOwner(Original saved, string acl)
    {
        if (saved.Sid != WindowsIdentity.GetCurrent().User!.Value ||
            (acl != saved.Locked && acl != saved.Acl))
            throw new IOException("权限与备份记录不一致，请先检查 UserEngine.ini 的 ACL。");
    }

    static void RestoreAcl(string value)
    {
        var security = Target.GetAccessControl();
        if (Dacl(security) == value) return;
        security.SetSecurityDescriptorSddlForm(value, AccessControlSections.Access);
        Target.SetAccessControl(security);
    }

    public void SetLevel(ProtectionLevel level, Patch clean)
    {
        if (level is not (ProtectionLevel.ReadOnly or ProtectionLevel.Persistent or ProtectionLevel.Strict))
            throw new ArgumentOutOfRangeException(nameof(level));
        if (clean.FileName != Disk.UserIni) throw new InvalidOperationException("保护目标不正确。");
        Disk.Plain(Disk.UserIni);
        var previous = Managed ? Disk.Read<Original>(Record) : null;
        if (!Target.Exists)
        {
            if (previous != null || clean.Original.Length != 0) throw new IOException("保护目标已丢失，请先检查文件。");
            Directory.CreateDirectory(Target.DirectoryName!);
            using var created = File.Open(Disk.UserIni, FileMode.CreateNew);
        }

        var sid = WindowsIdentity.GetCurrent().User!;
        var before = new Original(File.ReadAllBytes(Disk.UserIni), Target.Attributes, Dacl(Target.GetAccessControl()), sid.Value);
        if (!before.Data.SequenceEqual(clean.Original)) throw new IOException("全局配置已变更，请重新确认。");
        if (previous != null) CheckOwner(previous, before.Acl);
        var saved = previous ?? before;
        if (previous == null || clean.Changed)
            Disk.Save(Path.Combine(Disk.Home, $"UserEngine-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.json"), before);
        if (previous == null) Disk.Save(Record, saved);

        bool wasStrict = Strict;
        bool rewrote = false;
        bool basic = level == ProtectionLevel.ReadOnly;
        bool retainAcl = previous != null && before.Acl == previous.Locked && previous.ReadOnlyOnly == basic && !clean.Changed;
        try
        {
            if (wasStrict && (!retainAcl || level != ProtectionLevel.Strict)) Dispose();
            if (!retainAcl)
            {
                RestoreAcl(saved.Acl);
                if (clean.Changed)
                {
                    Target.IsReadOnly = false;
                    clean.Commit();
                    rewrote = true;
                }
                if (!Target.IsReadOnly) Target.IsReadOnly = true;
                if (!basic)
                {
                    var acl = Target.GetAccessControl();
                    var rights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes |
                                 FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete;
                    acl.AddAccessRule(new FileSystemAccessRule(sid, rights, AccessControlType.Deny));
                    Target.SetAccessControl(acl);
                }
            }
            if (!Target.IsReadOnly || Writable()) throw new IOException("写保护验证失败。");
            if (level == ProtectionLevel.Strict) Hold();
            Disk.Save(Record, saved with { Locked = Dacl(Target.GetAccessControl()), ReadOnlyOnly = basic });
        }
        catch
        {
            Dispose();
            if (rewrote)
            {
                RestoreAcl(saved.Acl);
                Target.IsReadOnly = false;
                Disk.Atomic(Disk.UserIni, before.Data, clean.Updated);
            }
            if (Target.Attributes != before.Attr)
            {
                RestoreAcl(saved.Acl);
                Target.Attributes = before.Attr;
            }
            RestoreAcl(before.Acl);
            if (wasStrict) Hold();
            if (previous == null) File.Delete(Record);
            throw;
        }
        Disk.Log("UserEngine.ini 已切换至" + Status() + "保护");
    }

    public void Disable(bool restore)
    {
        Disk.Plain(Disk.UserIni);
        var saved = Disk.Read<Original>(Record);
        CheckOwner(saved, Dacl(Target.GetAccessControl()));
        var current = File.ReadAllBytes(Disk.UserIni);
        if (restore && !current.SequenceEqual(saved.Data))
            Disk.Save(Path.Combine(Disk.Home, $"UserEngine-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.json"),
                saved with { Data = current, Attr = Target.Attributes, Acl = Dacl(Target.GetAccessControl()) });
        Dispose();
        RestoreAcl(saved.Acl);
        if (restore && !current.SequenceEqual(saved.Data))
        {
            Target.IsReadOnly = false;
            Disk.Atomic(Disk.UserIni, saved.Data, current);
        }
        Target.Attributes = saved.Attr;
        File.Delete(Record);
        Disk.Log(restore ? "已解除保护并还原原始内容" : "已解除保护，保留当前内容");
    }

    void Hold() => held ??= File.Open(Disk.UserIni, FileMode.Open, FileAccess.Read, FileShare.Read);
    public void Dispose() { held?.Dispose(); held = null; }
}
