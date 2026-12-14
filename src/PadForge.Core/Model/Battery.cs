namespace PadForge.Core.Model;

/// <summary>Charge of a physical controller.</summary>
/// <param name="Percent">0-100. XInput only knows four levels, given as 5, 20, 60 and 100.</param>
/// <param name="Exact">False when the percentage stands for one of those levels.</param>
public readonly record struct Battery(int Percent, bool Charging = false, bool Exact = true)
{
    public const int LowAt = 20;

    public bool IsLow => !Charging && Percent <= LowAt;

    public string Text
    {
        get
        {
            var level = Exact ? $"{Percent} %" : Percent >= 100 ? "pleine" : Percent >= 60 ? "moyenne" : Percent >= 20 ? "faible" : "vide";
            return "batterie " + level + (Charging ? " (en charge)" : "");
        }
    }
}
