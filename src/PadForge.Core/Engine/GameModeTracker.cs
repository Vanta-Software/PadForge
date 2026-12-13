using PadForge.Core.Model;

namespace PadForge.Core.Engine;

/// <summary>What the application must change (null = leave as it is).</summary>
public readonly record struct GameModeAction(Guid? SelectProfile, bool? SetSuspended)
{
    public bool IsNone => SelectProfile is null && SetSuspended is null;
}

/// <summary>
/// Decides which profile to activate when a watched game starts or stops. Pure logic: the caller
/// provides the running processes and applies the returned action.
/// <para>
/// When the game stops, the previous profile and suspension come back, unless the user changed
/// them during the game: a manual choice always wins.
/// </para>
/// </summary>
public sealed class GameModeTracker
{
    private Guid? _previousProfile;
    private Guid? _appliedProfile;
    private bool _resumed;

    /// <summary>Game currently driving the active profile, or null.</summary>
    public GameEntry? ActiveGame { get; private set; }

    public GameModeAction Update(GameModeSettings settings, IReadOnlySet<string> runningExecutables,
        Guid? currentProfile, bool isSuspended, Func<Guid, bool> profileExists)
    {
        bool Usable(GameEntry g) => settings.Enabled && g.Enabled && g.ProfileId is { } id && profileExists(id)
            && runningExecutables.Contains(g.Executable);

        Guid? select = null;
        bool? suspend = null;
        var profile = currentProfile;
        var suspended = isSuspended;

        // the entry object may have been replaced or removed by the user: always look it up again
        if (ActiveGame is { } active && !settings.Games.Any(g => g.Id == active.Id && Usable(g)))
        {
            if (profile == _appliedProfile && _previousProfile is { } previous && previous != profile && profileExists(previous))
                select = profile = previous;
            if (_resumed && !suspended) suspend = suspended = true;
            ActiveGame = null;
            _previousProfile = _appliedProfile = null;
            _resumed = false;
        }

        if (ActiveGame is null)
        {
            if (settings.Games.FirstOrDefault(Usable) is not { } game) return new GameModeAction(select, suspend);
            ActiveGame = game;
            _previousProfile = profile;
            _appliedProfile = game.ProfileId;
            select = game.ProfileId == currentProfile ? null : game.ProfileId;
            if (suspended)
            {
                _resumed = true;
                suspend = isSuspended ? false : null;
            }
            return new GameModeAction(select, suspend);
        }

        // the user picked another profile for this game while it runs
        var entry = settings.Games.First(g => g.Id == ActiveGame.Id);
        ActiveGame = entry;
        if (entry.ProfileId != _appliedProfile)
        {
            _appliedProfile = entry.ProfileId;
            if (entry.ProfileId != currentProfile) select = entry.ProfileId;
        }
        return new GameModeAction(select, suspend);
    }
}
