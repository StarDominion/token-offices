using System;
using System.Collections.Generic;
using Godot;

namespace AiOffice;

/// <summary>
/// What a robot looks like. Every part is one mesh around the joint it turns on, and all robots share the
/// meshes. The front is -Z.
/// <para>
/// The poses in RobotLife.cs count on these measures: hips at 0, shoulders at (0.225, 0.38), the head's joint
/// at 0.68, fists of radius 0.06 at 0.39 below the shoulder, and soles 0.48 below the hips.
/// </para>
/// </summary>
public static class RobotModel
{
    public enum Part { Torso, Head, Eye, LeftArm, RightArm, LeftLeg, RightLeg }

    private const int Shell = 0, Paint = 1, Joint = 2, Dark = 3, Metal = 4, Glow = 5;

    private static readonly Dictionary<Part, (ArrayMesh Mesh, int[] Slots)> Meshes = new();

    /// <summary>The materials of one robot: its own colour, and the light that shows its state.</summary>
    public static Material[] Materials(Material paint, Material glow) =>
    [
        Catalog.Paint(new("eef1f6"), 0.35f), paint, Catalog.Paint(new("434a59"), 0.5f, 0.4f),
        Catalog.Paint(new("12151d"), 0.15f), Catalog.Paint(new("a4adbc"), 0.32f, 0.55f), glow,
    ];

    public static MeshInstance3D Add(Node3D parent, Part part, Material[] materials)
    {
        if (!Meshes.TryGetValue(part, out var made))
        {
            var s = new Sculpt();
            switch (part)
            {
                case Part.Torso: Torso(s); break;
                case Part.Head: Head(s); break;
                case Part.Eye: Eye(s); break;
                case Part.LeftArm: Arm(s, -1); break;
                case Part.RightArm: Arm(s, 1); break;
                case Part.LeftLeg: Leg(s, -1); break;
                case Part.RightLeg: Leg(s, 1); break;
            }
            Meshes[part] = made = (s.ToMesh(), s.Slots);
        }
        var node = new MeshInstance3D { Mesh = made.Mesh };
        for (var i = 0; i < made.Slots.Length; i++) node.SetSurfaceOverrideMaterial(i, materials[made.Slots[i]]);
        parent.AddChild(node);
        return node;
    }

    // ---- placing ---------------------------------------------------------------------------------

    private static Transform3D At(float x, float y, float z) => new(Basis.Identity, new(x, y, z));

    /// <summary>For plates: on the front, looking forward.</summary>
    private static Transform3D Front(float x, float y, float z) => new(new Basis(Vector3.Up, Mathf.Pi), new(x, y, z));

    /// <summary>For round things: their axis points sideways, away from the middle.</summary>
    private static Transform3D Across(float side, float x, float y, float z) => new(new Basis(Vector3.Back, -side * Mathf.Pi / 2), new(x, y, z));

    /// <summary>For round things: their axis points forward (-1) or back (1).</summary>
    private static Transform3D Along(float way, float x, float y, float z) => new(new Basis(Vector3.Right, way * Mathf.Pi / 2), new(x, y, z));

    private static Transform3D Squash(Transform3D place, float x, float y, float z) => place * new Transform3D(Basis.FromScale(new(x, y, z)), Vector3.Zero);

    /// <summary>A screw head with a slot.</summary>
    private static void Screw(Sculpt s, Transform3D place, float radius = 0.008f)
    {
        s.Drum(Metal, radius, 0.006f, place, 0.002f);
        s.Box(Dark, new(radius * 1.4f, 0.002f, radius * 0.35f), 0.0005f, place.TranslatedLocal(new(0, 0.0028f, 0)), null, 1);
    }

    // ---- parts -----------------------------------------------------------------------------------

    private static void Torso(Sculpt s)
    {
        static Vector3 Oval(Vector3 p) => new(p.X, p.Y, p.Z * 0.8f);

        // Hips and a waist that looks as if it could bend.
        s.Box(Joint, new(0.25f, 0.09f, 0.19f), 0.042f, At(0, 0.045f, 0));
        s.Plate(Paint, new(0.1f, 0.05f), 0.02f, 0.012f, Front(0, 0.05f, -0.09f));
        s.Bellows(Joint, 0.128f, 0.014f, 0.08f, 0.16f, 3, At(0, 0, 0), Oval);

        // The chest narrows towards the waist.
        static Vector3 Taper(Vector3 p)
        {
            var wide = 0.82f + 0.18f * Mathf.SmoothStep(-0.17f, 0.06f, p.Y);
            return new(p.X * wide, p.Y, p.Z * wide);
        }
        s.Box(Shell, new(0.37f, 0.33f, 0.285f), 0.085f, At(0, 0.31f, 0), Taper, 4);
        s.Hoop(Paint, new(0.316f, 0.246f), 0.09f, 0.042f, new(new Basis(Vector3.Right, -Mathf.Pi / 2), new(0, 0.156f, 0)), 0.008f);
        s.Lathe(Paint, [(0.105f, 0.45f), (0.105f, 0.474f), (0.097f, 0.487f), (0.075f, 0.492f), (0.05f, 0.492f)], At(0, 0, 0), Oval);
        s.Bellows(Joint, 0.055f, 0.01f, 0.485f, 0.565f, 3, At(0, 0, 0));

        // A panel on the chest with a lamp in the colour of the robot's state.
        s.Plate(Joint, new(0.2f, 0.155f), 0.045f, 0.022f, Front(0, 0.325f, -0.125f));
        s.Plate(Paint, new(0.182f, 0.137f), 0.037f, 0.027f, Front(0, 0.325f, -0.125f), 0.006f);
        s.Drum(Dark, 0.038f, 0.012f, Along(-1, 0, 0.342f, -0.151f));
        s.Ring(Metal, 0.038f, 0.006f, Along(-1, 0, 0.342f, -0.155f));
        s.Ball(Glow, 0.027f, Squash(Along(-1, 0, 0.342f, -0.156f), 1, 0.4f, 1));
        for (var i = -1; i <= 1; i++) s.Box(Dark, new(0.022f, 0.008f, 0.008f), 0.003f, At(i * 0.03f, 0.281f, -0.152f), null, 1);
        foreach (var x in new[] { -0.074f, 0.074f })
            foreach (var y in new[] { 0.276f, 0.374f }) Screw(s, Along(-1, x, y, -0.153f), 0.007f);

        foreach (var side in new[] { -1f, 1f })
        {
            // Sockets for the arms and legs, and cooling slots under the arms.
            s.Drum(Joint, 0.068f, 0.03f, Across(side, side * 0.176f, 0.38f, 0));
            s.Drum(Joint, 0.05f, 0.03f, Across(side, side * 0.122f, 0.03f, 0));
            for (var i = 0; i < 3; i++) s.Box(Dark, new(0.012f, 0.009f, 0.09f), 0.004f, At(side * (0.164f + i * 0.004f), 0.242f + i * 0.02f, 0), null, 1);
            // Hoses from the back to the hips.
            s.Hose(Joint, 0.011f, new(side * 0.07f, 0.25f, 0.17f), new(side * 0.105f, 0.19f, 0.178f), new(side * 0.115f, 0.12f, 0.135f), new(side * 0.1f, 0.05f, 0.075f));
            s.Drum(Metal, 0.016f, 0.016f, At(side * 0.071f, 0.232f, 0.172f), 0.003f);
        }

        // Backpack with a fan. It must stay in front of the chair's back.
        s.Box(Paint, new(0.23f, 0.21f, 0.09f), 0.032f, At(0, 0.335f, 0.152f));
        s.Drum(Dark, 0.058f, 0.006f, Along(1, 0, 0.348f, 0.198f));
        s.Ring(Metal, 0.058f, 0.005f, Along(1, 0, 0.348f, 0.2f));
        s.Ring(Metal, 0.036f, 0.0025f, Along(1, 0, 0.348f, 0.202f));
        for (var i = 0; i < 3; i++)
            s.Box(Metal, new(0.112f, 0.005f, 0.004f), 0.0015f, new(new Basis(Vector3.Back, Mathf.Pi * i / 3), new(0, 0.348f, 0.202f)), null, 1);
        s.Drum(Metal, 0.013f, 0.008f, Along(1, 0, 0.348f, 0.203f), 0.003f);
        for (var i = 0; i < 2; i++) s.Box(Dark, new(0.1f, 0.008f, 0.006f), 0.003f, At(0, 0.256f + i * 0.016f, 0.196f), null, 1);
        foreach (var side in new[] { -1f, 1f })
        {
            Screw(s, Along(1, side * 0.088f, 0.262f, 0.197f));
            s.Ball(Glow, 0.008f, Squash(Along(1, side * 0.084f, 0.415f, 0.196f), 1, 0.6f, 1));
        }
    }

    private static void Head(Sculpt s)
    {
        s.Box(Shell, new(0.5f, 0.335f, 0.325f), 0.145f, At(0, 0, 0), null, 6);
        // A stripe over the top and down the back, with a dark seam on both sides.
        s.Hoop(Joint, new(0.33f, 0.34f), 0.147f, 0.1f, new(new Basis(Vector3.Up, Mathf.Pi / 2), new(-0.05f, 0, 0)), 0.002f);
        s.Hoop(Paint, new(0.336f, 0.347f), 0.15f, 0.084f, new(new Basis(Vector3.Up, Mathf.Pi / 2), new(-0.042f, 0, 0)));

        // The face is a bowed sheet of dark glass in a frame.
        static Vector3 Bow(Vector3 p) => p with { Z = p.Z - 0.9f * p.X * p.X - 0.6f * p.Y * p.Y };
        s.Plate(Dark, new(0.4f, 0.225f), 0.1f, 0.078f, Front(0, 0, -0.1f), 0.014f, Bow);
        s.Frame(Joint, new(0.436f, 0.261f), 0.118f, 0.026f, 0.066f, Front(0, 0, -0.1f), 0.006f, Bow);

        // A service hatch at the back, which is the side the user mostly sees.
        s.Plate(Joint, new(0.23f, 0.12f), 0.035f, 0.032f, At(0, -0.015f, 0.145f), 0.005f);
        for (var i = 0; i < 4; i++) s.Box(Metal, new(0.13f, 0.011f, 0.01f), 0.004f, At(0, -0.048f + i * 0.022f, 0.177f), null, 1);
        foreach (var x in new[] { -0.092f, 0.092f })
            foreach (var y in new[] { -0.053f, 0.023f }) Screw(s, Along(1, x, y, 0.178f));

        foreach (var side in new[] { -1f, 1f })
        {
            s.Drum(Joint, 0.09f, 0.04f, Across(side, side * 0.236f, 0, 0), 0.006f);
            s.Drum(Paint, 0.077f, 0.03f, Across(side, side * 0.264f, 0, 0), 0.008f);
            s.Ring(Metal, 0.047f, 0.005f, Across(side, side * 0.279f, 0, 0));
            s.Drum(Joint, 0.034f, 0.012f, Across(side, side * 0.28f, 0, 0), 0.004f);
            Screw(s, Across(side, side * 0.287f, 0, 0), 0.011f);
        }

        s.Lathe(Joint, [(0.045f, 0.155f), (0.045f, 0.176f), (0.036f, 0.184f), (0.02f, 0.188f), (0.014f, 0.2f), (0, 0.2f)], At(0, 0, 0));
        s.Drum(Metal, 0.008f, 0.1f, At(0, 0.24f, 0), 0.001f, 0.006f);
        for (var i = 0; i < 3; i++) s.Ring(Joint, 0.009f, 0.0035f, At(0, 0.21f + i * 0.011f, 0));
        s.Drum(Metal, 0.017f, 0.014f, At(0, 0.281f, 0), 0.003f, 0.02f);
        s.Ball(Glow, 0.032f, At(0, 0.31f, 0));
    }

    /// <summary>Blinking squeezes it from top to bottom.</summary>
    private static void Eye(Sculpt s) => s.Box(Glow, new(0.056f, 0.094f, 0.056f), 0.028f, Squash(At(0, 0, 0), 1, 1, 0.3f), null, 3);

    private static void Arm(Sculpt s, float side)
    {
        s.Ball(Paint, 0.064f, At(0, 0, 0));
        s.Ring(Joint, 0.061f, 0.005f, Across(side, side * 0.02f, 0, 0));
        s.Drum(Metal, 0.03f, 0.012f, Across(side, side * 0.061f, 0, 0), 0.004f);
        Screw(s, Across(side, side * 0.068f, 0, 0), 0.01f);

        // Upper arm, elbow, forearm.
        s.Drum(Joint, 0.029f, 0.17f, At(0, -0.115f, 0), 0.002f);
        s.Lathe(Shell, [(0.028f, -0.158f), (0.038f, -0.158f), (0.043f, -0.152f), (0.047f, -0.09f), (0.043f, -0.076f), (0.028f, -0.07f)], At(0, 0, 0));
        s.Drum(Joint, 0.038f, 0.076f, Across(side, 0, -0.192f, 0), 0.006f);
        foreach (var way in new[] { -1f, 1f })
        {
            s.Drum(Paint, 0.026f, 0.012f, Across(way, way * 0.041f, -0.192f, 0), 0.004f);
            Screw(s, Across(way, way * 0.047f, -0.192f, 0), 0.007f);
        }
        s.Lathe(Shell, [(0.026f, -0.33f), (0.047f, -0.33f), (0.052f, -0.324f), (0.051f, -0.29f), (0.041f, -0.226f), (0.036f, -0.219f), (0.024f, -0.216f)], At(0, 0, 0));
        s.Lathe(Paint, [(0.05f, -0.318f), (0.0545f, -0.315f), (0.0545f, -0.3f), (0.05f, -0.297f)], At(0, 0, 0));
        s.Bellows(Joint, 0.036f, 0.007f, -0.352f, -0.326f, 2, At(0, 0, 0));

        // A fist, thumb on the inside. The palm faces back, so that it faces down once the arm is raised to type.
        s.Box(Shell, new(0.1f, 0.094f, 0.08f), 0.032f, At(0, -0.393f, -0.02f), null, 4);
        for (var i = 0; i < 4; i++)
        {
            var x = (i - 1.5f) * 0.0245f;
            s.Box(Joint, new(0.022f, 0.036f, 0.062f), 0.011f, At(x, -0.431f, 0.024f), null, 1);
            s.Box(Joint, new(0.0215f, 0.05f, 0.026f), 0.0105f, At(x, -0.412f, 0.047f), null, 1);
        }
        s.Box(Joint, new(0.026f, 0.05f, 0.034f), 0.012f, new(new Basis(Vector3.Right, -0.5f), new(-side * 0.047f, -0.386f, 0.018f)), null, 1);
        s.Plate(Paint, new(0.05f, 0.034f), 0.012f, 0.006f, Front(0, -0.39f, -0.055f), 0.002f);
    }

    private static void Leg(Sculpt s, float side)
    {
        s.Ball(Joint, 0.054f, At(0, 0, 0));
        s.Drum(Metal, 0.022f, 0.01f, Across(side, side * 0.052f, 0, 0), 0.003f);

        // Thigh, knee, shin.
        s.Drum(Joint, 0.03f, 0.18f, At(0, -0.12f, 0), 0.002f);
        s.Lathe(Shell, [(0.03f, -0.178f), (0.04f, -0.178f), (0.046f, -0.171f), (0.053f, -0.085f), (0.048f, -0.068f), (0.03f, -0.058f)], At(0, 0, 0));
        s.Drum(Joint, 0.041f, 0.084f, Across(side, 0, -0.215f, 0), 0.006f);
        foreach (var way in new[] { -1f, 1f }) s.Drum(Metal, 0.022f, 0.01f, Across(way, way * 0.044f, -0.215f, 0), 0.003f);
        s.Box(Paint, new(0.062f, 0.066f, 0.03f), 0.014f, At(0, -0.215f, -0.038f));
        s.Lathe(Shell, [(0.03f, -0.376f), (0.052f, -0.376f), (0.058f, -0.369f), (0.057f, -0.33f), (0.046f, -0.258f), (0.04f, -0.25f), (0.026f, -0.246f)], At(0, 0, 0));
        s.Lathe(Paint, [(0.056f, -0.36f), (0.0605f, -0.357f), (0.06f, -0.342f), (0.055f, -0.339f)], At(0, 0, 0));
        s.Bellows(Joint, 0.043f, 0.008f, -0.415f, -0.37f, 3, At(0, 0, 0));

        // Boot with a sole and a toe cap.
        static Vector3 Boot(Vector3 p) => p with { Y = p.Y * (1 - 0.22f * Mathf.SmoothStep(0, -0.1f, p.Z)) };
        s.Box(Paint, new(0.112f, 0.085f, 0.185f), 0.034f, At(0, -0.43f, -0.03f), Boot, 4);
        s.Box(Shell, new(0.117f, 0.062f, 0.075f), 0.032f, At(0, -0.442f, -0.0885f), null, 4);
        s.Plate(Joint, new(0.124f, 0.196f), 0.045f, 0.022f, new(new Basis(Vector3.Right, Mathf.Pi / 2), new(0, -0.458f, -0.03f)), 0.005f, null, 0.02f);
    }
}
