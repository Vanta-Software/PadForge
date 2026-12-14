using PadForge.Core.Model;
using PadForge.Core.Storage;

namespace PadForge.Core.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "padforge-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void SeedsDefaultsOnceAndReloadsThem()
    {
        var store = new ProfileStore(_dir);
        Assert.True(store.SeedDefaultsIfEmpty());
        Assert.False(store.SeedDefaultsIfEmpty());

        var reopened = new ProfileStore(_dir).LoadProfiles();
        Assert.Equal(3, reopened.Count);
        Assert.Contains(reopened, p => p.Id == DefaultProfiles.ZqsdId && p.MouseStick.Enabled);
    }

    [Fact]
    public void ProfileRoundTripsThroughJson()
    {
        var original = DefaultProfiles.All().First(p => p.Id == DefaultProfiles.WasdId);
        original.Blocking.BlockMappedKeys = true;
        original.MouseStick.Sensitivity = 3.5;

        var json = PadForgeJson.SerializeProfile(original);
        Assert.Contains("\"LeftStickUp\"", json);   // enums are readable strings
        Assert.Contains("\"W\"", json);

        var copy = PadForgeJson.DeserializeProfile(json);
        Assert.Equal(original.Id, copy.Id);
        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(original.Mappings.Count, copy.Mappings.Count);
        Assert.Equal(original.Mappings[0].Source, copy.Mappings[0].Source);
        Assert.True(copy.Blocking.BlockMappedKeys);
        Assert.Equal(3.5, copy.MouseStick.Sensitivity);
    }

    [Fact]
    public void ImportGivesNewIdentityAndExportWritesFile()
    {
        var file = Path.Combine(_dir, "export.json");
        Directory.CreateDirectory(_dir);
        var profile = DefaultProfiles.PadToKeyboard();
        ProfileStore.Export(profile, file);

        var imported = ProfileStore.Import(file);
        Assert.NotEqual(profile.Id, imported.Id);
        Assert.Equal(profile.Name, imported.Name);
    }

    [Fact]
    public void Backup_restores_missing_profiles_and_overwrites_nothing()
    {
        var file = Path.Combine(_dir, "backup.json");
        Directory.CreateDirectory(_dir);
        var all = DefaultProfiles.All().ToList();
        ProfileStore.ExportAll(all, file);

        var (fresh, none) = ProfileStore.ImportAll(file, Array.Empty<Profile>());
        Assert.Equal(all.Select(p => p.Id), fresh.Select(p => p.Id));
        Assert.Equal(0, none);

        var edited = all[0].Clone();
        edited.Name = "Modifié depuis";
        var (added, skipped) = ProfileStore.ImportAll(file, all.Skip(1).Prepend(edited));
        Assert.Equal(all[0].Name, Assert.Single(added).Name);
        Assert.NotEqual(edited.Id, added[0].Id);
        Assert.Equal(all.Count - 1, skipped);

        File.WriteAllText(file, "[{}, null]");
        Assert.Throws<InvalidDataException>(() => ProfileStore.ImportAll(file, all));
    }

    [Fact]
    public void InvalidMappingsAreDroppedOnImport()
    {
        const string json = """
        {
          "name": "  Test  ",
          "mappings": [
            { "source": { "type": "Key", "key": "Z" }, "target": { "type": "Pad", "pad": "A" } },
            { "source": { "type": "Key" }, "target": { "type": "Pad", "pad": "B" } }
          ]
        }
        """;
        var p = PadForgeJson.DeserializeProfile(json);
        Assert.Equal("Test", p.Name);
        Assert.Single(p.Mappings);
        Assert.NotEqual(Guid.Empty, p.Id);
    }

    [Fact]
    public void GarbageIsRejectedWithReadableError()
    {
        Assert.Throws<InvalidDataException>(() => PadForgeJson.DeserializeProfile("{ not json"));
        Assert.Throws<InvalidDataException>(() => PadForgeJson.DeserializeProfile("""{ "schemaVersion": 99 }"""));
    }

    [Fact]
    public void SettingsPersist()
    {
        var store = new ProfileStore(_dir);
        var id = Guid.NewGuid();
        store.SaveSettings(new AppSettings { ActiveProfileId = id, ToggleHotkey = new Hotkey(VirtualKey.F9, Shift: true) });
        var loaded = new ProfileStore(_dir).LoadSettings();
        Assert.Equal(id, loaded.ActiveProfileId);
        Assert.Equal(new Hotkey(VirtualKey.F9, Shift: true), loaded.ToggleHotkey);
    }

    [Fact]
    public void DeleteRemovesProfile()
    {
        var store = new ProfileStore(_dir);
        store.SeedDefaultsIfEmpty();
        store.DeleteProfile(DefaultProfiles.WasdId);
        Assert.DoesNotContain(store.LoadProfiles(), p => p.Id == DefaultProfiles.WasdId);
    }
}
