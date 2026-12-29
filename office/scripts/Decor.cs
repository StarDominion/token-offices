using System;
using Godot;

namespace AiOffice;

/// <summary>The pieces that are there to look nice or to have fun with.</summary>
public static partial class Catalog
{
    private static readonly Color Soil = new("4a3a30"), Clay = new("b5654a"), Gold = new("d9ac4e");

    /// <summary>Leaves that fan out from one spot.</summary>
    private static void Tuft(Node3D parent, Vector3 at, int leaves, Vector3 scale, float turn = 0)
    {
        for (var i = 0; i < leaves; i++)
        {
            var pivot = new Node3D { Position = at, Rotation = new(0, turn + Mathf.Tau * i / leaves + i % 3 * 0.2f, 0), Scale = scale };
            parent.AddChild(pivot);
            var leaf = Sphere(pivot, 0.5f, new(0.225f, 0.25f, 0), Paint(Leaf.Lightened(0.07f * (i % 3)), 0.8f));
            leaf.Scale = new(0.12f, 0.6f, 0.2f);
            leaf.Rotation = new(0, 0, -0.45f * (0.7f + 0.25f * (i % 2)));
        }
    }

    private static StandardMaterial3D Clear(Color color) =>
        new() { AlbedoColor = color, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.1f };

    // ---- decoration ------------------------------------------------------------------------------

    private static Solid[] Cactus(Node3D f)
    {
        Cylinder(f, 0.11f, 0.2f, new(0, 0.1f, 0), Paint(Clay, 0.9f), 0.15f);
        Cylinder(f, 0.165f, 0.05f, new(0, 0.215f, 0), Paint(Clay, 0.9f));
        Cylinder(f, 0.145f, 0.02f, new(0, 0.235f, 0), Paint(Soil));
        var (green, rib) = (Paint(new("4c8a5c"), 0.8f), Paint(new("7fb487"), 0.8f));
        Capsule(f, 0.08f, 0.66f, new(0, 0.53f, 0), green);
        for (var i = 0; i < 8; i++)
        {
            var outward = Vector3.Right.Rotated(Vector3.Up, Mathf.Tau * (i + 0.5f) / 8) * 0.074f;
            Capsule(f, 0.011f, 0.52f, outward + new Vector3(0, 0.51f, 0), rib);
        }
        foreach (var (side, y, up) in new[] { (1, 0.5f, 0.24f), (-1, 0.4f, 0.2f) })
        {
            Capsule(f, 0.042f, 0.2f, new(side * 0.1f, y, 0), green).Rotation = new(0, 0, Mathf.Pi / 2);
            Capsule(f, 0.042f, up, new(side * 0.165f, y + up / 2 - 0.042f, 0), green);
        }
        for (var i = 0; i < 5; i++)
            Sphere(f, 0.026f, Vector3.Right.Rotated(Vector3.Up, Mathf.Tau * i / 5) * 0.03f + new Vector3(0, 0.865f, 0), Paint(new("e77a9b"), 0.8f));
        Sphere(f, 0.02f, new(0, 0.88f, 0), Paint(new("f4d06a"), 0.8f));
        return [new(new(0.42f, 0.9f, 0.34f), new(0, 0.45f, 0))];
    }

    /// <summary>Long and low enough to look over, for dividing a room.</summary>
    private static Solid[] Planter(Node3D f)
    {
        Box(f, new(1.84f, 0.05f, 0.32f), new(0, 0.025f, 0), Paint(Dark));
        Box(f, new(1.92f, 0.4f, 0.4f), new(0, 0.25f, 0), Paint(Wood, 0.6f));
        foreach (var y in new[] { 0.17f, 0.31f }) Box(f, new(1.925f, 0.012f, 0.405f), new(0, y, 0), Paint(Wood.Darkened(0.35f), 0.8f));
        Box(f, new(1.84f, 0.02f, 0.32f), new(0, 0.448f, 0), Paint(Soil));
        for (var i = 0; i < 6; i++)
        {
            var tall = i % 2 == 0 ? 1.05f : 0.75f;
            Tuft(f, new(-0.75f + i * 0.3f, 0.43f, 0), 7, new(0.5f, tall, 0.5f), i * 0.7f);
        }
        return [new(new(1.92f, 0.95f, 0.42f), new(0, 0.475f, 0))];
    }

    private static Solid[] Aquarium(Node3D f)
    {
        const float bottom = 0.72f, top = 1.26f;
        var frame = Paint(Dark, 0.5f, 0.2f);
        Box(f, new(1.38f, 0.66f, 0.4f), new(0, 0.37f, 0), Paint(Wood, 0.6f));
        Box(f, new(1.3f, 0.06f, 0.34f), new(0, 0.03f, 0), frame);
        foreach (var x in new[] { -0.34f, 0.34f })
        {
            Box(f, new(0.65f, 0.58f, 0.01f), new(x, 0.37f, -0.203f), Paint(Wood.Lightened(0.12f), 0.6f));
            Box(f, new(0.02f, 0.12f, 0.02f), new(x * 0.18f, 0.42f, -0.215f), frame);
        }
        Box(f, new(1.42f, 0.03f, 0.44f), new(0, bottom - 0.005f, 0), frame);
        Box(f, new(1.42f, 0.06f, 0.44f), new(0, top + 0.03f, 0), frame);
        Box(f, new(1.3f, 0.01f, 0.3f), new(0, top - 0.005f, 0), Paint(new("d8f4ff"), 0.5f, 0, 1.5f)).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        Box(f, new(1.36f, top - bottom, 0.38f), new(0, (bottom + top) / 2, 0), Clear(new(0.35f, 0.72f, 0.92f, 0.28f))).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

        // Sand, stones and weeds.
        Box(f, new(1.34f, 0.05f, 0.36f), new(0, bottom + 0.035f, 0), Paint(new("dcc796"), 1));
        foreach (var (x, z, r) in new[] { (0.36f, 0.05f, 0.1f), (0.48f, -0.03f, 0.07f), (-0.08f, 0.08f, 0.06f) })
            Sphere(f, r, new(x, bottom + 0.07f, z), Paint(Metal, 0.9f)).Scale = new(1.2f, 0.8f, 0.9f);
        for (var i = 0; i < 7; i++)
        {
            var (x, tall) = (i < 4 ? -0.58f + i * 0.07f : i * 0.06f, 0.2f + 0.07f * (i * 3 % 4));
            Capsule(f, 0.013f, tall, new(x, bottom + 0.05f + tall / 2, 0.06f - 0.05f * (i % 3)), Paint(Leaf.Lightened(0.1f * (i % 2)), 0.8f)).Rotation = new(0, 0, 0.12f * (i % 3 - 1));
        }

        Color[] colors = [new("f28a3c"), new("f4c93f"), new("e2566a"), new("f28a3c"), new("6c7fe0")];
        var fish = new Node3D[colors.Length];
        var tank = new Moving();
        for (var i = 0; i < fish.Length; i++)
        {
            var paint = Paint(colors[i], 0.4f);
            tank.AddChild(fish[i] = new Node3D());
            Sphere(fish[i], 0.05f, Vector3.Zero, paint).Scale = new(0.42f, 0.75f, 1.1f);
            Shape(fish[i], new PrismMesh { Size = new(0.07f, 0.05f, 0.008f) }, new(0, 0, 0.065f), paint).Rotation = new(-Mathf.Pi / 2, 0, Mathf.Pi / 2);
            foreach (var x in new[] { -0.017f, 0.017f }) Sphere(fish[i], 0.007f, new(x, 0.01f, -0.035f), Paint(Dark));
        }
        tank.Step = t =>
        {
            for (var i = 0; i < fish.Length; i++)
            {
                // Each swims its own long rounds, half of them the other way.
                var way = i % 2 == 0 ? 1 : -1;
                var a = way * (float)(t * (0.35 + 0.08 * i) % Mathf.Tau) + i * 1.9f;
                var (wide, deep) = (0.56f - 0.05f * i, 0.09f);
                fish[i].Position = new(wide * MathF.Cos(a), bottom + 0.17f + 0.075f * i + 0.02f * (float)Math.Sin(t * 0.9 + i), deep * MathF.Sin(a));
                var (dx, dz) = (-way * wide * MathF.Sin(a), way * deep * MathF.Cos(a));
                fish[i].Rotation = new(0, MathF.Atan2(-dx, -dz) + 0.18f * (float)Math.Sin(t * 9 + i), 0);
            }
        };
        f.AddChild(tank);
        return [new(new(1.42f, 1.32f, 0.44f), new(0, 0.66f, 0))];
    }

    private static Solid[] Sculpture(Node3D f)
    {
        Box(f, new(0.62f, 0.06f, 0.62f), new(0, 0.03f, 0), Paint(Pale));
        Box(f, new(0.5f, 0.68f, 0.5f), new(0, 0.38f, 0), Paint(Pale));
        Box(f, new(0.58f, 0.05f, 0.58f), new(0, 0.735f, 0), Paint(Pale));
        Box(f, new(0.24f, 0.07f, 0.01f), new(0, 0.5f, -0.252f), Paint(Gold, 0.35f, 0.4f));
        Cylinder(f, 0.12f, 0.05f, new(0, 0.785f, 0), Paint(Dark, 0.4f, 0.3f));
        Cylinder(f, 0.02f, 0.1f, new(0, 0.85f, 0), Paint(Dark, 0.4f, 0.3f));
        // Three rings inside one another, around a ball.
        foreach (var (radius, turn) in new[] { (0.33f, new Vector3(Mathf.Pi / 2, 0.3f, 0)), (0.26f, new Vector3(Mathf.Pi / 2, 1.5f, 0)), (0.19f, new Vector3(0.45f, 0, 0.35f)) })
            Shape(f, new TorusMesh { InnerRadius = radius - 0.045f, OuterRadius = radius, Rings = 40, RingSegments = 12 }, new(0, 1.2f, 0), Paint(Gold, 0.3f, 0.4f)).Rotation = turn;
        Sphere(f, 0.09f, new(0, 1.2f, 0), Paint(Accent, 0.35f, 0.2f));
        return [new(new(0.62f, 0.76f, 0.62f), new(0, 0.38f, 0)), new(new(0.6f, 0.76f, 0.6f), new(0, 1.15f, 0))];
    }

    /// <summary>Shows the time of this computer.</summary>
    private static Solid[] WallClock(Node3D f)
    {
        const float middle = 1.85f, wall = Plan.CellSize / 2 - Plan.Thick / 2;
        var clock = new Moving { Position = new(0, middle, wall) };
        f.AddChild(clock);
        var (dark, red) = (Paint(Dark, 0.5f), Paint(new("d0483a"), 0.5f));
        Cylinder(clock, 0.25f, 0.045f, new(0, 0, -0.0225f), dark).Rotation = new(Mathf.Pi / 2, 0, 0);
        Cylinder(clock, 0.225f, 0.006f, new(0, 0, -0.046f), Paint(new("fafbfc"), 0.6f)).Rotation = new(Mathf.Pi / 2, 0, 0);

        // Something on the dial that turns around its middle. Seen from the front, a larger Z is later.
        Node3D Hand(float width, float from, float to, float z, Material paint)
        {
            var pivot = new Node3D { Position = new(0, 0, z) };
            clock.AddChild(pivot);
            Box(pivot, new(width, to - from, 0.004f), new(0, (from + to) / 2, 0), paint);
            return pivot;
        }
        for (var i = 0; i < 12; i++) Hand(i % 3 == 0 ? 0.016f : 0.008f, i % 3 == 0 ? 0.17f : 0.185f, 0.21f, -0.05f, dark).Rotation = new(0, 0, Mathf.Tau * i / 12);
        var (hours, minutes, seconds) = (Hand(0.02f, -0.03f, 0.115f, -0.053f, dark), Hand(0.013f, -0.03f, 0.18f, -0.058f, dark), Hand(0.005f, -0.05f, 0.195f, -0.063f, red));
        Cylinder(clock, 0.014f, 0.02f, new(0, 0, -0.058f), red).Rotation = new(Mathf.Pi / 2, 0, 0);
        clock.Step = _ =>
        {
            var now = DateTime.Now.TimeOfDay;
            hours.Rotation = new(0, 0, Mathf.Tau * (float)(now.TotalHours % 12 / 12));
            minutes.Rotation = new(0, 0, Mathf.Tau * (float)(now.TotalMinutes % 60 / 60));
            seconds.Rotation = new(0, 0, Mathf.Tau * now.Seconds / 60);
        };
        return [new(new(0.5f, 0.5f, 0.07f), new(0, middle, wall - 0.035f))];
    }

    // ---- break room ------------------------------------------------------------------------------

    private static Solid[] Armchair(Node3D f)
    {
        var (cloth, cushion) = (Paint(new("c08a3e"), 0.95f), Paint(new("d29d50"), 0.95f));
        foreach (var x in new[] { -0.36f, 0.36f }) foreach (var z in new[] { -0.32f, 0.32f }) Cylinder(f, 0.018f, 0.12f, new(x, 0.06f, z), Paint(Wood, 0.5f), 0.026f);
        Box(f, new(0.88f, 0.26f, 0.82f), new(0, 0.25f, 0), cloth);
        Box(f, new(0.88f, 0.62f, 0.18f), new(0, 0.62f, 0.33f), cloth);
        foreach (var x in new[] { -0.37f, 0.37f }) Box(f, new(0.14f, 0.3f, 0.74f), new(x, 0.48f, -0.04f), cloth);
        Box(f, new(0.59f, 0.14f, 0.62f), new(0, 0.44f, -0.08f), cushion);
        Box(f, new(0.5f, 0.34f, 0.1f), new(0, 0.69f, 0.21f), cushion).Rotation = new(0.14f, 0, 0);
        return [new(new(0.88f, 0.93f, 0.84f), new(0, 0.465f, 0))];
    }

    private static Solid[] BeanBag(Node3D f)
    {
        var cloth = Paint(new("7c6bb0"), 0.95f);
        Sphere(f, 0.44f, new(0, 0.25f, 0), cloth).Scale = new(1, 0.57f, 0.98f);
        Sphere(f, 0.42f, new(0, 0.42f, 0.19f), cloth).Scale = new(1, 0.98f, 0.56f);
        Cylinder(f, 0.05f, 0.05f, new(0, 0.84f, 0.19f), Paint(new("9585c6"), 0.95f), 0.03f);
        return [new(new(0.8f, 0.5f, 0.8f), new(0, 0.25f, 0)), new(new(0.7f, 0.3f, 0.4f), new(0, 0.65f, 0.19f))];
    }

    private static Solid[] Flowers(Node3D f)
    {
        Cylinder(f, 0.21f, 0.03f, new(0, 0.535f, 0), Paint(Wood, 0.5f));
        Cylinder(f, 0.022f, 0.52f, new(0, 0.26f, 0), Paint(Dark));
        Cylinder(f, 0.14f, 0.02f, new(0, 0.01f, 0), Paint(Dark));
        Cylinder(f, 0.045f, 0.13f, new(0, 0.615f, 0), Paint(new("6fa3b8"), 0.3f), 0.07f);
        Cylinder(f, 0.07f, 0.07f, new(0, 0.715f, 0), Paint(new("6fa3b8"), 0.3f), 0.04f);
        Color[] colors = [new("e77a9b"), new("f4d06a"), new("f3f1ec"), new("e08a5b"), new("b08ad6"), new("e77a9b")];
        for (var i = 0; i < colors.Length; i++)
        {
            // The first stands upright in the middle, the others lean outwards around it.
            var (lean, tall) = (i == 0 ? 0 : 0.38f, i == 0 ? 0.3f : 0.23f + 0.03f * (i % 2));
            var stem = new Node3D { Position = new(0, 0.72f, 0), Basis = new Basis(Vector3.Up, Mathf.Tau * i / 5) * new Basis(Vector3.Forward, lean) };
            f.AddChild(stem);
            Cylinder(stem, 0.005f, tall, new(0, tall / 2, 0), Paint(Leaf));
            for (var petal = 0; petal < 5; petal++)
                Sphere(stem, 0.026f, Vector3.Right.Rotated(Vector3.Up, Mathf.Tau * petal / 5) * 0.03f + new Vector3(0, tall, 0), Paint(colors[i], 0.8f)).Scale = new(1, 0.6f, 1);
            Sphere(stem, 0.018f, new(0, tall + 0.012f, 0), Paint(i == 1 ? Accent : Gold, 0.8f));
        }
        return [new(new(0.42f, 0.55f, 0.42f), new(0, 0.275f, 0)), new(new(0.3f, 0.5f, 0.3f), new(0, 0.8f, 0))];
    }

    private static Solid[] Arcade(Node3D f)
    {
        var (body, side, black) = (Paint(new("2b2f45"), 0.5f), Paint(new("c8503f"), 0.5f), Paint(new("0b0d12"), 0.3f));
        Box(f, new(0.7f, 0.92f, 0.76f), new(0, 0.46f, 0.04f), body);
        Box(f, new(0.7f, 0.9f, 0.46f), new(0, 1.36f, 0.19f), body);
        foreach (var x in new[] { -0.365f, 0.365f })
        {
            Box(f, new(0.03f, 0.98f, 0.82f), new(x, 0.49f, 0.02f), side);
            Box(f, new(0.03f, 0.88f, 0.58f), new(x, 1.4f, 0.14f), side);
        }
        Box(f, new(0.4f, 0.4f, 0.01f), new(0, 0.42f, -0.345f), Paint(Dark));
        foreach (var x in new[] { -0.07f, 0.07f }) Box(f, new(0.03f, 0.07f, 0.01f), new(x, 0.48f, -0.353f), Paint(Gold, 0.5f, 0, 1));
        Box(f, new(0.68f, 0.2f, 0.12f), new(0, 1.72f, -0.08f), Paint(new("ffcf5c"), 0.5f, 0, 1.2f));
        foreach (var (x, wide) in new[] { (-0.2f, 0.12f), (-0.03f, 0.16f), (0.18f, 0.18f) }) Box(f, new(wide, 0.07f, 0.004f), new(x, 1.72f, -0.142f), side);

        // Stick and buttons, on a board that slopes towards the player.
        var board = new Node3D { Position = new(0, 0.96f, -0.24f), Rotation = new(-0.16f, 0, 0) };
        f.AddChild(board);
        Box(board, new(0.7f, 0.06f, 0.38f), Vector3.Zero, Paint(Dark, 0.5f));
        Cylinder(board, 0.01f, 0.1f, new(0.17f, 0.07f, -0.04f), Paint(Metal, 0.4f, 0.5f));
        Sphere(board, 0.03f, new(0.17f, 0.13f, -0.04f), Paint(new("e2566a"), 0.35f));
        Color[] buttons = [new("6fe3f0"), new("ffcf5c"), new("7fe39a")];
        for (var i = 0; i < 6; i++) Cylinder(board, 0.022f, 0.02f, new(-0.04f - 0.075f * (i % 3), 0.035f, -0.08f + 0.075f * (i / 3)), Paint(buttons[i % 3], 0.4f, 0, 0.6f));

        // The game: invaders that march to and fro above a small ship.
        Box(f, new(0.62f, 0.5f, 0.02f), new(0, 1.32f, -0.05f), black);
        var game = new Moving { Position = new(0, 1.32f, -0.063f) };
        f.AddChild(game);
        var invaders = new Node3D();
        game.AddChild(invaders);
        for (var i = 0; i < 12; i++)
        {
            var (x, y) = (-0.15f + 0.1f * (i % 4), 0.17f - 0.08f * (i / 4));
            Box(invaders, new(0.05f, 0.03f, 0.004f), new(x, y, 0), Paint(buttons[i / 4], 0.5f, 0, 1.5f));
            foreach (var leg in new[] { -0.018f, 0.018f }) Box(invaders, new(0.012f, 0.014f, 0.004f), new(x + leg, y - 0.021f, 0), Paint(buttons[i / 4], 0.5f, 0, 1.5f));
        }
        var ship = Box(game, new(0.07f, 0.02f, 0.004f), new(0, -0.2f, 0), Paint(new("eef1f6"), 0.5f, 0, 1.5f));
        var shot = Box(game, new(0.006f, 0.03f, 0.004f), Vector3.Zero, Paint(new("eef1f6"), 0.5f, 0, 1.5f));
        game.Step = t =>
        {
            // In steps, like the real one.
            var beat = (int)(t * 2 % 12);
            invaders.Position = new(0.02f * (beat < 6 ? beat - 3 : 9 - beat), 0, 0);
            ship.Position = new(0.2f * (float)Math.Sin(t * 1.3), -0.2f, 0);
            // A shot flies up from where the ship was when it was fired.
            var since = t * 1.6 % 1;
            shot.Position = new(0.2f * (float)Math.Sin((t - since / 1.6) * 1.3), -0.18f + 0.16f * (float)since, 0);
        };
        return [new(new(0.76f, 0.98f, 0.84f), new(0, 0.49f, 0.01f)), new(new(0.76f, 0.88f, 0.6f), new(0, 1.4f, 0.13f))];
    }

    /// <summary>Low enough for a painting above it.</summary>
    private static Solid[] Fireplace(Node3D f)
    {
        var (brick, light, soot) = (Paint(new("a3604c"), 0.95f), Paint(new("bb7a63"), 0.95f), Paint(new("1d1a1a"), 1));
        Box(f, new(1.4f, 0.05f, 0.46f), new(0, 0.025f, 0), Paint(Metal, 0.9f));
        Box(f, new(1.3f, 0.8f, 0.04f), new(0, 0.45f, 0.2f), soot);
        foreach (var x in new[] { -0.52f, 0.52f }) Box(f, new(0.28f, 0.84f, 0.4f), new(x, 0.46f, 0.01f), brick);
        Box(f, new(0.78f, 0.2f, 0.4f), new(0, 0.78f, 0.01f), brick);
        // Some bricks stand out a little, in a lighter colour.
        for (var row = 0; row < 7; row++)
            foreach (var x in new[] { -0.52f, 0.52f })
                Box(f, new(0.13f, 0.08f, 0.012f), new(x + (row % 2 == 0 ? -0.065f : 0.065f), 0.12f + row * 0.115f, -0.192f), light);
        for (var i = 0; i < 5; i++) Box(f, new(0.09f, 0.17f, 0.012f), new(-0.28f + i * 0.14f, 0.78f, -0.192f), light);
        Box(f, new(1.46f, 0.05f, 0.48f), new(0, 0.905f, 0), Paint(Wood, 0.5f));
        foreach (var (x, tall) in new[] { (0.55f, 0.14f), (0.62f, 0.09f) })
        {
            Cylinder(f, 0.022f, tall, new(x, 0.93f + tall / 2, -0.06f), Paint(Pale, 0.6f));
            Sphere(f, 0.012f, new(x, 0.945f + tall, -0.06f), Paint(new("ffc861"), 0.5f, 0, 2)).Scale = new(0.7f, 1.5f, 0.7f);
        }

        foreach (var (x, y, z, turn) in new[] { (-0.08f, 0.1f, -0.03f, 0.2f), (0.1f, 0.1f, 0.06f, -0.25f), (0.01f, 0.18f, 0.02f, 0.5f) })
            Cylinder(f, 0.05f, 0.42f, new(x, y, z), Paint(new("5a4030"), 0.95f)).Rotation = new(0, turn, Mathf.Pi / 2);
        var fire = new Moving { Position = new(0, 0.18f, 0.02f) };
        f.AddChild(fire);
        var flames = new Node3D[7];
        for (var i = 0; i < flames.Length; i++)
        {
            var (tall, inner) = (0.34f - 0.045f * Math.Abs(i % 5 - 2), i >= 5);
            fire.AddChild(flames[i] = new Node3D { Position = inner ? new(i == 5 ? -0.05f : 0.07f, 0, -0.06f) : new(-0.18f + i * 0.09f, 0, 0.02f * (i % 2)) });
            if (inner) tall = 0.19f;
            Cylinder(flames[i], inner ? 0.045f : 0.06f, tall, new(0, tall / 2, 0), Paint(inner ? new("ffd76a") : new("ff8a3c"), 0.6f, 0, inner ? 2.2f : 1.7f), 0.002f)
                .CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        var glow = new OmniLight3D { Position = new(0, 0.2f, -0.3f), LightColor = new("ff9a4d"), OmniRange = 3.5f };
        fire.AddChild(glow);
        fire.Step = t =>
        {
            for (var i = 0; i < flames.Length; i++)
            {
                var lick = (float)(Math.Sin(t * (6 + i) + i * 2) * 0.6 + Math.Sin(t * 11.3 + i * 5) * 0.4);
                flames[i].Scale = new(1, 1 + 0.25f * lick, 1);
                flames[i].Rotation = new(0, 0, 0.12f * (float)Math.Sin(t * 3.1 + i * 1.7));
            }
            glow.LightEnergy = 0.8f + 0.1f * (float)(Math.Sin(t * 7.3) + 0.5 * Math.Sin(t * 12.7));
        };
        return [new(new(1.46f, 0.93f, 0.48f), new(0, 0.465f, 0))];
    }
}
