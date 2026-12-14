using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class BackupArchiveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "capsul-backup-" + Guid.NewGuid().ToString("N"));

    public BackupArchiveTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private void Put(string rel, string text = "{}")
    {
        string path = Path.Combine(_dir, "src", rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Theory]
    [InlineData("config.json", true)]
    [InlineData("Capsul/settings.json", true)]
    [InlineData("Capsul/notes.json", true)]
    [InlineData("plugins-data/nas/settings.json", true)]
    [InlineData("Capsul/codex-home/auth.json", false)]   // вход в ChatGPT — токены в открытом виде
    [InlineData("Capsul/codex-package/package.json", false)]
    [InlineData("plugins/Hello/Hello.dll", false)]
    [InlineData("plugins/Hello/Hello.deps.json", false)]
    [InlineData("log.txt", false)]
    [InlineData("Capsul/error.log", false)]
    [InlineData("config.json.tmp", false)]
    [InlineData("Capsul/model.bin", false)]
    public void Include_Rules(string rel, bool included) => Assert.Equal(included, BackupArchive.Include(rel, 100));

    [Fact]
    public void Include_TooBig() => Assert.False(BackupArchive.Include("big.json", BackupArchive.MaxFileSize + 1));

    [Fact]
    public void CreateAndRestore_RoundTrip()
    {
        Put("config.json", "{\"a\":1}");
        Put("Capsul/settings.json", "{\"b\":2}");
        Put("Capsul/codex-home/auth.json", "{\"token\":\"secret\"}");
        Put("log.txt", "журнал");
        string zip = Path.Combine(_dir, "copy.zip");

        int n = BackupArchive.Create(Path.Combine(_dir, "src"), zip, new BackupManifest { Machine = "PC", Created = DateTime.Now });
        Assert.Equal(2, n);
        using (ZipArchive z = ZipFile.OpenRead(zip))
        {
            Assert.DoesNotContain(z.Entries, e => e.FullName.Contains("codex-home"));
            Assert.Contains(z.Entries, e => e.FullName == "Capsul/settings.json");
        }
        Assert.Equal("PC", BackupArchive.ReadManifest(zip)!.Machine);
        Assert.Equal(2, BackupArchive.ReadManifest(zip)!.Files);

        string target = Path.Combine(_dir, "dst");
        Assert.Equal(2, BackupArchive.Restore(zip, target));
        Assert.Equal("{\"b\":2}", File.ReadAllText(Path.Combine(target, "Capsul", "settings.json")));
        Assert.False(File.Exists(Path.Combine(target, "log.txt")));
    }

    [Fact]
    public void Restore_RejectsForeignZipAndEscapes()
    {
        string foreign = Path.Combine(_dir, "foreign.zip");
        using (ZipArchive z = ZipFile.Open(foreign, ZipArchiveMode.Create)) z.CreateEntry("settings.json");
        Assert.Throws<InvalidDataException>(() => BackupArchive.Restore(foreign, Path.Combine(_dir, "x")));

        string evil = Path.Combine(_dir, "evil.zip");
        using (ZipArchive z = ZipFile.Open(evil, ZipArchiveMode.Create))
        {
            z.CreateEntry(BackupArchive.ManifestName);
            using (var w = new StreamWriter(z.CreateEntry("../escaped.json").Open())) w.Write("{}");
        }
        string target = Path.Combine(_dir, "safe");
        Assert.Equal(0, BackupArchive.Restore(evil, target));
        Assert.False(File.Exists(Path.Combine(_dir, "escaped.json")));
    }

    [Fact]
    public void OldAutoCopies_KeepsNewestAndManual()
    {
        var files = Enumerable.Range(1, 5).Select(d => BackupArchive.AutoName(new DateTime(2026, 12, d, 9, 0, 0)))
            .Append("CapsulDock-backup-2026-01-01_0900.zip").ToList();
        var old = BackupArchive.OldAutoCopies(files, keep: 3);
        Assert.Equal(2, old.Count);
        Assert.Contains("CapsulDock-auto-2026-12-01_0900.zip", old);
        Assert.Contains("CapsulDock-auto-2026-12-02_0900.zip", old);
    }
}
