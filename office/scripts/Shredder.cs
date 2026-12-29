using System;
using System.Collections.Generic;
using Godot;

namespace AiOffice;

/// <summary>
/// The moving part of a shredder, where robots go when their agent is closed: toothed rollers in a hopper,
/// smoke, sparks and scraps. The robot does the jumping, see RobotExit.cs.
/// </summary>
public partial class Shredder : Node3D
{
    /// <summary>Half the width of the machine, and how high its cabinet, its teeth and the rim of its hopper are.</summary>
    public const float Half = 0.46f, Cabinet = 0.7f, Teeth = 0.85f, Rim = 1;

    /// <summary>Robots close to the machine, in the order in which they get their turn.</summary>
    public List<Robot> Line { get; } = new();
    public bool Running => _run > 0;

    private readonly Node3D _machine = new();
    private readonly Node3D[] _rollers = new Node3D[2];
    private readonly Node3D _strips = new();
    private readonly StandardMaterial3D _beacon = new() { AlbedoColor = new("7a1f1a"), EmissionEnabled = true, Emission = new("ff3b28"), EmissionEnergyMultiplier = 0 };
    private readonly StandardMaterial3D _paint = new() { AlbedoColor = new("e8eaee"), Roughness = 0.7f };
    private readonly OmniLight3D _fire = new() { Position = new(0, Rim, 0), LightColor = new("ff8a3c"), LightEnergy = 0, OmniRange = 4.5f };
    private CpuParticles3D _smoke = null!, _sparks = null!, _scraps = null!, _cloud = null!, _shower = null!;
    private float _run, _hot, _flash;
    private double _time;

    public Shredder()
    {
        AddChild(_machine);
        Build();
        AddChild(_fire);

        var grey = new Gradient { Offsets = [0, 0.15f, 0.6f, 1], Colors = [new(0.2f, 0.19f, 0.19f, 0), new(0.2f, 0.19f, 0.19f, 0.75f), new(0.42f, 0.42f, 0.44f, 0.45f), new(0.6f, 0.6f, 0.62f, 0)] };
        _smoke = Smoke(60, 2.6, grey, 25, 0.7f, 1.5f);
        _cloud = Smoke(46, 3, grey, 80, 1, 3.2f);
        var (thin, flat) = (new BoxMesh { Size = new(0.012f, 0.09f, 0.012f) }, new BoxMesh { Size = new(0.035f, 0.13f, 0.008f) });
        var glow = new StandardMaterial3D { AlbedoColor = new("ffd27a"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, EmissionEnabled = true, Emission = new("ffa63d"), EmissionEnergyMultiplier = 3 };
        _sparks = Bits(48, 0.6, thin, glow, 55, 2.5f, 5.5f);
        _sparks.ParticleFlagAlignY = true;
        // Each scrap is a bit of paint, of shell or of what was inside.
        var mixed = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.6f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        _scraps = Bits(44, 1, flat, mixed, 38, 2.2f, 4);
        _shower = Bits(110, 1.25, flat, mixed, 60, 2.5f, 5.5f);
        foreach (var burst in new[] { _cloud, _shower }) (burst.OneShot, burst.Explosiveness) = (true, 0.92f);
        SetPaint(new("e8eaee"));
    }

    private void Build()
    {
        var (body, dark, metal, yellow) = (Catalog.Paint(new("4a5263"), 0.45f, 0.35f), Catalog.Paint(new("15171d"), 0.6f), Catalog.Paint(new("a4adbc"), 0.3f, 0.6f), Catalog.Paint(new("f2b632"), 0.5f));
        const float width = Half * 2;
        Catalog.Box(_machine, new(width, Cabinet - 0.06f, width), new(0, 0.06f + (Cabinet - 0.06f) / 2, 0), body);
        Catalog.Box(_machine, new(width - 0.1f, 0.06f, width - 0.1f), new(0, 0.03f, 0), dark);
        Catalog.Box(_machine, new(width - 0.06f, 0.01f, width - 0.06f), new(0, Cabinet + 0.005f, 0), dark);

        // The hopper: four walls around the teeth, with black and yellow stripes along the rim.
        for (var side = 0; side < 4; side++)
        {
            var wall = new Node3D { Rotation = new(0, side * Mathf.Pi / 2, 0) };
            _machine.AddChild(wall);
            Catalog.Box(wall, new(width, Rim - Cabinet, 0.04f), new(0, (Rim + Cabinet) / 2, -Half + 0.02f), body);
            for (var i = 0; i < 8; i++)
                Catalog.Box(wall, new(width / 8, 0.07f, 0.05f), new(-Half + (i + 0.5f) * width / 8, Rim - 0.035f, -Half + 0.02f), i % 2 == 0 ? yellow : dark);
        }

        const float radius = 0.11f;
        for (var i = 0; i < 2; i++)
        {
            var roller = _rollers[i] = new Node3D { Position = new(0, Teeth - radius - 0.04f, i == 0 ? -0.18f : 0.18f) };
            _machine.AddChild(roller);
            Catalog.Cylinder(roller, radius, width - 0.1f, Vector3.Zero, dark).Rotation = new(0, 0, Mathf.Pi / 2);
            for (var ring = 0; ring < 9; ring++)
                for (var tooth = 0; tooth < 4; tooth++)
                {
                    var pivot = new Node3D { Rotation = new(tooth * Mathf.Pi / 2 + ring * 0.5f, 0, 0) };
                    roller.AddChild(pivot);
                    Catalog.Box(pivot, new(0.045f, 0.06f, 0.05f), new((ring - 4) * 0.092f, radius + 0.01f, 0), metal);
                }
        }

        // The front: a sign, two buttons, and the slot where what is left comes out.
        _machine.AddChild(new Label3D
        {
            Text = "EXIT INTERVIEWS", Position = new(0, 0.585f, -Half - 0.004f), Rotation = new(0, Mathf.Pi, 0),
            FontSize = 48, PixelSize = 0.0016f, OutlineSize = 0, Modulate = new("f2b632"),
        });
        Catalog.Box(_machine, new(0.66f, 0.09f, 0.01f), new(0, 0.4f, -Half - 0.002f), dark);
        Catalog.Cylinder(_machine, 0.022f, 0.02f, new(0.36f, 0.5f, -Half - 0.005f), Catalog.Paint(new("d0483a"), 0.4f)).Rotation = new(Mathf.Pi / 2, 0, 0);
        Catalog.Cylinder(_machine, 0.022f, 0.02f, new(0.29f, 0.5f, -Half - 0.005f), Catalog.Paint(new("4fae62"), 0.4f)).Rotation = new(Mathf.Pi / 2, 0, 0);
        _strips.Position = new(0, 0.41f, -Half - 0.015f);
        _machine.AddChild(_strips);
        for (var i = 0; i < 13; i++)
        {
            var length = 0.2f + 0.035f * (i * 5 % 4);
            Catalog.Box(_strips, new(0.032f, length, 0.006f), new((i - 6) * 0.047f, -length / 2, -0.008f * (i % 3)), _paint);
        }
        _strips.Scale = new(1, 0.15f, 1);

        // A warning light on a corner at the back.
        Catalog.Cylinder(_machine, 0.045f, 0.03f, new(Half - 0.06f, Rim + 0.015f, Half - 0.06f), dark);
        Catalog.Capsule(_machine, 0.035f, 0.1f, new(Half - 0.06f, Rim + 0.06f, Half - 0.06f), _beacon);
    }

    // ---- particles -------------------------------------------------------------------------------

    private CpuParticles3D Emitter(int amount, double seconds, Mesh mesh, Material material, float spread, float slow, float fast)
    {
        var p = new CpuParticles3D
        {
            Position = new(0, Teeth + 0.05f, 0), Emitting = false, Amount = amount, Lifetime = seconds, LocalCoords = false, Mesh = mesh, MaterialOverride = material,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new(0.26f, 0.03f, 0.2f),
            Direction = Vector3.Up, Spread = spread, InitialVelocityMin = slow, InitialVelocityMax = fast,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(p);
        return p;
    }

    private CpuParticles3D Smoke(int amount, double seconds, Gradient colors, float spread, float slow, float fast)
    {
        var puff = new GradientTexture2D
        {
            Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new(0.5f, 0.5f), FillTo = new(1, 0.5f),
            Gradient = new Gradient { Offsets = [0, 0.45f, 1], Colors = [Colors.White, new(1, 1, 1, 0.6f), new(1, 1, 1, 0)] },
        };
        var p = Emitter(amount, seconds, new QuadMesh { Size = new(0.5f, 0.5f) }, new StandardMaterial3D
        {
            AlbedoTexture = puff, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, BillboardKeepScale = true,
        }, spread, slow, fast);
        p.Gravity = new(0, 0.35f, 0);
        (p.DampingMin, p.DampingMax) = (0.7f, 1.3f);
        (p.AngleMin, p.AngleMax) = (0, 360);
        (p.ScaleAmountMin, p.ScaleAmountMax) = (0.9f, 1.7f);
        p.ScaleAmountCurve = CurveOf((0, 0.35f), (1, 1));
        p.ColorRamp = colors;
        return p;
    }

    private CpuParticles3D Bits(int amount, double seconds, Mesh mesh, Material material, float spread, float slow, float fast)
    {
        var p = Emitter(amount, seconds, mesh, material, spread, slow, fast);
        p.Gravity = new(0, -9, 0);
        p.ParticleFlagRotateY = true;
        (p.AngleMin, p.AngleMax) = (0, 360);
        (p.AngularVelocityMin, p.AngularVelocityMax) = (-700, 700);
        (p.ScaleAmountMin, p.ScaleAmountMax) = (0.6f, 1.3f);
        p.ScaleAmountCurve = CurveOf((0, 1), (0.8f, 1), (1, 0));
        return p;
    }

    private static Curve CurveOf(params (float X, float Y)[] points)
    {
        var curve = new Curve();
        foreach (var (x, y) in points) curve.AddPoint(new(x, y));
        return curve;
    }

    private void SetPaint(Color paint)
    {
        _paint.AlbedoColor = paint;
        _scraps.ColorInitialRamp = _shower.ColorInitialRamp = new Gradient
        {
            InterpolationMode = Gradient.InterpolationModeEnum.Constant, Offsets = [0, 0.45f, 0.75f, 0.9f],
            Colors = [paint, new("eef1f6"), new("434a59"), new("a4adbc")],
        };
    }

    // ---- at work ---------------------------------------------------------------------------------

    /// <summary>Starts the rollers, before there is anything between them.</summary>
    public void SpinUp() => _run = 0.4f;

    /// <summary>To be called for as long as there is a robot between the teeth.</summary>
    public void Chew(Color paint)
    {
        if (_paint.AlbedoColor != paint) SetPaint(paint);
        if (_hot <= 0) _strips.Scale = new(1, 0.05f, 1);
        (_run, _hot) = (0.4f, 0.4f);
    }

    /// <summary>The last piece goes with a bang.</summary>
    public void Bang()
    {
        _flash = 1;
        foreach (var burst in new[] { _cloud, _shower })
        {
            burst.Restart();
            burst.Emitting = true;
        }
    }

    public override void _Process(double delta)
    {
        var dt = (float)delta;
        _time += delta;
        _run = MathF.Max(-2, _run - dt);
        _hot = MathF.Max(0, _hot - dt);
        _flash = MathF.Max(0, _flash - dt * 2.2f);
        var chewing = _hot > 0;
        _sparks.Emitting = _scraps.Emitting = chewing;
        // It goes on smoking for a while afterwards.
        _smoke.Emitting = chewing || !Running && _run > -1.6f && _strips.Scale.Y > 0.5f;

        var on = Running ? 1f : 0;
        for (var i = 0; i < 2; i++) _rollers[i].RotateX((i == 0 ? 1 : -1) * dt * (chewing ? 7 + 5 * (float)Math.Sin(_time * 9) : 14 * on));
        if (chewing) _strips.Scale = _strips.Scale with { Y = MathF.Min(1, _strips.Scale.Y + dt * 0.35f) };

        // The whole machine jumps about under the strain.
        var strain = chewing ? 1 : MathF.Max(_flash, 0.15f * on);
        _machine.Position = new Vector3(Noise(71, 0), MathF.Abs(Noise(53, 1)) * 1.6f, Noise(64, 2)) * 0.016f * strain;
        _machine.Rotation = new Vector3(Noise(47, 3), Noise(39, 4), Noise(58, 5)) * 0.028f * strain;

        _beacon.EmissionEnergyMultiplier = Running ? 1.5f + 2.5f * MathF.Max(0, Noise(12, 0)) : 0;
        _fire.LightEnergy = (chewing ? 1.6f + 0.9f * Noise(43, 0) * Noise(17, 1) : 0) + 5 * _flash;
    }

    private float Noise(float speed, float phase) => (float)Math.Sin(_time * speed + phase);
}
