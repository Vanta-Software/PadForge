using PadForge.Core.Model;

namespace PadForge.Core.Engine;

internal readonly record struct MacroEvent(TimeSpan At, Binding Output, bool Down);

/// <summary>Turns macro steps into timed press / release events.</summary>
internal static class MacroTimeline
{
    public static MacroEvent[] Build(IReadOnlyList<MacroStep> steps)
    {
        var events = new List<MacroEvent>();
        var held = new List<Binding>();
        var at = TimeSpan.Zero;
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var output = step.Output.Normalize();
            events.Add(new MacroEvent(at, output, true));
            held.Add(output);
            if (step.WithNext && i < steps.Count - 1) continue;

            at += TimeSpan.FromMilliseconds(Math.Clamp(step.HoldMs, MacroStep.MinHoldMs, MacroStep.MaxMs));
            for (var j = held.Count - 1; j >= 0; j--) events.Add(new MacroEvent(at, held[j], false));
            held.Clear();
            at += TimeSpan.FromMilliseconds(Math.Clamp(step.PauseMs, 0, MacroStep.MaxMs));
        }
        return events.ToArray();
    }
}
