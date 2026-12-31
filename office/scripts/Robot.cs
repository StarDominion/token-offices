using System;
using System.Collections.Generic;
using Godot;

namespace AiOffice;

/// <summary>A robot's body. Walks to its desk, sits down, and shows what the robot is doing.</summary>
public partial class Robot : Node3D
{
    public const uint Layer = 2;
    private const float Speed = 2.4f;

    private static readonly Dictionary<string, Color> StateColors = new()
    {
        ["starting"] = new("9fb4d0"), ["working"] = new("6fe3f0"), ["idle"] = new("8fd19e"),
        ["attention"] = new("ffb84d"), ["done"] = new("8fe388"), ["exited"] = new("f07070"),
    };

    public static Color ColorOf(string state) => StateColors.GetValueOrDefault(state, Colors.White);

    /// <summary>The robot is out of the door, or shredded.</summary>
    public event Action? Left;

    public string Id { get; private set; } = "";
    public Furniture? Desk;
    public bool Seated { get; private set; }
    public bool Walking => _path.Count > 0;

    /// <summary>In no hurry: on the way to an errand or back from one.</summary>
    private bool Strolling { get; set; }

    /// <summary>The camera is where the robot's head is, so only what it holds is drawn.</summary>
    public bool Unseen
    {
        get => _unseen;
        set
        {
            _unseen = value;
            _body.Visible = _keys.Visible = !value;
            _sign.Visible = !value && !_leaving;
        }
    }

    /// <summary>Robots on storeys that are left out of the view cannot be clicked either.</summary>
    public void SetShown(bool on)
    {
        Visible = on;
        _solid.CollisionLayer = on ? Layer : 0;
    }

    private bool _unseen;
    private StaticBody3D _solid = null!;
    private readonly List<Vector3> _path = new();
    private string _state = "";
    private double _time = GD.Randf() * 10;
    private Node3D _body = null!, _torso = null!, _head = null!, _mug = null!, _book = null!;
    private readonly Node3D[] _arms = new Node3D[2], _legs = new Node3D[2];
    private readonly MeshInstance3D[] _eyes = new MeshInstance3D[2];
    private readonly Dictionary<RobotModel.Part, MeshInstance3D> _parts = new();
    /// <summary>What it looks like now.</summary>
    public RobotModel.Look? Look { get; private set; }
    private readonly StandardMaterial3D _glow = new() { EmissionEnabled = true, EmissionEnergyMultiplier = 1.3f };
    private Node3D _sign = null!;
    private Label3D _name = null!, _doing = null!, _rank = null!, _thought = null!, _alertMark = null!;
    private Node3D _alert = null!;
    private readonly Label3D[] _snores = new Label3D[3];
    private CpuParticles3D _keys = null!;
    private Node3D _cloud = null!;
    private readonly Node3D[] _dots = new Node3D[3];
    private Label3D _idea = null!;

    public static Robot Create(string id, Color color)
    {
        var r = new Robot { Id = id, _color = color };
        r.Build(color);
        r.SetState("idle");
        return r;
    }

    private MeshInstance3D AddPart(Node3D joint, RobotModel.Part part)
    {
        var node = _parts[part] = new MeshInstance3D();
        joint.AddChild(node);
        return node;
    }

    /// <summary>Changes what the robot looks like. Its own colour stays, and so does whatever it is doing.</summary>
    public void Wear(RobotModel.Look look)
    {
        if (look == Look) return;
        var first = Look == null;
        Look = look;
        var materials = look.Materials(Catalog.Paint(_color, 0.35f, 0.1f), _glow);
        foreach (var (part, node) in _parts) look.Dress(node, part, materials);
        if (first || !IsInsideTree()) return;
        _body.Scale = Vector3.One * 0.8f;
        CreateTween().TweenProperty(_body, "scale", Vector3.One, 0.35).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
    }

    private void Build(Color color)
    {
        var paint = Catalog.Paint(color, 0.35f, 0.1f);
        var shell = Catalog.Paint(new("eef1f6"), 0.35f);
        var root = new Node3D();
        AddChild(root);
        _body = root;

        // The origin is at the hips: sitting puts them on the chair, standing lifts them by the legs.
        _torso = new Node3D();
        root.AddChild(_torso);
        AddPart(_torso, RobotModel.Part.Torso);

        _head = new Node3D { Position = new(0, 0.68f, 0) };
        _torso.AddChild(_head);
        AddPart(_head, RobotModel.Part.Head);

        for (var i = 0; i < 2; i++)
        {
            var side = i == 0 ? -1f : 1f;
            _eyes[i] = AddPart(_head, i == 0 ? RobotModel.Part.LeftEye : RobotModel.Part.RightEye);

            _arms[i] = new Node3D { Position = new(side * 0.225f, 0.38f, 0) };
            _torso.AddChild(_arms[i]);
            AddPart(_arms[i], i == 0 ? RobotModel.Part.LeftArm : RobotModel.Part.RightArm);

            _legs[i] = new Node3D { Position = new(side * 0.09f, 0.02f, 0) };
            root.AddChild(_legs[i]);
            AddPart(_legs[i], i == 0 ? RobotModel.Part.LeftLeg : RobotModel.Part.RightLeg);
        }
        Wear(RobotModel.LookFor(""));

        _mug = new Node3D { Position = new(0, -0.41f, 0), Visible = false };
        _arms[1].AddChild(_mug);
        Catalog.Cylinder(_mug, 0.045f, 0.11f, new(0, 0.03f, -0.07f), paint);
        Catalog.Cylinder(_mug, 0.038f, 0.004f, new(0, 0.086f, -0.07f), Catalog.Paint(new("4a3020"), 0.3f));
        _book = new Node3D { Position = new(0, -0.41f, 0), Visible = false };
        _arms[0].AddChild(_book);
        for (var i = 0; i < 2; i++)
        {
            var page = new Node3D { Position = new(0.13f, 0.05f, 0), Rotation = new(0, 0, i == 0 ? -0.2f : 0.2f) };
            _book.AddChild(page);
            var x = i == 0 ? -0.085f : 0.085f;
            Catalog.Box(page, new(0.18f, 0.012f, 0.24f), new(x, 0, 0), paint);
            Catalog.Box(page, new(0.16f, 0.014f, 0.22f), new(x, 0.008f, 0), shell);
        }

        _keys = new CpuParticles3D
        {
            Position = new(0, 0.33f, -0.59f), Emitting = false, Amount = 8, Lifetime = 0.7, LocalCoords = false,
            Mesh = new BoxMesh { Size = new(0.022f, 0.012f, 0.022f) }, MaterialOverride = shell,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new(0.18f, 0, 0.04f),
            Direction = Vector3.Up, Spread = 40, InitialVelocityMin = 1, InitialVelocityMax = 2.4f, Gravity = new(0, -8, 0),
        };
        AddChild(_keys);

        _sign = new Node3D();
        AddChild(_sign);
        // Offsets in font units keep the lines apart at any distance.
        _name = Label(60, Colors.White, 106);
        _doing = Label(44, new("c3cbd9"), 50);
        _rank = Label(36, Hud.Gold, 4);
        _thought = Label(48, new("ffe9a8"), 168);
        for (var i = 0; i < _snores.Length; i++)
        {
            _snores[i] = Label(110, new("a9c8ff"), 0);
            _snores[i].Text = "Z";
            _snores[i].Reparent(this, false);
        }
        MakeAlert();
        MakeCloud();

        _solid = new StaticBody3D { CollisionLayer = Layer, CollisionMask = 0 };
        _solid.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(0.6f, 1.3f, 0.5f) }, Position = new(0, 0.3f, 0) });
        AddChild(_solid);
    }

    private Label3D Label(int fontSize, Color color, float lift)
    {
        var label = new Label3D
        {
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = fontSize, PixelSize = 0.0033f,
            OutlineSize = 16, Modulate = color, OutlineModulate = new(0.05f, 0.06f, 0.09f, 0.9f), Offset = new(0, lift),
            NoDepthTest = true, RenderPriority = 2, OutlineRenderPriority = 1, VisibilityRangeBegin = 2.6f,
        };
        _sign.AddChild(label);
        return label;
    }

    /// <summary>A big round badge with a question mark, readable from the other end of the office.</summary>
    private void MakeAlert()
    {
        _alert = new Node3D();
        _sign.AddChild(_alert);
        var amber = ColorOf("attention");
        var disc = new GradientTexture2D
        {
            Width = 128, Height = 128, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new(0.5f, 0.5f), FillTo = new(1, 0.5f),
            Gradient = new Gradient { Offsets = [0, 0.8f, 0.83f, 0.96f, 1], Colors = [amber, amber, Colors.White, Colors.White, new(1, 1, 1, 0)] },
        };
        Catalog.Shape(_alert, new QuadMesh { Size = new(0.62f, 0.62f) }, Vector3.Zero, new StandardMaterial3D
        {
            AlbedoTexture = disc, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, BillboardKeepScale = true, NoDepthTest = true, RenderPriority = 3, DisableFog = true,
        }).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        _alertMark = new Label3D
        {
            Text = "?", FontSize = 150, PixelSize = 0.0033f, OutlineSize = 22, Modulate = new("1c1408"), OutlineModulate = new("1c1408"),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, RenderPriority = 5, OutlineRenderPriority = 4,
        };
        _alert.AddChild(_alertMark);
    }

    /// <summary>A thought cloud. Its parts lie in one plane that is turned to the camera.</summary>
    private void MakeCloud()
    {
        _cloud = new Node3D { TopLevel = true, Visible = false };
        AddChild(_cloud);
        var round = new GradientTexture2D
        {
            Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new(0.5f, 0.5f), FillTo = new(1, 0.5f),
            Gradient = new Gradient { Offsets = [0, 0.92f, 1], Colors = [Colors.White, Colors.White, new(1, 1, 1, 0)] },
        };
        MeshInstance3D Disc(float x, float y, float size, Color color, int priority)
        {
            var disc = Catalog.Shape(_cloud, new QuadMesh { Size = new(size, size) }, new(x, y, 0), new StandardMaterial3D
            {
                AlbedoTexture = round, AlbedoColor = color, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true, RenderPriority = priority, DisableFog = true,
            });
            disc.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            return disc;
        }
        foreach (var (x, y, size) in new[] { (0f, 0f, 0.07f), (0.08f, 0.09f, 0.11f), (0.2f, 0.27f, 0.24f), (0.36f, 0.34f, 0.32f), (0.38f, 0.24f, 0.26f), (0.54f, 0.28f, 0.24f) })
            Disc(x, y, size, Colors.White, 1);
        for (var i = 0; i < 3; i++) _dots[i] = Disc(0.26f + i * 0.11f, 0.285f, 0.065f, new("3b4252"), 2);
        _idea = new Label3D
        {
            Position = new(0.37f, 0.285f, 0), FontSize = 48, PixelSize = 0.003f, OutlineSize = 0, Modulate = new("3b4252"),
            NoDepthTest = true, RenderPriority = 2,
        };
        _cloud.AddChild(_idea);
    }

    private void ShowCloud()
    {
        var camera = GetViewport().GetCamera3D();
        _cloud.Visible = Musing && Visible && !Unseen && camera != null;
        if (!_cloud.Visible) return;
        var basis = camera!.GlobalBasis.Orthonormalized();
        var scale = Mathf.Clamp(camera.GlobalPosition.DistanceTo(GlobalPosition) / 9, 1, 2.2f);
        _cloud.GlobalTransform = new(basis.Scaled(Vector3.One * scale), _head.GlobalPosition + (basis.X * 0.24f + basis.Y * 0.2f));
        // Dots for a while, then a scrap of what is going on in there.
        var turn = (int)(_time / 1.6);
        var idea = turn % 2 == 1;
        _idea.Visible = idea;
        _idea.Text = Ideas[turn / 2 % Ideas.Length];
        for (var i = 0; i < 3; i++)
        {
            _dots[i].Visible = !idea;
            _dots[i].Scale = Vector3.One * (0.75f + 0.4f * MathF.Max(0, Wave(6, -i * 0.9f)));
        }
    }

    private void ShowSigns()
    {
        ShowCloud();
        if (NoDesk) _thought.Text = Grumbles[(int)(_time / 3.5) % Grumbles.Length];
        _thought.Modulate = NoDesk ? Anger : new("ffe9a8");
        if (_alert.Visible)
        {
            // It grows with the distance to the camera, so that it stays obvious from far away.
            var away = GetViewport().GetCamera3D() is { } camera ? camera.GlobalPosition.DistanceTo(GlobalPosition) : 0;
            var scale = Mathf.Clamp(away / 9, 1, 4);
            _alert.Scale = Vector3.One * scale * (1 + 0.1f * Wave(5));
            _alert.Position = new(0, 0.5f + scale * (0.34f + MathF.Abs(Wave(3.5f)) * 0.12f), 0);
        }
        _thought.Visible = NoDesk ? !Walking && _time / 3.5 % 1 < 0.7 : _state == "idle" && Doing != Act.None && _startled <= 0;
        var snoring = !Unseen && _state == "idle" && Doing is Act.Sleep or Act.Nap && _startled <= 0;
        for (var i = 0; i < _snores.Length; i++)
        {
            var z = _snores[i];
            z.Visible = snoring;
            if (!snoring) continue;
            // Three letters rise one after the other, growing and fading.
            var t = (float)((_time * 0.4 + i / 3.0) % 1);
            var at = ToLocal(_head.GlobalPosition);
            z.Position = at + new Vector3(0.12f + MathF.Sin(t * 5) * 0.08f, 0.2f + t * 0.8f, 0);
            z.Scale = Vector3.One * (0.4f + 0.8f * t);
            var alpha = MathF.Min(1, 4 * (1 - t)) * MathF.Min(1, 6 * t);
            z.Modulate = z.Modulate with { A = alpha };
            z.OutlineModulate = z.OutlineModulate with { A = alpha };
        }
    }

    public void SetText(string name, string doing)
    {
        _name.Text = Shorten(name, 26);
        _doing.Text = Shorten(doing, 32);
    }

    private static string Shorten(string s, int n) => s.Length <= n ? s : s[..(n - 1)].TrimEnd() + "…";

    /// <summary>
    /// With <paramref name="asks"/> a robot that needs attention waits for an answer, otherwise something
    /// went wrong. With <paramref name="thinks"/> a working robot is thinking rather than using a tool.
    /// </summary>
    public void SetState(string state, bool asks = true, bool thinks = false)
    {
        _alertMark.Text = asks ? "?" : "!";
        // Many tools finish at once. The robot still gets to hit the keyboard for them.
        if (state == "working" && !thinks) _typesUntil = _time + 3;
        _thinks = thinks;
        if (state == _state) return;
        _state = state;
        if (state == "idle") Begin(Act.Stretch);
        else Rouse();
        _doing.Modulate = state == "attention" ? ColorOf(state) : new("c3cbd9");
        _glow.AlbedoColor = _glow.Emission = ColorOf(state);
        _alert.Visible = state == "attention";
    }

    // ---- moving about ----------------------------------------------------------------------------

    /// <summary>How high the hips are when the robot stands.</summary>
    private Vector3 Hips => new(0, 0.47f, 0);

    /// <summary>Where on the floor the robot is, or where it would get up from its seat.</summary>
    public Vector3 Floor => Seated && Desk != null ? Desk.Approach : Errand != null && !Walking ? Errand.Stand : Position - Hips;
    /// <summary>Where on the floor the robot is going, or is already.</summary>
    public Vector3 Destination => Walking ? _path[^1] : Floor;

    public void StandAt(Vector3 at)
    {
        if (Seated) LeaveTidy();
        Seated = false;
        Position = at + Hips;
    }

    /// <summary>Puts the keyboard and the chair straight.</summary>
    private void LeaveTidy()
    {
        if (Desk?.Keyboard is { } board) board.Transform = Transform3D.Identity;
        if (Desk?.Chair is { } chair) chair.Rotation = Vector3.Zero;
    }

    public void Sit()
    {
        _path.Clear();
        Errand = null;
        _hurry = false;
        _atDesk = 0;
        Seated = true;
        if (_state == "idle") Begin(Act.None);
    }

    /// <summary>Walks to the desk along the given route.</summary>
    public void Walk(List<Vector3> points)
    {
        if (!Walking) StandAt(Floor);
        Strolling = _state == "idle" && Errand != null && !_hurry;
        Errand = null;
        Begin(Act.None);
        _path.Clear();
        _path.AddRange(points);
    }

    public override void _Process(double delta)
    {
        var dt = (float)delta;
        _time += delta;
        if (Leaping) Leap(dt);
        else if (_startled > 0) _startled -= dt;
        else if (Walking) Step(dt);
        // Follow the desk, so that moving it in build mode takes the robot along.
        if (Seated && Desk != null) GlobalTransform = Desk.SeatTransform;
        else if (Errand != null && !Walking) Settle(Errand, dt);
        if (_state == "idle") _awake += dt;
        if (_state == "idle" && !Walking && !_leaving && Desk != null) Live(dt);

        // At a desk the sign hangs over the monitor, where it does not cover the console.
        var over = Seated && Desk?.Screen != null
            ? new Vector3(0, Desk.Screen.Position.Y + Desk.ScreenSize.Y / 2 + 0.17f, Desk.Screen.Position.Z) - Desk.Seat
            : new Vector3(0, 1.15f, 0);
        _sign.Position = _sign.Position.Lerp(over, MathF.Min(1, dt * 6));
        Animate(dt);
    }

    private void Step(float delta)
    {
        if (Queuing = MustWait()) return;
        var target = _path[0] + Hips;
        var gap = target - Position;
        if (new Vector2(gap.X, gap.Z).Length() > 0.01f) Rotation = new(0, Mathf.LerpAngle(Rotation.Y, Mathf.Atan2(-gap.X, -gap.Z), MathF.Min(1, delta * 10)), 0);
        var speed = _hurry ? 4f : NoDesk ? 3f : !Strolling ? Speed : _gait switch { Gait.Skip => 1.9f, Gait.Sulk => 0.8f, Gait.Sneak => 1, _ => 1.4f };
        _step = (_step + speed * delta * 4) % (Mathf.Tau * 2);
        Position = Position.MoveToward(target, speed * delta);
        if (Position.DistanceTo(target) > 0.02f) return;
        _path.RemoveAt(0);
        if (Walking) return;
        if (_leaving) Arrive();
        else if (Errand != null) Begin(Errand.Act);
        else if (Desk != null) Sit();
    }
}
