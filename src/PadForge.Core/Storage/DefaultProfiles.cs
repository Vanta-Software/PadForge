using PadForge.Core.Model;

namespace PadForge.Core.Storage;

/// <summary>Example profiles created on first launch. They are ordinary, editable profiles.</summary>
public static class DefaultProfiles
{
    public static readonly Guid PadToKeyboardId = Guid.Parse("6f0c7c51-2a8e-4d1b-9a77-0d6c1a1f0001");
    public static readonly Guid ZqsdId = Guid.Parse("6f0c7c51-2a8e-4d1b-9a77-0d6c1a1f0002");
    public static readonly Guid WasdId = Guid.Parse("6f0c7c51-2a8e-4d1b-9a77-0d6c1a1f0003");

    public static IEnumerable<Profile> All()
    {
        yield return PadToKeyboard();
        yield return KeyboardMouseToPad("Jeu de tir (ZQSD)", ZqsdId,
            VirtualKey.Z, VirtualKey.Q, VirtualKey.S, VirtualKey.D, VirtualKey.A, VirtualKey.E,
            "Disposition AZERTY : ZQSD pour le stick gauche, la souris pour le stick droit.");
        yield return KeyboardMouseToPad("Jeu de tir (WASD)", WasdId,
            VirtualKey.W, VirtualKey.A, VirtualKey.S, VirtualKey.D, VirtualKey.Q, VirtualKey.E,
            "Disposition QWERTY : WASD pour le stick gauche, la souris pour le stick droit.");
    }

    public static Profile PadToKeyboard() => new()
    {
        Id = PadToKeyboardId,
        Name = "Bureau",
        Description = "Manette → clavier et souris : le bouton A tape la touche E.",
        Mappings =
        {
            new(Binding.OfPad(PadControl.A), Binding.OfKey(VirtualKey.E)),
            new(Binding.OfPad(PadControl.B), Binding.OfKey(VirtualKey.Space)),
            new(Binding.OfPad(PadControl.X), Binding.OfKey(VirtualKey.R)),
            new(Binding.OfPad(PadControl.Y), Binding.OfKey(VirtualKey.F)),
            new(Binding.OfPad(PadControl.Start), Binding.OfKey(VirtualKey.Escape)),
            new(Binding.OfPad(PadControl.Back), Binding.OfKey(VirtualKey.Tab)),
            new(Binding.OfPad(PadControl.RightTrigger), Binding.OfMouse(MouseButton.Left)),
            new(Binding.OfPad(PadControl.LeftTrigger), Binding.OfMouse(MouseButton.Right)),
            new(Binding.OfPad(PadControl.DPadUp), Binding.OfKey(VirtualKey.Up)),
            new(Binding.OfPad(PadControl.DPadDown), Binding.OfKey(VirtualKey.Down)),
            new(Binding.OfPad(PadControl.DPadLeft), Binding.OfKey(VirtualKey.Left)),
            new(Binding.OfPad(PadControl.DPadRight), Binding.OfKey(VirtualKey.Right)),
        },
    };

    /// <summary>Profile created with the first game of the "Jeux" mode: the pad is copied onto a virtual Xbox 360 pad.</summary>
    public static Profile PadToXbox() => new()
    {
        Name = "Jeux (manette Xbox)",
        Description = "Le jeu voit une manette Xbox 360, pilotée par votre manette.",
        PadToPad = new PadToPadSettings { Enabled = true },
        VirtualPad = VirtualPadType.Xbox360,
    };

    private static Profile KeyboardMouseToPad(string name, Guid id,
        VirtualKey up, VirtualKey left, VirtualKey down, VirtualKey right,
        VirtualKey leftBumper, VirtualKey rightBumper, string description) => new()
    {
        Id = id,
        Name = name,
        Description = description,
        Mappings =
        {
            new(Binding.OfKey(up), Binding.OfPad(PadControl.LeftStickUp)),
            new(Binding.OfKey(down), Binding.OfPad(PadControl.LeftStickDown)),
            new(Binding.OfKey(left), Binding.OfPad(PadControl.LeftStickLeft)),
            new(Binding.OfKey(right), Binding.OfPad(PadControl.LeftStickRight)),
            new(Binding.OfMouse(MouseButton.Left), Binding.OfPad(PadControl.RightTrigger)),
            new(Binding.OfMouse(MouseButton.Right), Binding.OfPad(PadControl.LeftTrigger)),
            new(Binding.OfKey(VirtualKey.Space), Binding.OfPad(PadControl.A)),
            new(Binding.OfKey(VirtualKey.C), Binding.OfPad(PadControl.B)),
            new(Binding.OfKey(VirtualKey.R), Binding.OfPad(PadControl.X)),
            new(Binding.OfKey(VirtualKey.F), Binding.OfPad(PadControl.Y)),
            new(Binding.OfKey(leftBumper), Binding.OfPad(PadControl.LeftShoulder)),
            new(Binding.OfKey(rightBumper), Binding.OfPad(PadControl.RightShoulder)),
            new(Binding.OfKey(VirtualKey.LShift), Binding.OfPad(PadControl.LeftThumb)),
            new(Binding.OfKey(VirtualKey.V), Binding.OfPad(PadControl.RightThumb)),
            new(Binding.OfKey(VirtualKey.Enter), Binding.OfPad(PadControl.Start)),
            new(Binding.OfKey(VirtualKey.Tab), Binding.OfPad(PadControl.Back)),
            new(Binding.OfKey(VirtualKey.Up), Binding.OfPad(PadControl.DPadUp)),
            new(Binding.OfKey(VirtualKey.Down), Binding.OfPad(PadControl.DPadDown)),
            new(Binding.OfKey(VirtualKey.Left), Binding.OfPad(PadControl.DPadLeft)),
            new(Binding.OfKey(VirtualKey.Right), Binding.OfPad(PadControl.DPadRight)),
        },
        MouseStick = new MouseStickSettings { Enabled = true, Stick = StickSide.Right },
    };
}
