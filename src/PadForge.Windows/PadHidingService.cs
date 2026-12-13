using System.Diagnostics;
using PadForge.Core.Hiding;

namespace PadForge.Windows;

public enum PadHidingStatus
{
    /// <summary>Nothing is hidden (or the last request was undone).</summary>
    Visible,
    Working,
    Hidden,
    Error,
}

/// <summary>
/// Applies hiding requests on its own thread, so the 1 kHz engine loop never waits for the driver.
/// Failed requests (driver busy…) are retried until they succeed or change.
/// </summary>
public sealed class PadHidingService : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly PadHider? _hider;
    private readonly Thread? _thread;
    private string[] _wanted = Array.Empty<string>();
    private bool _stopping;
    private PadHidingStatus _status = PadHidingStatus.Visible;
    private string _message = "";

    /// <param name="journalPath">Where hidden devices are recorded, or null to disable hiding (self-test).</param>
    public PadHidingService(string? journalPath)
    {
        if (journalPath is null || Environment.ProcessPath is not { } exe || HidHideDevice.ToNativePath(exe) is not { } image) return;
        _hider = new PadHider(HidHideDevice.Open, image, journalPath);
        _thread = new Thread(Run) { IsBackground = true, Name = "PadForge pad hiding" };
        _thread.Start(); // first undoes what a crashed run may have left hidden
    }

    public (PadHidingStatus Status, string Message) State { get { lock (_gate) return (_status, _message); } }

    /// <summary>Devices to hide from now on (device instance paths). Returns immediately.</summary>
    public void Request(string[] devices)
    {
        lock (_gate)
        {
            _wanted = devices;
            Monitor.Pulse(_gate);
        }
    }

    private void Run()
    {
        while (true)
        {
            string[] wanted;
            lock (_gate)
            {
                if (_stopping) return;
                wanted = _wanted;
            }

            var failed = !TryApply(wanted);

            lock (_gate)
            {
                if (_stopping) return;
                if (!ReferenceEquals(wanted, _wanted)) continue;
                if (failed) Monitor.Wait(_gate, RetryDelay);
                else Monitor.Wait(_gate);
            }
        }
    }

    private bool TryApply(string[] wanted)
    {
        try
        {
            if (!_hider!.IsUpToDate(wanted))
            {
                SetState(PadHidingStatus.Working, "");
                _hider.Apply(wanted);
                Trace.WriteLine($"PadForge: {wanted.Length} manette(s) masquée(s)");
            }
            SetState(wanted.Length > 0 ? PadHidingStatus.Hidden : PadHidingStatus.Visible, "");
            return true;
        }
        catch (Exception ex) when (ex is PadHidingException or IOException or UnauthorizedAccessException)
        {
            SetState(PadHidingStatus.Error, ex.Message);
            return false;
        }
    }

    private void SetState(PadHidingStatus status, string message)
    {
        lock (_gate) (_status, _message) = (status, message);
    }

    /// <summary>Makes every controller visible again.</summary>
    public void Dispose()
    {
        if (_thread is null) return;
        lock (_gate)
        {
            _stopping = true;
            Monitor.Pulse(_gate);
        }
        if (!_thread.Join(2000)) return; // the journal lets the next start finish the job
        for (var attempt = 0; attempt < 3 && !TryApply(Array.Empty<string>()); attempt++) Thread.Sleep(150);
    }
}
