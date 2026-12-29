using System;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>What a robot can be up to while it has no work.</summary>
public enum Act
{
    None,
    // At the desk.
    LookAround, Stretch, Drum, Groove, LeanBack, Scratch, Swivel, Yawn, NodOff, Sleep,
    // Elsewhere, see Errands.
    Drink, Ponder, Read, Inspect, Water, Gaze, Lounge, Nap, Visit, Dance, JumpingJacks, PushUps, Bored, Play, Admire,
}

/// <summary>How a robot moves and what it does with its free time.</summary>
public partial class Robot
{
    private static readonly Act[] DeskActs = [Act.LookAround, Act.Stretch, Act.Drum, Act.Groove, Act.LeanBack, Act.Scratch, Act.Swivel];

    /// <summary>What a robot thinks while doing something. Question marks are kept for robots that need the user.</summary>
    private static string[] ThoughtsOf(Act act) => act switch
    {
        Act.Groove or Act.Dance => ["la la la", "beep boop"],
        Act.Yawn or Act.NodOff => ["so sleepy…", "just five minutes…"],
        Act.Drink => ["ahh, oil", "one more cup"],
        Act.Ponder => ["hmm…", "carry the one…"],
        Act.Read => ["interesting…", "the manual!"],
        Act.Inspect => ["it needs a thump"],
        Act.Water => ["grow, little one"],
        Act.Gaze => ["one day…", "so many robots out there"],
        Act.Lounge => ["lovely"],
        Act.Play => ["high score!", "one more try", "pew pew"],
        Act.Admire => ["pretty…", "so calming"],
        Act.Visit => ["psst…", "guess what", "nice code"],
        Act.JumpingJacks or Act.PushUps => ["one, two…", "feel the servos"],
        Act.Bored => ["give me work!", "I'm bored…", "I could build something"],
        _ => [""],
    };

    private static float SecondsOf(Act act) => act switch
    {
        Act.Stretch or Act.Yawn => 3,
        Act.NodOff => 7,
        Act.Sleep or Act.Nap => Between(30, 75),
        Act.Lounge or Act.Read or Act.Play => Between(10, 18),
        _ => Between(5, 9),
    };

    /// <summary>Finds something to do away from the desk, or null. The argument is true for a tired robot.</summary>
    public Func<bool, Errand?>? FindErrand;
    /// <summary>Asked for when the robot should walk back to its desk.</summary>
    public Action? HeadBack;

    public Act Doing { get; private set; }
    /// <summary>What the robot is away from its desk for, also while it is on its way there.</summary>
    public Errand? Errand { get; private set; }
    public bool Asleep => Doing is Act.NodOff or Act.Sleep or Act.Nap;

    /// <summary>The user is at this robot's desk, so it stays there.</summary>
    public bool Attended
    {
        get => _attended;
        set
        {
            _attended = value;
            if (value) Rouse();
        }
    }

    private bool _attended;
    private float _actLeft, _awake, _atDesk;
    private float _stamina = Between(60, 150);
    private float _startled;
    private bool _hurry;

    private static float Between(float a, float b) => (float)GD.RandRange(a, b);

    // ---- free time -------------------------------------------------------------------------------

    public void Begin(Act act)
    {
        Doing = act;
        _actLeft = SecondsOf(act);
        var thoughts = ThoughtsOf(act);
        _thought.Text = thoughts[GD.RandRange(0, thoughts.Length - 1)];
    }

    public void SetOut(Errand errand)
    {
        Walk(errand.Route);
        Errand = errand;
        _gait = (Gait)GD.RandRange(0, 3);
    }

    /// <summary>Ends whatever the robot does for itself and gets it back to its desk quickly.</summary>
    private void Rouse()
    {
        if (Asleep) _startled = 0.7f;
        Begin(Act.None);
        if (Errand == null || _leaving) return;
        _hurry = true;
        HeadBack?.Invoke();
    }

    private void Live(float delta)
    {
        if (Seated) _atDesk += delta;
        _actLeft -= delta;
        if (_actLeft > 0 || Attended) return;
        var tired = _awake > _stamina;
        if (Doing is Act.Sleep or Act.Nap)
        {
            (_awake, _stamina) = (0, Between(60, 150));
            Begin(Act.Stretch);
        }
        else if (Errand != null)
        {
            if (GD.Randf() < 0.5f && FindErrand?.Invoke(tired) is { } next) SetOut(next);
            else HeadBack?.Invoke();
        }
        else if (Doing == Act.Yawn && tired) Begin(Act.NodOff);
        else if (Doing == Act.NodOff) Begin(Act.Sleep);
        else if (_atDesk > 12 && GD.Randf() < 0.45f && FindErrand?.Invoke(tired) is { } errand) SetOut(errand);
        else if (tired) Begin(Act.Yawn);
        else Begin(DeskActs.Where(a => a != Doing).ElementAt(GD.RandRange(0, DeskActs.Length - 2)));
    }

    /// <summary>Slides into place at the end of the walk, for example from the floor onto the sofa.</summary>
    private void Settle(Errand errand, float delta)
    {
        var ease = Ease(8, delta);
        Position = Position.Lerp(errand.At + (errand.SeatHeight > 0 ? new(0, errand.SeatHeight, 0) : Hips), ease);
        Rotation = new(0, Mathf.LerpAngle(Rotation.Y, errand.Yaw, ease), 0);
    }

    // ---- poses -----------------------------------------------------------------------------------

    /// <summary>
    /// Arms and legs hang down at zero; a larger X swings them forward and up. Spread moves arms outwards.
    /// Lean and Head tip forward with a negative X. Shift and Turn move the whole body.
    /// </summary>
    private struct Pose
    {
        public Vector3 Left, Right, LeftLeg, RightLeg, Head, Lean, Shift, Turn;
        public float Eyes;

        public void Arms(float left, float right, float spread)
        {
            Left = new(left, 0, -spread);
            Right = new(right, 0, spread);
        }

        public void Legs(float left, float right, float spread = 0)
        {
            LeftLeg = new(left, 0, -spread);
            RightLeg = new(right, 0, spread);
        }

        public static Pose Mix(in Pose a, in Pose b, float t) => new()
        {
            Left = a.Left.Lerp(b.Left, t), Right = a.Right.Lerp(b.Right, t),
            LeftLeg = a.LeftLeg.Lerp(b.LeftLeg, t), RightLeg = a.RightLeg.Lerp(b.RightLeg, t),
            Head = a.Head.Lerp(b.Head, t), Lean = a.Lean.Lerp(b.Lean, t), Shift = a.Shift.Lerp(b.Shift, t), Turn = a.Turn.Lerp(b.Turn, t),
            Eyes = b.Eyes,
        };
    }

    private enum Gait { Stroll, Skip, Sulk, Sneak }

    private Pose _pose = new() { Eyes = 1 };
    private Gait _gait;
    private float _step;

    /// <summary>The same share of the way per second at any frame rate.</summary>
    private static float Ease(float rate, float delta) => 1 - MathF.Exp(-rate * delta);

    private float Wave(float speed, float phase = 0) => (float)Math.Sin(_time * speed + phase);

    /// <summary>
    /// Where the body goes so that, leaning by <see cref="DeskLean"/>, the fists land on the keyboard.
    /// </summary>
    private static readonly Vector3 DeskReach = new(0, 0.014f, -0.035f);
    private const float DeskLean = -0.45f;

    /// <summary>Where the left (0) or right (1) fist is in the room.</summary>
    public Vector3 Fist(int side) => _arms[side].GlobalTransform * new Vector3(0, -0.39f, 0);

    private void Animate(float delta)
    {
        var p = new Pose { Eyes = 1 };
        p.Arms(0.55f, 0.55f, 0.12f);
        if (Seated || Errand?.SeatHeight > 0 && !Walking) p.Legs(1.35f, 1.35f);
        var quick = 9f;
        var (mug, book) = (false, false);
        var tip = 0f;

        if (_startled > 0)
        {
            p.Arms(2.6f, 2.6f, 0.7f);
            p.Head = new(0.25f, Wave(40) * 0.15f, 0);
            p.Shift.Y = MathF.Sin(MathF.Min(1, _startled / 0.7f) * Mathf.Pi) * 0.22f;
            p.Eyes = 1.4f;
            quick = 25;
        }
        else if (Leaping)
        {
            LeapPose(ref p);
            quick = 18;
        }
        else if (Queuing) QueuePose(ref p);
        else if (Walking) WalkPose(ref p);
        else if (NoDesk)
        {
            Fume(ref p);
            quick = 16;
        }
        else switch (_state)
        {
            case "working" when Musing:
                Muse(ref p, delta);
                break;
            case "working" when Seated:
                Bash(ref p, delta);
                quick = 40;
                break;
            case "working" or "starting":
                p.Arms(1.25f, 1.25f, -0.1f);
                p.Head = new(-0.06f + Wave(1.7f) * 0.04f, Wave(0.9f) * 0.12f, 0);
                break;
            case "attention":
                // Up on the chair, jumping and waving both arms.
                if (Seated) p.Shift.Y = 0.47f;
                p.Legs(0, 0, 0.12f);
                p.Shift.Y += MathF.Abs(Wave(5)) * 0.12f;
                p.Arms(2.8f, 2.8f, 0.4f + Wave(10) * 0.35f);
                p.Head = new(0.1f, 0, Wave(5) * 0.15f);
                p.Eyes = 1.25f;
                break;
            case "done":
                p.Arms(2.8f, 2.8f, 0.35f + Wave(8) * 0.12f);
                p.Shift.Y = MathF.Abs(Wave(6)) * 0.05f;
                break;
            case "exited":
                p.Arms(0.1f, 0.1f, 0.05f);
                p.Head = new(-0.5f, 0, 0);
                p.Eyes = 0.3f;
                break;
            default:
                IdlePose(ref p, ref mug, ref book, ref tip);
                break;
        }

        if (NoDesk) CarryLaptop(ref p);
        // After a few turns on the chair, take the short way back.
        if (!Musing || _musing != Musings.Spin) _spin = _pose.Turn.Y = Mathf.Wrap(_pose.Turn.Y, -Mathf.Pi, Mathf.Pi);
        if (_time % 4.3 < 0.13) p.Eyes = MathF.Min(p.Eyes, 0.12f);
        Apply(Pose.Mix(_pose, p, Ease(quick, delta)), Mathf.Lerp(_pose.Eyes, p.Eyes, Ease(25, delta)));

        // Things in the hands stay upright whatever the arm does.
        (_mug.Visible, _book.Visible) = (mug, book);
        _mug.Rotation = new(tip - _pose.Right.X - _pose.Lean.X, 0, 0);
        _book.Rotation = new(0.9f - _pose.Left.X - _pose.Lean.X, 0, 0);
        HoldLaptop(delta);
        ShowSigns();
        Rattle(delta);
    }

    private void Apply(Pose pose, float eyes)
    {
        pose.Eyes = eyes;
        _pose = pose;
        (_arms[0].Rotation, _arms[1].Rotation) = (pose.Left, pose.Right);
        (_legs[0].Rotation, _legs[1].Rotation) = (pose.LeftLeg, pose.RightLeg);
        (_head.Rotation, _torso.Rotation) = (pose.Head, pose.Lean);
        (_body.Position, _body.Rotation) = (pose.Shift, pose.Turn);
        foreach (var eye in _eyes) eye.Scale = new(1, eyes, 1);
        // A high back must not turn in front of the console while the user is looking at it.
        if (Seated && Desk?.Chair is { } chair) chair.Rotation = Unseen ? Vector3.Zero : pose.Turn;
    }

    private void WalkPose(ref Pose p)
    {
        var swing = MathF.Sin(_step) * 0.6f;
        var bounce = MathF.Abs(MathF.Cos(_step));
        p.Legs(swing, -swing);
        p.Arms(-swing, swing, 0.12f);
        p.Shift.Y = bounce * 0.03f;
        if (_state == "attention")
        {
            p.Arms(2.8f, 2.8f, 0.4f + Wave(10) * 0.35f);
            p.Eyes = 1.25f;
        }
        else if (_hurry)
        {
            p.Lean.X = -0.25f;
            p.Arms(-swing * 1.8f, swing * 1.8f, 0.15f);
        }
        else if (Strolling) switch (_gait)
        {
            case Gait.Skip:
                p.Shift.Y = bounce * 0.12f;
                p.Arms(-swing * 1.6f, swing * 1.6f, 0.25f);
                p.Head.Z = MathF.Sin(_step) * 0.15f;
                break;
            case Gait.Sulk:
                p.Lean.X = -0.2f;
                p.Head = new(-0.4f, MathF.Sin(_step * 0.5f) * 0.15f, 0);
                p.Arms(0.2f, 0.2f, 0.03f);
                p.Eyes = 0.45f;
                break;
            case Gait.Sneak:
                p.Lean.X = -0.3f;
                p.Arms(1.3f + swing * 0.3f, 1.3f - swing * 0.3f, 0.05f);
                p.Head = new(0.2f, Wave(2.5f) * 0.6f, 0);
                break;
            default:
                p.Head.Y = Wave(1.1f) * 0.4f;
                break;
        }
    }

    private void IdlePose(ref Pose p, ref bool mug, ref bool book, ref float tip)
    {
        p.Eyes = 0.8f;
        switch (Doing)
        {
            case Act.LookAround:
                p.Head = new(Wave(0.9f) * 0.15f, Wave(1.3f) * 0.8f, 0);
                p.Eyes = 1;
                break;
            case Act.Stretch:
                p.Arms(2.95f, 2.95f, 0.15f + Wave(3) * 0.1f);
                p.Lean = new(0.12f, 0, Wave(2) * 0.18f);
                p.Head.X = 0.25f;
                p.Eyes = 0.2f;
                break;
            case Act.Drum:
                p.Arms(1.4f + MathF.Max(0, Wave(14)) * 0.25f, 1.4f + MathF.Max(0, Wave(14, 2)) * 0.25f, 0);
                p.Head = new(-0.1f, Wave(0.8f) * 0.4f, 0.12f);
                break;
            case Act.Groove:
                p.Arms(1.4f + Wave(7) * 0.5f, 1.4f - Wave(7) * 0.5f, 0.1f);
                p.Lean.Z = Wave(3.5f) * 0.15f;
                p.Head = new(Wave(7) * 0.15f, 0, Wave(3.5f) * 0.25f);
                p.Eyes = 0.25f;
                break;
            case Act.LeanBack:
                p.Turn.X = 0.22f;
                p.Arms(3.3f, 3.3f, 0.45f);
                p.Head = new(0.2f, Wave(0.5f) * 0.3f, 0);
                p.Eyes = 0.5f;
                break;
            case Act.Scratch:
                p.Right = new(2.75f + Wave(16) * 0.12f, 0, -0.1f);
                p.Head = new(0.05f, 0.25f, -0.25f);
                break;
            case Act.Swivel:
                p.Turn.Y = Wave(2.2f) * 0.5f;
                p.Head.Y = Wave(2.2f, -0.6f) * 0.3f;
                break;
            case Act.Yawn:
                p.Right = new(2.2f, 0, -0.5f);
                p.Left = new(2.9f, 0, -0.35f);
                p.Lean.X = 0.12f;
                p.Head.X = 0.4f;
                p.Eyes = 0.12f;
                break;
            case Act.NodOff:
                // The head sinks lower and lower, then jerks up again.
                var sink = (float)(_time % 2.4 / 2.4);
                p.Lean.X = -0.3f * sink;
                p.Head = new(sink < 0.88f ? -0.75f * sink : 0.15f, 0, 0.15f * sink);
                p.Arms(0.4f, 0.4f, 0.05f);
                p.Eyes = sink < 0.88f ? 0.45f * (1 - sink) : 1.1f;
                break;
            case Act.Sleep:
                // Face down on the keyboard with dangling arms.
                p.Shift = DeskReach;
                p.Lean.X = -0.85f + Wave(1.3f) * 0.03f;
                p.Arms(0.85f, 0.85f, 0.05f);
                p.Head = new(0.1f, 0, 0.3f);
                p.Eyes = 0.06f;
                break;
            case Act.Nap:
                p.Lean.X = 0.3f + Wave(1.3f) * 0.03f;
                p.Arms(0.3f, 0.3f, 0.45f);
                p.Head = new(0.25f, 0, 0.45f);
                p.Eyes = 0.06f;
                break;
            case Act.Lounge:
                p.Lean.X = 0.25f;
                p.Arms(3.3f, 3.3f, 0.45f);
                p.Legs(1.45f + Wave(3) * 0.12f, 1.35f);
                p.Head.Y = Wave(0.6f) * 0.4f;
                break;
            case Act.Drink:
                var sip = Mathf.SmoothStep(-0.2f, 0.5f, Wave(1.8f));
                p.Right = new(Mathf.Lerp(1.3f, 2.15f, sip), 0, -0.45f * sip);
                p.Head.X = 0.2f * sip;
                (mug, tip) = (true, 0.6f * sip);
                break;
            case Act.Ponder:
                // Writes for a while, then steps back in thought.
                var writes = Wave(1.1f) > -0.2f;
                p.Right = writes ? new(1.9f + Wave(9) * 0.12f, 0, Wave(5) * 0.25f) : new(2.3f, 0, -0.55f);
                p.Head = writes ? new(0.1f, 0, 0) : new(0.15f, 0, 0.25f);
                break;
            case Act.Read:
                p.Left = new(1.2f, 0, 0.3f);
                p.Right = new(1.2f + (_time % 4 < 0.4 ? 0.4f : 0), 0, -0.3f);
                p.Head = new(-0.35f, Wave(1.6f) * 0.12f, 0);
                book = true;
                break;
            case Act.Inspect:
                // Listens, then gives it a good thump.
                var thump = (float)(_time % 1.8 / 1.8);
                p.Lean.X = -0.15f;
                p.Head = new(0, 0.35f, 0.2f);
                p.Right = new(thump < 0.7f ? 2.4f : 1.5f, 0, 0);
                if (thump is > 0.72f and < 0.85f) p.Shift.Z = -0.04f;
                break;
            case Act.Water:
                p.Lean.X = -0.2f;
                p.Right = new(1.6f, 0, -0.2f);
                p.Head = new(-0.25f, Wave(1) * 0.15f, 0.1f);
                (mug, tip) = (true, -1.1f + Wave(3) * 0.2f);
                break;
            case Act.Play:
                // One fist on the stick, the other hammers the buttons.
                p.Left = new(1.35f + MathF.Max(0, Wave(17)) * 0.2f, 0, 0.1f);
                p.Right = new(1.4f, 0, Wave(5) * 0.15f);
                p.Lean = new(-0.12f, 0, Wave(2.5f) * 0.1f);
                p.Head = new(0.1f, 0, Wave(2.5f) * 0.12f);
                p.Eyes = 1.15f;
                break;
            case Act.Gaze or Act.Admire:
                p.Arms(-0.4f, -0.4f, -0.2f);
                p.Head = new(0.05f, Wave(0.5f) * 0.4f, 0.06f);
                p.Shift.Y = MathF.Max(0, Wave(1.5f)) * 0.02f;
                break;
            case Act.Visit:
                p.Right = new(1.5f + Wave(4) * 0.5f, 0, 0.15f + Wave(2.7f) * 0.2f);
                p.Left = new(0.9f + Wave(3, 1) * 0.3f, 0, -0.15f);
                p.Head = new(-0.1f + Wave(5) * 0.1f, Wave(1.1f) * 0.25f, 0.1f);
                p.Eyes = 1;
                break;
            case Act.Dance:
                p.Shift = new(Wave(3.5f) * 0.1f, MathF.Abs(Wave(7)) * 0.07f, 0);
                p.Turn = new(0, Wave(1.75f) * 1.2f, 0);
                p.Lean.Z = Wave(3.5f) * 0.2f;
                p.Arms(1.9f + Wave(7) * 0.9f, 1.9f - Wave(7) * 0.9f, 0.3f);
                p.Legs(MathF.Max(0, Wave(3.5f)) * 0.5f, MathF.Max(0, -Wave(3.5f)) * 0.5f, 0.1f);
                p.Head.Z = -Wave(3.5f) * 0.25f;
                break;
            case Act.JumpingJacks:
                var open = 0.5f - 0.5f * Wave(8);
                p.Arms(0, 0, 0.15f + 2.6f * open);
                p.Legs(0, 0, 0.42f * open);
                p.Shift.Y = MathF.Abs(Wave(8, Mathf.Pi / 2)) * 0.1f - 0.04f * open;
                p.Eyes = 1;
                break;
            case Act.PushUps:
                PushUp(ref p, 0.5f + 0.5f * Wave(4));
                break;
            case Act.Bored:
                // Shrugs, then taps a foot with the arms hanging.
                var shrugs = Wave(1.6f) > 0.2f;
                p.Arms(shrugs ? 1.1f : 0.05f, shrugs ? 1.1f : 0.05f, shrugs ? 0.75f : 0.08f);
                p.Legs(0, MathF.Max(0, Wave(11)) * 0.18f);
                p.Head = new(shrugs ? 0.1f : -0.15f, Wave(0.8f) * 0.7f, shrugs ? 0.25f : 0);
                break;
            default:
                p.Head = new(Wave(0.5f) * 0.05f, Wave(0.35f) * 0.45f, 0);
                p.Eyes = 0.5f;
                break;
        }
    }

    /// <summary>Lies on the toes and fists. Up goes from 0, chest near the floor, to 1.</summary>
    private void PushUp(ref Pose p, float up)
    {
        const float legs = 0.45f, back = 0.36f, arm = 0.39f, rest = 0.05f;
        var slope = Mathf.Lerp(0.2f, 0.5f, up);
        var shoulder = rest + (legs + back) * MathF.Sin(slope);
        p.Turn.X = slope - Mathf.Pi / 2;
        p.Shift.Y = (rest + legs * MathF.Sin(slope) - 0.47f);
        var reach = MathF.Acos(Mathf.Clamp((shoulder - 0.06f) / arm, -1, 1));
        p.Arms(-p.Turn.X + reach, -p.Turn.X + reach, 0.1f);
        p.Legs(0, 0);
        p.Head.X = 0.5f;
        p.Eyes = 1;
    }

    // ---- thinking --------------------------------------------------------------------------------

    private enum Musings { Chin, Spin, Recline, Tap }

    private static readonly string[] Ideas = ["{ }", "1 + 1", "if…", "0101", "x = y", "a, b, c"];

    private Musings _musing;
    private float _musingLeft, _spin;
    private double _typesUntil;
    private bool _thinks;

    /// <summary>At the desk and deep in thought.</summary>
    public bool Musing => Seated && _state == "working" && _thinks && _time > _typesUntil && _startled <= 0;

    /// <summary>At a keyboard and using it, be it that of a laptop.</summary>
    public bool Typing => _state == "working" && _startled <= 0 && (Seated ? !Musing : NoDesk && !Walking && !_thinks);

    /// <summary>Thinks in one of several ways, changing from time to time.</summary>
    private void Muse(ref Pose p, float delta)
    {
        if ((_musingLeft -= delta) <= 0)
        {
            _musing = (Musings)(((int)_musing + GD.RandRange(1, 3)) % 4);
            _musingLeft = Between(5, 9);
        }
        switch (_musing)
        {
            case Musings.Spin:
                // Pushes off now and then, and rolls out in between.
                _spin += delta * (1.1f + 3 * MathF.Pow(0.5f + 0.5f * Wave(1.6f), 2));
                p.Turn.Y = _spin;
                ChinInHand(ref p);
                p.Head = new(0.15f, 0, 0.12f);
                p.Legs(1.45f, 1.45f, 0.1f);
                break;
            case Musings.Recline:
                // Tips the chair back and looks at the ceiling, hands behind the head.
                p.Turn.X = 0.24f + Wave(1.2f) * 0.04f;
                p.Arms(3.3f, 3.3f, 0.45f);
                p.Head = new(0.3f, Wave(0.7f) * 0.25f, 0);
                p.Legs(1.4f + MathF.Max(0, Wave(9)) * 0.08f, 1.3f);
                p.Eyes = 0.7f;
                break;
            case Musings.Tap:
                // Taps the side of its head, as if something were loose in there.
                p.Right = new(2.7f + MathF.Max(0, Wave(9)) * 0.2f, 0, 0.12f);
                p.Left = new(1.1f, 0, 0.35f);
                p.Head = new(0.08f, 0.2f, 0.22f + MathF.Max(0, Wave(9)) * 0.04f);
                p.Eyes = 0.6f;
                break;
            default:
                p.Lean = new(-0.12f, 0, Wave(0.8f) * 0.04f);
                ChinInHand(ref p);
                p.Head = new(-0.2f + Wave(0.9f) * 0.06f, Wave(0.6f) * 0.12f, -0.12f);
                p.Eyes = 0.6f;
                break;
        }
    }

    /// <summary>The right fist under the chin, the other arm across the chest.</summary>
    private void ChinInHand(ref Pose p)
    {
        p.Right = new(2.15f + Wave(1.7f) * 0.03f, 0, -0.48f);
        p.Left = new(1.2f, 0, 0.6f);
    }

    // ---- typing ----------------------------------------------------------------------------------

    private enum Fury { Mash, Slam, Glare }

    private Fury _fury;
    private float _furyLeft, _beat, _jolt;

    /// <summary>Fists rise slowly and come down hard. A beat runs from 0 to 1 and lands at Hit.</summary>
    private const float Hit = 0.72f;
    private static float Raised(float beat) => beat < 0.5f ? Mathf.SmoothStep(0, 0.5f, beat) : beat < Hit ? 1 - (beat - 0.5f) / (Hit - 0.5f) : 0;

    /// <summary>Types with both fists: a flurry of blows, some slams with both at once, or an angry look at the result.</summary>
    private void Bash(ref Pose p, float delta)
    {
        if ((_furyLeft -= delta) <= 0)
        {
            _fury = GD.Randf() switch { < 0.6f => Fury.Mash, < 0.88f => Fury.Slam, _ => _fury == Fury.Glare ? Fury.Mash : Fury.Glare };
            _furyLeft = _fury switch { Fury.Mash => Between(2, 4), Fury.Slam => Between(1.6f, 2.8f), _ => Between(0.6f, 1.1f) };
            _beat = 0;
        }
        p.Shift = DeskReach;
        if (_fury == Fury.Glare)
        {
            p.Lean.X = DeskLean;
            p.Arms(1.62f - DeskLean, 1.62f - DeskLean, -0.28f);
            p.Head = new(0.3f, Wave(22) * 0.12f, 0);
            p.Eyes = 0.45f;
            return;
        }
        var slam = _fury == Fury.Slam;
        var (before, now) = (_beat, _beat + delta / (slam ? 0.6f : 0.36f));
        _beat = now % 1;
        var (l, r) = (_beat, slam ? _beat : (_beat + 0.5f) % 1);
        // A blow lands whenever one of the beats passes Hit.
        if (MathF.Floor(now - Hit) > MathF.Floor(before - Hit)) _jolt = slam ? 1 : 0.55f;
        else if (!slam && MathF.Floor(now + 0.5f - Hit) > MathF.Floor(before + 0.5f - Hit)) _jolt = -0.55f;

        var (left, right) = (Raised(l), Raised(r));
        var top = slam ? 3.1f : 2.6f;
        p.Lean = new(DeskLean + (slam ? 0.4f * left : 0), 0, slam ? 0 : (right - left) * 0.12f);
        p.Arms(Mathf.Lerp(1.62f, top, left) - DeskLean, Mathf.Lerp(1.62f, top, right) - DeskLean, -0.28f);
        p.Head = new(0.25f - (slam ? 0.3f * (1 - left) : 0), (left - right) * 0.15f, Wave(9) * 0.06f);
        p.Eyes = 0.6f;
    }

    /// <summary>The keyboard jumps under the blows, and keys fly off.</summary>
    private void Rattle(float delta)
    {
        _keys.Emitting = Seated && Typing && _fury != Fury.Glare;
        _jolt = Mathf.Lerp(_jolt, 0, Ease(14, delta));
        if (!Seated || Desk?.Keyboard is not { } board) return;
        var on = Unseen ? 0 : _jolt;
        board.Position = new(0, MathF.Abs(on) * 0.03f, 0);
        board.Rotation = new(0, 0, on * 0.04f);
    }
}
