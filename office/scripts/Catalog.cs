using System;
using System.Collections.Generic;
using Godot;

namespace AiOffice;

/// <summary>The tabs of the build bar.</summary>
public enum Category { Building, Desks, Work, BreakRoom, Decoration, Wall }

/// <summary>
/// One kind of furniture. Size is the footprint in half-metre cells (width, depth). A piece faces -Z:
/// whoever sits at a desk looks towards -Z, and stairs go up towards -Z. Flat pieces lie on the floor and
/// do not block anything. Hanging pieces need a wall at their back, and leave the floor free too. The price is
/// in tokens. Paintings have room for a picture of up to so many metres.
/// </summary>
public sealed record ItemKind(string Name, Vector2I Size, long Price, Category Category, bool IsDesk = false, bool IsFlat = false, bool IsStairs = false, bool IsHanging = false, Vector2 Picture = default)
{
    /// <summary>True for what stands on the floor, in the way of others.</summary>
    public bool Blocks => !IsFlat && !IsHanging;
}

/// <summary>A solid box of a piece, for clicking on it and for bumping into it.</summary>
public readonly record struct Solid(Vector3 Size, Vector3 Center);

/// <summary>Everything that can be placed in the office, built from simple shapes.</summary>
public static partial class Catalog
{
    public static readonly Dictionary<string, ItemKind> Items = new()
    {
        ["desk"] = new("Workstation", new(4, 4), 75_000, Category.Desks, IsDesk: true),
        ["small_desk"] = new("Hot desk", new(3, 4), 45_000, Category.Desks, IsDesk: true),
        ["crate_desk"] = new("Crate desk", new(3, 4), 30_000, Category.Desks, IsDesk: true),
        ["standing_desk"] = new("Standing desk", new(3, 4), 60_000, Category.Desks, IsDesk: true),
        ["workbench"] = new("Workbench", new(4, 4), 80_000, Category.Desks, IsDesk: true),
        ["glass_desk"] = new("Glass desk", new(4, 4), 90_000, Category.Desks, IsDesk: true),
        ["corner_desk"] = new("Corner desk", new(5, 4), 100_000, Category.Desks, IsDesk: true),
        ["gaming_desk"] = new("Gaming desk", new(5, 4), 120_000, Category.Desks, IsDesk: true),
        ["executive_desk"] = new("Executive desk", new(5, 4), 150_000, Category.Desks, IsDesk: true),
        ["control_desk"] = new("Mission control", new(5, 4), 190_000, Category.Desks, IsDesk: true),
        ["plant"] = new("Plant", new(1, 1), 5_000, Category.Decoration),
        ["tree"] = new("Tall plant", new(2, 2), 12_000, Category.Decoration),
        ["sofa"] = new("Sofa", new(4, 2), 38_000, Category.BreakRoom),
        ["table"] = new("Coffee table", new(2, 2), 15_000, Category.BreakRoom),
        ["coffee"] = new("Coffee bar", new(3, 1), 50_000, Category.BreakRoom),
        ["shelf"] = new("Bookshelf", new(3, 1), 25_000, Category.Work),
        ["rack"] = new("Server rack", new(2, 2), 60_000, Category.Work),
        ["board"] = new("Whiteboard", new(4, 1), 25_000, Category.Work),
        ["shredder"] = new("Shredder", new(2, 2), 30_000, Category.Work),
        ["divider"] = new("Divider", new(4, 1), 10_000, Category.Work),
        ["lamp"] = new("Floor lamp", new(1, 1), 10_000, Category.Decoration),
        ["cooler"] = new("Water cooler", new(1, 1), 20_000, Category.BreakRoom),
        ["rug"] = new("Rug", new(6, 4), 15_000, Category.Decoration, IsFlat: true),
        ["painting_small"] = new("Small painting", new(2, 1), 6_000, Category.Wall, IsHanging: true, Picture: new(0.48f, 0.6f)),
        ["painting"] = new("Painting", new(2, 1), 10_000, Category.Wall, IsHanging: true, Picture: new(0.88f, 1.12f)),
        ["painting_tall"] = new("Tall painting", new(2, 1), 15_000, Category.Wall, IsHanging: true, Picture: new(0.88f, 1.8f)),
        ["painting_wide"] = new("Wide painting", new(4, 1), 20_000, Category.Wall, IsHanging: true, Picture: new(1.88f, 1.12f)),
        ["painting_large"] = new("Large painting", new(6, 1), 38_000, Category.Wall, IsHanging: true, Picture: new(2.88f, 1.8f)),
        ["cactus"] = new("Cactus", new(1, 1), 6_000, Category.Decoration),
        ["planter"] = new("Planter", new(4, 1), 18_000, Category.Decoration),
        ["clock"] = new("Wall clock", new(2, 1), 8_000, Category.Wall, IsHanging: true),
        ["sculpture"] = new("Sculpture", new(2, 2), 30_000, Category.Decoration),
        ["aquarium"] = new("Aquarium", new(3, 1), 45_000, Category.Decoration),
        ["armchair"] = new("Armchair", new(2, 2), 22_000, Category.BreakRoom),
        ["beanbag"] = new("Bean bag", new(2, 2), 12_000, Category.BreakRoom),
        ["flowers"] = new("Flowers", new(1, 1), 9_000, Category.BreakRoom),
        ["fireplace"] = new("Fireplace", new(3, 1), 55_000, Category.BreakRoom),
        ["arcade"] = new("Arcade machine", new(2, 2), 60_000, Category.BreakRoom),
        ["stairs"] = new("Stairs", new(2, 8), 125_000, Category.Building, IsStairs: true),
    };

    private static readonly Color Wood = new("b98a5e"), Pale = new("e8eaee"), Dark = new("2a2e38");
    private static readonly Color Metal = new("8a92a0"), Leaf = new("4f8f5b"), Accent = new("e08a5b");

    private static readonly Dictionary<(Color, float, float, float), StandardMaterial3D> Materials = new();

    // ---- shapes ----------------------------------------------------------------------------------

    public static StandardMaterial3D Paint(Color color, float rough = 0.7f, float metal = 0, float glow = 0)
    {
        if (Materials.TryGetValue((color, rough, metal, glow), out var m)) return m;
        m = new StandardMaterial3D { AlbedoColor = color, Roughness = rough, Metallic = metal };
        if (glow > 0)
        {
            m.EmissionEnabled = true;
            m.Emission = color;
            m.EmissionEnergyMultiplier = glow;
        }
        return Materials[(color, rough, metal, glow)] = m;
    }

    public static MeshInstance3D Shape(Node3D parent, Mesh mesh, Vector3 at, Material material)
    {
        var node = new MeshInstance3D { Mesh = mesh, Position = at, MaterialOverride = material };
        parent.AddChild(node);
        return node;
    }

    public static MeshInstance3D Box(Node3D parent, Vector3 size, Vector3 at, Material material) =>
        Shape(parent, new BoxMesh { Size = size }, at, material);

    public static MeshInstance3D Cylinder(Node3D parent, float radius, float height, Vector3 at, Material material, float? top = null) =>
        Shape(parent, new CylinderMesh { BottomRadius = radius, TopRadius = top ?? radius, Height = height, RadialSegments = 24 }, at, material);

    public static MeshInstance3D Sphere(Node3D parent, float radius, Vector3 at, Material material) =>
        Shape(parent, new SphereMesh { Radius = radius, Height = radius * 2, RadialSegments = 24, Rings = 12 }, at, material);

    public static MeshInstance3D Capsule(Node3D parent, float radius, float height, Vector3 at, Material material) =>
        Shape(parent, new CapsuleMesh { Radius = radius, Height = height, RadialSegments = 24, Rings = 6 }, at, material);

    // ---- furniture -------------------------------------------------------------------------------

    /// <summary>Adds the piece's meshes to <paramref name="f"/> and returns its solid boxes.</summary>
    public static Solid[] Build(string type, Furniture f) => type switch
    {
        "desk" => Desk(f, 1.8f, 1.3f),
        "small_desk" => Desk(f, 1.36f, 1.08f),
        "crate_desk" => CrateDesk(f),
        "standing_desk" => StandingDesk(f),
        "workbench" => Workbench(f),
        "glass_desk" => GlassDesk(f),
        "corner_desk" => CornerDesk(f),
        "gaming_desk" => GamingDesk(f),
        "executive_desk" => ExecutiveDesk(f),
        "control_desk" => ControlDesk(f),
        "plant" => Plant(f),
        "tree" => Tree(f),
        "sofa" => Sofa(f),
        "table" => Table(f),
        "coffee" => Coffee(f),
        "shelf" => Shelf(f),
        "rack" => Rack(f),
        "board" => Board(f),
        "shredder" => MakeShredder(f),
        "divider" => Divider(f),
        "lamp" => Lamp(f),
        "cooler" => Cooler(f),
        "rug" => Rug(f),
        "painting" or "painting_small" or "painting_tall" or "painting_wide" or "painting_large" => Painting(f),
        "cactus" => Cactus(f),
        "planter" => Planter(f),
        "clock" => WallClock(f),
        "sculpture" => Sculpture(f),
        "aquarium" => Aquarium(f),
        "armchair" => Armchair(f),
        "beanbag" => BeanBag(f),
        "flowers" => Flowers(f),
        "fireplace" => Fireplace(f),
        "arcade" => Arcade(f),
        "stairs" => Stairs(f),
        _ => [],
    };

    private static Solid[] Plant(Node3D f)
    {
        Cylinder(f, 0.13f, 0.3f, new(0, 0.15f, 0), Paint(Pale), 0.17f);
        Cylinder(f, 0.15f, 0.02f, new(0, 0.29f, 0), Paint(Soil));
        // Narrow enough to stand against a wall.
        Tuft(f, new(0, 0.28f, 0), 9, new(0.65f, 1, 0.65f));
        return [new(new(0.4f, 0.8f, 0.4f), new(0, 0.4f, 0))];
    }

    private static Solid[] Tree(Node3D f)
    {
        Cylinder(f, 0.24f, 0.45f, new(0, 0.225f, 0), Paint(Dark), 0.3f);
        Cylinder(f, 0.035f, 1.1f, new(0, 0.95f, 0), Paint(new("6b5240")));
        Sphere(f, 0.4f, new(0, 1.75f, 0), Paint(Leaf.Lightened(0.08f), 0.9f));
        Sphere(f, 0.3f, new(0.27f, 1.5f, 0.1f), Paint(Leaf.Lightened(0.06f), 0.9f));
        Sphere(f, 0.29f, new(-0.25f, 1.55f, 0.12f), Paint(Leaf.Lightened(0.04f), 0.9f));
        Sphere(f, 0.27f, new(0.02f, 1.48f, -0.26f), Paint(Leaf, 0.9f));
        return [new(new(0.6f, 2.1f, 0.6f), new(0, 1.05f, 0))];
    }

    private static Solid[] Sofa(Node3D f)
    {
        var cloth = Paint(new("5b7a8c"), 0.95f);
        Box(f, new(1.9f, 0.28f, 0.85f), new(0, 0.24f, 0), cloth);
        Box(f, new(1.9f, 0.5f, 0.2f), new(0, 0.55f, 0.34f), cloth);
        foreach (var x in new[] { -0.86f, 0.86f }) Box(f, new(0.18f, 0.4f, 0.85f), new(x, 0.42f, 0), cloth);
        foreach (var x in new[] { -0.39f, 0.39f }) Box(f, new(0.74f, 0.14f, 0.62f), new(x, 0.44f, -0.08f), Paint(new("6b8c9f"), 0.95f));
        return [new(new(1.9f, 0.8f, 0.88f), new(0, 0.4f, 0))];
    }

    private static Solid[] Table(Node3D f)
    {
        Cylinder(f, 0.42f, 0.04f, new(0, 0.4f, 0), Paint(Wood, 0.5f));
        Cylinder(f, 0.04f, 0.38f, new(0, 0.2f, 0), Paint(Dark));
        Cylinder(f, 0.24f, 0.02f, new(0, 0.01f, 0), Paint(Dark));
        Box(f, new(0.2f, 0.02f, 0.27f), new(0.1f, 0.43f, 0.05f), Paint(Accent));
        return [new(new(0.84f, 0.42f, 0.84f), new(0, 0.21f, 0))];
    }

    private static Solid[] Coffee(Node3D f)
    {
        Box(f, new(1.44f, 0.86f, 0.45f), new(0, 0.43f, 0), Paint(Pale));
        Box(f, new(1.48f, 0.04f, 0.48f), new(0, 0.88f, 0), Paint(Wood, 0.5f));
        foreach (var x in new[] { -0.36f, 0.36f }) Box(f, new(0.68f, 0.76f, 0.01f), new(x, 0.44f, -0.228f), Paint(new("d6dae1")));
        Box(f, new(0.34f, 0.4f, 0.32f), new(-0.42f, 1.1f, 0), Paint(Dark, 0.35f, 0.3f));
        Box(f, new(0.22f, 0.03f, 0.01f), new(-0.42f, 1.22f, -0.165f), Paint(Accent, 0.5f, 0, 1));
        for (var i = 0; i < 4; i++) Cylinder(f, 0.035f, 0.08f, new(0.05f + i * 0.11f, 0.94f, 0.05f), Paint(i % 2 == 1 ? Accent : Pale, 0.5f));
        return [new(new(1.48f, 1.3f, 0.48f), new(0, 0.65f, 0))];
    }

    private static Solid[] Shelf(Node3D f)
    {
        var wood = Paint(Wood, 0.6f);
        foreach (var x in new[] { -0.71f, 0.71f }) Box(f, new(0.04f, 1.9f, 0.36f), new(x, 0.95f, 0), wood);
        Box(f, new(1.42f, 1.9f, 0.02f), new(0, 0.95f, 0.17f), wood);
        Color[] covers = [new("c96f53"), new("5b7a8c"), new("d9b36c"), new("6f8f6a"), new("8a6f9c"), new("d8dce4")];
        for (var row = 0; row < 5; row++)
        {
            var floor = 0.06f + row * 0.46f;
            Box(f, new(1.42f, 0.035f, 0.36f), new(0, floor, 0), wood);
            if (row == 4) break;
            var x = -0.66f;
            for (var i = row * 5; x < 0.6f - 0.12f * (row % 3); i++)
            {
                var w = 0.045f + 0.02f * (i * 7 % 3);
                var h = 0.26f + 0.035f * (i * 5 % 4);
                Box(f, new(w, h, 0.24f), new(x + w / 2, floor + 0.02f + h / 2, 0.02f), Paint(covers[i * 11 % covers.Length], 0.9f));
                x += w + 0.006f;
            }
        }
        return [new(new(1.46f, 1.92f, 0.38f), new(0, 0.96f, 0))];
    }

    private static Solid[] Rack(Node3D f)
    {
        Box(f, new(0.8f, 2, 0.85f), new(0, 1, 0), Paint(new("20232c"), 0.4f, 0.3f));
        for (var i = 0; i < 9; i++)
        {
            Box(f, new(0.7f, 0.16f, 0.02f), new(0, 0.22f + i * 0.2f, -0.43f), Paint(new("343945"), 0.5f, 0.3f));
            for (var j = 0; j < 5; j++)
                Box(f, new(0.022f, 0.022f, 0.01f), new(-0.29f + j * 0.055f, 0.22f + i * 0.2f, -0.445f), Paint((i * 3 + j) % 4 == 0 ? new("ffb45e") : new("7fe39a"), 0.5f, 0, 2));
        }
        return [new(new(0.8f, 2, 0.85f), new(0, 1, 0))];
    }

    private static Solid[] Board(Furniture f)
    {
        var frame = Paint(Metal, 0.4f, 0.5f);
        Box(f, new(1.9f, 1.1f, 0.03f), new(0, 1.35f, 0), Paint(new("fafbfc"), 0.25f));
        foreach (var y in new[] { 0.79f, 1.91f }) Box(f, new(1.94f, 0.04f, 0.05f), new(0, y, 0), frame);
        foreach (var x in new[] { -0.95f, 0.95f })
        {
            Box(f, new(0.04f, 1.9f, 0.05f), new(x, 0.97f, 0), frame);
            Box(f, new(0.05f, 0.04f, 0.45f), new(x, 0.04f, 0), frame);
        }
        f.ScreenSize = BoardView.Area / 1000;
        f.Surface = Shape(f, new QuadMesh { Size = f.ScreenSize }, new(0, 1.35f, -0.019f), Paint(new("fafbfc")));
        f.Surface.Rotation = new(0, Mathf.Pi, 0);
        f.Surface.Visible = false;
        f.AddChild(f.Sample = new Node3D());
        Color[] notes = [new("4c8fd6"), new("d0604c"), new("4f9a62")];
        for (var i = 0; i < 3; i++)
        {
            Box(f.Sample, new(0.38f, 0.24f, 0.004f), new(-0.6f + i * 0.6f, 1.6f, -0.018f), Paint(notes[i], 0.9f));
            if (i < 2) Box(f.Sample, new(0.18f, 0.015f, 0.004f), new(-0.3f + i * 0.6f, 1.6f, -0.018f), Paint(Dark));
            for (var j = 0; j < 3; j++)
                Box(f.Sample, new(0.36f - 0.07f * ((i + j) % 3), 0.014f, 0.004f), new(-0.6f + i * 0.6f, 1.36f - j * 0.08f, -0.018f), Paint(Dark));
        }
        return [new(new(1.94f, 1.95f, 0.1f), new(0, 0.97f, 0))];
    }

    private static Solid[] MakeShredder(Furniture f)
    {
        f.AddChild(f.Shredder = new Shredder());
        return [new(new(Shredder.Half * 2, Shredder.Rim, Shredder.Half * 2), new(0, Shredder.Rim / 2, 0))];
    }

    private static Solid[] Divider(Node3D f)
    {
        Box(f, new(1.96f, 1.3f, 0.07f), new(0, 0.75f, 0), Paint(new("8fa3ad"), 1));
        Box(f, new(2, 0.04f, 0.09f), new(0, 1.42f, 0), Paint(Wood, 0.5f));
        foreach (var x in new[] { -0.9f, 0.9f }) Box(f, new(0.06f, 0.1f, 0.36f), new(x, 0.05f, 0), Paint(Dark));
        return [new(new(2, 1.44f, 0.1f), new(0, 0.72f, 0))];
    }

    private static Solid[] Lamp(Node3D f)
    {
        Cylinder(f, 0.15f, 0.03f, new(0, 0.015f, 0), Paint(Dark));
        Cylinder(f, 0.015f, 1.5f, new(0, 0.76f, 0), Paint(Dark));
        var shade = Cylinder(f, 0.2f, 0.28f, new(0, 1.58f, 0), Paint(new("ffe2b0"), 0.9f, 0, 1.1f), 0.13f);
        shade.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        f.AddChild(new OmniLight3D { Position = new(0, 1.55f, 0), LightColor = new("ffd9a0"), LightEnergy = 0.7f, OmniRange = 4 });
        return [new(new(0.3f, 1.7f, 0.3f), new(0, 0.85f, 0))];
    }

    private static Solid[] Cooler(Node3D f)
    {
        Box(f, new(0.34f, 0.95f, 0.34f), new(0, 0.475f, 0), Paint(Pale));
        Box(f, new(0.2f, 0.18f, 0.02f), new(0, 0.76f, -0.17f), Paint(Dark));
        var glass = new StandardMaterial3D { AlbedoColor = new(0.5f, 0.78f, 0.95f, 0.55f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.1f };
        Cylinder(f, 0.14f, 0.38f, new(0, 1.16f, 0), glass);
        return [new(new(0.36f, 1.35f, 0.36f), new(0, 0.67f, 0))];
    }

    private static Solid[] Rug(Node3D f)
    {
        Box(f, new(2.9f, 0.012f, 1.9f), new(0, 0.006f, 0), Paint(new("9c5f4c"), 1));
        Box(f, new(2.6f, 0.014f, 1.6f), new(0, 0.0075f, 0), Paint(new("c98f6d"), 1));
        Box(f, new(2.4f, 0.016f, 1.4f), new(0, 0.009f, 0), Paint(new("a86a54"), 1));
        return [];
    }

    /// <summary>One or more metres of wall. The frame takes the shape of the picture in it.</summary>
    private static Solid[] Painting(Furniture f)
    {
        const float middle = 1.55f, wall = Plan.CellSize / 2 - Plan.Thick / 2;
        f.Frame = Box(f, Vector3.One, new(0, middle, wall - 0.02f), Paint(new("3a2c22"), 0.5f));
        f.Canvas = Shape(f, new QuadMesh(), new(0, middle, wall - 0.042f), new StandardMaterial3D { Roughness = 0.9f });
        f.Canvas.Rotation = new(0, Mathf.Pi, 0);
        f.ShowPicture(f.OwnPicture);
        return [new(new(f.Kind.Picture.X + Furniture.FrameWidth * 2, f.Kind.Picture.Y + Furniture.FrameWidth * 2, 0.05f), new(0, middle, wall - 0.025f))];
    }

    /// <summary>Up one storey over four metres. Furniture gives it a ramp to walk on.</summary>
    private static Solid[] Stairs(Furniture f)
    {
        const int steps = 15;
        const float length = 4, height = Plan.StoreyHeight, half = 0.5f, rise = height / steps, run = length / steps;
        var (wood, side, rail) = (Paint(Wood, 0.6f), Paint(Pale, 0.8f), Paint(Dark, 0.4f, 0.4f));
        for (var i = 0; i < steps; i++)
        {
            var (top, z) = ((i + 1) * rise, length / 2 - (i + 0.5f) * run);
            var body = MathF.Min(top - 0.04f, 0.45f);
            Box(f, new(half * 2 - 0.1f, body, run), new(0, top - 0.04f - body / 2, z), side);
            Box(f, new(half * 2 - 0.06f, 0.04f, run + 0.03f), new(0, top - 0.02f, z + 0.015f), wood);
        }
        // Handrails follow the flight, from half a metre in, and stop below the floor above.
        var slope = MathF.Atan2(height, length);
        foreach (var x in new[] { -half + 0.04f, half - 0.04f })
        {
            foreach (var i in new[] { 0, 4, 8, 12 })
                Box(f, new(0.03f, 0.9f, 0.03f), new(x, (i + 1) * rise + 0.45f, length / 2 - (i + 0.5f) * run), rail);
            Box(f, new(0.04f, 0.04f, 12.5f * run / MathF.Cos(slope)), new(x, 7 * rise + 0.9f, length / 2 - 6.5f * run), rail).Rotation = new(slope, 0, 0);
        }

        // On the floor above, a railing on the three sides where one could fall.
        f.AddChild(f.Upper = new Node3D { Position = new(0, height, 0) });
        var fence = new StaticBody3D { CollisionLayer = Furniture.SolidLayer, CollisionMask = 0 };
        f.Upper.AddChild(fence);
        void Fence(Vector3 size, Vector3 at)
        {
            Box(f.Upper, size with { Y = 0.04f }, at + new Vector3(0, 0.95f, 0), rail);
            Box(f.Upper, size with { Y = 0.03f }, at + new Vector3(0, 0.5f, 0), rail);
            fence.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size with { Y = 0.95f } }, Position = at + new Vector3(0, 0.475f, 0) });
        }
        foreach (var x in new[] { -half, half })
        {
            Fence(new(0.04f, 0, length), new(x, 0, 0));
            for (var i = 0; i <= 4; i++) Box(f.Upper, new(0.04f, 0.95f, 0.04f), new(x, 0.475f, length / 2 - i), rail);
        }
        Fence(new(half * 2, 0, 0.04f), new(0, 0, length / 2));
        return [];
    }
}
