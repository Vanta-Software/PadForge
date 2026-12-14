using PadForge.Core.Model;

namespace PadForge.Core.Engine;

/// <summary>Turns the presses and releases the user plays into macro steps.</summary>
public sealed class MacroRecorder
{
    private sealed class Press
    {
        public required Binding Output;
        public TimeSpan Start;
        public TimeSpan? End;
    }

    private readonly List<Press> _presses = new();

    public void Add(Binding input, bool down, TimeSpan at)
    {
        var open = _presses.LastOrDefault(p => p.End is null && p.Output == input);
        if (!down)
        {
            if (open is not null) open.End = at;
        }
        else if (open is null && _presses.Count < MacroStep.MaxSteps) // a held key repeats
        {
            _presses.Add(new Press { Output = input, Start = at });
        }
    }

    public List<MacroStep> Build(TimeSpan stoppedAt)
    {
        var steps = new List<MacroStep>();
        for (var i = 0; i < _presses.Count; i++)
        {
            var press = _presses[i];
            var end = press.End ?? stoppedAt;
            var next = i + 1 < _presses.Count ? _presses[i + 1] : null;
            // a modifier still down, or a press that contains the next one, is a combination
            var withNext = next is not null && next.Start < end && (IsModifier(press.Output) || end >= (next.End ?? stoppedAt));
            var released = next is not null && next.Start < end ? next.Start : end;
            var pause = next is null || withNext ? TimeSpan.Zero : next.Start - released;
            steps.Add(new MacroStep
            {
                Output = press.Output,
                HoldMs = (int)Math.Clamp((released - press.Start).TotalMilliseconds, MacroStep.MinHoldMs, MacroStep.MaxMs),
                PauseMs = (int)Math.Clamp(pause.TotalMilliseconds, 0, MacroStep.MaxMs),
                WithNext = withNext,
            });
        }
        // the last step of a combination releases everything: it must last as long as the combination did
        for (var i = 1; i < steps.Count; i++)
        {
            if (!steps[i - 1].WithNext || steps[i].WithNext) continue;
            var held = (_presses[i].End ?? stoppedAt) - _presses[i].Start;
            steps[i] = steps[i] with { HoldMs = (int)Math.Clamp(held.TotalMilliseconds, MacroStep.MinHoldMs, MacroStep.MaxMs) };
        }
        return steps;
    }

    private static bool IsModifier(Binding b) => b.Key is VirtualKey.LControl or VirtualKey.RControl
        or VirtualKey.LShift or VirtualKey.RShift or VirtualKey.LAlt or VirtualKey.RAlt;
}
