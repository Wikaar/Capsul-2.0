using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

/// <summary>Общий файл настроек «Центра Капсулы»: перенос старых файлов, резервные копии, запись блоков.</summary>
public sealed class SettingsFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "capsul-settings-" + Guid.NewGuid().ToString("N"));

    public SettingsFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string P(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Empty_file_has_no_blocks()
    {
        var f = new SettingsFile(P("settings.json"));
        Assert.False(f.Has("Dock"));
        Assert.Null(f.Take("Dock", P("config.json")));
    }

    [Fact]
    public void Legacy_file_is_migrated_and_kept_as_bak()
    {
        File.WriteAllText(P("config.json"), "{\"IconSize\":48}");
        var f = new SettingsFile(P("settings.json"));

        string? json = f.Take("Dock", P("config.json"));

        Assert.NotNull(json);
        Assert.Equal(48, (int)JsonNode.Parse(json!)!["IconSize"]!);
        Assert.False(File.Exists(P("config.json")));
        Assert.True(File.Exists(P("config.json.bak")));
        Assert.True(f.Has("Dock"));

        // после перезапуска блок читается из общего файла, без старого
        var again = new SettingsFile(P("settings.json"));
        Assert.Equal(48, (int)JsonNode.Parse(again.Take("Dock", P("config.json"))!)!["IconSize"]!);
        Assert.Equal(SettingsFile.CurrentVersion, (int)JsonNode.Parse(File.ReadAllText(P("settings.json")))!["Version"]!);
    }

    [Fact]
    public void Second_migration_does_not_overwrite_first_backup()
    {
        File.WriteAllText(P("config.json.bak"), "{\"old\":1}");
        File.WriteAllText(P("config.json"), "{\"IconSize\":64}");
        var f = new SettingsFile(P("settings.json"));

        f.Take("Dock", P("config.json"));

        Assert.Equal("{\"old\":1}", File.ReadAllText(P("config.json.bak")));
        Assert.Single(Directory.GetFiles(_dir, "config.json.bak-*"));
    }

    [Fact]
    public void Blocks_are_stored_side_by_side()
    {
        var f = new SettingsFile(P("settings.json"));
        f.Put("Dock", new JsonObject { ["A"] = 1 });
        f.Put("Capsul", new JsonObject { ["B"] = 2 });

        var again = new SettingsFile(P("settings.json"));
        Assert.True(again.Has("Dock"));
        Assert.True(again.Has("Capsul"));
        Assert.Equal(2, (int)JsonNode.Parse(again.Take("Capsul", null)!)!["B"]!);
        Assert.False(File.Exists(P("settings.json.tmp")));
    }

    [Fact]
    public void Frozen_file_is_not_written()
    {
        var f = new SettingsFile(P("settings.json")) { Frozen = () => true };
        f.Put("Dock", new JsonObject { ["A"] = 1 });
        Assert.False(File.Exists(P("settings.json")));
    }

    [Fact]
    public void Broken_file_is_kept_and_reads_as_empty()
    {
        File.WriteAllText(P("settings.json"), "{ не json");
        var f = new SettingsFile(P("settings.json"));
        Assert.False(f.Has("Dock"));
        Assert.True(File.Exists(P("settings.json.broken")));
    }

    [Fact]
    public void Broken_legacy_file_is_still_retired()
    {
        File.WriteAllText(P("ewelink.json"), "мусор");
        var f = new SettingsFile(P("settings.json"));
        Assert.Null(f.Take("EWeLink", P("ewelink.json")));
        Assert.True(File.Exists(P("ewelink.json.bak")));
        Assert.DoesNotContain(Directory.GetFiles(_dir), x => x.EndsWith("ewelink.json"));
    }

    [Fact]
    public void Local_profile_round_trips_without_changing_flat_layout()
    {
        var path = P("desktop.json");
        File.WriteAllText(path, """{"Language":"en","VoiceDictionary":{"a":"b"}}""");
        var profile = new SettingsFile(path, "Desktop");
        var value = JsonNode.Parse(profile.Take("Desktop", null)!)!.AsObject();
        value["Language"] = "ru";
        profile.Put("Desktop", value);
        var stored = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("ru", stored["Language"]!.GetValue<string>());
        Assert.Equal("b", stored["VoiceDictionary"]!["a"]!.GetValue<string>());
        Assert.Null(stored["Desktop"]);
        Assert.Null(stored["Version"]);
        Assert.Throws<ArgumentException>(() => profile.Put("Dock", new JsonObject()));
    }

    [Fact]
    public void Failed_write_keeps_previous_profile_in_memory()
    {
        var path = P("desktop.json");
        var profile = new SettingsFile(path, "Desktop");
        profile.Put("Desktop", new JsonObject { ["Language"] = "en" });
        Directory.CreateDirectory(path + ".tmp");
        Assert.ThrowsAny<Exception>(() => profile.Put("Desktop", new JsonObject { ["Language"] = "ru" }));
        Assert.Equal("en", JsonNode.Parse(profile.Take("Desktop", null)!)!["Language"]!.GetValue<string>());
    }
}
