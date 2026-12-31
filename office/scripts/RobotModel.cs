using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>
/// What robots look like. A look is a set of parts, one for each harness, and every part is one mesh around the
/// joint it turns on. All robots with the same look share the meshes. The front is -Z.
/// <para>
/// The poses in RobotLife.cs count on these measures, whatever the look: hips at 0, shoulders at (0.225, 0.38),
/// the head's joint at 0.68, fists of radius 0.06 at 0.39 below the shoulder, and soles 0.48 below the hips.
/// </para>
/// </summary>
public static class RobotModel
{
    public enum Part { Torso, Head, LeftEye, RightEye, LeftArm, RightArm, LeftLeg, RightLeg }

    private const int Shell = 0, Paint = 1, Joint = 2, Dark = 3, Metal = 4, Glow = 5;

    /// <summary>How to make each part, and the colours of what is not painted in the robot's own. The side is -1 for left and 1 for right.</summary>
    public sealed record Look(string Name, Color Shell, Color Joint, Color Metal,
        Action<Sculpt> Torso, Action<Sculpt> Head, Action<Sculpt, float> Eye, Action<Sculpt, float> Arm, Action<Sculpt, float> Leg)
    {
        private readonly Dictionary<Part, (ArrayMesh Mesh, int[] Slots)> _made = new();

        /// <summary>The materials of one robot: its own colour, and the light that shows its state.</summary>
        public Material[] Materials(Material paint, Material glow) =>
        [
            Catalog.Paint(Shell, 0.35f), paint, Catalog.Paint(Joint, 0.5f, 0.4f), Catalog.Paint(new("12151d"), 0.15f), Catalog.Paint(Metal, 0.32f, 0.55f), glow,
        ];

        public void Dress(MeshInstance3D node, Part part, Material[] materials)
        {
            if (!_made.TryGetValue(part, out var made))
            {
                var s = new Sculpt();
                switch (part)
                {
                    case Part.Torso: Torso(s); break;
                    case Part.Head: Head(s); break;
                    case Part.LeftEye: Eye(s, -1); break;
                    case Part.RightEye: Eye(s, 1); break;
                    case Part.LeftArm: Arm(s, -1); break;
                    case Part.RightArm: Arm(s, 1); break;
                    case Part.LeftLeg: Leg(s, -1); break;
                    case Part.RightLeg: Leg(s, 1); break;
                }
                _made[part] = made = (s.ToMesh(), s.Slots);
            }
            node.Mesh = made.Mesh;
            for (var i = 0; i < made.Slots.Length; i++) node.SetSurfaceOverrideMaterial(i, materials[made.Slots[i]]);
        }
    }

    /// <summary>White, with a face like a screen and an antenna.</summary>
    private static readonly Look Classic = new("Classic", new("eef1f6"), new("434a59"), new("a4adbc"), Torso, Head, Eye, Arm, Leg);

    /// <summary>Graphite, with a round helmet, a visor that shows a prompt, and tanks on its back.</summary>
    private static readonly Look Prompt = new("Prompt", new("4a5364"), new("272c37"), new("bcc5d4"), Barrel, Helmet, PromptEye, PlatedArm, PlatedLeg);

    /// <summary>The look for each harness. Whatever is not in here gets the first one.</summary>
    private static readonly Dictionary<string, Look> Looks = new() { ["claude"] = Classic, ["codex"] = Prompt };

    public static IEnumerable<Look> All => Looks.Values;
    public static Look LookFor(string harness) => Looks.GetValueOrDefault(harness, Classic);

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

    // ---- the classic look ------------------------------------------------------------------------

    private static Vector3 Oval(Vector3 p) => new(p.X, p.Y, p.Z * 0.8f);

    /// <summary>Hips and a waist that looks as if it could bend.</summary>
    private static void Hips(Sculpt s)
    {
        s.Box(Joint, new(0.25f, 0.09f, 0.19f), 0.042f, At(0, 0.045f, 0));
        s.Plate(Paint, new(0.1f, 0.05f), 0.02f, 0.012f, Front(0, 0.05f, -0.09f));
        s.Bellows(Joint, 0.128f, 0.014f, 0.08f, 0.16f, 3, At(0, 0, 0), Oval);
        foreach (var side in new[] { -1f, 1f }) s.Drum(Joint, 0.05f, 0.03f, Across(side, side * 0.122f, 0.03f, 0));
    }

    private static void Torso(Sculpt s)
    {
        Hips(s);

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
            // Sockets for the arms, and cooling slots under them.
            s.Drum(Joint, 0.068f, 0.03f, Across(side, side * 0.176f, 0.38f, 0));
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

    /// <summary>It is placed by its node, since blinking squeezes it from top to bottom around that.</summary>
    private static void Eye(Sculpt s, float side) => s.Box(Glow, new(0.056f, 0.094f, 0.056f), 0.028f, Squash(At(side * 0.075f, 0.005f, -0.171f), 1, 1, 0.3f), null, 3);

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
        Fist(s, side);
    }

    private static void Fist(Sculpt s, float side)
    {
        s.Bellows(Joint, 0.036f, 0.007f, -0.352f, -0.326f, 2, At(0, 0, 0));
        // Thumb on the inside. The palm faces back, so that it faces down once the arm is raised to type.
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
        Boot(s);
    }

    private static void Boot(Sculpt s)
    {
        s.Bellows(Joint, 0.043f, 0.008f, -0.415f, -0.37f, 3, At(0, 0, 0));
        // With a sole and a toe cap.
        static Vector3 Slope(Vector3 p) => p with { Y = p.Y * (1 - 0.22f * Mathf.SmoothStep(0, -0.1f, p.Z)) };
        s.Box(Paint, new(0.112f, 0.085f, 0.185f), 0.034f, At(0, -0.43f, -0.03f), Slope, 4);
        s.Box(Shell, new(0.117f, 0.062f, 0.075f), 0.032f, At(0, -0.442f, -0.0885f), null, 4);
        s.Plate(Joint, new(0.124f, 0.196f), 0.045f, 0.022f, new(new Basis(Vector3.Right, Mathf.Pi / 2), new(0, -0.458f, -0.03f)), 0.005f, null, 0.02f);
    }

    // ---- the look with a prompt ------------------------------------------------------------------

    private static void Barrel(Sculpt s)
    {
        Hips(s);
        static Vector3 Flat(Vector3 p) => new(p.X, p.Y, p.Z * 0.74f);
        s.Lathe(Shell, [(0.09f, 0.142f), (0.135f, 0.146f), (0.158f, 0.17f), (0.182f, 0.23f), (0.196f, 0.3f), (0.198f, 0.36f), (0.184f, 0.41f), (0.15f, 0.45f), (0.09f, 0.47f)], At(0, 0, 0), Flat);
        // A band around the waist, and a high collar.
        s.Lathe(Paint, [(0.155f, 0.155f), (0.167f, 0.158f), (0.187f, 0.212f), (0.184f, 0.222f), (0.17f, 0.222f)], At(0, 0, 0), Flat);
        s.Lathe(Paint, [(0.125f, 0.44f), (0.13f, 0.462f), (0.112f, 0.503f), (0.1f, 0.507f), (0.092f, 0.498f), (0.09f, 0.46f)], At(0, 0, 0), Flat);
        s.Bellows(Joint, 0.055f, 0.01f, 0.465f, 0.565f, 4, At(0, 0, 0));

        // A little screen with lines of code, in the colour of the robot's state.
        static Vector3 Bow(Vector3 p) => p with { Z = p.Z - 1.6f * p.X * p.X };
        s.Plate(Joint, new(0.204f, 0.142f), 0.034f, 0.066f, Front(0, 0.33f, -0.092f), 0.006f, Bow);
        s.Plate(Dark, new(0.18f, 0.118f), 0.024f, 0.071f, Front(0, 0.33f, -0.092f), 0.003f, Bow);
        // Seen from the front, they begin on the left, which is +X.
        foreach (var (from, wide, y) in new[] { (0.066f, 0.06f, 0.36f), (0.04f, 0.09f, 0.33f), (0.066f, 0.045f, 0.3f) })
            s.Box(Glow, new(wide, 0.014f, 0.008f), 0.004f, At(from - wide / 2, y, -0.1625f), p => p with { Z = p.Z + 1.6f * p.X * p.X }, 1);

        foreach (var side in new[] { -1f, 1f })
        {
            s.Drum(Joint, 0.066f, 0.04f, Across(side, side * 0.172f, 0.38f, 0));
            // Two tanks on the back. They must stay in front of the chair's back.
            s.Lathe(Paint, [(0, 0.212f), (0.024f, 0.214f), (0.042f, 0.228f), (0.049f, 0.25f), (0.049f, 0.39f), (0.042f, 0.412f), (0.024f, 0.426f), (0, 0.428f)], At(side * 0.06f, 0, 0.158f));
            foreach (var y in new[] { 0.268f, 0.372f }) s.Drum(Metal, 0.0515f, 0.012f, At(side * 0.06f, y, 0.158f), 0.003f);
            s.Drum(Metal, 0.014f, 0.02f, At(side * 0.06f, 0.434f, 0.158f), 0.003f);
            s.Hose(Joint, 0.009f, new(side * 0.06f, 0.44f, 0.158f), new(side * 0.058f, 0.468f, 0.135f), new(side * 0.05f, 0.476f, 0.095f), new(side * 0.04f, 0.47f, 0.05f));
            s.Box(Glow, new(0.012f, 0.05f, 0.008f), 0.004f, At(side * 0.06f, 0.32f, 0.2065f), null, 1);
        }
        s.Box(Joint, new(0.05f, 0.15f, 0.05f), 0.012f, At(0, 0.32f, 0.15f));
    }

    private static void Helmet(Sculpt s)
    {
        // Wider than deep, and flat below.
        static Vector3 Wide(Vector3 p) => new(p.X, p.Y, p.Z * 0.73f);
        var dome = Enumerable.Range(0, 12).Select(i => Mathf.Pi / 2 * i / 11).Select(a => (0.242f * MathF.Cos(a), 0.198f * MathF.Sin(a)));
        s.Lathe(Shell, [(0, -0.166f), (0.12f, -0.166f), (0.165f, -0.158f), (0.198f, -0.137f), (0.222f, -0.1f), (0.236f, -0.055f), .. dome], At(0, 0, 0), Wide);
        s.Lathe(Paint, [(0.205f, -0.137f), (0.2205f, -0.128f), (0.2375f, -0.092f), (0.232f, -0.083f), (0.222f, -0.08f)], At(0, 0, 0), Wide);

        // The visor goes halfway round.
        static Vector3 Bow(Vector3 p) => p with { Z = p.Z - 1.75f * p.X * p.X - 0.9f * p.Y * p.Y };
        s.Plate(Joint, new(0.404f, 0.172f), 0.082f, 0.108f, Front(0, 0.008f, -0.075f), 0.008f, Bow);
        s.Plate(Dark, new(0.376f, 0.144f), 0.07f, 0.114f, Front(0, 0.008f, -0.075f), 0.006f, Bow);

        // A ridge over the top, from the visor to the neck.
        s.Hose(Paint, 0.017f, new(0, 0.105f, -0.145f), new(0, 0.165f, -0.09f), new(0, 0.192f, 0), new(0, 0.165f, 0.09f), new(0, 0.08f, 0.158f), new(0, -0.02f, 0.17f));

        // The back is what the user mostly sees.
        s.Plate(Joint, new(0.15f, 0.082f), 0.03f, 0.03f, At(0, -0.055f, 0.148f), 0.005f, p => p with { Z = p.Z - 1.2f * p.X * p.X });
        for (var i = -2; i <= 2; i++) s.Box(i == 0 ? Glow : Metal, new(0.011f, 0.05f, 0.01f), 0.004f, At(i * 0.024f, -0.055f, 0.178f - i * i * 0.0007f), null, 1);

        foreach (var side in new[] { -1f, 1f })
        {
            s.Drum(Joint, 0.062f, 0.04f, Across(side, side * 0.236f, 0.005f, 0.01f), 0.008f);
            s.Drum(Paint, 0.05f, 0.022f, Across(side, side * 0.258f, 0.005f, 0.01f), 0.006f);
            s.Drum(Metal, 0.02f, 0.012f, Across(side, side * 0.27f, 0.005f, 0.01f), 0.004f);
            // Blades that point up and back, with a light along the tip.
            var blade = new Transform3D(new Basis(Vector3.Back, -side * 0.2f) * new Basis(Vector3.Right, 0.35f), new(side * 0.258f, 0.03f, 0.02f));
            s.Box(Paint, new(0.02f, 0.21f, 0.052f), 0.01f, blade.TranslatedLocal(new(0, 0.115f, 0)), p => p with { Z = p.Z * (1 - 1.6f * MathF.Max(0, p.Y)) });
            s.Box(Glow, new(0.0225f, 0.05f, 0.036f), 0.01f, blade.TranslatedLocal(new(0, 0.208f, 0)), null, 2);
        }
    }

    /// <summary>One eye is an arrow and the other a line, like a prompt that waits for a command.</summary>
    private static void PromptEye(Sculpt s, float side)
    {
        if (side > 0)
        {
            // From the front this is on the left, and +X points left.
            foreach (var way in new[] { -1f, 1f })
                s.Box(Glow, new(0.078f, 0.023f, 0.014f), 0.007f, new(new Basis(Vector3.Back, way * 0.66f), new(0.08f, way * 0.0215f + 0.008f, -0.1815f)), null, 2);
        }
        else s.Box(Glow, new(0.082f, 0.023f, 0.014f), 0.007f, At(-0.06f, -0.029f, -0.183f), null, 2);
    }

    private static void PlatedArm(Sculpt s, float side)
    {
        s.Ball(Joint, 0.056f, At(0, 0, 0));
        // A shoulder plate that comes down over the upper arm.
        s.Box(Paint, new(0.07f, 0.13f, 0.125f), 0.033f, At(side * 0.028f, -0.012f, 0), p => p with { X = p.X * (1 + 1.6f * p.Y) }, 4);
        Screw(s, Across(side, side * 0.063f, -0.01f, 0), 0.012f);

        s.Drum(Joint, 0.031f, 0.17f, At(0, -0.115f, 0), 0.002f);
        s.Ring(Metal, 0.032f, 0.006f, At(0, -0.105f, 0));
        s.Ring(Metal, 0.032f, 0.006f, At(0, -0.135f, 0));
        s.Drum(Joint, 0.036f, 0.082f, Across(side, 0, -0.192f, 0), 0.006f);
        foreach (var way in new[] { -1f, 1f }) s.Drum(Metal, 0.022f, 0.01f, Across(way, way * 0.043f, -0.192f, 0), 0.003f);

        // A square cuff with a stripe on the outside.
        s.Box(Shell, new(0.098f, 0.125f, 0.098f), 0.024f, At(0, -0.272f, 0), p => new(p.X * (0.9f - 1.6f * p.Y), p.Y, p.Z * (0.9f - 1.6f * p.Y)), 3);
        s.Box(Paint, new(0.012f, 0.085f, 0.036f), 0.005f, new(new Basis(Vector3.Back, side * 0.075f), new(side * 0.044f, -0.274f, 0)), null, 1);
        Fist(s, side);
    }

    private static void PlatedLeg(Sculpt s, float side)
    {
        s.Ball(Joint, 0.054f, At(0, 0, 0));
        s.Drum(Metal, 0.022f, 0.01f, Across(side, side * 0.052f, 0, 0), 0.003f);
        s.Drum(Joint, 0.032f, 0.18f, At(0, -0.12f, 0), 0.002f);
        s.Box(Shell, new(0.098f, 0.115f, 0.1f), 0.026f, At(0, -0.118f, 0), p => new(p.X * (0.96f + 0.9f * p.Y), p.Y, p.Z * (0.96f + 0.9f * p.Y)), 3);
        s.Drum(Joint, 0.039f, 0.088f, Across(side, 0, -0.215f, 0), 0.006f);
        foreach (var way in new[] { -1f, 1f }) s.Drum(Metal, 0.024f, 0.01f, Across(way, way * 0.046f, -0.215f, 0), 0.003f);
        // The shin guard covers the knee.
        s.Box(Shell, new(0.104f, 0.12f, 0.104f), 0.026f, At(0, -0.313f, 0), p => new(p.X * (0.95f - 1.2f * p.Y), p.Y, p.Z * (0.95f - 1.2f * p.Y)), 3);
        s.Box(Paint, new(0.066f, 0.15f, 0.026f), 0.012f, At(0, -0.268f, -0.05f), p => p with { X = p.X * (1 + 1.5f * p.Y) }, 2);
        Boot(s);
    }
}
