// PadForge self-test: exercises the real Windows adapters (hooks, SendInput, XInput, SDL, ViGEm)
// without touching the user's profiles. It only injects F13/F14, keys no common application uses,
// and swallows them, plus a small mouse movement that is undone at the end.

using System.Runtime.InteropServices;
using PadForge.Core.Model;
using PadForge.Windows;

var results = new List<(string Name, bool? Ok, string Detail)>();
void Report(string name, bool? ok, string detail)
{
    results.Add((name, ok, detail));
    var tag = ok switch { true => "OK  ", false => "ÉCHEC", null => "INFO" };
    Console.WriteLine($"[{tag}] {name} — {detail}");
}

Console.OutputEncoding = System.Text.Encoding.UTF8;

// "--update": checks the GitHub releases and downloads + verifies the installer (never runs it).
if (args.Contains("--update"))
{
    Console.WriteLine("PadForge — test des mises à jour (aucune installation)\n");
    var repo = Updater.ConfiguredRepository;
    if (repo is null) { Console.WriteLine("Dépôt de mises à jour non configuré."); return 1; }
    var dir = Path.Combine(Path.GetTempPath(), "PadForge-update-test");
    using var updater = new Updater(repo, new Version(0, 0, 1), dir);
    var latest = await updater.GetLatestAsync(CancellationToken.None);
    if (latest is null) { Console.WriteLine($"[ÉCHEC] Aucune version publiée sur {repo}."); return 1; }
    Console.WriteLine($"[OK  ] Dernière version sur {repo} : {latest.Version} ({latest.Tag}) · installateur : {latest.Setup?.Name ?? "absent"} · SHA-256 publié : {latest.Setup?.Sha256 is not null}");
    var path = await updater.DownloadSetupAsync(latest, null, CancellationToken.None);
    Console.WriteLine($"[OK  ] Téléchargé et empreinte vérifiée : {path} ({new FileInfo(path).Length / 1048576.0:0.0} Mo)");
    File.Delete(path);
    return 0;
}

Console.WriteLine("PadForge — autotest des adaptateurs Windows\n");

// 0. "Jeux" mode: process detection; HidHide: read-only check -----------------------------
var self = Path.GetFileName(Environment.ProcessPath!);
var watch = System.Diagnostics.Stopwatch.StartNew();
var names = RunningPrograms.ExecutableNames();
Report("Détection des jeux (processus)", names.Contains(self.ToUpperInvariant()), $"{names.Count} programmes lus en {watch.ElapsedMilliseconds} ms, dont {self}");
try
{
    using var hidHide = HidHideDevice.Open();
    Report("Pilote HidHide (facultatif)", true, $"actif : {hidHide.Active} · {hidHide.HiddenDevices.Count} périphérique(s) masqué(s)");
}
catch (PadForge.Core.Hiding.PadHidingException ex)
{
    Report("Pilote HidHide (facultatif)", null, ex.Message);
}

// 1. Physical controllers (XInput + SDL) -------------------------------------------------
using var host = new RemapHost();
host.Start();
SelfInput.Pump(1300); // SDL scans devices every 500 ms
var pads = host.Physical.Pads;
Report("Lecture des manettes physiques", host.SdlError is null,
    (host.SdlError is null ? "XInput + SDL actifs" : "SDL indisponible : " + host.SdlError) + " · " +
    (pads.Count == 0 ? "aucune manette branchée" : string.Join(" ; ", pads.Select(p => $"{p.Name} [{p.Source}, {p.Family}, {p.Key}, masquable : {p.InstancePath ?? "non"}]"))));
var physicalBefore = pads.Select(p => p.Key).OrderBy(k => k).ToArray();
Report("Hooks clavier/souris + Raw Input", true, "installés");

// 2. Hook capture: an injected F13 must reach the engine (and be swallowed) ---------------
Binding? captured = null;
host.Engine.BeginCapture(b => captured = b);
SelfInput.Key(0x7C, up: false); // F13
SelfInput.Key(0x7C, up: true);
SelfInput.Pump(150);
Report("Hook clavier → moteur", captured == Binding.OfKey(VirtualKey.F13),
    captured is null ? "la touche injectée n'a pas été vue" : "touche vue : " + captured);

// 3. Key → key mapping through SendInput -------------------------------------------------
host.ApplyProfile(new Profile
{
    Name = "selftest",
    Mappings = { new(Binding.OfKey(VirtualKey.F13), Binding.OfKey(VirtualKey.F14)) },
    Blocking = new BlockingSettings { BlockMappedKeys = true },
});
SelfInput.Key(0x7C, up: false);
SelfInput.Pump(100);
var heldWhilePressed = SelfInput.IsDown(0x7D);
SelfInput.Key(0x7C, up: true);
SelfInput.Pump(100);
var releasedAfter = !SelfInput.IsDown(0x7D);
Report("Remappage touche → touche (SendInput)", heldWhilePressed && releasedAfter,
    $"F14 appuyée pendant F13 : {heldWhilePressed}, relâchée ensuite : {releasedAfter}");

// 4. Suspension releases emulated keys -------------------------------------------------
SelfInput.Key(0x7C, up: false);
SelfInput.Pump(100);
host.Engine.SetSuspended(true);
SelfInput.Pump(100);
var releasedOnSuspend = !SelfInput.IsDown(0x7D);
SelfInput.Key(0x7C, up: true);
host.Engine.SetSuspended(false);
Report("Relâchement à la suspension", releasedOnSuspend, releasedOnSuspend ? "F14 relâchée" : "F14 restée appuyée");

// 5. Virtual pad -----------------------------------------------------------------------
host.ApplyProfile(new Profile
{
    Name = "selftest-pad",
    Mappings =
    {
        new(Binding.OfKey(VirtualKey.F13), Binding.OfPad(PadControl.LeftStickUp)),
        new(Binding.OfKey(VirtualKey.F13), Binding.OfPad(PadControl.RightTrigger)),
    },
    MouseStick = new MouseStickSettings { Enabled = true, Stick = StickSide.Right, ReleaseDelayMs = 40 },
    Blocking = new BlockingSettings { BlockMappedKeys = true },
});

var deadline = DateTime.UtcNow.AddSeconds(6);
while (host.PadStatus is VirtualPadStatus.Connecting or VirtualPadStatus.NotNeeded && DateTime.UtcNow < deadline) SelfInput.Pump(50);
while (host.PadStatus == VirtualPadStatus.Connected && host.VirtualPadSlot is null && DateTime.UtcNow < deadline) SelfInput.Pump(50);

if (host.PadStatus != VirtualPadStatus.Connected)
{
    Report("Manette virtuelle (ViGEmBus)", false, host.PadMessage);
}
else
{
    var slot = host.VirtualPadSlot;
    Report("Manette virtuelle (ViGEmBus)", true, host.PadMessage);
    if (slot is { } s)
    {
        SelfInput.Key(0x7C, up: false);
        SelfInput.Pump(120);
        var pressed = SelfInput.ReadXInput(s);
        SelfInput.Key(0x7C, up: true);
        SelfInput.Pump(120);
        var released = SelfInput.ReadXInput(s);
        Report("Touche → stick gauche + RT (relu en XInput)",
            pressed is { LeftY: 32767, RightTrigger: 255 } && released is { LeftY: 0, RightTrigger: 0 },
            $"appuyé : LY={pressed?.LeftY} RT={pressed?.RightTrigger} · relâché : LY={released?.LeftY} RT={released?.RightTrigger}");

        // mouse → right stick: move right for 150 ms, then stop
        short maxRx = 0;
        var trace = new List<string>();
        for (var i = 0; i < 30; i++)
        {
            SelfInput.MouseMove(8, 0);
            SelfInput.Pump(5);
            var rx = SelfInput.ReadXInput(s)?.RightX ?? (short)0;
            trace.Add($"{rx}/{host.VirtualOutput.RightX}");
            maxRx = Math.Max(maxRx, rx);
        }
        if (Environment.GetEnvironmentVariable("PADFORGE_TRACE") == "1")
            Console.WriteLine("   trace XInput/moteur : " + string.Join(" ", trace));
        SelfInput.Pump(150);
        var afterStop = SelfInput.ReadXInput(s);
        for (var i = 0; i < 30; i++) SelfInput.MouseMove(-8, 0); // put the cursor back
        SelfInput.Pump(150);
        Report("Souris → stick droit puis retour au neutre", maxRx > 3000 && afterStop is { RightX: 0, RightY: 0 },
            $"déviation max RX={maxRx}, après arrêt RX={afterStop?.RightX}");
        var selfRead = host.Physical.Pads.Any(p => p.Key == XInputReader.KeyOf(s));
        Report("Manette virtuelle Xbox 360 non relue comme physique", !selfRead,
            selfRead ? "l'emplacement virtuel apparaît dans les manettes physiques" : "exclue de la lecture");

        // pad → pad: the virtual pad must mirror the physical one (live state, sticks at rest included)
        host.ApplyProfile(new Profile { Name = "selftest-pad2pad", PadToPad = new PadToPadSettings { Enabled = true } });
        SelfInput.Pump(200);
        if (host.Physical.ConnectedCount == 0)
        {
            Report("Manette → manette (recopie)", null, "aucune manette physique branchée : test sauté");
        }
        else
        {
            var phys = host.Physical.Merged;
            var virt = SelfInput.ReadXInput(s);
            static bool Near(int a, int b) => Math.Abs(a - b) <= 400; // the pad keeps moving slightly between the two reads
            var same = virt is { } v && v.Buttons == phys.Buttons && v.LeftTrigger == phys.LeftTrigger && v.RightTrigger == phys.RightTrigger
                       && Near(v.LeftX, phys.LeftX) && Near(v.LeftY, phys.LeftY) && Near(v.RightX, phys.RightX) && Near(v.RightY, phys.RightY);
            Report("Manette → manette (recopie relue en XInput)", same,
                $"physique : LX={phys.LeftX} LY={phys.LeftY} RX={phys.RightX} RY={phys.RightY} boutons={phys.Buttons} · " +
                $"virtuelle : LX={virt?.LeftX} LY={virt?.LeftY} RX={virt?.RightX} RY={virt?.RightY} boutons={virt?.Buttons}");
        }
    }
    else
    {
        Report("Emplacement XInput de la manette virtuelle", false, "Windows n'a pas attribué d'emplacement");
    }
}

// 6. Virtual DualShock 4 -----------------------------------------------------------------
host.ApplyProfile(new Profile
{
    Name = "selftest-ds4",
    VirtualPad = VirtualPadType.DualShock4,
    Mappings = { new(Binding.OfKey(VirtualKey.F13), Binding.OfPad(PadControl.RightTrigger)) },
    Blocking = new BlockingSettings { BlockMappedKeys = true },
});
deadline = DateTime.UtcNow.AddSeconds(6);
SelfInput.Pump(100);
while (host.PadStatus != VirtualPadStatus.Connected && DateTime.UtcNow < deadline) SelfInput.Pump(50);
Report("Manette virtuelle DualShock 4 (ViGEmBus)", host.PadStatus == VirtualPadStatus.Connected, host.PadMessage);
if (host.PadStatus == VirtualPadStatus.Connected)
{
    SelfInput.Pump(1500); // let Windows enumerate the HID device and SDL rescan
    SelfInput.Key(0x7C, up: false);
    SelfInput.Pump(120);
    var output = host.VirtualOutput;
    var physicalDuring = host.Physical;
    SelfInput.Key(0x7C, up: true);
    SelfInput.Pump(120);
    var keys = physicalDuring.Pads.Select(p => p.Key).OrderBy(k => k).ToArray();
    Report("Touche → R2 sur la DualShock 4", output.RightTrigger == 255 && host.VirtualOutput.RightTrigger == 0,
        $"appuyé : R2={output.RightTrigger} · relâché : R2={host.VirtualOutput.RightTrigger}");
    Report("DualShock 4 virtuelle non relue comme physique", keys.SequenceEqual(physicalBefore) && physicalDuring.Merged.RightTrigger == 0,
        $"manettes physiques avant : {physicalBefore.Length}, pendant : {keys.Length} ({string.Join(", ", keys)})");
}

// 6. Stick → cursor: the injector's relative move really moves the Windows cursor -------
using (var injector = new SendInputInjector())
{
    var start = SelfInput.Cursor();
    var dir = start.X > 200 ? -1 : 1;
    injector.MouseMove(40 * dir, 0);
    injector.Flush(TimeSpan.FromMilliseconds(200));
    SelfInput.Pump(50);
    var moved = SelfInput.Cursor();
    injector.MouseMove(-40 * dir, 0);
    injector.Flush(TimeSpan.FromMilliseconds(200));
    var dx = (moved.X - start.X) * dir;
    Report("Stick → déplacement souris (SendInput)", dx > 0 && moved.Y == start.Y,
        $"curseur déplacé de {moved.X - start.X} px puis remis en place");
}

host.ApplyProfile(null);
SelfInput.Pump(100);

var failed = results.Count(r => r.Ok == false);
Console.WriteLine(failed == 0 ? "\nTous les tests ont réussi." : $"\n{failed} test(s) en échec.");
return failed == 0 ? 0 : 1;

internal static unsafe class SelfInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nuint dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nuint dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    private struct UNION { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public UNION u; }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE { public uint packet; public ushort buttons; public byte lt, rt; public short lx, ly, rx, ry; }

    [DllImport("user32.dll")] private static extern uint SendInput(uint n, INPUT* inputs, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out XINPUT_STATE state);

    public static void Key(ushort vk, bool up)
    {
        var input = new INPUT { type = 1, u = new UNION { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u : 0u } } };
        SendInput(1, &input, sizeof(INPUT));
    }

    public static void MouseMove(int dx, int dy)
    {
        var input = new INPUT { type = 0, u = new UNION { mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = 0x0001 } } };
        SendInput(1, &input, sizeof(INPUT));
    }

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    public static POINT Cursor() { GetCursorPos(out var p); return p; }

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static GamepadState? ReadXInput(int slot)
    {
        if (XInputGetState((uint)slot, out var s) != 0) return null;
        return new GamepadState((PadButtons)s.buttons, s.lt, s.rt, s.lx, s.ly, s.rx, s.ry);
    }

    public static void Pump(int ms) => Thread.Sleep(ms);
}
