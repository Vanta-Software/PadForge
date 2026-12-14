using System.Windows.Input;
using PadForge.Core.Model;

namespace PadForge.App.ViewModels;

/// <summary>A line of the "Entrée → Sortie" table. Several mappings may share one line.</summary>
public abstract class RowViewModel : ObservableObject
{
    public ICommand RemoveCommand { get; protected init; } = null!;

    /// <summary>Identity of the line, used to rebuild the table only when its structure changes.</summary>
    public abstract IEnumerable<object?> LayoutKeys { get; }
}

/// <summary>One key of a direction group (e.g. the "Q" of ZQSD).</summary>
public sealed class KeySlotViewModel : ObservableObject
{
    private bool _isCapturing;

    public KeySlotViewModel(StickDirection direction, MappingViewModel? mapping, Action<KeySlotViewModel> capture)
    {
        Direction = direction;
        Mapping = mapping;
        CaptureCommand = new RelayCommand(() => capture(this));
        if (mapping is not null)
            mapping.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MappingViewModel.SourceLabel)) OnPropertyChanged(nameof(Label));
            };
    }

    public StickDirection Direction { get; }
    public MappingViewModel? Mapping { get; }
    public bool IsEmpty => Mapping is null;
    public string Label => Mapping?.SourceLabel ?? "+";

    public string DirectionName => Direction switch
    {
        StickDirection.Up => "haut",
        StickDirection.Left => "gauche",
        StickDirection.Down => "bas",
        _ => "droite",
    };

    public bool IsCapturing
    {
        get => _isCapturing;
        set => SetField(ref _isCapturing, value);
    }

    public ICommand CaptureCommand { get; }
}

/// <summary>Four keys driving one stick (ZQSD, WASD, arrows…).</summary>
public sealed class StickGroupRow : RowViewModel
{
    public StickGroupRow(StickSide side, IReadOnlyList<KeySlotViewModel> slots, Action<StickGroupRow> remove)
    {
        Side = side;
        Slots = slots;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public StickSide Side { get; }
    public IReadOnlyList<KeySlotViewModel> Slots { get; }
    public string OutputLabel => Side == StickSide.Left ? "Stick gauche" : "Stick droit";

    public override IEnumerable<object?> LayoutKeys =>
        new object?[] { "group", Side }.Concat(Slots.Select(s => (object?)s.Mapping));
}

/// <summary>"Déplacement souris → stick".</summary>
public sealed class MouseMoveRow : RowViewModel
{
    public MouseMoveRow(ProfileViewModel profile)
    {
        Profile = profile;
        RemoveCommand = new RelayCommand(() => profile.MouseStickEnabled = false);
    }

    public ProfileViewModel Profile { get; }

    public override IEnumerable<object?> LayoutKeys => new object?[] { "mouse" };
}

/// <summary>"Stick de la manette → déplacement souris" (pad mode).</summary>
public sealed class PadMouseRow : RowViewModel
{
    public PadMouseRow(ProfileViewModel profile)
    {
        Profile = profile;
        RemoveCommand = new RelayCommand(() => profile.PadMouseEnabled = false);
    }

    public ProfileViewModel Profile { get; }

    public override IEnumerable<object?> LayoutKeys => new object?[] { "padmouse" };
}

/// <summary>"Commandes non remappées → recopiées" (pad → pad), always shown first in that mode.</summary>
public sealed class PassthroughRow : RowViewModel
{
    public PassthroughRow(ProfileViewModel profile)
    {
        Profile = profile;
        RemoveCommand = new RelayCommand(() => profile.PadToPadEnabled = false);
    }

    public ProfileViewModel Profile { get; }

    public override IEnumerable<object?> LayoutKeys => new object?[] { "passthrough" };
}

/// <summary>A single source → target mapping.</summary>
public sealed class BindingRow : RowViewModel
{
    public BindingRow(MappingViewModel mapping, IReadOnlyList<BindingOption> outputs,
        Action<BindingRow> capture, Action<BindingRow> remove)
    {
        Mapping = mapping;
        Outputs = outputs.Any(o => o.Value == mapping.Target)
            ? outputs
            : outputs.Prepend(new BindingOption(mapping.Target, BindingOptions.Label(mapping.Target))).ToList();
        CaptureCommand = new RelayCommand(() => capture(this));
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public MappingViewModel Mapping { get; }
    public IReadOnlyList<BindingOption> Outputs { get; }
    public ICommand CaptureCommand { get; }

    public override IEnumerable<object?> LayoutKeys => new object?[] { "binding", Mapping };
}

/// <summary>One background offered in the settings; a null image is the ribbons.</summary>
public sealed record Wallpaper(string? Image, string Label, bool IsSelected, System.Windows.Media.ImageSource? Thumbnail);
