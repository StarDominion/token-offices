using System;
using Godot;

namespace AiOffice;

/// <summary>A robot that has no desk stands around with a laptop on one arm, and is angry about it.</summary>
public partial class Robot
{
    private static readonly Color Anger = new("ff8372");
    /// <summary>Question marks are kept for robots that need the user.</summary>
    private static readonly string[] Grumbles = ["I need a desk!", "My arm hurts!", "Grrr!", "So unprofessional!", "Not even a chair!"];

    public static readonly Vector2 LaptopScreenSize = new(0.4f, 0.4f * TerminalView.DefaultRows * TerminalView.Cell.Y / (TerminalView.DefaultCols * TerminalView.Cell.X));

    private Node3D? _laptop;
    private MeshInstance3D? _laptopScreen;
    private readonly Node3D[] _brows = new Node3D[2];
    private readonly CpuParticles3D[] _steam = new CpuParticles3D[2];
    private TerminalView? _console;

    public bool NoDesk => Desk == null && !_leaving;

    /// <summary>The console of what this robot is working on, for the laptop.</summary>
    public void ShowConsole(TerminalView? view)
    {
        if (view == _console) return;
        _console = view;
        if (_laptopScreen != null) _laptopScreen.MaterialOverride = Furniture.ConsoleOf(view);
    }

    public MeshInstance3D LaptopScreen
    {
        get
        {
            GetLaptop();
            return _laptopScreen!;
        }
    }

    /// <summary>Most robots never need any of this, so it is made when it is first used.</summary>
    private void GetLaptop()
    {
        if (_laptop != null) return;
        var (dark, metal) = (Catalog.Paint(new("1c1f27"), 0.4f), Catalog.Paint(new("aab1bd"), 0.35f, 0.5f));
        AddChild(_laptop = new Node3D());
        Catalog.Box(_laptop, new(0.43f, 0.014f, 0.27f), Vector3.Zero, metal);
        Catalog.Box(_laptop, new(0.38f, 0.004f, 0.13f), new(0, 0.008f, -0.03f), dark);
        Catalog.Box(_laptop, new(0.11f, 0.004f, 0.06f), new(0, 0.008f, 0.09f), Catalog.Paint(new("8f96a3"), 0.4f, 0.4f));
        var lid = new Node3D { Position = new(0, 0.007f, -0.13f), Rotation = new(-0.3f, 0, 0) };
        _laptop.AddChild(lid);
        var middle = 0.018f + LaptopScreenSize.Y / 2;
        Catalog.Box(lid, new(0.43f, LaptopScreenSize.Y + 0.03f, 0.01f), new(0, middle, 0), metal);
        Catalog.Box(lid, new(0.42f, LaptopScreenSize.Y + 0.02f, 0.002f), new(0, middle, 0.0055f), dark);
        _laptopScreen = Catalog.Shape(lid, new QuadMesh { Size = LaptopScreenSize }, new(0, middle, 0.008f), Furniture.ConsoleOf(_console));

        var red = new StandardMaterial3D { AlbedoColor = new("ff5a47"), EmissionEnabled = true, Emission = new("ff5a47"), EmissionEnergyMultiplier = 1.2f };
        for (var i = 0; i < 2; i++)
        {
            var side = i == 0 ? -1f : 1f;
            // Low in the middle and high at the outside.
            _brows[i] = Catalog.Box(_head, new(0.1f, 0.022f, 0.02f), new(side * 0.075f, 0.072f, -0.185f), red);
            _brows[i].Rotation = new(0, 0, side * 0.45f);
            _steam[i] = new CpuParticles3D
            {
                Position = new(side * 0.3f, 0.03f, 0), Emitting = false, Amount = 10, Lifetime = 0.7, LocalCoords = false,
                Mesh = new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 8, Rings = 4 },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new(1, 1, 1, 0.55f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
                Direction = new(side, 0.5f, 0), Spread = 14, InitialVelocityMin = 0.5f, InitialVelocityMax = 0.9f, Gravity = new(0, 0.5f, 0),
                ScaleAmountMin = 0.7f, ScaleAmountMax = 1.6f,
            };
            _head.AddChild(_steam[i]);
        }
    }

    /// <summary>Now and then the laptop starts to slide, and a knee and the other hand have to save it.</summary>
    private bool Slipping => !Attended && !Walking && _state != "attention" && _time % 7 < 1.5;

    /// <summary>What a robot without a desk does while it stands, apart from the arm with the laptop.</summary>
    private void Fume(ref Pose p)
    {
        p.Legs(0, 0, 0.08f);
        p.Eyes = 0.65f;
        switch (_state)
        {
            case "attention":
                p.Right = new(2.8f, 0, 0.4f + Wave(10) * 0.35f);
                p.Shift.Y = MathF.Abs(Wave(5)) * 0.12f;
                p.Head = new(0.1f, 0, Wave(5) * 0.15f);
                p.Eyes = 1.1f;
                return;
            case "exited":
                p.Right = new(0.1f, 0, 0.05f);
                p.Head = new(-0.5f, 0, 0);
                p.Eyes = 0.3f;
                return;
            case "working" or "starting" when !_thinks:
                // Pecks at the keys with one fist, bent over the little screen.
                p.Right = new(1.6f + MathF.Max(0, Wave(15)) * 0.35f, 0, -0.33f + Wave(3.1f) * 0.08f);
                p.Lean = new(-0.06f, 0, Wave(1.3f) * 0.04f);
                p.Head = new(-0.32f, Wave(7) * 0.05f, Wave(1.3f) * 0.08f);
                break;
            default:
                // Fist on the hip, tapping a foot, shaking its head at the state of this place.
                p.Right = new(-0.25f, 0, 0.75f);
                p.RightLeg = new(MathF.Max(0, Wave(11)) * 0.2f, 0, 0.12f);
                p.Head = new(-0.05f, Wave(0.7f) * 0.5f + (_time % 5 < 1.2 ? Wave(12) * 0.25f : 0), 0.05f);
                break;
        }
        if (!Slipping) return;
        p.LeftLeg = new(1.25f, 0, 0.1f);
        p.RightLeg = new(0, 0, 0.05f);
        p.Right = new(1.4f, 0, -0.3f);
        p.Lean = new(-0.12f, 0, Wave(9) * 0.1f);
        p.Shift.Y = MathF.Abs(Wave(12)) * 0.04f;
        p.Head = new(-0.35f, Wave(16) * 0.12f, 0);
        p.Eyes = 1.25f;
    }

    /// <summary>The left arm is always under the laptop.</summary>
    private void CarryLaptop(ref Pose p) => p.Left = new(1.25f, 0, 0.45f);

    private void HoldLaptop(float delta)
    {
        if (NoDesk) GetLaptop();
        if (_laptop == null) return;
        _laptop.Visible = NoDesk;
        foreach (var brow in _brows) brow.Visible = NoDesk;
        foreach (var jet in _steam) jet.Emitting = NoDesk && !Unseen && !Walking && _time % 3.5 < 1.1;
        if (!NoDesk) return;
        // It rests on the fist, except while the user reads what is on it.
        var (at, tilt) = Attended
            ? (new Vector3(0, 0.36f, -0.4f), Vector3.Zero)
            : (ToLocal(Fist(0)) + new Vector3(0.05f, 0.069f, -0.02f), new Vector3(Wave(2.3f) * 0.04f, 0.06f, Slipping ? Wave(9) * 0.3f : Wave(1.9f) * 0.05f));
        var ease = Ease(18, delta);
        _laptop.Position = _laptop.Position.Lerp(at, ease);
        _laptop.Rotation = _laptop.Rotation.Lerp(tilt, ease);
    }

    // ---- money -----------------------------------------------------------------------------------

    /// <summary>Tokens that this robot just earned, with what they would be if it did one thing at a time.</summary>
    public void Earn(long written, long kept) => Rise($"+{Money.Text(kept)}{(kept < written ? $" of {Money.Text(written)}" : "")}", Hud.Gold);

    /// <summary>A few words float up over its head.</summary>
    public void Rise(string text, Color color)
    {
        if (Unseen || !Visible) return;
        var label = new Label3D
        {
            Text = text, Position = new(0, 1.5f, 0), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 64, PixelSize = 0.0036f, OutlineSize = 16, Modulate = color, OutlineModulate = new(0.05f, 0.06f, 0.09f, 0.9f),
            NoDepthTest = true, RenderPriority = 4, OutlineRenderPriority = 3,
        };
        AddChild(label);
        var rise = label.CreateTween().SetParallel();
        rise.TweenProperty(label, "position:y", 2.4f, 1.8).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        rise.TweenProperty(label, "modulate:a", 0.0, 0.6).SetDelay(1.2);
        rise.TweenProperty(label, "outline_modulate:a", 0.0, 0.6).SetDelay(1.2);
        rise.Chain().TweenCallback(Callable.From(label.QueueFree));
    }

    // ---- rank ------------------------------------------------------------------------------------

    private static readonly Color[] Crowns = [Hud.Gold, new("c07a45"), new("cfd6e0"), new("ffc93c"), new("4fd69a"), new("5aa8ff"), new("ff5d7a")];

    private Node3D? _crown;
    private int _prestige;

    /// <summary>Bronze, silver, gold and three kinds of jewel.</summary>
    public static Color CrownColor(int prestige) => Crowns[Math.Min(prestige, Crowns.Length - 1)];

    /// <summary>Writes the rank under the name. With prestige comes a crown, in another colour every time.</summary>
    public void ShowRank(string rank, int prestige)
    {
        _rank.Text = rank;
        if (prestige == _prestige) return;
        _prestige = prestige;
        _crown?.QueueFree();
        _crown = null;
        if (prestige == 0) return;
        var metal = Catalog.Paint(CrownColor(prestige), 0.25f, 0.4f);
        // Around the foot of the antenna.
        _head.AddChild(_crown = new Node3D { Position = new(0, 0.165f, 0) });
        Catalog.Cylinder(_crown, 0.115f, 0.05f, Vector3.Zero, metal, 0.125f);
        for (var i = 0; i < 6; i++)
        {
            var at = new Vector3(0, 0.05f, 0.112f).Rotated(Vector3.Up, Mathf.Tau * i / 6);
            Catalog.Cylinder(_crown, 0.026f, 0.055f, at, metal, 0.004f);
            Catalog.Sphere(_crown, 0.011f, at + new Vector3(0, 0.03f, 0), metal);
        }
    }
}
