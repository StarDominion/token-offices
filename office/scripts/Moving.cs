using System;
using Godot;

namespace AiOffice;

/// <summary>A part of a piece that is never still, like the fish in an aquarium. It rests while nobody can see it.</summary>
public partial class Moving : Node3D
{
    /// <summary>Puts everything where it belongs at a time in seconds.</summary>
    public Action<double>? Step;

    /// <summary>Starts anywhere, so that two of the same kind do not move alike.</summary>
    private double _time = GD.RandRange(0.0, 100.0);

    public override void _Ready() => Step?.Invoke(_time);

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        _time += delta;
        Step?.Invoke(_time);
    }
}
