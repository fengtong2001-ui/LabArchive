using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using LabArchive.Core;

namespace LabArchive.Core.Tests;

public class OriginalSaveTests
{
    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    private static string Text(string path) => File.ReadAllText(path);

    private static (string Root, string File) Setup(TempDir dir, string content = "编号,均值\n0007,12\n")
    {
        string file = dir.File("项目甲/结果草表.csv", content);
        return (ArchivePath.Canonical(dir.Path), file);
    }

    private static string Experiment(string root) => Path.Combine(root, "项目甲");

    private static string[] Backups(string root) =>
        Directory.Exists(Path.Combine(root, "项目甲", OriginalSave.BackupFolder))
            ? Directory.GetFiles(Path.Combine(root, "项目甲", OriginalSave.BackupFolder))
            : Array.Empty<string>();

    private static string[] Stages(string root) =>
        Directory.GetFiles(Path.Combine(root, "项目甲"), ".labarchive-save-*");

    [Fact]
    public void Replace_swaps_the_content_and_keeps_the_previous_one_as_a_backup()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        (SourceStamp stamp, string document) = OriginalSave.OpenSnapshot(file, Text, Experiment(root));
        Assert.Equal("编号,均值\n0007,12\n", document);

        OriginalSave.Saved<string> saved = OriginalSave.Replace(
            file, root, stamp,
            proposal => File.WriteAllBytes(proposal, Utf8("编号,均值\n0007,13\n")),
            Text);

        Assert.Equal("编号,均值\n0007,13\n", Text(file));
        Assert.Equal("编号,均值\n0007,13\n", saved.Document);
        Assert.NotNull(saved.Stamp);

        string backup = Assert.Single(Backups(root));
        Assert.Equal("编号,均值\n0007,12\n", Text(backup));
        Assert.Matches(
            new Regex(@"^结果草表-保存前-\d{8}-\d{6}-[0-9a-f]{8}\.csv$"),
            Path.GetFileName(backup));
        Assert.Empty(Stages(root));
    }

    [Fact]
    public void Replace_keeps_the_original_when_another_application_changed_it()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(file, Text, Experiment(root));
        File.WriteAllBytes(file, Utf8("别人改过了\n"));

        ReadIssueException error = Assert.Throws<ReadIssueException>(() => OriginalSave.Replace(
            file, root, stamp,
            proposal => File.WriteAllBytes(proposal, Utf8("我的草稿\n")),
            Text));

        Assert.Equal("原文件已被其他应用修改。未覆盖，草稿可以另存。", error.Message);
        Assert.Equal("别人改过了\n", Text(file));
        Assert.Empty(Backups(root));
        Assert.Empty(Stages(root));
    }

    [Fact]
    public void Replace_keeps_the_original_when_the_file_was_moved_away()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(file, Text, Experiment(root));
        File.Move(file, Path.Combine(dir.Path, "项目甲", "搬走了.csv"));

        ReadIssueException error = Assert.Throws<ReadIssueException>(() => OriginalSave.Replace(
            file, root, stamp,
            proposal => File.WriteAllBytes(proposal, Utf8("我的草稿\n")),
            Text));

        Assert.Equal("原文件已被移动、替换或修改。未覆盖，草稿可以另存。", error.Message);
        Assert.Empty(Backups(root));
        Assert.Empty(Stages(root));
    }

    [Fact]
    public void Replace_keeps_the_original_when_the_staged_content_fails_verification()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(file, Text, Experiment(root));

        Assert.Throws<ReadIssueException>(() => OriginalSave.Replace<string>(
            file, root, stamp,
            proposal => File.WriteAllBytes(proposal, Utf8("我的草稿\n")),
            _ => throw new ReadIssueException("此格式仅支持预览。请用对应的编辑器打开。")));

        Assert.Equal("编号,均值\n0007,12\n", Text(file));
        Assert.Empty(Backups(root));
        Assert.Empty(Stages(root));
    }

    [Fact]
    public void Replace_refuses_a_read_only_original()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        try
        {
            (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(file, Text, Path.Combine(root, "项目甲"));

            ReadIssueException error = Assert.Throws<ReadIssueException>(() => OriginalSave.Replace(
                file, root, stamp,
                proposal => File.WriteAllBytes(proposal, Utf8("我的草稿\n")),
                Text));

            Assert.Equal("原文件没有写入权限，或与别处共用硬链接。请另存副本。", error.Message);
            Assert.Equal("编号,均值\n0007,12\n", Text(file));
            Assert.Empty(Backups(root));
        }
        finally
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Replace_refuses_a_file_outside_the_archive_root()
    {
        using var dir = new TempDir();
        (string root, _) = Setup(dir);
        using var outside = new TempDir();
        string stray = outside.File("结果草表.csv", "编号,均值\n0008,95\n");
        (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(stray, Text);

        Assert.Throws<ReadIssueException>(() => OriginalSave.Replace(
            stray, root, stamp,
            proposal => File.WriteAllBytes(proposal, Utf8("我的草稿\n")),
            Text));

        Assert.Equal("编号,均值\n0008,95\n", Text(stray));
    }

    [Fact]
    public void Replace_refuses_a_backup_folder_that_is_a_link()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(file, Text, Experiment(root));
        string elsewhere = dir.File("别处/占位.txt", "x");
        try { Directory.CreateSymbolicLink(Path.Combine(root, "项目甲", OriginalSave.BackupFolder), Path.GetDirectoryName(elsewhere)!); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }

        ReadIssueException failure = Assert.Throws<ReadIssueException>(() => OriginalSave.Replace(
            file, root, stamp,
            proposal => File.WriteAllBytes(proposal, Utf8("我的草稿\n")),
            Text));

        Assert.Equal("备份路径不可写或是符号链接，未覆盖。", failure.Message);
        Assert.Equal("编号,均值\n0007,12\n", Text(file));
    }

    [Fact]
    public void Replace_refuses_a_shared_hard_link()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        CreateHardLink(Path.Combine(root, "项目甲", "同源.csv"), file);
        (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(file, Text, Path.Combine(root, "项目甲"));

        ReadIssueException error = Assert.Throws<ReadIssueException>(() => OriginalSave.Replace(
            file, root, stamp,
            proposal => File.WriteAllBytes(proposal, Utf8("我的草稿\n")),
            Text));

        Assert.Equal("原文件没有写入权限，或与别处共用硬链接。请另存副本。", error.Message);
        Assert.Equal("编号,均值\n0007,12\n", Text(file));
    }

    [Fact]
    public void Replace_creates_a_private_backup_directory_on_windows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(file, Text, Experiment(root));

        OriginalSave.Replace(file, root, stamp,
            proposal => File.WriteAllBytes(proposal, Utf8("新内容\n")), Text);

        DirectorySecurity acl = new DirectoryInfo(Path.Combine(root, "项目甲", OriginalSave.BackupFolder))
            .GetAccessControl();
        Assert.True(acl.AreAccessRulesProtected);
        var user = (SecurityIdentifier)new NTAccount(Environment.UserDomainName, Environment.UserName)
            .Translate(typeof(SecurityIdentifier));
        Assert.Equal(user, acl.GetOwner(typeof(SecurityIdentifier)));
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow) continue;
            var sid = (SecurityIdentifier)rule.IdentityReference;
            Assert.True(sid.Equals(user) ||
                sid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
                sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
        }
    }

    [Fact]
    public void Replace_refuses_an_existing_backup_folder_open_to_other_users()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        (SourceStamp stamp, _) = OriginalSave.OpenSnapshot(file, Text, Experiment(root));
        string backups = Path.Combine(root, "项目甲", OriginalSave.BackupFolder);
        Directory.CreateDirectory(backups);
        DirectorySecurity acl = new DirectoryInfo(backups).GetAccessControl();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.FullControl,
            AccessControlType.Allow));
        new DirectoryInfo(backups).SetAccessControl(acl);

        ReadIssueException error = Assert.Throws<ReadIssueException>(() => OriginalSave.Replace(
            file, root, stamp, proposal => File.WriteAllBytes(proposal, Utf8("新内容\n")), Text));

        Assert.Contains("其他用户", error.Message);
        Assert.Equal("编号,均值\n0007,12\n", Text(file));
        Assert.Empty(Backups(root));
    }

    [Fact]
    public void OpenSnapshot_notices_a_change_while_the_document_is_being_read()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);

        ReadIssueException error = Assert.Throws<ReadIssueException>(() => OriginalSave.OpenSnapshot(
            file,
            path =>
            {
                File.WriteAllBytes(path, Utf8("读取期间被改\n"));
                return Text(path);
            },
            Experiment(root)));

        Assert.Equal("读取期间文件发生变化。请重新打开。", error.Message);
    }

    [Fact]
    public void OpenSnapshot_refuses_a_file_that_is_not_in_the_experiment_folder()
    {
        using var dir = new TempDir();
        (string root, _) = Setup(dir);
        string other = dir.File("项目乙/结果草表.csv", "x");

        ReadIssueException error = Assert.Throws<ReadIssueException>(() =>
            OriginalSave.OpenSnapshot(other, Text, Path.Combine(root, "项目甲")));

        Assert.Equal("编辑文件不在原实验目录。", error.Message);
    }
    [Fact]
    public void AvailableBackupDirectory_is_null_until_the_folder_exists()
    {
        using var dir = new TempDir();
        (string root, _) = Setup(dir);
        string experiment = Path.Combine(root, "项目甲");

        Assert.Null(OriginalSave.AvailableBackupDirectory(experiment, root));

        string backups = Path.Combine(experiment, OriginalSave.BackupFolder);
        Directory.CreateDirectory(backups);
        Assert.Equal(backups, OriginalSave.AvailableBackupDirectory(experiment, root));
    }

    [Fact]
    public void Directories_resolves_the_backup_folder_next_to_the_file()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);

        (string parent, string backups) = OriginalSave.Directories(file, root);

        Assert.Equal(Path.Combine(root, "项目甲"), parent);
        Assert.Equal(Path.Combine(parent, OriginalSave.BackupFolder), backups);
    }

    [Fact]
    public void RevealReceipt_forgets_a_file_that_was_replaced()
    {
        using var dir = new TempDir();
        (string root, string file) = Setup(dir);
        var receipt = new RevealReceipt(file);

        Assert.Equal(file, receipt.Current(root));

        File.WriteAllBytes(file, Utf8("换了内容\n"));
        Assert.Null(receipt.Current(root));
    }

    [Fact]
    public void Stamps_reject_a_link_instead_of_following_it()
    {
        using var dir = new TempDir();
        string target = dir.File("真身.csv", "x");
        string link = Path.Combine(dir.Path, "链接.csv");
        try { File.CreateSymbolicLink(link, target); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }

        ReadIssueException failure = Assert.Throws<ReadIssueException>(() => SourceStamps.Read(link));

        Assert.Equal("只编辑普通文件，不会通过符号链接写入。", failure.Message);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);

    private static void CreateHardLink(string link, string target)
    {
        if (!CreateHardLinkW(link, target, IntPtr.Zero))
            throw new IOException("无法创建硬链接。");
    }
}
