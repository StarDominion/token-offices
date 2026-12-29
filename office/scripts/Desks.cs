using System;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>
/// The desks. They may look like anything, but robots type with their fists, so every keyboard lies at the
/// same place seen from the seat: <see cref="Reach"/>. Nothing may stand between a screen and the camera in
/// front of it, and the last row of cells, behind the chair, stays free to walk through.
/// </summary>
public static partial class Catalog
{
    /// <summary>From the seat to the middle of the keyboard's keys.</summary>
    public static readonly Vector3 Reach = new(0, 0.307f, -0.59f);
    private const float TableTop = 0.76f, KeysAt = -0.25f;

    private static readonly Color Black = new("14161c"), Oak = new("c9a26d"), Steel = new("b4bcc8"), Mahogany = new("6b3a28"), Lit = new("6fe3f0");

    // ---- parts that desks share ------------------------------------------------------------------

    /// <summary>A block with soft edges.</summary>
    private static MeshInstance3D Soft(Node3D parent, Vector3 size, float radius, Vector3 at, Material material, Func<Vector3, Vector3>? warp = null)
    {
        var s = new Sculpt();
        s.Box(0, size, radius, Transform3D.Identity, warp);
        return Shape(parent, s.ToMesh(), at, material);
    }

    /// <summary>A flat board with round corners, lying with its upper side at the given height.</summary>
    private static MeshInstance3D Slab(Node3D parent, Vector2 size, float corner, float thick, Vector3 at, Material material)
    {
        var s = new Sculpt();
        s.Plate(0, size, corner, thick, new(new Basis(Vector3.Right, -Mathf.Pi / 2), new(0, -thick, 0)), 0.006f, null, MathF.Min(size.X, size.Y) / 2 - 0.01f);
        return Shape(parent, s.ToMesh(), at, material);
    }

    private static MeshInstance3D Turned(Node3D parent, (float, float)[] outline, Vector3 at, Material material)
    {
        var s = new Sculpt();
        s.Lathe(0, outline, Transform3D.Identity);
        return Shape(parent, s.ToMesh(), at, material);
    }

    /// <summary>A round bar from one point to another.</summary>
    private static MeshInstance3D Rod(Node3D parent, Vector3 from, Vector3 to, float radius, Material material)
    {
        var rod = Cylinder(parent, radius, from.DistanceTo(to), (from + to) / 2, material);
        rod.Basis = new(new Quaternion(Vector3.Up, (to - from).Normalized()));
        return rod;
    }

    private static MeshInstance3D Torus(Node3D parent, float radius, float thick, Vector3 at, Material material) =>
        Shape(parent, new TorusMesh { InnerRadius = radius - thick, OuterRadius = radius + thick, Rings = 32, RingSegments = 8 }, at, material);

    /// <summary>The console. Its shape follows from the rows and columns of a terminal. Bottom is the lower edge of the picture.</summary>
    private static Solid Monitor(Furniture f, float width, float bottom, float z, Material casing, float border = 0.025f, float thick = 0.04f)
    {
        var screen = new Vector2(width, width * TerminalView.DefaultRows * TerminalView.Cell.Y / (TerminalView.DefaultCols * TerminalView.Cell.X));
        var middle = bottom + screen.Y / 2;
        Box(f, new(screen.X + border * 2, screen.Y + border * 2, thick), new(0, middle, z), casing);
        f.ScreenSize = screen;
        f.Screen = Shape(f, new QuadMesh { Size = screen }, new(0, middle, z + thick / 2 + 0.003f), Furniture.ScreenOff);
        return new(new(screen.X, screen.Y, thick + 0.02f), new(0, middle, z));
    }

    private static void Stand(Node3D f, float z, float to, Material material, float from = TableTop)
    {
        Cylinder(f, 0.15f, 0.02f, new(0, from + 0.01f, z), material);
        Box(f, new(0.07f, to - from, 0.04f), new(0, (from + to) / 2, z - 0.04f), material);
    }

    /// <summary>Keyboard and mouse on a table of the given height.</summary>
    private static void Keys(Furniture f, Material plate, Material keys, float height = TableTop, Material? mouse = null)
    {
        f.AddChild(f.Keyboard = new Node3D());
        Box(f.Keyboard, new(0.44f, 0.018f, 0.15f), new(0, height + 0.01f, KeysAt), plate);
        Box(f.Keyboard, new(0.4f, 0.012f, 0.11f), new(0, height + 0.021f, KeysAt), keys);
        Box(f, new(0.06f, 0.02f, 0.1f), new(0.33f, height + 0.01f, KeysAt), mouse ?? plate);
    }

    /// <summary>The part of a chair that turns with the robot. Its origin is the seat, and backs start 0.25 m behind that.</summary>
    private static Node3D Chair(Furniture f, float height = TableTop)
    {
        f.Seat = new Vector3(0, height + 0.027f, KeysAt) - Reach;
        f.AddChild(f.Chair = new Node3D { Position = f.Seat });
        return f.Chair;
    }

    /// <summary>A column on five feet with casters.</summary>
    private static void SwivelBase(Furniture f, Material material)
    {
        var (x, z) = (f.Seat.X, f.Seat.Z);
        Cylinder(f, 0.028f, f.Seat.Y - 0.1f, new(x, f.Seat.Y / 2 + 0.02f, z), material);
        for (var i = 0; i < 5; i++)
        {
            var way = Vector3.Back.Rotated(Vector3.Up, Mathf.Tau * i / 5);
            Rod(f, new(x, 0.11f, z), new Vector3(x, 0.07f, z) + way * 0.25f, 0.018f, material);
            Sphere(f, 0.03f, new Vector3(x, 0.03f, z) + way * 0.25f, Paint(Black, 0.4f));
        }
    }

    /// <summary>An extra display that only shows something busy: lines of code, or a chart.</summary>
    private static Node3D SideScreen(Node3D parent, Vector2 size, Vector3 at, float yaw, bool chart, Material? casing = null)
    {
        var display = new Node3D { Position = at, Rotation = new(0, yaw, 0) };
        parent.AddChild(display);
        Box(display, new(size.X + 0.03f, size.Y + 0.03f, 0.03f), Vector3.Zero, casing ?? Paint(Black, 0.35f));
        Box(display, new(size.X, size.Y, 0.002f), new(0, 0, 0.016f), Paint(new("10131a"), 0.2f));
        Color[] colors = [new("7db4ff"), new("7fe39a"), new("ffb45e"), new("c79bff"), new("d8dce4")];
        var (wide, high) = (size.X * 0.86f, size.Y * 0.82f);
        if (chart)
        {
            const int bars = 9;
            for (var i = 0; i < bars; i++)
            {
                var tall = high * (0.25f + 0.08f * i - 0.13f * (i * 5 % 3));
                Box(display, new(wide / bars * 0.65f, tall, 0.002f), new(-wide / 2 + wide * (i + 0.5f) / bars, (tall - high) / 2, 0.018f), Paint(colors[i * 2 / bars], 0.6f, 0, 0.9f));
            }
            return display;
        }
        var lines = Math.Max(4, (int)(high / 0.036f));
        for (var i = 0; i < lines; i++)
        {
            var (from, y) = (wide * 0.09f * (i * 3 % 4), high / 2 - high * (i + 0.5f) / lines);
            for (var word = 0; word < 1 + i * 7 % 3; word++)
            {
                var length = wide * (0.12f + 0.06f * ((i + word) * 5 % 3));
                Box(display, new(length, high / lines * 0.42f, 0.002f), new(-wide / 2 + from + length / 2, y, 0.018f), Paint(colors[(i + word * 2) % colors.Length], 0.6f, 0, 0.8f));
                from += length + wide * 0.04f;
            }
        }
        return display;
    }

    /// <summary>A cup with something to drink in it, standing on a table.</summary>
    private static void Mug(Node3D f, Vector3 at, Color color)
    {
        Cylinder(f, 0.038f, 0.09f, at + new Vector3(0, 0.045f, 0), Paint(color, 0.5f));
        Cylinder(f, 0.032f, 0.003f, at + new Vector3(0, 0.0905f, 0), Paint(new("4a3020"), 0.3f));
        var ear = Torus(f, 0.024f, 0.006f, at + new Vector3(-0.042f, 0.045f, 0), Paint(color, 0.5f));
        ear.Rotation = new(Mathf.Pi / 2, 0, 0);
    }

    private static void SmallPlant(Node3D f, Vector3 at, Color pot, float size = 0.25f)
    {
        Cylinder(f, 0.035f, 0.07f, at + new Vector3(0, 0.035f, 0), Paint(pot, 0.8f), 0.048f);
        Cylinder(f, 0.042f, 0.004f, at + new Vector3(0, 0.069f, 0), Paint(Soil));
        Tuft(f, at + new Vector3(0, 0.065f, 0), 7, new(size, size, size));
    }

    /// <summary>What to click on: the table, the screen and the chair.</summary>
    private static Solid[] SolidDesk(Furniture f, Solid screen, float width, float height = TableTop, params Solid[] more) =>
    [
        new(new(width, height + 0.02f, 0.8f), new(0, height / 2 + 0.01f, -0.5f)), screen,
        new(new(0.45f, f.Seat.Y + 0.47f, 0.5f), new(0, (f.Seat.Y + 0.47f) / 2, 0.4f)), .. more,
    ];

    // ---- plain desks -----------------------------------------------------------------------------

    private static Solid[] Desk(Furniture f, float width, float screenWidth)
    {
        var (wood, frame) = (Paint(Wood, 0.55f), Paint(Dark, 0.5f, 0.2f));
        var half = width / 2;
        Box(f, new(width, 0.05f, 0.8f), new(0, 0.735f, -0.5f), wood);
        foreach (var x in new[] { -half + 0.06f, half - 0.06f }) Box(f, new(0.05f, 0.71f, 0.7f), new(x, 0.355f, -0.5f), frame);
        Box(f, new(width - 0.12f, 0.35f, 0.03f), new(0, 0.5f, -0.84f), frame);

        // Computer: tower, monitor, keyboard, mouse. And coffee.
        Box(f, new(0.2f, 0.44f, 0.46f), new(half - 0.22f, 0.24f, -0.5f), Paint(new("1c1f27"), 0.4f));
        Box(f, new(0.012f, 0.3f, 0.012f), new(half - 0.22f, 0.26f, -0.264f), Paint(Lit, 0.5f, 0, 1.5f));
        Stand(f, -0.72f, 1.05f, frame);
        var screen = Monitor(f, screenWidth, 0.86f, -0.72f, Paint(Black, 0.35f));
        Keys(f, Paint(Pale, 0.6f), frame);
        Cylinder(f, 0.04f, 0.095f, new(-half + 0.2f, 0.807f, -0.3f), Paint(Accent, 0.5f));

        var (chair, seat) = (Chair(f), Paint(new("3b4252"), 0.9f));
        Cylinder(chair, 0.24f, 0.06f, new(0, -0.03f, 0.02f), seat);
        Box(chair, new(0.42f, 0.46f, 0.05f), new(0, 0.28f, 0.28f), seat);
        Cylinder(f, 0.03f, 0.38f, new(0, 0.24f, 0.36f), frame);
        Cylinder(f, 0.26f, 0.03f, new(0, 0.045f, 0.36f), frame);
        f.Tray = new(half - 0.16f, TableTop, -0.3f);
        return SolidDesk(f, screen, width);
    }

    /// <summary>What there is before there is money: planks on two crates, an old tube monitor and a bucket to sit on.</summary>
    private static Solid[] CrateDesk(Furniture f)
    {
        var (pine, gap) = (Paint(new("cfa671"), 0.9f), Paint(new("6e5234"), 1));
        foreach (var x in new[] { -0.5f, 0.5f })
        {
            Box(f, new(0.34f, 0.62f, 0.6f), new(x, 0.32f, -0.5f), gap);
            for (var i = 0; i < 4; i++) Box(f, new(0.37f, 0.135f, 0.63f), new(x, 0.08f + i * 0.16f, -0.5f), pine);
            foreach (var dx in new[] { -0.17f, 0.17f })
                foreach (var z in new[] { -0.8f, -0.2f }) Box(f, new(0.06f, 0.65f, 0.06f), new(x + dx, 0.33f, z), Paint(new("b98d58"), 0.9f));
            // Stencilled on the side that faces the user: this way up.
            foreach (var dx in new[] { -0.05f, 0.05f })
            {
                Box(f, new(0.018f, 0.09f, 0.004f), new(x + dx, 0.4f, -0.183f), gap);
                Shape(f, new PrismMesh { Size = new(0.06f, 0.05f, 0.004f) }, new(x + dx, 0.465f, -0.183f), gap);
            }
        }
        foreach (var z in new[] { -0.78f, -0.22f }) Box(f, new(1.36f, 0.05f, 0.09f), new(0, 0.685f, z), Paint(new("b98d58"), 0.9f));
        Color[] planks = [new("d8b27e"), new("c89e68"), new("dcb988"), new("cba46f"), new("d3ab76")];
        for (var i = 0; i < 5; i++) Box(f, new(1.42f - 0.03f * (i * 2 % 3), 0.05f, 0.152f), new(0.01f * (i % 3 - 1), 0.735f, -0.82f + i * 0.16f), Paint(planks[i], 0.85f));

        // The monitor is as deep as it is wide.
        var (beige, shade) = (Paint(new("d9cfb4"), 0.7f), Paint(new("bfb497"), 0.8f));
        var screen = Monitor(f, 1, 0.9f, -0.54f, Paint(new("2a2822"), 0.5f), 0.02f, 0.05f);
        var (middle, half) = (0.9f + f.ScreenSize.Y / 2, f.ScreenSize / 2);
        foreach (var x in new[] { -1, 1 }) Box(f, new(0.07f, f.ScreenSize.Y + 0.17f, 0.12f), new(x * (half.X + 0.045f), middle - 0.025f, -0.565f), beige);
        Box(f, new(1.02f, 0.06f, 0.12f), new(0, middle + half.Y + 0.035f, -0.565f), beige);
        Box(f, new(1.02f, 0.12f, 0.12f), new(0, middle - half.Y - 0.065f, -0.565f), beige);
        Box(f, new(1.06f, 0.68f, 0.16f), new(0, middle - 0.02f, -0.7f), beige);
        Box(f, new(0.72f, 0.46f, 0.14f), new(0, middle - 0.03f, -0.84f), shade);
        for (var i = 0; i < 5; i++) Box(f, new(0.5f, 0.012f, 0.004f), new(0, middle + 0.1f - i * 0.045f, -0.911f), Paint(new("6d6552")));
        Box(f, new(0.03f, 0.014f, 0.01f), new(0.45f, 0.835f, -0.503f), Paint(new("7fe39a"), 0.5f, 0, 2));
        foreach (var x in new[] { 0.3f, 0.37f }) Cylinder(f, 0.018f, 0.02f, new(x, 0.835f, -0.5f), shade).Rotation = new(Mathf.Pi / 2, 0, 0);
        Box(f, new(0.09f, 0.09f, 0.003f), new(-0.46f, 1.545f, -0.503f), Paint(new("f4e06a"), 0.9f)).Rotation = new(0, 0, 0.08f);

        Keys(f, beige, shade);
        // A paper cup, and yesterday's pizza.
        Cylinder(f, 0.028f, 0.1f, new(-0.38f, 0.81f, -0.24f), Paint(Pale, 0.8f), 0.038f);
        Cylinder(f, 0.037f, 0.035f, new(-0.38f, 0.81f, -0.24f), Paint(Accent, 0.8f));
        Box(f, new(0.2f, 0.03f, 0.2f), new(0.55f, 0.775f, -0.26f), Paint(new("c9b08a"), 0.95f)).Rotation = new(0, 0.3f, 0);

        var bucket = Paint(new("4d7fae"), 0.6f);
        var seat = Chair(f);
        Slab(seat, new(0.4f, 0.4f), 0.12f, 0.07f, Vector3.Zero, Paint(new("b5553f"), 0.95f));
        Cylinder(f, 0.2f, 0.4f, new(0, 0.2f, f.Seat.Z), bucket, 0.165f);
        Torus(f, 0.2f, 0.012f, new(0, 0.012f, f.Seat.Z), bucket);
        Cylinder(f, 0.187f, 0.12f, new(0, 0.2f, f.Seat.Z), Paint(Pale, 0.8f), 0.177f);
        f.Tray = new(-0.57f, TableTop, -0.3f);
        return SolidDesk(f, screen with { Size = new(1.14f, 0.76f, 0.4f), Center = new(0, middle, -0.7f) }, 1.42f);
    }

    /// <summary>A third of a metre higher than the others, with a stool to match.</summary>
    private static Solid[] StandingDesk(Furniture f)
    {
        const float top = 1.06f;
        var (white, metal) = (Paint(new("f2f3f5"), 0.4f), Paint(Steel, 0.35f, 0.4f));
        Slab(f, new(1.42f, 0.74f), 0.07f, 0.035f, new(0, top, -0.47f), white);
        foreach (var x in new[] { -0.52f, 0.52f })
        {
            // Legs that slide out of one another.
            Soft(f, new(0.08f, 0.04f, 0.68f), 0.015f, new(x, 0.02f, -0.47f), white);
            Box(f, new(0.085f, 0.5f, 0.06f), new(x, 0.29f, -0.52f), white);
            Box(f, new(0.065f, 0.46f, 0.042f), new(x, 0.77f, -0.52f), metal);
        }
        Box(f, new(1.1f, 0.05f, 0.05f), new(0, 1, -0.52f), white);
        // The buttons that move it, and the height it is at.
        Box(f, new(0.16f, 0.025f, 0.05f), new(0.46f, 1.012f, -0.125f), Paint(Black, 0.4f));
        Box(f, new(0.05f, 0.013f, 0.003f), new(0.42f, 1.012f, -0.099f), Paint(Lit, 0.5f, 0, 1.6f));
        foreach (var x in new[] { 0.48f, 0.51f }) Box(f, new(0.015f, 0.011f, 0.003f), new(x, 1.012f, -0.099f), Paint(Pale, 0.5f));

        // The monitor hangs from an arm.
        var screen = Monitor(f, 1.08f, top + 0.09f, -0.66f, white, 0.014f, 0.025f);
        Cylinder(f, 0.045f, 0.02f, new(0, top + 0.01f, -0.78f), metal);
        Cylinder(f, 0.018f, 0.4f, new(0, top + 0.2f, -0.78f), metal);
        Rod(f, new(0, top + 0.38f, -0.78f), new(0, top + 0.4f, -0.67f), 0.018f, metal);
        Keys(f, Paint(new("5b6675"), 0.5f), white, top);
        SmallPlant(f, new(-0.6f, top, -0.3f), new("e6b8a2"));
        Cylinder(f, 0.032f, 0.2f, new(0.64f, top + 0.1f, -0.28f), Paint(new("3fa7a0"), 0.35f, 0.2f));
        Cylinder(f, 0.02f, 0.035f, new(0.64f, top + 0.215f, -0.28f), Paint(Dark, 0.5f));

        Slab(f, new(0.9f, 0.62f), 0.1f, 0.02f, new(0, 0.02f, 0.18f), Paint(new("4b5563"), 1));
        var stool = Chair(f, top);
        Turned(stool, [(0, -0.05f), (0.12f, -0.05f), (0.185f, -0.03f), (0.195f, -0.012f), (0.17f, 0), (0, -0.004f)], Vector3.Zero, Paint(new("3fa7a0"), 0.8f));
        Turned(f, [(0, 0.02f), (0.22f, 0.02f), (0.22f, 0.035f), (0.06f, 0.055f), (0.026f, 0.1f), (0.026f, f.Seat.Y - 0.05f), (0, f.Seat.Y - 0.05f)], new(0, 0, f.Seat.Z), metal);
        Torus(f, 0.15f, 0.01f, new(0, 0.33f, f.Seat.Z), metal);
        for (var i = 0; i < 3; i++) Rod(f, new(0, 0.33f, f.Seat.Z), new Vector3(0, 0.33f, f.Seat.Z) + Vector3.Right.Rotated(Vector3.Up, Mathf.Tau * i / 3) * 0.15f, 0.007f, metal);
        f.Tray = new(0.49f, top, -0.28f);
        return SolidDesk(f, screen, 1.42f, top);
    }

    /// <summary>L-shaped: papers and shelves on one side, a second screen on the other.</summary>
    private static Solid[] CornerDesk(Furniture f)
    {
        var (birch, white, grey) = (Paint(new("dcc39a"), 0.55f), Paint(new("eceef1"), 0.6f), Paint(new("9aa3b0"), 0.5f, 0.2f));
        Box(f, new(2.4f, 0.04f, 0.8f), new(0, 0.74f, -0.5f), birch);
        Box(f, new(0.56f, 0.04f, 0.58f), new(0.92f, 0.74f, 0.19f), birch);
        Box(f, new(2.3f, 0.3f, 0.02f), new(0, 0.55f, -0.86f), white);
        foreach (var z in new[] { -0.84f, -0.16f }) Rod(f, new(-1.14f, 0, z), new(-1.14f, 0.72f, z), 0.025f, white);
        Rod(f, new(1.14f, 0, -0.84f), new(1.14f, 0.72f, -0.84f), 0.025f, white);
        // Drawers under the short side, opening towards the chair.
        Box(f, new(0.5f, 0.68f, 0.5f), new(0.93f, 0.38f, 0.2f), white);
        for (var i = 0; i < 3; i++)
        {
            Box(f, new(0.012f, 0.205f, 0.47f), new(0.675f, 0.155f + i * 0.222f, 0.2f), white);
            Box(f, new(0.02f, 0.014f, 0.16f), new(0.662f, 0.2f + i * 0.222f, 0.2f), grey);
        }

        Stand(f, -0.72f, 1.05f, grey);
        var screen = Monitor(f, 1.24f, 0.86f, -0.72f, Paint(Black, 0.35f));
        Keys(f, white, grey);
        var second = SideScreen(f, new(0.6f, 0.36f), new(1.02f, 1.06f, -0.02f), -1.25f, chart: true);
        Box(second, new(0.05f, 0.28f, 0.02f), new(0, -0.15f, -0.025f), grey);
        Cylinder(second, 0.11f, 0.015f, new(0, -0.293f, -0.02f), grey);

        // A small set of shelves, with room on top for a plant.
        foreach (var x in new[] { -1.17f, -0.71f }) Box(f, new(0.02f, 0.62f, 0.26f), new(x, 1.07f, -0.75f), white);
        foreach (var y in new[] { 1.06f, 1.38f }) Box(f, new(0.48f, 0.02f, 0.26f), new(-0.94f, y, -0.75f), birch);
        Box(f, new(0.46f, 0.6f, 0.01f), new(-0.94f, 1.07f, -0.875f), white);
        Color[] covers = [new("c96f53"), new("5b7a8c"), new("d9b36c"), new("6f8f6a"), new("8a6f9c")];
        for (var i = 0; i < 13; i++)
        {
            var (shelf, place, tall) = (i / 7, i % 7, 0.19f + 0.02f * (i * 5 % 4));
            Box(f, new(0.042f, tall, 0.18f), new(-1.12f + place * 0.047f, (shelf == 0 ? 0.76f : 1.07f) + tall / 2, -0.76f), Paint(covers[i * 3 % 5], 0.9f));
        }
        SmallPlant(f, new(-0.86f, 1.39f, -0.75f), Pale, 0.35f);
        for (var i = 0; i < 3; i++) Box(f, new(0.22f, 0.012f, 0.3f), new(-0.92f, 0.767f + i * 0.013f, -0.32f), Paint(i == 1 ? Accent : new("f7f7f4"), 0.9f)).Rotation = new(0, 0.12f * (i - 1), 0);
        Mug(f, new(-0.6f, TableTop, -0.26f), new("5b7a8c"));
        // A lamp that bends over the corner.
        Cylinder(f, 0.07f, 0.02f, new(1.08f, 0.77f, -0.76f), Paint(Accent, 0.5f));
        Rod(f, new(1.08f, 0.77f, -0.76f), new(1.14f, 1.2f, -0.8f), 0.011f, grey);
        Rod(f, new(1.14f, 1.2f, -0.8f), new(0.98f, 1.46f, -0.64f), 0.011f, grey);
        Cylinder(f, 0.085f, 0.1f, new(0.96f, 1.45f, -0.62f), Paint(Accent, 0.5f), 0.035f);
        Cylinder(f, 0.07f, 0.006f, new(0.96f, 1.4f, -0.62f), Paint(new("ffe2b0"), 0.9f, 0, 1.6f));

        var (chair, cloth) = (Chair(f), Paint(new("c98a3c"), 0.95f));
        Soft(chair, new(0.46f, 0.07f, 0.44f), 0.03f, new(0, -0.035f, 0.03f), cloth);
        Soft(chair, new(0.42f, 0.4f, 0.05f), 0.024f, new(0, 0.32f, 0.285f), cloth);
        Box(chair, new(0.06f, 0.3f, 0.02f), new(0, 0.08f, 0.318f), white);
        SwivelBase(f, white);
        f.Tray = new(0.55f, TableTop, -0.3f);
        return SolidDesk(f, screen, 2.4f, TableTop, new(new(0.56f, 0.78f, 0.58f), new(0.92f, 0.39f, 0.19f)), new(new(0.48f, 0.64f, 0.26f), new(-0.94f, 1.07f, -0.75f)), new(new(0.25f, 0.42f, 0.6f), new(1.02f, 1.06f, -0.02f)));
    }

    /// <summary>As little desk as possible.</summary>
    private static Solid[] GlassDesk(Furniture f)
    {
        var (chrome, white) = (Paint(new("d3d9e2"), 0.2f, 0.45f), Paint(new("f4f5f7"), 0.3f));
        var glass = Clear(new(0.55f, 0.85f, 0.88f, 0.38f));
        Slab(f, new(1.86f, 0.8f), 0.3f, 0.022f, new(0, TableTop, -0.5f), glass).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        foreach (var x in new[] { -0.62f, 0.62f })
        {
            // Crossed bars, with a pad under the glass at every end.
            foreach (var z in new[] { -0.8f, -0.2f })
            {
                Rod(f, new(x * 1.12f, 0.01f, z), new(x * 0.94f, 0.73f, -1 - z), 0.017f, chrome);
                Cylinder(f, 0.032f, 0.01f, new(x * 0.94f, 0.733f, z), chrome);
                Cylinder(f, 0.032f, 0.012f, new(x * 1.12f, 0.006f, z), chrome);
            }
        }
        Rod(f, new(-0.64f, 0.37f, -0.5f), new(0.64f, 0.37f, -0.5f), 0.014f, chrome);

        var screen = Monitor(f, 1.26f, 0.88f, -0.7f, white, 0.01f, 0.018f);
        Slab(f, new(0.36f, 0.2f), 0.09f, 0.01f, new(0, TableTop + 0.01f, -0.72f), chrome);
        Rod(f, new(0, TableTop, -0.78f), new(0, 1.12f, -0.712f), 0.016f, chrome);
        Keys(f, white, Paint(new("dfe3e9"), 0.5f));
        // One orchid, one tablet, one ornament.
        Turned(f, [(0, 0), (0.03f, 0), (0.05f, 0.04f), (0.035f, 0.09f), (0.018f, 0.13f), (0.024f, 0.16f), (0, 0.16f)], new(-0.76f, TableTop, -0.52f), white);
        var (stem, petals) = (Paint(Leaf, 0.8f), Paint(new("d98bc0"), 0.7f));
        Vector3[] curve = [new(-0.76f, 0.9f, -0.52f), new(-0.77f, 1.1f, -0.52f), new(-0.75f, 1.24f, -0.5f), new(-0.71f, 1.31f, -0.46f)];
        for (var i = 0; i < 3; i++) Rod(f, curve[i], curve[i + 1], 0.005f, stem);
        foreach (var at in new[] { curve[3], curve[2], new Vector3(-0.77f, 1.16f, -0.5f) })
        {
            for (var i = 0; i < 5; i++) Sphere(f, 0.024f, at + new Vector3(0, 0.03f, 0.012f).Rotated(Vector3.Back, Mathf.Tau * i / 5), petals).Scale = new(1, 1, 0.4f);
            Sphere(f, 0.012f, at + new Vector3(0, 0, 0.02f), Paint(Gold, 0.7f));
        }
        Slab(f, new(0.18f, 0.25f), 0.015f, 0.008f, new(-0.56f, TableTop + 0.008f, -0.3f), Paint(Black, 0.2f)).Rotation = new(0, 0.2f, 0);
        Cylinder(f, 0.035f, 0.02f, new(0.78f, TableTop + 0.01f, -0.5f), white);
        Torus(f, 0.06f, 0.012f, new(0.78f, TableTop + 0.09f, -0.5f), Paint(Gold, 0.3f, 0.4f)).Rotation = new(Mathf.Pi / 2, 0.5f, 0);

        // A shell on a foot like a tulip's.
        var (shell, cushion) = (Chair(f), Paint(new("d0483a"), 0.95f));
        Turned(shell, [(0, -0.09f), (0.09f, -0.085f), (0.19f, -0.06f), (0.235f, -0.015f), (0.225f, -0.01f), (0, -0.03f)], new(0, 0, 0.03f), white);
        Soft(shell, new(0.5f, 0.5f, 0.024f), 0.011f, new(0, 0.2f, 0.32f), white, p => new(p.X * (1 - 0.35f * MathF.Max(0, p.Y)), p.Y, p.Z - 1.7f * p.X * p.X));
        Cylinder(shell, 0.2f, 0.035f, new(0, -0.0175f, 0.02f), cushion);
        Turned(f, [(0, 0), (0.25f, 0), (0.25f, 0.01f), (0.12f, 0.03f), (0.045f, 0.09f), (0.03f, 0.2f), (0.04f, 0.33f), (0.085f, 0.4f), (0, 0.4f)], new(0, 0, f.Seat.Z), white);
        f.Tray = new(0.55f, TableTop, -0.3f);
        return SolidDesk(f, screen, 1.86f);
    }

    // ---- desks for a trade -----------------------------------------------------------------------

    /// <summary>For those who like to repair their own servos.</summary>
    private static Solid[] Workbench(Furniture f)
    {
        var (beam, iron, red) = (Paint(new("a87848"), 0.8f), Paint(new("4c535f"), 0.45f, 0.4f), Paint(new("c8402f"), 0.45f, 0.1f));
        // A thick top of glued beams.
        for (var i = 0; i < 6; i++) Box(f, new(1.88f, 0.08f, 0.134f), new(0, 0.72f, -0.835f + i * 0.134f), Paint(i % 2 == 0 ? new("c4935a") : new("b5834c"), 0.75f));
        foreach (var x in new[] { -0.84f, 0.84f })
            foreach (var z in new[] { -0.82f, -0.2f }) Box(f, new(0.1f, 0.68f, 0.1f), new(x, 0.34f, z), beam);
        foreach (var x in new[] { -0.84f, 0.84f }) Box(f, new(0.05f, 0.08f, 0.52f), new(x, 0.16f, -0.51f), beam);
        Box(f, new(1.74f, 0.03f, 0.4f), new(0, 0.2f, -0.66f), beam);
        // On the shelf below: a toolbox and tins of paint.
        Box(f, new(0.44f, 0.18f, 0.2f), new(-0.5f, 0.31f, -0.66f), red);
        Box(f, new(0.45f, 0.012f, 0.21f), new(-0.5f, 0.35f, -0.66f), iron);
        Rod(f, new(-0.62f, 0.44f, -0.66f), new(-0.38f, 0.44f, -0.66f), 0.012f, iron);
        foreach (var x in new[] { -0.62f, -0.38f }) Rod(f, new(x, 0.39f, -0.66f), new(x, 0.44f, -0.66f), 0.01f, iron);
        Color[] tins = [new("4d7fae"), new("e0a63c"), new("6f9a62")];
        for (var i = 0; i < 3; i++)
        {
            Cylinder(f, 0.075f, 0.15f, new(0.3f + i * 0.18f, 0.29f, -0.66f), Paint(Steel, 0.4f, 0.3f));
            Cylinder(f, 0.077f, 0.08f, new(0.3f + i * 0.18f, 0.285f, -0.66f), Paint(tins[i], 0.7f));
        }

        // Tools hang on both sides of the monitor.
        const float wall = -0.885f, front = wall + 0.025f;
        Box(f, new(1.88f, 1.1f, 0.03f), new(0, 1.31f, wall), Paint(new("d8bd92"), 0.9f));
        foreach (var y in new[] { 0.78f, 1.86f }) Box(f, new(1.92f, 0.04f, 0.05f), new(0, y, wall), beam);
        foreach (var x in new[] { -0.94f, 0.94f }) Box(f, new(0.04f, 1.1f, 0.05f), new(x, 1.31f, wall), beam);
        var holes = new Sculpt();
        for (var i = 0; i < 6; i++)
            for (var j = 0; j < 14; j++)
                foreach (var side in new[] { -1, 1 }) holes.Box(0, new(0.01f, 0.01f, 0.004f), 0.001f, new(Basis.Identity, new(side * (0.63f + i * 0.055f), 0.87f + j * 0.07f, wall + 0.015f)), null, 1);
        Shape(f, holes.ToMesh(), Vector3.Zero, Paint(new("8d744d")));
        var (grip, steel) = (Paint(new("e0a63c"), 0.6f), Paint(Steel, 0.35f, 0.4f));
        // Left: a hammer and screwdrivers. Right: spanners and a saw.
        Rod(f, new(-0.85f, 1.32f, front), new(-0.85f, 1.64f, front), 0.013f, beam);
        Box(f, new(0.14f, 0.045f, 0.045f), new(-0.85f, 1.66f, front + 0.01f), iron);
        for (var i = 0; i < 3; i++)
        {
            Cylinder(f, 0.015f, 0.1f, new(-0.76f + i * 0.055f, 1.66f, front), i == 1 ? red : grip);
            Cylinder(f, 0.005f, 0.13f + 0.03f * i, new(-0.76f + i * 0.055f, 1.55f - 0.015f * i, front), steel);
        }
        for (var i = 0; i < 3; i++)
        {
            var (x, tall) = (0.66f + i * 0.07f, 0.24f - 0.05f * i);
            Box(f, new(0.018f, tall, 0.008f), new(x, 1.66f - tall / 2, front), steel);
            foreach (var y in new[] { 1.66f, 1.66f - tall }) Torus(f, 0.018f, 0.007f, new(x, y, front), steel).Rotation = new(Mathf.Pi / 2, 0, 0);
        }
        Box(f, new(0.075f, 0.36f, 0.005f), new(0.86f, 1.14f, front), steel).Rotation = new(0, 0, 0.12f);
        Soft(f, new(0.1f, 0.11f, 0.025f), 0.012f, new(0.835f, 1.36f, front), red);
        Torus(f, 0.075f, 0.015f, new(-0.78f, 1.13f, front), Paint(Accent, 0.8f)).Rotation = new(Mathf.Pi / 2, 0, 0);
        // A tube light over all of it.
        foreach (var x in new[] { -0.5f, 0.5f }) Rod(f, new(x, 1.86f, wall), new(x, 1.93f, -0.72f), 0.01f, iron);
        Box(f, new(1.2f, 0.04f, 0.1f), new(0, 1.94f, -0.71f), iron);
        Box(f, new(1.12f, 0.02f, 0.05f), new(0, 1.915f, -0.71f), Paint(new("fff3d6"), 0.6f, 0, 1.6f)).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

        var screen = Monitor(f, 1.14f, 0.92f, -0.82f, iron, 0.03f, 0.05f);
        Keys(f, iron, Paint(new("e0a63c"), 0.6f));
        // A vice at the corner, and a jar of screws.
        Box(f, new(0.13f, 0.06f, 0.13f), new(-0.74f, 0.79f, -0.22f), iron);
        foreach (var z in new[] { -0.25f, -0.13f }) Box(f, new(0.15f, 0.08f, 0.035f), new(-0.74f, 0.85f, z), Paint(new("4d7fae"), 0.5f, 0.2f));
        Rod(f, new(-0.74f, 0.82f, -0.12f), new(-0.74f, 0.82f, -0.03f), 0.013f, steel);
        Rod(f, new(-0.81f, 0.82f, -0.035f), new(-0.67f, 0.82f, -0.035f), 0.007f, steel);
        Cylinder(f, 0.045f, 0.05f, new(0.7f, 0.787f, -0.35f), steel);
        Cylinder(f, 0.05f, 0.11f, new(0.7f, 0.815f, -0.35f), Clear(new(0.8f, 0.92f, 1, 0.3f)));
        Cylinder(f, 0.052f, 0.02f, new(0.7f, 0.88f, -0.35f), red);

        var stool = Chair(f);
        Cylinder(stool, 0.19f, 0.045f, new(0, -0.0225f, 0), Paint(new("b5834c"), 0.6f));
        Cylinder(stool, 0.05f, 0.05f, new(0, -0.065f, 0), iron);
        for (var i = 0; i < 4; i++)
        {
            var way = new Vector3(1, 0, 1).Normalized().Rotated(Vector3.Up, Mathf.Pi / 2 * i);
            Rod(f, new Vector3(0, 0.4f, f.Seat.Z) + way * 0.06f, new Vector3(0, 0, f.Seat.Z) + way * 0.23f, 0.014f, iron);
        }
        Torus(f, 0.17f, 0.009f, new(0, 0.14f, f.Seat.Z), iron);
        f.Tray = new(0.52f, TableTop, -0.3f);
        return SolidDesk(f, screen, 1.88f, TableTop, new Solid(new(1.92f, 1.14f, 0.08f), new(0, 1.32f, wall)));
    }

    /// <summary>Three screens, and lights that go through all colours.</summary>
    private static Solid[] GamingDesk(Furniture f)
    {
        var (black, carbon, red) = (Paint(Black, 0.45f), Paint(new("262a34"), 0.35f, 0.2f), Paint(new("e23b4e"), 0.5f));
        // Its own light, since every desk is somewhere else in the rainbow.
        var glow = new StandardMaterial3D { AlbedoColor = Colors.Black, EmissionEnabled = true, EmissionEnergyMultiplier = 1.7f };
        var lights = new Moving();
        f.AddChild(lights);

        // The top reaches further forward at both ends than in the middle.
        var top = new Sculpt();
        top.Box(0, new(2.36f, 0.045f, 0.78f), 0.02f, new(Basis.Identity, new(0, 0.7375f, -0.52f)), p => new(p.X, p.Y, p.Z > 0 ? p.Z + 0.03f * Mathf.SmoothStep(0.45f, 0.75f, MathF.Abs(p.X)) : p.Z));
        Shape(f, top.ToMesh(), Vector3.Zero, carbon);
        Box(f, new(2.2f, 0.012f, 0.012f), new(0, 0.71f, -0.14f), glow);
        Box(f, new(2.3f, 0.03f, 0.012f), new(0, 0.74f, -0.916f), glow);
        Box(f, new(0.98f, 0.004f, 0.36f), new(0, TableTop + 0.001f, -0.29f), glow);
        Box(f, new(0.96f, 0.004f, 0.34f), new(0, TableTop + 0.002f, -0.29f), black);
        // Legs like a K.
        foreach (var x in new[] { -0.98f, 0.98f })
        {
            Box(f, new(0.09f, 0.04f, 0.72f), new(x, 0.02f, -0.5f), black);
            Rod(f, new(x, 0.03f, -0.8f), new(x, 0.72f, -0.6f), 0.035f, black);
            Rod(f, new(x, 0.3f, -0.72f), new(x, 0.72f, -0.25f), 0.028f, red);
            Rod(f, new(x, 0.3f, -0.72f), new(x, 0.03f, -0.22f), 0.028f, black);
        }

        Stand(f, -0.76f, 1.05f, black);
        var screen = Monitor(f, 1.22f, 0.86f, -0.76f, black);
        foreach (var y in new[] { 0.95f, 1.47f }) Box(f, new(0.9f, 0.018f, 0.01f), new(0, y, -0.784f), glow);
        foreach (var x in new[] { -0.45f, 0.45f }) Box(f, new(0.018f, 0.538f, 0.01f), new(x, 1.21f, -0.784f), glow);
        foreach (var side in new[] { -1, 1 })
        {
            var display = SideScreen(f, new(0.56f, 0.56f), new(side * 0.93f, 1.16f, -0.635f), -side * 0.5f, side > 0);
            Box(display, new(0.05f, 0.4f, 0.02f), new(0, -0.2f, -0.025f), black);
            Cylinder(display, 0.1f, 0.014f, new(0, -0.393f, -0.02f), black);
        }
        Keys(f, glow, black, TableTop, carbon);

        // The tower has a window, with fans that turn behind it.
        Box(f, new(0.24f, 0.54f, 0.5f), new(0.72f, 0.29f, -0.52f), black);
        Box(f, new(0.2f, 0.5f, 0.01f), new(0.72f, 0.29f, -0.268f), Paint(new("1f2430"), 0.2f));
        var fans = new Node3D[3];
        for (var i = 0; i < 3; i++)
        {
            lights.AddChild(fans[i] = new Node3D { Position = new(0.72f, 0.13f + i * 0.16f, -0.258f) });
            Torus(fans[i], 0.066f, 0.007f, Vector3.Zero, glow).Rotation = new(Mathf.Pi / 2, 0, 0);
            for (var blade = 0; blade < 3; blade++) Box(fans[i], new(0.11f, 0.018f, 0.004f), Vector3.Zero, Paint(Metal, 0.5f)).Rotation = new(0.3f, 0, Mathf.Pi * blade / 3);
        }
        lights.Step = t =>
        {
            glow.Emission = Color.FromHsv((float)(t * 0.06 % 1), 0.8f, 1);
            for (var i = 0; i < 3; i++) fans[i].Rotation = new(0, 0, -(float)(t * (5 + i) % Mathf.Tau));
        };

        // Headphones on a stand, and something with a lot of sugar.
        Cylinder(f, 0.06f, 0.015f, new(-0.72f, 0.767f, -0.3f), black);
        Cylinder(f, 0.01f, 0.24f, new(-0.72f, 0.88f, -0.3f), black);
        Torus(f, 0.075f, 0.01f, new(-0.72f, 0.95f, -0.3f), red).Rotation = new(Mathf.Pi / 2, 0, 0);
        foreach (var x in new[] { -0.795f, -0.645f }) Cylinder(f, 0.04f, 0.035f, new(x, 0.92f, -0.3f), black).Rotation = new(0, 0, Mathf.Pi / 2);
        Cylinder(f, 0.028f, 0.13f, new(0.62f, 0.825f, -0.3f), Paint(new("9be35a"), 0.3f, 0.3f));
        Cylinder(f, 0.026f, 0.005f, new(0.62f, 0.8925f, -0.3f), Paint(Steel, 0.3f, 0.4f));

        // A seat from a racing car.
        var chair = Chair(f);
        Soft(chair, new(0.42f, 0.09f, 0.46f), 0.035f, new(0, -0.045f, 0.03f), black);
        foreach (var x in new[] { -0.215f, 0.215f })
        {
            Soft(chair, new(0.06f, 0.1f, 0.42f), 0.028f, new(x, -0.02f, 0.04f), red);
            Soft(chair, new(0.07f, 0.42f, 0.09f), 0.03f, new(x, 0.32f, 0.275f), red).Rotation = new(0, 0, -MathF.Sign(x) * 0.08f);
        }
        Soft(chair, new(0.4f, 0.76f, 0.07f), 0.033f, new(0, 0.4f, 0.295f), black, p => new(p.X * (1 - 0.45f * MathF.Max(0, p.Y - 0.05f)), p.Y, p.Z));
        foreach (var x in new[] { -0.06f, 0.06f }) Box(chair, new(0.025f, 0.6f, 0.076f), new(x, 0.4f, 0.295f), red);
        SwivelBase(f, carbon);
        f.Tray = new(0.79f, TableTop, -0.28f);
        return SolidDesk(f, screen, 2.36f, TableTop, new(new(0.55f, 0.6f, 0.3f), new(-0.93f, 1.16f, -0.635f)), new(new(0.55f, 0.6f, 0.3f), new(0.93f, 1.16f, -0.635f)));
    }

    /// <summary>A desk to sign things at.</summary>
    private static Solid[] ExecutiveDesk(Furniture f)
    {
        var (wood, dark, brass) = (Paint(Mahogany, 0.35f), Paint(Mahogany.Darkened(0.3f), 0.4f), Paint(Gold, 0.3f, 0.4f));
        foreach (var x in new[] { -0.82f, 0.82f })
        {
            Box(f, new(0.54f, 0.06f, 0.78f), new(x, 0.03f, -0.52f), dark);
            Box(f, new(0.5f, 0.64f, 0.74f), new(x, 0.38f, -0.52f), wood);
            // Drawers for whoever sits here, panels for whoever stands in front.
            for (var i = 0; i < 3; i++)
            {
                Box(f, new(0.43f, 0.18f, 0.014f), new(x, 0.17f + i * 0.2f, -0.145f), dark);
                Box(f, new(0.39f, 0.14f, 0.02f), new(x, 0.17f + i * 0.2f, -0.143f), wood);
                Sphere(f, 0.014f, new(x, 0.17f + i * 0.2f, -0.122f), brass);
            }
            Box(f, new(0.42f, 0.54f, 0.014f), new(x, 0.38f, -0.895f), dark);
            Box(f, new(0.34f, 0.46f, 0.024f), new(x, 0.38f, -0.895f), wood);
        }
        Box(f, new(1.16f, 0.56f, 0.03f), new(0, 0.42f, -0.8f), wood);
        for (var i = 0; i < 3; i++) Box(f, new(0.3f, 0.42f, 0.012f), new(-0.36f + i * 0.36f, 0.42f, -0.82f), dark);
        Soft(f, new(2.3f, 0.035f, 0.88f), 0.012f, new(0, 0.71f, -0.52f), dark);
        Soft(f, new(2.36f, 0.035f, 0.92f), 0.014f, new(0, 0.7415f, -0.52f), wood);
        // Green leather with a gold line around it.
        Box(f, new(1.3f, 0.002f, 0.4f), new(0, TableTop, -0.3f), brass);
        Box(f, new(1.27f, 0.004f, 0.37f), new(0, TableTop, -0.3f), Paint(new("2f5a43"), 0.85f));

        Stand(f, -0.74f, 1.05f, brass);
        var screen = Monitor(f, 1.24f, 0.86f, -0.74f, wood, 0.035f);
        Box(f, new(1.255f, f.ScreenSize.Y + 0.015f, 0.002f), new(0, 0.86f + f.ScreenSize.Y / 2, -0.7195f), brass);
        Keys(f, dark, Paint(new("e9dfc8"), 0.6f));

        // A banker's lamp.
        Cylinder(f, 0.08f, 0.02f, new(0.92f, 0.77f, -0.6f), brass);
        Cylinder(f, 0.011f, 0.3f, new(0.92f, 0.92f, -0.6f), brass);
        var shade = Shape(f, new CapsuleMesh { Radius = 0.065f, Height = 0.32f, RadialSegments = 24, Rings = 6 }, new(0.92f, 1.09f, -0.58f), Paint(new("2f8a5a"), 0.25f, 0, 0.45f));
        shade.Rotation = new(0, 0, Mathf.Pi / 2);
        Box(f, new(0.25f, 0.01f, 0.09f), new(0.92f, 1.022f, -0.58f), Paint(new("fff0c4"), 0.6f, 0, 1.6f));
        // A globe that turns, very slowly.
        Cylinder(f, 0.07f, 0.02f, new(-0.92f, 0.77f, -0.6f), dark);
        Cylinder(f, 0.012f, 0.06f, new(-0.92f, 0.81f, -0.6f), brass);
        Torus(f, 0.142f, 0.007f, new(-0.92f, 0.975f, -0.6f), brass).Rotation = new(Mathf.Pi / 2, 0.4f, 0);
        var tilt = new Node3D { Position = new(-0.92f, 0.975f, -0.6f), Rotation = new(0, 0, -0.41f) };
        var globe = new Moving();
        f.AddChild(tilt);
        tilt.AddChild(globe);
        Sphere(globe, 0.125f, Vector3.Zero, Paint(new("3f7fa6"), 0.45f));
        foreach (var (lat, lon, size) in new[] { (0.75f, 0.2f, 0.075f), (-0.1f, 0.5f, 0.055f), (0.5f, 2.6f, 0.085f), (0, 2.3f, 0.055f), (0.85f, 3.6f, 0.08f), (-0.45f, 4.6f, 0.045f), (0.3f, 4.1f, 0.05f), (1.5f, 0, 0.05f) })
        {
            var outward = Vector3.Right.Rotated(Vector3.Back, lat).Rotated(Vector3.Up, lon);
            var land = Cylinder(globe, size, 0.02f, outward * MathF.Sqrt(0.128f * 0.128f - size * size), Paint(new("7f9a56"), 0.8f), size * 0.6f);
            land.Basis = new(new Quaternion(Vector3.Up, outward));
        }
        globe.Step = t => globe.Rotation = new(0, (float)(t * 0.15 % Mathf.Tau), 0);
        // A name plate for visitors, a pen in its holder, and old books.
        Shape(f, new PrismMesh { Size = new(0.08f, 0.07f, 0.34f) }, new(0.42f, 0.795f, -0.92f), brass).Rotation = new(0, Mathf.Pi / 2, 0);
        Box(f, new(0.16f, 0.02f, 0.07f), new(0.74f, 0.77f, -0.28f), dark);
        Rod(f, new(0.76f, 0.775f, -0.28f), new(0.8f, 0.92f, -0.31f), 0.006f, brass);
        foreach (var (i, color) in new[] { "7a2f2a", "2f4a63", "8a6a34" }.Select((c, i) => (i, new Color(c))))
            Box(f, new(0.17f - 0.01f * i, 0.032f, 0.23f - 0.015f * i), new(-0.8f, 0.776f + i * 0.033f, -0.27f), Paint(color, 0.8f)).Rotation = new(0, 0.15f * (i - 1), 0);

        // A high chair with buttons in its back.
        var (chair, leather) = (Chair(f), Paint(new("5a231d"), 0.5f));
        Soft(chair, new(0.48f, 0.1f, 0.46f), 0.045f, new(0, -0.05f, 0.03f), leather);
        Soft(chair, new(0.5f, 0.84f, 0.09f), 0.044f, new(0, 0.42f, 0.305f), leather);
        for (var row = 0; row < 5; row++)
            for (var i = 0; i < 3 - row % 2; i++) Sphere(chair, 0.011f, new(-0.13f + 0.065f * (row % 2) + i * 0.13f, 0.2f + row * 0.13f, 0.262f), brass);
        foreach (var x in new[] { -0.24f, 0.24f }) Soft(chair, new(0.05f, 0.36f, 0.13f), 0.024f, new(x, 0.62f, 0.265f), leather);
        SwivelBase(f, brass);
        f.Tray = new(0.52f, TableTop, -0.3f);
        return SolidDesk(f, screen, 2.36f, TableTop, new(new(0.3f, 0.36f, 0.3f), new(-0.92f, 0.94f, -0.6f)), new(new(0.32f, 0.4f, 0.16f), new(0.92f, 0.96f, -0.59f)));
    }

    /// <summary>Ready for launch: a console that bends around the chair, full of lights and switches.</summary>
    private static Solid[] ControlDesk(Furniture f)
    {
        var (hull, trim, panel) = (Paint(new("55657a"), 0.5f, 0.15f), Paint(new("e08a3c"), 0.6f), Paint(new("252c38"), 0.55f));
        Color[] colors = [new("7fe39a"), new("ffb45e"), Lit, new("ff5d5d")];
        // Lamps in groups that blink in turn. Off is a darker shade of the same colour.
        const int groups = 6;
        var lamps = Enumerable.Range(0, groups).Select(_ => new Sculpt()).ToArray();
        void Lamp(int i, Transform3D at, float size = 0.022f) => lamps[i * 5 % groups].Box(i * 3 % colors.Length, new(size, 0.01f, size), 0.003f, at, null, 1);
        var switches = new Sculpt();

        // The middle has a table for the keyboard, and rises behind it.
        Box(f, new(1.24f, 0.05f, 0.5f), new(0, 0.735f, -0.35f), hull);
        Box(f, new(1.24f, 0.7f, 0.34f), new(0, 0.35f, -0.77f), hull);
        Box(f, new(1.24f, 0.02f, 0.012f), new(0, 0.735f, -0.096f), trim);
        var slope = new Transform3D(new Basis(Vector3.Right, 0.5f), new(0, 0.79f, -0.56f));
        Box(f, new(1.2f, 0.03f, 0.2f), slope.Origin, panel).Basis = slope.Basis;
        for (var i = 0; i < 22; i++) Lamp(i, slope * new Transform3D(Basis.Identity, new(-0.55f + 0.0524f * i, 0.017f, i % 2 * 0.045f)));

        foreach (var side in new[] { -1, 1 })
        {
            var wing = new Transform3D(new Basis(Vector3.Up, -side * 0.65f), new(side * 0.81f, 0, -0.33f));
            void Part(Vector3 size, Vector3 at, Material material, float tilt = 0) => Box(f, size, wing * at, material).Basis = wing.Basis * new Basis(Vector3.Right, tilt);
            Part(new(0.62f, 0.74f, 0.4f), new(0, 0.37f, -0.02f), hull);
            Part(new(0.64f, 0.05f, 0.5f), new(0, 0.755f, 0), hull);
            Part(new(0.64f, 0.02f, 0.012f), new(0, 0.755f, 0.254f), trim);
            Part(new(0.6f, 0.4f, 0.1f), new(0, 0.98f, -0.19f), hull);
            Part(new(0.56f, 0.03f, 0.3f), new(0, 0.795f, 0.06f), panel, 0.12f);
            var board = wing * new Transform3D(new Basis(Vector3.Right, 0.12f), new(0, 0.81f, 0.06f));
            for (var i = 0; i < 21; i++)
            {
                var at = new Vector3(-0.23f + i % 7 * 0.0767f, 0.002f, -0.1f + i / 7 * 0.075f);
                // The big red button has the last corner for itself.
                if (side > 0 && i % 7 > 4 && i / 7 > 0) continue;
                if ((i + side) % 3 == 0) switches.Drum(0, 0.012f, 0.035f, board * new Transform3D(new Basis(Vector3.Right, i % 2 == 0 ? 0.4f : -0.4f), at + new Vector3(0, 0.014f, 0)), 0.003f, 0.007f);
                else Lamp(i + side + 1, board * new Transform3D(Basis.Identity, at), 0.032f);
            }
            if (side < 0) continue;
            var button = board * new Vector3(0.19f, 0.01f, 0.012f);
            Cylinder(f, 0.052f, 0.02f, button, Paint(new("f4d03f"), 0.6f)).Basis = board.Basis;
            Cylinder(f, 0.036f, 0.05f, button, Paint(new("e2362f"), 0.35f, 0, 0.35f)).Basis = board.Basis;
        }

        Box(f, new(1.24f, 0.3f, 0.1f), new(0, 0.81f, -0.88f), hull);
        var screen = Monitor(f, 1.16f, 0.94f, -0.8f, panel, 0.035f, 0.06f);
        // Above it a beam with a row of lamps, and a beacon.
        var above = 0.94f + f.ScreenSize.Y + 0.09f;
        Box(f, new(1.3f, 0.09f, 0.14f), new(0, above, -0.8f), hull);
        Box(f, new(1.3f, 0.012f, 0.15f), new(0, above - 0.05f, -0.8f), trim);
        for (var i = 0; i < 12; i++) Lamp(i + 3, new(new Basis(Vector3.Right, Mathf.Pi / 2), new(-0.55f + 0.1f * i, above, -0.729f)), 0.04f);

        var life = new Moving();
        f.AddChild(life);
        // Left a radar, right how the numbers are doing.
        var radar = new Node3D { Transform = new Transform3D(new Basis(Vector3.Up, 0.65f), Vector3.Zero) };
        life.AddChild(radar);
        radar.Position = new Transform3D(new Basis(Vector3.Up, 0.65f), new(-0.81f, 0, -0.33f)) * new Vector3(0, 1.2f, -0.11f);
        Cylinder(radar, 0.27f, 0.05f, Vector3.Zero, hull).Rotation = new(Mathf.Pi / 2, 0, 0);
        Cylinder(radar, 0.24f, 0.004f, new(0, 0, 0.026f), Paint(new("0c2a1c"), 0.3f, 0, 0.4f)).Rotation = new(Mathf.Pi / 2, 0, 0);
        var green = Paint(new("4be38a"), 0.5f, 0, 1.1f);
        foreach (var r in new[] { 0.08f, 0.155f, 0.232f }) Torus(radar, r, 0.0025f, new(0, 0, 0.029f), green).Rotation = new(Mathf.Pi / 2, 0, 0);
        foreach (var turn in new[] { 0, Mathf.Pi / 2 }) Box(radar, new(0.46f, 0.003f, 0.002f), new(0, 0, 0.029f), green).Rotation = new(0, 0, turn);
        var sweep = new Node3D { Position = new(0, 0, 0.032f) };
        radar.AddChild(sweep);
        Box(sweep, new(0.23f, 0.01f, 0.002f), new(0.115f, 0, 0), green);
        (float Angle, float Far)[] echoes = [(0.7f, 0.17f), (2.4f, 0.11f), (4.1f, 0.2f)];
        var blips = echoes.Select(e => Sphere(radar, 0.013f, new(e.Far * MathF.Cos(e.Angle), e.Far * MathF.Sin(e.Angle), 0.03f), green)).ToArray();
        var wall = new Transform3D(new Basis(Vector3.Up, -0.65f), new(0.81f, 0, -0.33f));
        SideScreen(f, new(0.52f, 0.36f), wall * new Vector3(0, 1.37f - 0.18f, -0.12f), -0.65f, chart: true, hull);

        Cylinder(f, 0.05f, 0.02f, new(0.5f, above + 0.055f, -0.8f), panel);
        var beacon = new Node3D { Position = new(0.5f, above + 0.1f, -0.8f) };
        life.AddChild(beacon);
        Cylinder(beacon, 0.04f, 0.08f, Vector3.Zero, Clear(new(1, 0.6f, 0.15f, 0.5f)));
        Box(beacon, new(0.05f, 0.05f, 0.012f), Vector3.Zero, Paint(new("ffb03a"), 0.4f, 0, 2.5f));
        Shape(f, switches.ToMesh(), Vector3.Zero, Paint(Steel, 0.35f, 0.4f));

        var lit = new MeshInstance3D[groups];
        for (var i = 0; i < groups; i++) f.AddChild(lit[i] = new MeshInstance3D { Mesh = lamps[i].ToMesh() });
        void Light(int group, bool on)
        {
            var slots = lamps[group].Slots;
            for (var i = 0; i < slots.Length; i++) lit[group].SetSurfaceOverrideMaterial(i, on ? Paint(colors[slots[i]], 0.5f, 0, 1.6f) : Paint(colors[slots[i]].Darkened(0.65f), 0.5f));
        }
        var was = Enumerable.Repeat(-1, groups).ToArray();
        life.Step = t =>
        {
            var angle = (float)(t * 1.6 % Mathf.Tau);
            sweep.Rotation = new(0, 0, -angle);
            for (var i = 0; i < blips.Length; i++)
            {
                // Brightest just after the beam has passed, then it fades by shrinking.
                var since = Mathf.PosMod(angle + echoes[i].Angle, Mathf.Tau) / Mathf.Tau;
                blips[i].Scale = Vector3.One * MathF.Max(0.15f, 1 - since);
            }
            beacon.Rotation = new(0, (float)(t * 4 % Mathf.Tau), 0);
            for (var i = 0; i < groups; i++)
            {
                var on = t * (0.5 + 0.13 * i) % 1 < 0.6 ? 1 : 0;
                if (on != was[i]) Light(i, (was[i] = on) == 1);
            }
        };

        Keys(f, panel, Paint(new("c9d1dc"), 0.6f));
        var (seat, cloth) = (Chair(f), Paint(new("2f3745"), 0.8f));
        Soft(seat, new(0.48f, 0.1f, 0.46f), 0.04f, new(0, -0.05f, 0.03f), cloth);
        Soft(seat, new(0.46f, 0.56f, 0.08f), 0.038f, new(0, 0.3f, 0.3f), cloth);
        Soft(seat, new(0.3f, 0.15f, 0.08f), 0.036f, new(0, 0.7f, 0.31f), trim);
        foreach (var x in new[] { -0.09f, 0.09f }) Rod(seat, new(x, 0.55f, 0.31f), new(x, 0.65f, 0.31f), 0.011f, Paint(Steel, 0.35f, 0.4f));
        foreach (var x in new[] { -0.17f, 0.17f }) Box(seat, new(0.03f, 0.45f, 0.083f), new(x, 0.3f, 0.3f), trim);
        Turned(f, [(0, 0), (0.27f, 0), (0.27f, 0.03f), (0.2f, 0.05f), (0.09f, 0.08f), (0.09f, f.Seat.Y - 0.1f), (0, f.Seat.Y - 0.1f)], new(0, 0, f.Seat.Z), hull);
        f.Tray = new(-0.312f, TableTop, -0.21f);
        return SolidDesk(f, screen, 1.24f, TableTop, new(new(0.6f, 1.45f, 0.75f), new(-0.9f, 0.725f, -0.4f)), new(new(0.6f, 1.4f, 0.75f), new(0.9f, 0.7f, -0.4f)));
    }
}
