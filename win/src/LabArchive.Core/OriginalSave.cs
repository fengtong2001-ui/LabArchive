using System.Globalization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace LabArchive.Core;

/// <summary>
/// Replaces a file in place. The new content is written to a private staging area and verified
/// before anything is touched, the previous content is copied into the backup folder, and only
/// then is the original swapped in one atomic step. Every failure leaves the original as it was.
/// </summary>
public static class OriginalSave
{
    public const string BackupFolder = ".实验档案备份";

    private const int StemLimit = 35;
    private const string SavePrefix = ".labarchive-save-";
    private const string WorkPrefix = "LabArchive-edit-";

    /// <param name="Backup">Copy of the content that was replaced.</param>
    /// <param name="Document">What <c>verify</c> read back from the staged content.</param>
    /// <param name="Stamp">Stamp of the file as installed, or null when it changed again right away.</param>
    public sealed record Saved<T>(string Backup, T Document, SourceStamp? Stamp);

    /// <summary>Parent of the file and the backup folder beside it, both checked against the root.</summary>
    public static (string Parent, string Backups) Directories(string source, string root)
    {
        string parent = FolderArchive.ValidatedTarget(ArchivePath.Parent(source), root);
        return (parent, Path.Combine(parent, BackupFolder));
    }

    /// <summary>The backup folder when it exists and is a real folder inside the root.</summary>
    public static string? AvailableBackupDirectory(string experiment, string root)
    {
        string path = Path.Combine(experiment, BackupFolder);
        if (!IsRealDirectory(path)) return null;
        try { return FolderArchive.ValidatedTarget(path, root); }
        catch (ReadIssueException) { return null; }
    }

    /// <summary>Loads a document together with the stamp a later save has to match.</summary>
    /// <param name="experiment">Folder the file has to sit directly in, when the caller already knows it.</param>
    public static (SourceStamp Stamp, T Document) OpenSnapshot<T>(
        string source, Func<string, T> load, string? experiment = null)
    {
        if (experiment is not null &&
            !string.Equals(ArchivePath.Canonical(ArchivePath.Parent(source)), ArchivePath.Canonical(experiment), ArchivePath.Comparison))
        {
            throw new ReadIssueException("编辑文件不在原实验目录。");
        }
        SourceStamp before = SourceStamps.Read(source);
        T document = load(source);
        if (SourceStamps.TryRead(source) != before) throw new ReadIssueException("读取期间文件发生变化。请重新打开。");
        return (before, document);
    }

    public static Saved<T> Replace<T>(
        string source, string root, SourceStamp expected, Action<string> write, Func<string, T> verify)
    {
        (string parent, string backups) = Directories(source, root);

        void OriginalUnchanged()
        {
            SourceStamp? now = SourceStamps.TryRead(source);
            if (now is null) throw new ReadIssueException("原文件已被移动、替换或修改。未覆盖，草稿可以另存。");
            if (now != expected) throw new ReadIssueException("原文件已被其他应用修改。未覆盖，草稿可以另存。");
        }

        OriginalUnchanged();
        if (expected.Links != 1 || expected.Attributes.HasFlag(FileAttributes.ReadOnly))
            throw new ReadIssueException("原文件没有写入权限，或与别处共用硬链接。请另存副本。");

        string work = Path.Combine(Path.GetTempPath(), WorkPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string? stagePath = null, backupPath = null;
        bool installed = false, keepBackup = false;
        try
        {
            string proposal = Path.Combine(work, "staged" + Path.GetExtension(source));
            write(proposal);

            SourceStamp proposed = SourceStamps.Read(proposal);
            if (proposed.Links != 1) throw new ReadIssueException("待保存文件不是独立的普通文件，未覆盖。");
            T payload = verify(proposal);
            if (SourceStamps.TryRead(proposal) != proposed) throw new ReadIssueException("校验期间待保存文件改变，未覆盖。");
            OriginalUnchanged();

            // The staged file has to sit next to the original: the swap is only atomic on one volume.
            stagePath = Path.Combine(parent, SavePrefix + Guid.NewGuid().ToString("N"));
            Copy(proposal, stagePath, "无法创建安全写入文件，未覆盖。");
            SourceStamp staged = SourceStamps.Read(stagePath);
            if (staged.Size != proposed.Size) throw new ReadIssueException("未能完整写入磁盘。未覆盖。");
            OriginalUnchanged();

            EnsureBackupDirectory(backups);
            HardenBackupDirectory(backups);
            backupPath = Path.Combine(backups, BackupName(source));
            Copy(source, backupPath, "无法建立可恢复备份，未覆盖。");
            if (SourceStamps.TryRead(backupPath)?.Size != expected.Size)
                throw new ReadIssueException("原文件备份未完整写入，未覆盖。");
            KeepOriginalMetadata(backupPath, expected);

            _ = FolderArchive.ValidatedTarget(parent, root);
            _ = FolderArchive.ValidatedTarget(backups, root);
            if (SourceStamps.TryRead(stagePath) != staged) throw new ReadIssueException("准备好的文件或备份已移位，未覆盖。");
            OriginalUnchanged();

            try { File.Replace(stagePath, source, null); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new ReadIssueException("系统拒绝替换原文件，未覆盖。");
            }
            installed = true;
            keepBackup = true;

            SourceStamp? fresh = SourceStamps.TryRead(source);
            return new Saved<T>(backupPath, payload, fresh == staged ? fresh : null);
        }
        finally
        {
            if (!installed && stagePath is not null) TryDelete(stagePath);
            if (!keepBackup && backupPath is not null) TryDelete(backupPath);
            TryDeleteDirectory(work);
        }
    }

    private static void Copy(string from, string to, string failure)
    {
        try
        {
            using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
            output.Flush(flushToDisk: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReadIssueException(failure);
        }
    }

    private static void EnsureBackupDirectory(string backups)
    {
        if (IsRealDirectory(backups)) return;
        if (File.Exists(backups) || new FileInfo(backups).LinkTarget is not null)
            throw new ReadIssueException("备份路径不可写或是符号链接，未覆盖。");
        try
        {
            if (OperatingSystem.IsWindows())
                new DirectoryInfo(backups).Create(PrivateBackupAcl());
            else
                Directory.CreateDirectory(backups);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            throw new ReadIssueException("无法创建备份文件夹，未覆盖。");
        }
    }

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier CurrentUserSid() =>
        (SecurityIdentifier)new NTAccount(Environment.UserDomainName, Environment.UserName)
            .Translate(typeof(SecurityIdentifier));

    [SupportedOSPlatform("windows")]
    private static DirectorySecurity PrivateBackupAcl()
    {
        SecurityIdentifier user = CurrentUserSid();
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.SetOwner(user);
        Grant(acl, user, FileSystemRights.FullControl);
        Grant(acl, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);
        Grant(acl, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl);
        return acl;
    }

    [SupportedOSPlatform("windows")]
    private static void Grant(DirectorySecurity acl, SecurityIdentifier sid, FileSystemRights rights) =>
        acl.AddAccessRule(new FileSystemAccessRule(
            sid, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));

    private static void HardenBackupDirectory(string backups)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            SecurityIdentifier user = CurrentUserSid();
            const AccessControlSections sections = AccessControlSections.Owner | AccessControlSections.Access;
            DirectorySecurity acl = new DirectoryInfo(backups).GetAccessControl(sections);
            var trusted = new HashSet<SecurityIdentifier>
            {
                user,
                new(WellKnownSidType.LocalSystemSid, null),
                new(WellKnownSidType.BuiltinAdministratorsSid, null),
            };
            if (acl.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner ||
                !owner.Equals(user) || !acl.AreAccessRulesProtected)
                throw new ReadIssueException("备份文件夹不是当前用户的私有目录，未覆盖。请在资源管理器中删除后重建。");

            foreach (FileSystemAccessRule rule in acl.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType == AccessControlType.Allow &&
                    !trusted.Contains(rule.IdentityReference as SecurityIdentifier ??
                        (rule.IdentityReference.Translate(typeof(SecurityIdentifier)) as SecurityIdentifier)!))
                {
                    throw new ReadIssueException("备份文件夹允许其他用户访问，未覆盖。请在资源管理器中删除后重建。");
                }
            }
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or PlatformNotSupportedException or System.Security.SecurityException)
        {
            throw new ReadIssueException("无法确认备份文件夹的私有权限，未覆盖。");
        }
    }

    private static bool IsRealDirectory(string path)
    {
        if (!Directory.Exists(path)) return false;
        var info = new DirectoryInfo(path);
        return info.LinkTarget is null && !info.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    private static void KeepOriginalMetadata(string backup, SourceStamp expected)
    {
        try
        {
            File.SetAttributes(backup, expected.Attributes & ~FileAttributes.ReadOnly);
            File.SetLastWriteTimeUtc(backup, DateTime.FromFileTimeUtc(expected.LastWrite));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReadIssueException("无法建立可恢复备份，未覆盖。");
        }
    }

    private static string BackupName(string source)
    {
        string stem = Stem(Path.GetFileNameWithoutExtension(source));
        string when = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string unique = Guid.NewGuid().ToString("N")[..8];
        return $"{stem}-保存前-{when}-{unique}{Path.GetExtension(source)}";
    }

    private static string Stem(string name)
    {
        var builder = new StringBuilder();
        int taken = 0;
        foreach (Rune rune in name.EnumerateRunes())
        {
            if (taken++ == StemLimit) break;
            builder.Append(rune.ToString());
        }
        return builder.ToString();
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Remembers which file was opened so the UI can tell whether the same file is still there before
/// showing it again.
/// </summary>
public sealed class RevealReceipt
{
    public string Path { get; }

    private readonly SourceStamp _stamp;

    public RevealReceipt(string path)
    {
        Path = path;
        _stamp = SourceStamps.Read(path);
    }

    /// <summary>The path while it still names the same file inside the root, otherwise null.</summary>
    public string? Current(string root)
    {
        try
        {
            _ = FolderArchive.ValidatedTarget(ArchivePath.Parent(Path), root);
            return SourceStamps.TryRead(Path) == _stamp ? Path : null;
        }
        catch (ReadIssueException) { return null; }
    }
}
