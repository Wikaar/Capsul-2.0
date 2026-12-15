using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class StacksTests
{
    private static readonly DateTime T = new(2026, 12, 10, 12, 0, 0);

    private static List<StackEntry> Sample() => new()
    {
        new StackEntry(@"C:\d\b.pdf", "b.pdf", false, T.AddHours(-1), ".pdf"),
        new StackEntry(@"C:\d\A.zip", "A.zip", false, T, ".zip"),
        new StackEntry(@"C:\d\фото", "фото", true, T.AddHours(-5), ""),
        new StackEntry(@"C:\d\c.pdf", "c.pdf", false, T.AddHours(-3), ".pdf"),
    };

    [Fact]
    public void Sort_ByAdded_NewestFirst() =>
        Assert.Equal(new[] { "A.zip", "b.pdf", "c.pdf", "фото" }, Stacks.Sort(Sample(), "added").Select(e => e.Name));

    [Fact]
    public void Sort_ByName() =>
        Assert.Equal(new[] { "A.zip", "b.pdf", "c.pdf", "фото" }, Stacks.Sort(Sample(), "name").Select(e => e.Name));

    [Fact]
    public void Sort_ByKind_FoldersFirst() =>
        Assert.Equal(new[] { "фото", "b.pdf", "c.pdf", "A.zip" }, Stacks.Sort(Sample(), "kind").Select(e => e.Name));

    [Theory]
    [InlineData("auto", 5, "fan")]
    [InlineData("auto", 12, "fan")]
    [InlineData("auto", 13, "grid")]
    [InlineData("fan", 40, "grid")]
    [InlineData("grid", 3, "grid")]
    [InlineData("fan", 3, "fan")]
    public void ViewFor(string view, int count, string expected) => Assert.Equal(expected, Stacks.ViewFor(view, count));

    [Fact]
    public void Newest_PrefersFiles() => Assert.Equal("A.zip", Stacks.Newest(Sample())!.Name);

    [Theory]
    [InlineData("setup.exe.crdownload", true)]
    [InlineData("movie.mkv.part", true)]
    [InlineData("desktop.ini", true)]
    [InlineData("~$отчёт.docx", true)]
    [InlineData("отчёт.docx", false)]
    public void Skip_PartialAndService(string name, bool skip) => Assert.Equal(skip, Stacks.Skip(name, FileAttributes.Normal));

    [Fact]
    public void Read_RealFolder()
    {
        string dir = Path.Combine(Path.GetTempPath(), "stack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        File.WriteAllText(Path.Combine(dir, "a.txt"), "1");
        File.WriteAllText(Path.Combine(dir, "b.iso.crdownload"), "1");
        try
        {
            List<StackEntry> list = Stacks.Read(dir);
            Assert.Equal(new[] { "a.txt", "sub" }, list.Select(e => e.Name).OrderBy(n => n));
            Assert.True(list.Single(e => e.Name == "sub").IsFolder);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Read_MissingFolder_Empty() => Assert.Empty(Stacks.Read(Path.Combine(Path.GetTempPath(), "нет-такой-" + Guid.NewGuid())));
}
