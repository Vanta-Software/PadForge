using System.Text.Json;
using PadForge.Core.Storage;

namespace PadForge.Core.Hiding;

/// <summary>Settings of the HidHide filter driver (see PadForge.Windows.HidHideDevice).</summary>
public interface IHidHideDevice : IDisposable
{
    /// <summary>Device instance paths hidden from applications.</summary>
    List<string> HiddenDevices { get; set; }

    /// <summary>Applications that still see the hidden devices (native paths, \Device\HarddiskVolume…).</summary>
    List<string> AllowedApplications { get; set; }

    /// <summary>Main switch of the driver.</summary>
    bool Active { get; set; }

    /// <summary>Inverse mode: the application list becomes the list of refused applications.</summary>
    bool Inverse { get; }
}

public sealed class PadHidingException : Exception
{
    public PadHidingException(string message) : base(message) { }
}

/// <summary>
/// Hides physical controllers with HidHide while PadForge needs it, and restores exactly what it changed.
/// Devices and settings configured by the user in HidHide are never removed.
/// <para>
/// HidHide keeps its list across reboots, so what PadForge added is written to a journal file
/// <em>before</em> the driver is changed: after a crash or a power cut, the next start makes the
/// controller visible again.
/// </para>
/// </summary>
public sealed class PadHider
{
    private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    private readonly Func<IHidHideDevice> _open;
    private readonly string _ownImage;
    private readonly string _journalPath;
    private Journal _journal;

    /// <param name="open">Opens the driver; throws when it is missing or busy.</param>
    /// <param name="ownImage">Native path of the PadForge executable, which must keep seeing the pads.</param>
    public PadHider(Func<IHidHideDevice> open, string ownImage, string journalPath)
    {
        _open = open;
        _ownImage = ownImage;
        _journalPath = journalPath;
        _journal = LoadJournal(journalPath);
    }

    /// <summary>Devices currently hidden by PadForge (including those left by a previous run).</summary>
    public IReadOnlyCollection<string> Hidden => _journal.Devices;

    public bool IsUpToDate(IReadOnlyCollection<string> wanted) =>
        !_journal.Pending && new HashSet<string>(_journal.Devices, Comparer).SetEquals(wanted);

    /// <summary>Hides exactly <paramref name="wanted"/> on behalf of PadForge (empty = everything visible again).</summary>
    public void Apply(IReadOnlyCollection<string> wanted)
    {
        if (IsUpToDate(wanted)) return;
        using var driver = _open();

        if (wanted.Count > 0)
        {
            if (driver.Inverse)
                throw new PadHidingException("HidHide est réglé en mode inversé : désactivez ce mode dans sa fenêtre de configuration.");
            // first keep our own access, then hide
            var allowed = driver.AllowedApplications;
            if (!allowed.Contains(_ownImage, Comparer))
            {
                allowed.Add(_ownImage);
                driver.AllowedApplications = allowed;
            }
        }

        var hidden = driver.HiddenDevices;
        var mine = new HashSet<string>(_journal.Devices.Except(_journal.Foreign, Comparer), Comparer);
        var target = new HashSet<string>(wanted, Comparer);
        var kept = hidden.Where(d => !mine.Contains(d) || target.Contains(d)).ToList();
        var added = target.Where(d => !hidden.Contains(d, Comparer)).ToList();
        // a device the user already hides in HidHide is tracked but flagged as theirs: it stays hidden afterwards
        var foreign = target.Where(d => hidden.Contains(d, Comparer) && !mine.Contains(d)).ToList();

        var wasActive = driver.Active;
        var activated = _journal.Activated || (target.Count > 0 && !wasActive);
        SaveJournal(new Journal { Devices = target.Union(mine, Comparer).ToList(), Foreign = foreign, Activated = activated, Pending = true });

        driver.HiddenDevices = kept.Concat(added).ToList();
        if (target.Count > 0)
        {
            if (!wasActive) driver.Active = true;
            SaveJournal(new Journal { Devices = target.ToList(), Foreign = foreign, Activated = activated });
        }
        else
        {
            if (activated && wasActive) driver.Active = false; // it was off before PadForge used it
            SaveJournal(new Journal());
        }
    }

    private static Journal LoadJournal(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var j = JsonSerializer.Deserialize<Journal>(File.ReadAllText(path), PadForgeJson.Options) ?? new Journal();
                j.Devices ??= new();
                j.Foreign ??= new();
                return j;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // unreadable journal: nothing known to restore
        }
        return new Journal();
    }

    private void SaveJournal(Journal journal)
    {
        if (journal.Devices.Count == 0)
        {
            File.Delete(_journalPath);
        }
        else
        {
            var tmp = _journalPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(journal, PadForgeJson.Options));
            File.Move(tmp, _journalPath, overwrite: true);
        }
        _journal = journal;
    }

    private sealed class Journal
    {
        public List<string> Devices { get; set; } = new();
        public List<string> Foreign { get; set; } = new();
        public bool Activated { get; set; }

        /// <summary>The driver change was announced but not confirmed.</summary>
        public bool Pending { get; set; }
    }
}
