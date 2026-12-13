using PadForge.Core.Engine;
using PadForge.Core.Model;
using PadForge.Core.Storage;

namespace PadForge.Core.Tests;

public class GameModeTests
{
    private static readonly Guid Desktop = Guid.NewGuid();
    private static readonly Guid Xbox = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    private readonly GameModeSettings _settings = new()
    {
        Games = { new GameEntry { Name = "GTA V", Executable = "GTA5.exe", ProfileId = Xbox } },
    };
    private readonly GameModeTracker _tracker = new();
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase) { "explorer.exe" };
    private Guid? _profile = Desktop;
    private bool _suspended;

    /// <summary>One poll, applied like the application does.</summary>
    private GameModeAction Tick()
    {
        var action = _tracker.Update(_settings, _running, _profile, _suspended, id => id == Desktop || id == Xbox || id == Other);
        _profile = action.SelectProfile ?? _profile;
        _suspended = action.SetSuspended ?? _suspended;
        return action;
    }

    [Fact]
    public void NothingHappensWithoutAGame()
    {
        Assert.True(Tick().IsNone);
        Assert.Null(_tracker.ActiveGame);
    }

    [Fact]
    public void ProfileFollowsTheGameAndComesBack()
    {
        _running.Add("gta5.EXE"); // Windows names are case-insensitive
        Tick();
        Assert.Equal(Xbox, _profile);
        Assert.Equal("GTA V", _tracker.ActiveGame?.Name);
        Assert.True(Tick().IsNone); // stable while the game runs

        _running.Remove("GTA5.exe");
        Tick();
        Assert.Equal(Desktop, _profile);
        Assert.Null(_tracker.ActiveGame);
    }

    [Fact]
    public void ManualChoiceDuringTheGameIsKept()
    {
        _running.Add("GTA5.exe");
        Tick();
        _profile = Other;
        Assert.True(Tick().IsNone);
        _running.Remove("GTA5.exe");
        Tick();
        Assert.Equal(Other, _profile);
    }

    [Fact]
    public void SuspensionIsLiftedForTheGameThenRestored()
    {
        _suspended = true;
        _running.Add("GTA5.exe");
        Tick();
        Assert.False(_suspended);
        _running.Remove("GTA5.exe");
        Tick();
        Assert.True(_suspended);
    }

    [Fact]
    public void SuspendingDuringTheGameIsNotFought()
    {
        _running.Add("GTA5.exe");
        Tick();
        _suspended = true;
        Assert.True(Tick().IsNone);
        Assert.True(_suspended);
    }

    [Fact]
    public void DisabledOrIncompleteEntriesAreIgnored()
    {
        _running.Add("GTA5.exe");
        _settings.Enabled = false;
        Assert.True(Tick().IsNone);
        _settings.Enabled = true;
        _settings.Games[0].Enabled = false;
        Assert.True(Tick().IsNone);
        _settings.Games[0].Enabled = true;
        _settings.Games[0].ProfileId = Guid.NewGuid(); // deleted profile
        Assert.True(Tick().IsNone);
    }

    [Fact]
    public void TurningTheModeOffDuringAGameRestoresTheProfile()
    {
        _running.Add("GTA5.exe");
        Tick();
        _settings.Enabled = false;
        Tick();
        Assert.Equal(Desktop, _profile);
    }

    [Fact]
    public void ChangingTheProfileOfARunningGameAppliesIt()
    {
        _running.Add("GTA5.exe");
        Tick();
        _settings.Games[0].ProfileId = Other;
        Tick();
        Assert.Equal(Other, _profile);
        _running.Remove("GTA5.exe");
        Tick();
        Assert.Equal(Desktop, _profile);
    }

    [Fact]
    public void SecondGameTakesOverAndTheFirstProfileStillComesBack()
    {
        _settings.Games.Add(new GameEntry { Name = "B", Executable = "b.exe", ProfileId = Other });
        _running.Add("GTA5.exe");
        Tick();
        _running.Add("b.exe");
        Assert.True(Tick().IsNone); // the first game keeps its profile
        _running.Remove("GTA5.exe");
        Tick();
        Assert.Equal(Other, _profile);
        _running.Remove("b.exe");
        Tick();
        Assert.Equal(Desktop, _profile);
    }

    [Fact]
    public void SettingsFromOlderVersionsAndHandTypedPathsLoad()
    {
        var dir = Path.Combine(Path.GetTempPath(), "PadForgeTests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProfileStore(dir);
            File.WriteAllText(Path.Combine(dir, "settings.json"), """{ "startSuspended": true }""");
            Assert.Empty(store.LoadSettings().GameMode.Games);

            store.SaveSettings(new AppSettings
            {
                GameMode = new GameModeSettings
                {
                    KeepRunningInBackground = true,
                    Games = { new GameEntry { Executable = @"D:\Jeux\GTA5.exe", ProfileId = Xbox }, new GameEntry() },
                },
            });
            var loaded = store.LoadSettings().GameMode;
            var game = Assert.Single(loaded.Games);
            Assert.Equal("GTA5.exe", game.Executable);
            Assert.Equal("GTA5", game.Name);
            Assert.Equal(Xbox, game.ProfileId);
            Assert.True(loaded.KeepRunningInBackground);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void XboxProfileCopiesThePadAndHidingIsOffByDefault()
    {
        var p = PadForgeJson.DeserializeProfile(PadForgeJson.SerializeProfile(DefaultProfiles.PadToXbox()));
        Assert.True(p.PadToPad.Enabled && p.UsesVirtualPad);
        Assert.Equal(VirtualPadType.Xbox360, p.VirtualPad);
        Assert.False(p.Blocking.HidePhysicalPad);
    }
}
