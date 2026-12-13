using PadForge.Core.Hiding;

namespace PadForge.Core.Tests;

public sealed class PadHiderTests : IDisposable
{
    private const string Own = @"\Device\HarddiskVolume3\PadForge\PadForge.exe";
    private const string DualSense = @"HID\VID_054C&PID_0CE6&MI_03\7&1&0&0000";
    private const string UserDevice = @"HID\VID_1234&PID_5678\1";

    private sealed class FakeDriver : IHidHideDevice
    {
        private List<string> _hidden = new(), _allowed = new();
        public bool Busy, FailOnHide;
        public List<string> HiddenDevices
        {
            get => _hidden.ToList();
            set { if (FailOnHide) throw new PadHidingException("panne"); _hidden = value.ToList(); }
        }
        public List<string> AllowedApplications { get => _allowed.ToList(); set => _allowed = value.ToList(); }
        public bool Active { get; set; }
        public bool Inverse { get; set; }
        public void Dispose() { }
    }

    private readonly FakeDriver _driver = new();
    private readonly string _journal = Path.Combine(Path.GetTempPath(), "PadForgeTests-" + Guid.NewGuid().ToString("N") + ".json");

    private PadHider Create() => new(() => _driver.Busy ? throw new PadHidingException("occupé") : _driver, Own, _journal);

    public void Dispose() => File.Delete(_journal);

    [Fact]
    public void HidesThenRestoresEverything()
    {
        var hider = Create();
        hider.Apply(new[] { DualSense });
        Assert.Equal(new[] { DualSense }, _driver.HiddenDevices);
        Assert.Contains(Own, _driver.AllowedApplications); // PadForge must keep reading the pad
        Assert.True(_driver.Active);

        hider.Apply(Array.Empty<string>());
        Assert.Empty(_driver.HiddenDevices);
        Assert.False(_driver.Active);
        Assert.False(File.Exists(_journal));
    }

    [Fact]
    public void UserConfigurationIsPreserved()
    {
        _driver.Active = true;
        _driver.HiddenDevices = new() { UserDevice };
        _driver.AllowedApplications = new() { "autre.exe" };
        var hider = Create();
        hider.Apply(new[] { DualSense });
        Assert.Equal(new[] { UserDevice, DualSense }, _driver.HiddenDevices);
        hider.Apply(Array.Empty<string>());
        Assert.Equal(new[] { UserDevice }, _driver.HiddenDevices);
        Assert.Contains("autre.exe", _driver.AllowedApplications);
        Assert.True(_driver.Active);
    }

    [Fact]
    public void PadAlreadyHiddenByTheUserStaysHidden()
    {
        _driver.Active = true;
        _driver.HiddenDevices = new() { DualSense.ToLowerInvariant() };
        var hider = Create();
        hider.Apply(new[] { DualSense });
        hider.Apply(new[] { DualSense, "HID\\B" });
        hider.Apply(Array.Empty<string>());
        Assert.Equal(new[] { DualSense.ToLowerInvariant() }, _driver.HiddenDevices);
    }

    [Fact]
    public void CrashIsRepairedAtTheNextStart()
    {
        Create().Apply(new[] { DualSense }); // …then the process dies without restoring
        var next = Create();
        Assert.False(next.IsUpToDate(Array.Empty<string>()));
        next.Apply(Array.Empty<string>());
        Assert.Empty(_driver.HiddenDevices);
        Assert.False(_driver.Active);
    }

    [Fact]
    public void FailedOrBusyDriverCanBeRetried()
    {
        var hider = Create();
        _driver.Busy = true;
        Assert.Throws<PadHidingException>(() => hider.Apply(new[] { DualSense }));
        Assert.False(hider.IsUpToDate(new[] { DualSense }));
        _driver.Busy = false;
        hider.Apply(new[] { DualSense });
        _driver.Busy = true;
        Assert.Throws<PadHidingException>(() => hider.Apply(Array.Empty<string>()));
        Assert.False(hider.IsUpToDate(Array.Empty<string>())); // still to be undone
    }

    [Fact]
    public void RequestThatFailedHalfwayIsNotReportedAsDone()
    {
        var hider = Create();
        _driver.FailOnHide = true;
        Assert.Throws<PadHidingException>(() => hider.Apply(new[] { DualSense }));
        Assert.False(hider.IsUpToDate(new[] { DualSense }));
        _driver.FailOnHide = false;
        hider.Apply(new[] { DualSense });
        Assert.Equal(new[] { DualSense }, _driver.HiddenDevices);
        Assert.True(_driver.Active);
    }

    [Fact]
    public void InverseModeIsRefused()
    {
        _driver.Inverse = true;
        Assert.Throws<PadHidingException>(() => Create().Apply(new[] { DualSense }));
        Assert.Empty(_driver.HiddenDevices);
    }
}
