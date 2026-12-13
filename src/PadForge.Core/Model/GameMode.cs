namespace PadForge.Core.Model;

/// <summary>A game watched by the "Jeux" mode: when its process runs, its profile becomes active.</summary>
public sealed class GameEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";

    /// <summary>File name of the game process, without folder ("GTA5.exe").</summary>
    public string Executable { get; set; } = "";

    /// <summary>Profile activated while the game runs.</summary>
    public Guid? ProfileId { get; set; }

    public bool Enabled { get; set; } = true;
}

/// <summary>Automatic activation of a profile while a game is running.</summary>
public sealed class GameModeSettings
{
    public bool Enabled { get; set; } = true;

    public List<GameEntry> Games { get; set; } = new();

    /// <summary>Closing the window keeps PadForge running in the notification area.</summary>
    public bool KeepRunningInBackground { get; set; }

    /// <summary>Drops unusable entries and folders typed by hand ("D:\x\GTA5.exe" → "GTA5.exe").</summary>
    public void Normalize()
    {
        Games = (Games ?? new()).Where(g => g is not null && !string.IsNullOrWhiteSpace(g.Executable)).ToList();
        foreach (var g in Games)
        {
            g.Executable = FileName(g.Executable);
            if (g.Id == Guid.Empty) g.Id = Guid.NewGuid();
            if (string.IsNullOrWhiteSpace(g.Name)) g.Name = Path.GetFileNameWithoutExtension(g.Executable);
        }
        Games.RemoveAll(g => g.Executable.Length == 0);
    }

    private static string FileName(string path) => path.Trim()[(path.Trim().LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
}

/// <summary>Games PadForge knows by name, offered as one-click entries.</summary>
public sealed record KnownGame(string Name, string Executable)
{
    /// <summary>GTA V Legacy only reads Xbox pads. (The Enhanced edition reads the DualSense by itself.)</summary>
    public static KnownGame Gta5 { get; } = new("GTA V", "GTA5.exe");
}
