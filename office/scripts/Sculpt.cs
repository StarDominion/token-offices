using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>
/// Collects shapes with soft edges into a single mesh with one surface per slot, so that a part with a lot of
/// detail still takes only a few draw calls. Slots are numbers; whoever shows the mesh gives each one a material.
/// </summary>
public sealed class Sculpt
{
    private sealed class Surface
    {
        public readonly List<Vector3> Points = new(), Normals = new();
        public readonly List<int> Indices = new();
    }

    private readonly SortedDictionary<int, Surface> _surfaces = new();

    /// <summary>The slot of each surface of the finished mesh.</summary>
    public int[] Slots => _surfaces.Keys.ToArray();

    public ArrayMesh ToMesh()
    {
        var mesh = new ArrayMesh();
        foreach (var s in _surfaces.Values)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = s.Points.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = s.Normals.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = s.Indices.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        return mesh;
    }

    // ---- shapes ----------------------------------------------------------------------------------
    // Each is made around its own origin, bent by the optional warp, and then put in place.

    /// <summary>A box with round edges and corners.</summary>
    public void Box(int slot, Vector3 size, float radius, Transform3D place, Func<Vector3, Vector3>? warp = null, int steps = 3)
    {
        var half = size / 2;
        var r = MathF.Min(radius, MathF.Min(half.X, MathF.Min(half.Y, half.Z)));
        var inner = half - Vector3.One * r;
        // Points along an edge: equal angles around both corners, and a few between them for the warp to bend.
        float[] Ticks(float reach)
        {
            var corner = Enumerable.Range(0, steps + 1).Select(i => reach + r * MathF.Tan(Mathf.Pi / 4 * i / steps)).ToArray();
            var between = warp == null ? [] : new[] { -0.5f * reach, 0, 0.5f * reach };
            return [.. corner.Reverse().Select(t => -t), .. between, .. corner];
        }
        for (var axis = 0; axis < 3; axis++)
        {
            var (a, b) = ((axis + 1) % 3, (axis + 2) % 3);
            var (us, vs) = (Ticks(inner[a]), Ticks(inner[b]));
            foreach (var side in new[] { -1, 1 })
                Patch(slot, us.Length, vs.Length, (i, j) =>
                {
                    var p = Vector3.Zero;
                    (p[axis], p[a], p[b]) = (side * half[axis], us[i], vs[j]);
                    var core = p.Clamp(-inner, inner);
                    var normal = (p - core).Normalized();
                    return (core + normal * r, normal);
                }, place, warp);
        }
    }

    /// <summary>Turns an outline around the Y axis. It is a list of (radius, height), going up along the outside.</summary>
    public void Lathe(int slot, (float R, float Y)[] outline, Transform3D place, Func<Vector3, Vector3>? warp = null)
    {
        // Small things need fewer corners to look round.
        var around = Math.Clamp((int)(9 + 190 * outline.Max(p => p.R)), 10, 28);
        foreach (var (from, to, first, last) in Edges(outline))
            Patch(slot, around + 1, 2, (i, j) =>
            {
                var angle = Mathf.Tau * (i % around) / around;
                var outward = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
                var (p, n) = j == 0 ? (from, first) : (to, last);
                return (outward * p.X + Vector3.Up * p.Y, outward * n.X + Vector3.Up * n.Y);
            }, place, warp);
    }

    /// <summary>A cylinder with bevelled rims, standing on the Y axis.</summary>
    public void Drum(int slot, float radius, float height, Transform3D place, float bevel = 0.004f, float? top = null)
    {
        var (h, end) = (height / 2, top ?? radius);
        Lathe(slot, [(0, -h), (radius - bevel, -h), (radius, bevel - h), (end, h - bevel), (end - bevel, h), (0, h)], place);
    }

    public void Ball(int slot, float radius, Transform3D place)
    {
        var rows = radius > 0.02f ? 10 : 6;
        Lathe(slot, Enumerable.Range(0, rows + 1).Select(i => Mathf.Pi * i / rows)
            .Select(a => (radius * MathF.Sin(a), -radius * MathF.Cos(a))).ToArray(), place);
    }

    /// <summary>A ring around the Y axis.</summary>
    public void Ring(int slot, float radius, float thickness, Transform3D place) =>
        Lathe(slot, Enumerable.Range(0, 7).Select(i => Mathf.Tau * i / 6)
            .Select(a => (radius + thickness * MathF.Cos(a), thickness * MathF.Sin(a))).ToArray(), place);

    /// <summary>A rubber sleeve with folds, standing on the Y axis.</summary>
    public void Bellows(int slot, float radius, float depth, float from, float to, int folds, Transform3D place, Func<Vector3, Vector3>? warp = null)
    {
        var points = folds * 4;
        Lathe(slot, Enumerable.Range(0, points + 1)
            .Select(i => (radius - depth * (0.5f + 0.5f * MathF.Cos(Mathf.Tau * i / 4)), Mathf.Lerp(from, to, (float)i / points))).ToArray(), place, warp);
    }

    /// <summary>A panel with round corners in the XY plane that rises towards +Z. It has no back, except for a lip where its edge is visible from behind.</summary>
    public void Plate(int slot, Vector2 size, float corner, float depth, Transform3D place, float bevel = 0.004f, Func<Vector3, Vector3>? warp = null, float lip = 0)
    {
        var middle = MathF.Min(size.X, size.Y) / 2;
        var top = (warp == null ? [1f] : new[] { 0.25f, 0.5f, 0.75f, 1 }).Select(t => (Mathf.Lerp(bevel, middle, t), depth));
        (float, float)[] back = lip > 0 ? [(lip, 0)] : [];
        Extrude(slot, size, corner, [.. back, (0, 0), (0, depth - bevel), (bevel * 0.3f, depth - bevel * 0.3f), (bevel, depth), .. top], place, warp);
    }

    /// <summary>Like a plate, but only a rim of the given width.</summary>
    public void Frame(int slot, Vector2 size, float corner, float width, float depth, Transform3D place, float bevel = 0.004f, Func<Vector3, Vector3>? warp = null) =>
        Extrude(slot, size, corner, [(0, 0), (0, depth - bevel), (bevel, depth), (width - bevel, depth), (width, depth - bevel), (width, 0)], place, warp);

    /// <summary>A strap around a round-cornered body, from z = 0 to the given width.</summary>
    public void Hoop(int slot, Vector2 size, float corner, float width, Transform3D place, float bevel = 0.004f) =>
        Extrude(slot, size, corner, [(bevel * 2, 0), (0, bevel), (0, width - bevel), (bevel * 2, width)], place, null);

    /// <summary>A round hose through the given points. Its ends are open, so hide them in something.</summary>
    public void Hose(int slot, float radius, params Vector3[] through)
    {
        const int steps = 5, around = 8;
        var line = new List<Vector3>();
        Vector3 At(int i) => through[Math.Clamp(i, 0, through.Length - 1)];
        for (var i = 0; i < through.Length - 1; i++)
            for (var s = i == 0 ? 0 : 1; s <= steps; s++)
                line.Add(At(i).CubicInterpolate(At(i + 1), At(i - 1), At(i + 2), (float)s / steps));

        var frames = new Basis[line.Count];
        var side = (line[1] - line[0]).Cross(Vector3.Up);
        if (side.LengthSquared() < 1e-8f) side = Vector3.Right;
        for (var i = 0; i < line.Count; i++)
        {
            var along = (line[Math.Min(i + 1, line.Count - 1)] - line[Math.Max(i - 1, 0)]).Normalized();
            side = (side - along * side.Dot(along)).Normalized();
            frames[i] = new(side, along, side.Cross(along));
        }
        Patch(slot, around + 1, line.Count, (i, j) =>
        {
            var angle = Mathf.Tau * (i % around) / around;
            var outward = frames[j] * new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
            return (line[j] + outward * radius, outward);
        }, Transform3D.Identity, null);
    }

    // ---- how they are made -----------------------------------------------------------------------

    /// <summary>Follows a round-cornered rectangle with a profile of (distance inwards, height).</summary>
    private void Extrude(int slot, Vector2 size, float corner, (float In, float Z)[] profile, Transform3D place, Func<Vector3, Vector3>? warp)
    {
        // Only a warp needs points along the straight sides.
        var (bend, straight) = (corner > 0.05f ? 6 : 4, warp == null ? 1 : 6);
        var rim = new List<(Vector2 Corner, Vector2 Normal, float Along)>();
        Vector2[] corners = [new(1, 1), new(-1, 1), new(-1, -1), new(1, -1)];
        for (var c = 0; c < 4; c++)
        {
            for (var i = 0; i <= bend; i++) rim.Add((corners[c], Vector2.FromAngle(Mathf.Pi / 2 * (c + (float)i / bend)), 0f));
            for (var i = 1; i < straight; i++) rim.Add((corners[c], Vector2.FromAngle(Mathf.Pi / 2 * (c + 1)), (float)i / straight));
        }
        foreach (var (from, to, first, last) in Edges(profile.Select(p => (-p.In, p.Z)).ToArray()))
            Patch(slot, rim.Count + 1, 2, (i, j) =>
            {
                var (at, normal, along) = rim[i % rim.Count];
                var (p, n) = j == 0 ? (from, first) : (to, last);
                var half = size / 2 + Vector2.One * p.X;
                var round = Mathf.Clamp(corner + p.X, 0, MathF.Min(half.X, half.Y));
                var core = half - Vector2.One * round;
                // The next corner is a quarter turn on; straight stretches run from one to the other.
                var next = new Vector2(-at.Y, at.X);
                var flat = (at * core).Lerp(next * core, along) + normal * round;
                return (new(flat.X, flat.Y, p.Y), new(normal.X * n.X, normal.Y * n.X, n.Y));
            }, place, warp);
    }

    /// <summary>
    /// The edges of an outline with a normal at each end. Gentle bends are shaded smoothly, sharp ones stay
    /// sharp. The longer edge counts for more, which keeps large faces flat next to a small bevel.
    /// </summary>
    private static IEnumerable<(Vector2 From, Vector2 To, Vector2 First, Vector2 Last)> Edges((float R, float Y)[] outline)
    {
        var points = outline.Select(p => new Vector2(p.R, p.Y)).ToArray();
        var closed = points[0].DistanceTo(points[^1]) < 1e-5f;
        var count = points.Length - 1;
        Vector2 Out(int i) => new Vector2(points[i + 1].Y - points[i].Y, points[i].X - points[i + 1].X).Normalized();
        Vector2 Blend(int i, int other)
        {
            if (closed) other = Mathf.PosMod(other, count);
            if (other < 0 || other >= count || Out(i).Dot(Out(other)) < 0.6f) return Out(i);
            var (own, its) = (points[i].DistanceSquaredTo(points[i + 1]), points[other].DistanceSquaredTo(points[other + 1]));
            return (Out(i) * own + Out(other) * its).Normalized();
        }
        for (var i = 0; i < count; i++) yield return (points[i], points[i + 1], Blend(i, i - 1), Blend(i, i + 1));
    }

    private void Patch(int slot, int columns, int rows, Func<int, int, (Vector3 At, Vector3 Normal)> shape, Transform3D place, Func<Vector3, Vector3>? warp)
    {
        if (!_surfaces.TryGetValue(slot, out var s)) _surfaces[slot] = s = new();
        var start = s.Points.Count;
        var turn = place.Basis.Inverse().Transposed();
        for (var j = 0; j < rows; j++)
            for (var i = 0; i < columns; i++)
            {
                var (at, normal) = shape(i, j);
                if (warp != null) (at, normal) = (warp(at), Bent(warp, at) * normal);
                s.Points.Add(place * at);
                s.Normals.Add((turn * normal).Normalized());
            }
        for (var j = 0; j < rows - 1; j++)
            for (var i = 0; i < columns - 1; i++)
            {
                var a = start + j * columns + i;
                Triangle(s, a, a + 1, a + columns);
                Triangle(s, a + 1, a + columns + 1, a + columns);
            }
    }

    /// <summary>How a warp turns the normals around a point.</summary>
    private static Basis Bent(Func<Vector3, Vector3> warp, Vector3 at)
    {
        const float e = 0.002f;
        Vector3 Slope(Vector3 way) => (warp(at + way * e) - warp(at - way * e)) / (2 * e);
        return new Basis(Slope(Vector3.Right), Slope(Vector3.Up), Slope(Vector3.Back)).Inverse().Transposed();
    }

    /// <summary>Adds a triangle that faces the way its normals point. Godot's front faces run clockwise.</summary>
    private static void Triangle(Surface s, int a, int b, int c)
    {
        var face = (s.Points[b] - s.Points[a]).Cross(s.Points[c] - s.Points[a]);
        if (face.LengthSquared() < 1e-16f) return;
        if (face.Dot(s.Normals[a] + s.Normals[b] + s.Normals[c]) > 0) (b, c) = (c, b);
        s.Indices.AddRange([a, b, c]);
    }
}
