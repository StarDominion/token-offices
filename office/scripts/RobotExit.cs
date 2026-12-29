using System;
using System.Collections.Generic;
using Godot;

namespace AiOffice;

/// <summary>How a robot leaves for good: out of the door, or into the shredder when its agent was closed.</summary>
public partial class Robot
{
    // When each part of the jump begins, in seconds.
    private const float Crouches = 0.9f, Jumps = 1.25f, Lands = 1.95f, Ends = 5.2f;

    /// <summary>On its way out. Its agent is gone already.</summary>
    public bool Leaving => _leaving;
    /// <summary>The shredder it is on its way to, or in.</summary>
    public Furniture? Fate { get; private set; }
    /// <summary>It has reached the shredder, and there is no way back.</summary>
    public bool Leaping => _leap >= 0;
    /// <summary>It is between the teeth.</summary>
    public bool Shredding => _leap >= Lands;
    /// <summary>It stands in line, because someone else goes first.</summary>
    public bool Queuing { get; private set; }
    /// <summary>The highest point of the robot that is left, above the floor under the shredder.</summary>
    public float Top => Position.Y - (Fate?.Position.Y ?? 0) + 1.02f * _body.Scale.Y;

    private Color _color;
    private bool _leaving, _gone;
    private float _leap = -1;
    private Vector3 _leapFrom;

    /// <summary>
    /// Walks along the given route and out of the office, or to a shredder and into it. Raises
    /// <see cref="Left"/> when nothing is left to see. Can be called again to send it another way.
    /// </summary>
    public void Leave(List<Vector3> points, Furniture? shredder = null)
    {
        Fate?.Shredder?.Line.Remove(this);
        Walk(points);
        Desk = null;
        Fate = shredder;
        _leaving = true;
        _hurry = Queuing = false;
        Unseen = false;
        _sign.Visible = false;
        if (_path.Count == 0) Arrive();
    }

    /// <summary>At the end of the way out.</summary>
    private void Arrive()
    {
        if (Fate == null)
        {
            Vanish();
            return;
        }
        (_leap, _leapFrom) = (0, Position);
    }

    private void Vanish()
    {
        if (_gone) return;
        _gone = true;
        Left?.Invoke();
    }

    /// <summary>One at a time: robots near the shredder keep their distance until it is their turn.</summary>
    private bool MustWait()
    {
        if (Fate?.Shredder is not { } machine) return false;
        var from = Position;
        var left = 0f;
        foreach (var p in _path)
        {
            left += from.DistanceTo(p + Hips);
            from = p + Hips;
        }
        if (left > 3) return false;
        if (!machine.Line.Contains(this)) machine.Line.Add(this);
        // Someone may also be carrying the shredder around.
        return left < MathF.Max(machine.Line.IndexOf(this) * 0.7f, Fate.Held ? 0.7f : 0);
    }

    /// <summary>Waves goodbye, jumps, and goes down between the teeth feet first.</summary>
    private void Leap(float delta)
    {
        if (_gone) return;
        if (Fate is not { Shredder: { } machine } || !IsInstanceValid(Fate) || Fate.IsQueuedForDeletion())
        {
            Vanish(); // sold in the middle of it
            return;
        }
        _leap += delta;
        var middle = Fate.GlobalPosition;
        var away = middle - _leapFrom;
        var yaw = Mathf.Atan2(-away.X, -away.Z);
        var teeth = middle + new Vector3(0, Shredder.Teeth, 0) + Hips;
        if (_leap < Jumps)
        {
            Rotation = new(0, Mathf.LerpAngle(Rotation.Y, yaw, Ease(9, delta)), 0);
            machine.SpinUp();
        }
        else if (_leap < Lands)
        {
            // Half a turn in the air, to face the office one last time.
            var t = (_leap - Jumps) / (Lands - Jumps);
            Position = _leapFrom.Lerp(teeth, t) + new Vector3(0, MathF.Sin(t * Mathf.Pi) * 0.75f, 0);
            Rotation = new(0, yaw + Mathf.Pi * Mathf.SmoothStep(0, 1, t), 0);
            machine.SpinUp();
        }
        else if (_leap < Ends)
        {
            // The teeth take it bite by bite, and what they have is squashed.
            var t = (_leap - Lands) / (Ends - Lands);
            const float bites = 5 * Mathf.Tau;
            var eaten = t - MathF.Sin(t * bites) / bites * 0.9f;
            var shake = new Vector3(Wave(67), Wave(83, 1) * 0.5f, Wave(59, 2)) * 0.02f;
            Position = teeth.Lerp(middle + new Vector3(0, 0.1f, 0), eaten) + shake;
            Rotation = new(Wave(31) * 0.05f, yaw + Mathf.Pi + Wave(7) * 0.22f, Wave(37, 1) * 0.07f);
            _body.Scale = new Vector3(1, Mathf.Lerp(1, 0.4f, eaten), 1);
            _glow.AlbedoColor = _glow.Emission = Wave(45) > 0 ? ColorOf("exited") : Colors.White;
            machine.Chew(_color);
        }
        else
        {
            machine.Bang();
            machine.Line.Remove(this);
            Vanish();
        }
    }

    private void LeapPose(ref Pose p)
    {
        if (_leap < Crouches)
        {
            p.Right = new(2.8f, 0, 0.35f + Wave(11) * 0.35f);
            p.Head = new(0.1f, 0, Wave(5.5f) * 0.12f);
        }
        else if (_leap < Jumps)
        {
            p.Arms(-0.9f, -0.9f, 0.15f);
            p.Lean.X = -0.45f;
            p.Shift.Y = -0.03f;
            p.Head.X = 0.3f;
        }
        else if (_leap < Lands)
        {
            p.Arms(2.9f, 2.9f, 0.3f);
            p.Legs(0.9f, -0.3f);
            p.Eyes = 1.3f;
        }
        else
        {
            // Arms up, waving about as long as they stick out.
            p.Arms(2.95f + Wave(19) * 0.25f, 2.95f + Wave(23, 1) * 0.25f, 0.2f + Wave(17) * 0.12f);
            p.Head = new(0.2f + Wave(29) * 0.12f, Wave(21) * 0.3f, Wave(25, 2) * 0.15f);
            p.Eyes = 1.45f;
        }
    }

    /// <summary>In line, and not at ease: looks past the others and taps a foot.</summary>
    private void QueuePose(ref Pose p)
    {
        p.Arms(0.15f, 0.15f, 0.05f);
        p.Legs(0, MathF.Max(0, Wave(11)) * 0.18f);
        p.Lean.Z = Wave(1.1f) * 0.14f;
        p.Head = new(0, Wave(1.7f) * 0.5f, Wave(1.1f) * 0.15f);
    }
}
