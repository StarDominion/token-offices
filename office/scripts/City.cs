using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

public enum Look { Plain, Walls, Glass }

/// <summary>One box of the city: a storey-high ledge, a whole building, or a tree trunk.</summary>
public readonly record struct Block(Vector3 Size, Vector3 Center, Color Color, Look Look = Look.Plain, float Seed = 0)
{
    public float Top => Center.Y + Size.Y / 2;
}

/// <summary>
/// The city around the office, which stands on the ground on a plot of its own. It is only scenery: nothing
/// in it can be clicked or walked into. It is made up from a fixed seed, so it is the same city every time.
/// </summary>
public partial class City : Node3D
{
    private const float Storey = 3.3f;
    /// <summary>The height of the streets. The ground floor of the office is at zero.</summary>
    public const float Street = -0.15f;
    private const float Lawn = 0.12f;

    /// <summary>Distance between blocks, half a block up to the curb, and half of what is built on. See street.gdshader.</summary>
    private const float Pitch = 64, Curb = 25, Lot = 22;
    private const int Reach = 7;
    private const float Span = (Reach * 2 + 1) * Pitch;
    /// <summary>The middle of the office's own block. The plot takes up all of it but the pavement.</summary>
    private static readonly Vector2 Home = new(Plan.Tiles / 2f, Plan.Tiles / 2f);

    private static readonly Color[] WallColors = [new("b07a62"), new("d3c3a6"), new("b4b2ab"), new("dedbd2"), new("828c97"), new("c39474"), new("9d8f84")];
    private static readonly Color[] GlassColors = [new("5d7c92"), new("4b687d"), new("6c919e"), new("587a80")];
    private static readonly Color[] CarColors = [new("e9e9e6"), new("20242b"), new("8b9199"), new("b23a34"), new("2f5f9e"), new("e3b23c"), new("d8d8d5")];
    private static readonly Color Leaf = new("5c8a4c"), Trunk = new("6a5442"), Grass = new("7a9c5c"), Ledge = new("c9c7c0"), Unit = new("9b9ea1");

    private static readonly Shader BuildingShader = GD.Load<Shader>("res://shaders/city.gdshader");

    private readonly Random _random = new(20);
    private readonly List<Block> _blocks = new();
    private readonly List<(Transform3D, Color, Color)> _trees = new();
    /// <summary>Buildings that the camera can get behind: what space they take and which blocks they are made of.</summary>
    private readonly List<(Aabb Space, int First, int Count)> _nearby = new();
    private bool[] _hidden = [];
    private MultiMesh _drawn = null!;

    public IReadOnlyList<Block> Blocks => _blocks;
    /// <summary>How many buildings are left out of the view now.</summary>
    public int Hidden => _hidden.Count(h => h);

    public override void _Ready()
    {
        for (var x = -Reach; x <= Reach; x++)
            for (var z = -Reach; z <= Reach; z++)
                if (x == 0 && z == 0) FillHome();
                else Fill(Home + new Vector2(x, z) * Pitch, Math.Max(Math.Abs(x), Math.Abs(z)));
        _drawn = Draw(this, _blocks).Multimesh;
        _hidden = new bool[_nearby.Count];
        Repeat(this, new SphereMesh { Radius = 1, Height = 2, RadialSegments = 8, Rings = 4 },
            new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 1 }, _trees);

        var ground = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/street.gdshader") };
        ground.SetShaderParameter("home", Home);
        Catalog.Shape(this, new PlaneMesh { Size = new(2000, 2000) }, new(Home.X, Street, Home.Y), ground);
        AddTraffic();
    }

    // ---- the office's own block --------------------------------------------------------------------

    /// <summary>A lawn to build on, with trees along the pavement.</summary>
    private void FillHome()
    {
        _blocks.Add(Standing(Home, new(Plan.Tiles + 1, Plan.Tiles + 1), Street, Lawn, Grass));
        AddStreetTrees(Home);
    }

    // ---- the others --------------------------------------------------------------------------------

    /// <summary>
    /// The camera circles the office at up to CameraRig.MaxDistance. Buildings there are low, and those that
    /// still get in the way are left out, see <see cref="ClearView"/>.
    /// </summary>
    public static bool IsNear(float x, float z, Vector2 half)
    {
        const float clear = CameraRig.MaxDistance + 5;
        return x + half.X > -clear && x - half.X < Plan.Tiles + clear && z + half.Y > -clear && z - half.Y < Plan.Tiles + clear;
    }

    private void Fill(Vector2 middle, int ring)
    {
        var near = IsNear(middle.X, middle.Y, new(Curb, Curb));
        if (ring <= 3) AddStreetTrees(middle);
        var kind = _random.NextSingle();
        if (kind < 0.1f)
        {
            _blocks.Add(Standing(middle, new(Lot * 2, Lot * 2), Street, 0.15f, Grass));
            for (var i = 0; i < 24; i++) AddTree(new(middle.X + Between(-19, 19), Street, middle.Y + Between(-19, 19)), Between(0.9f, 1.5f));
            return;
        }
        if (kind < 0.35f)
        {
            Build(middle, new(Between(28, 42), Between(28, 42)), Storeys(near, ring), units: 4);
            return;
        }
        var cut = new Vector2(Between(-6, 6), Between(-6, 6));
        foreach (var (x0, x1) in new[] { (-Lot, cut.X - 1), (cut.X + 1, Lot) })
            foreach (var (z0, z1) in new[] { (-Lot, cut.Y - 1), (cut.Y + 1, Lot) })
                Build(middle + new Vector2(x0 + x1, z0 + z1) / 2, new(x1 - x0 - Between(0, 2), z1 - z0 - Between(0, 2)), Storeys(near, ring), units: 2);
    }

    /// <summary>Low around the office, highest a few blocks away, lower again towards the edge.</summary>
    private int Storeys(bool near, int ring) =>
        near ? _random.Next(2, 6) : 6 + (int)(MathF.Pow(_random.NextSingle(), 2) * (ring <= 4 ? 30 : 20));

    private void Build(Vector2 middle, Vector2 size, int storeys, int units)
    {
        var glass = storeys > 13 && _random.NextSingle() < 0.55f;
        Build(middle, size, storeys, Pick(glass ? GlassColors : WallColors), glass ? Look.Glass : Look.Walls, units);
    }

    private void Build(Vector2 middle, Vector2 size, int storeys, Color color, Look look, int units)
    {
        var first = _blocks.Count;
        var y = Street;
        var seed = Between(0, 0.99f);
        // Tall buildings step back on the way up.
        while (storeys > 14 && _random.NextSingle() < 0.7f)
        {
            var part = storeys / 2;
            _blocks.Add(Standing(middle, size, y, part * Storey, color, look, seed));
            y += part * Storey;
            storeys -= part;
            size *= Between(0.7f, 0.88f);
        }
        _blocks.Add(Standing(middle, size, y, storeys * Storey, color, look, seed));
        y += storeys * Storey;
        for (var i = 0; i < units; i++)
        {
            var unit = new Vector2(Between(1.5f, 4), Between(1.5f, 4));
            var room = (size - unit) / 2 - Vector2.One;
            _blocks.Add(Standing(middle + new Vector2(Between(-room.X, room.X), Between(-room.Y, room.Y)), unit, y, Between(0.9f, 2.4f), Unit));
        }
        if (IsNear(middle.X, middle.Y, size / 2))
            _nearby.Add((new(new(middle.X - size.X / 2, Street, middle.Y - size.Y / 2), new(size.X, y - Street + 2.4f, size.Y)), first, _blocks.Count - first));
    }

    /// <summary>
    /// Leaves out buildings that stand between the camera and the part of the office it looks at. Pass null
    /// to see them all.
    /// </summary>
    public void ClearView(Transform3D? camera, Vector3 focus)
    {
        var side = camera is { } c ? c.Basis.X * c.Origin.DistanceTo(focus) * 0.45f : Vector3.Zero;
        for (var i = 0; i < _nearby.Count; i++)
        {
            var (space, first, count) = _nearby[i];
            var hide = false;
            if (camera is { } at)
            {
                var room = space.Grow(1.5f);
                hide = room.HasPoint(at.Origin) || Crosses(room, at.Origin, focus) || Crosses(room, at.Origin, focus + side) || Crosses(room, at.Origin, focus - side);
            }
            if (hide == _hidden[i]) continue;
            _hidden[i] = hide;
            for (var b = first; b < first + count; b++)
                _drawn.SetInstanceTransform(b, new(Basis.FromScale(hide ? Vector3.Zero : _blocks[b].Size), _blocks[b].Center));
        }
    }

    /// <summary>True when the straight line from a to b passes through a box.</summary>
    private static bool Crosses(Aabb box, Vector3 a, Vector3 b)
    {
        var (enter, leave) = (0f, 1f);
        for (var axis = 0; axis < 3; axis++)
        {
            var (from, by) = (a[axis], b[axis] - a[axis]);
            var (low, high) = (box.Position[axis], box.End[axis]);
            if (MathF.Abs(by) < 1e-6f)
            {
                if (from < low || from > high) return false;
                continue;
            }
            var (t0, t1) = ((low - from) / by, (high - from) / by);
            enter = MathF.Max(enter, MathF.Min(t0, t1));
            leave = MathF.Min(leave, MathF.Max(t0, t1));
        }
        return enter <= leave;
    }

    private void AddStreetTrees(Vector2 middle)
    {
        for (var along = -18; along <= 18; along += 9)
            foreach (var side in new[] { -23.6f, 23.6f })
            {
                if (_random.NextSingle() < 0.8f) AddTree(new(middle.X + along, Street, middle.Y + side), 0.8f);
                if (_random.NextSingle() < 0.8f) AddTree(new(middle.X + side, Street, middle.Y + along), 0.8f);
            }
    }

    private void AddTree(Vector3 at, float scale)
    {
        scale *= Between(0.8f, 1.2f);
        var crown = new Vector3(1.9f, 2.3f, 1.9f) * scale;
        _blocks.Add(Standing(new(at.X, at.Z), new(0.3f, 0.3f), at.Y, 2 * scale, Trunk));
        _trees.Add((new(Basis.FromScale(crown), at + new Vector3(0, 1.4f * scale + crown.Y, 0)), Linear(Leaf.Lightened(Between(0, 0.15f)).Darkened(Between(0, 0.2f))), default));
    }

    // ---- traffic -----------------------------------------------------------------------------------

    /// <summary>
    /// All cars drive at one speed, in groups of up to two for each block. Groups on crossing roads are
    /// half a block out of step, so cars pass between each other at the crossings and never touch.
    /// </summary>
    private void AddTraffic()
    {
        var tool = new SurfaceTool();
        tool.AppendFrom(new BoxMesh { Size = new(1.8f, 0.7f, 4.3f) }, 0, new(Basis.Identity, new(0, 0.65f, 0)));
        tool.AppendFrom(new BoxMesh { Size = new(1.6f, 0.55f, 2.2f) }, 0, new(Basis.Identity, new(0, 1.27f, -0.2f)));
        List<(Transform3D, Color, Color)> cars = new();
        var crossing = Home + Vector2.One * Pitch / 2;
        for (var road = -5; road <= 4; road++)
            for (var heading = 0; heading < 4; heading++)
            {
                var alongX = heading % 2 == 1;
                var origin = new Vector3(crossing.X + (alongX ? 0 : road * Pitch), Street, crossing.Y + (alongX ? road * Pitch : 0));
                var lane = new Transform3D(new Basis(Vector3.Up, heading * Mathf.Pi / 2), origin) * new Transform3D(Basis.Identity, new(-2.6f, 0, 0));
                for (var block = 0; block < Reach * 2 + 1; block++)
                    foreach (var place in new[] { Between(0, 3), Between(10, 13) })
                        if (_random.NextSingle() < 0.45f)
                            cars.Add((lane, Linear(Pick(CarColors)), new(block * Pitch + place + (alongX ? Pitch / 2 : 0), 0, 0)));
            }
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/traffic.gdshader") };
        material.SetShaderParameter("loop_length", Span);
        // The shader moves them, so the engine cannot know by itself where they are.
        Repeat(this, tool.Commit(), material, cars).CustomAabb = new(new(-Span, Street, -Span), new(Span * 2, 3, Span * 2));
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private float Between(float low, float high) => low + (high - low) * _random.NextSingle();

    private Color Pick(Color[] from) => from[_random.Next(from.Length)];

    private static Color Linear(Color c) => c.SrgbToLinear();

    private static Block Standing(Vector2 middle, Vector2 size, float bottom, float height, Color color, Look look = Look.Plain, float seed = 0) =>
        new(new(size.X, height, size.Y), new(middle.X, bottom + height / 2, middle.Y), color, look, seed);

    private static MultiMeshInstance3D Draw(Node3D parent, List<Block> blocks) =>
        Repeat(parent, new BoxMesh { Size = Vector3.One }, new ShaderMaterial { Shader = BuildingShader },
            blocks.ConvertAll(b => (new Transform3D(Basis.FromScale(b.Size), b.Center), Linear(b.Color), new Color(b.Size.X, b.Size.Y, b.Size.Z, (int)b.Look + b.Seed))));

    /// <summary>Draws one mesh many times in one go, each with its own colour and four numbers for the shader.</summary>
    private static MultiMeshInstance3D Repeat(Node3D parent, Mesh mesh, Material material, List<(Transform3D At, Color Color, Color Custom)> all)
    {
        var many = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = mesh, InstanceCount = all.Count };
        for (var i = 0; i < all.Count; i++)
        {
            many.SetInstanceTransform(i, all[i].At);
            many.SetInstanceColor(i, all[i].Color);
            many.SetInstanceCustomData(i, all[i].Custom);
        }
        var node = new MultiMeshInstance3D { Multimesh = many, MaterialOverride = material };
        parent.AddChild(node);
        return node;
    }
}
