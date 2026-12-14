using System.Text;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class QuickLookRulesTests
{
    [Theory]
    [InlineData(@"C:\a\photo.JPG", "image")]
    [InlineData(@"C:\a\doc.pdf", "pdf")]
    [InlineData(@"C:\a\clip.mkv", "video")]
    [InlineData(@"C:\a\song.flac", "audio")]
    [InlineData(@"C:\a\Program.cs", "text")]
    [InlineData(@"C:\a\.gitignore", "text")]
    [InlineData(@"C:\a\setup.exe", "other")]
    public void KindOf(string path, string kind) => Assert.Equal(kind, QuickLookRules.KindOf(path));

    [Fact]
    public void KindOf_Folder() => Assert.Equal("folder", QuickLookRules.KindOf(@"C:\a", isFolder: true));

    [Fact]
    public void LooksLikeText()
    {
        Assert.True(QuickLookRules.LooksLikeText(Encoding.UTF8.GetBytes("Привет, мир!\r\nстрока 2\tтаб")));
        Assert.False(QuickLookRules.LooksLikeText(new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 }));
    }

    private static readonly string[] ListParents = { "SHELLDLL_DefView", "ShellTabWindowClass", "CabinetWClass" };
    private static readonly string[] DesktopParents = { "SHELLDLL_DefView", "Progman" };

    [Fact]
    public void Intercept_ExplorerFileList() =>
        Assert.True(QuickLookRules.ShouldIntercept("CabinetWClass", "DirectUIHWND", ListParents, false, false));

    [Fact]
    public void Intercept_Desktop() =>
        Assert.True(QuickLookRules.ShouldIntercept("Progman", "SysListView32", DesktopParents, false, false));

    [Fact]
    public void NoIntercept_Rename() =>
        Assert.False(QuickLookRules.ShouldIntercept("CabinetWClass", "Edit", ListParents, false, false));

    [Fact]
    public void NoIntercept_AddressBar() =>
        Assert.False(QuickLookRules.ShouldIntercept("CabinetWClass", "Edit", new[] { "ComboBox", "Address Band Root", "CabinetWClass" }, false, false));

    [Fact]
    public void NoIntercept_Modifiers_Menu_OtherApps()
    {
        Assert.False(QuickLookRules.ShouldIntercept("CabinetWClass", "DirectUIHWND", ListParents, true, false));
        Assert.False(QuickLookRules.ShouldIntercept("CabinetWClass", "DirectUIHWND", ListParents, false, true));
        Assert.False(QuickLookRules.ShouldIntercept("Notepad", "Edit", new[] { "Notepad" }, false, false));
        // навигационная панель слева — тоже DirectUIHWND, но не внутри SHELLDLL_DefView
        Assert.False(QuickLookRules.ShouldIntercept("CabinetWClass", "SysTreeView32", new[] { "NamespaceTreeControl", "CabinetWClass" }, false, false));
    }
}
