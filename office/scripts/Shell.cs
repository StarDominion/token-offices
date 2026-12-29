using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>What the building looks like: floors, walls and roofs, and which of them are left out of the view.</summary>
public partial class Plan
{
    /// <summary>For things to walk on. The mouse cannot reach through them either.</summary>
    public const uint GroundLayer = 8;

    public const float Thick = 0.12f;
    private const float WallHeight = StoreyHeight - Slab, Slab = 0.2f;
    private const float Sill = 0.7f, Lintel = 2.45f, DoorHeight = 2.2f, StubHeight = 0.3f;

    private sealed record Piece(Edge At, Node3D Full, Node3D Stub, StaticBody3D? Body)
    {
        public (bool Whole, bool Solid)? State;
    }
    private sealed class Storey
    {
        public required Node3D Node, Roof;
        public required StaticBody3D Ground;
        public readonly List<Piece> Walls = new();
    }

    private readonly Storey?[] _storeys = new Storey?[Levels];
    private Node3D? _grid;
    private bool _gridOn;
    private int _shown = -1;

    private readonly ShaderMaterial _floor = new() { Shader = GD.Load<Shader>("res://shaders/floor.gdshader") };
    private readonly ShaderMaterial _lines = new() { Shader = GD.Load<Shader>("res://shaders/grid.gdshader") };
    private static readonly StandardMaterial3D Glass = new()
    {
        AlbedoColor = new(0.7f, 0.86f, 0.95f, 0.1f), Roughness = 0.1f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
    };

    /// <summary>The storey the user looks at from above. Those over it are left out.</summary>
    public int ViewLevel
    {
        get => _viewLevel;
        set
        {
            _viewLevel = Mathf.Clamp(value, 0, Levels - 1);
            DrawGrid();
        }
    }
    private int _viewLevel;

    // ---- building --------------------------------------------------------------------------------

    /// <summary>Puts up everything again after floors, walls or stairs have changed.</summary>
    public void BuildShell()
    {
        for (var level = 0; level < Levels; level++)
        {
            if (_storeys[level] is { } old)
            {
                RemoveChild(old.Node);
                old.Node.QueueFree();
            }
            _storeys[level] = TilesOn(level).Any() ? BuildStorey(level) : null;
        }
        DrawGrid();
        _shown = -1;
    }

    private Storey BuildStorey(int level)
    {
        var node = new Node3D { Position = new(0, level * StoreyHeight, 0) };
        AddChild(node);
        var roof = new Node3D();
        node.AddChild(roof);
        var ground = new StaticBody3D { CollisionLayer = GroundLayer, CollisionMask = 0 };
        node.AddChild(ground);
        var storey = new Storey { Node = node, Roof = roof, Ground = ground };

        var pale = Catalog.Paint(new("c9ccd2"), 1);
        var thick = level == 0 ? 0.15f : Slab;
        foreach (var a in Areas(Cells, (x, z) => HasFloor(level, new(x, z))))
        {
            var (size, middle) = (new Vector2(a.Size.X, a.Size.Y) * CellSize, new Vector2(a.Position.X + a.Size.X / 2f, a.Position.Y + a.Size.Y / 2f) * CellSize);
            // Light falls through ceilings, as it would be dark inside otherwise.
            Catalog.Box(node, new(size.X, thick, size.Y), new(middle.X, -0.002f - thick / 2, middle.Y), pale).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            Catalog.Shape(node, new PlaneMesh { Size = size }, new(middle.X, 0, middle.Y), _floor);
            ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(size.X, thick, size.Y) }, Position = new(middle.X, -thick / 2, middle.Y) });
        }
        var top = Catalog.Paint(new("8f949c"), 1);
        var stairs = On(level).Where(f => f.Kind.IsStairs).ToList();
        foreach (var a in Areas(Cells, (x, z) => HasTile(level, new(x >> 1, z >> 1)) && !HasTile(level + 1, new(x >> 1, z >> 1)) && !stairs.Any(s => s.Area.HasPoint(new(x, z)))))
            Catalog.Box(roof, new(a.Size.X * CellSize, Slab, a.Size.Y * CellSize), new((a.Position.X + a.Size.X / 2f) * CellSize, WallHeight + Slab / 2, (a.Position.Y + a.Size.Y / 2f) * CellSize), top)
                .CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

        foreach (var (e, kind) in _walls.Where(w => w.Key.Level == level))
        {
            var place = new Node3D { Position = e.Middle with { Y = 0 }, Rotation = new(0, e.AlongX ? 0 : -Mathf.Pi / 2, 0) };
            node.AddChild(place);
            var (full, stub) = (WallModel(kind, low: false), WallModel(kind, low: true));
            stub.Visible = false;
            place.AddChild(full);
            place.AddChild(stub);
            StaticBody3D? body = null;
            if (kind != WallKind.Door)
            {
                body = new StaticBody3D { CollisionMask = 0 };
                body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(1 + Thick, WallHeight, Thick) }, Position = new(0, WallHeight / 2, 0) });
                place.AddChild(body);
            }
            storey.Walls.Add(new(e, full, stub, body));
        }
        return storey;
    }

    /// <summary>One metre of wall along x, whole or cut down.</summary>
    public static Node3D WallModel(WallKind kind, bool low)
    {
        var model = new Node3D();
        var meshes = MeshesOf(kind);
        model.AddChild(new MeshInstance3D { Mesh = low ? meshes.Low : meshes.Whole });
        if (kind == WallKind.Window && !low)
            Catalog.Box(model, new(1, Lintel - Sill, 0.03f), new(0, (Sill + Lintel) / 2, 0), Glass).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        return model;
    }

    private static readonly Dictionary<WallKind, (Mesh, Mesh)> WallMeshes = new();

    /// <summary>Each kind is made once and used everywhere.</summary>
    private static (Mesh Whole, Mesh Low) MeshesOf(WallKind kind)
    {
        if (WallMeshes.TryGetValue(kind, out var known)) return known;
        var paint = Catalog.Paint(new("d9d4ca"), 0.95f);
        var trim = Catalog.Paint(new("f3f1ec"), 0.8f);
        var frame = Catalog.Paint(new("596274"), 0.4f, 0.4f);
        var cut = Catalog.Paint(kind == WallKind.Window ? new("8fc3e6") : new("aeb4c0"), 0.9f);
        // Walls reach a little over their ends, so that corners are closed.
        const float w = 1 + Thick;
        static (Vector3, Vector3) Part(float left, float right, float low, float high, float thick) =>
            (new(right - left, high - low, thick), new((left + right) / 2, (low + high) / 2, 0));
        Mesh Join(params (Material Material, (Vector3 Size, Vector3 At)[] Boxes)[] parts)
        {
            var mesh = new ArrayMesh();
            foreach (var (material, boxes) in parts)
            {
                var tool = new SurfaceTool();
                foreach (var (size, at) in boxes) tool.AppendFrom(new BoxMesh { Size = size }, 0, new(Basis.Identity, at));
                tool.SetMaterial(material);
                tool.Commit(mesh);
            }
            return mesh;
        }
        var skirting = Part(-w / 2 - 0.01f, w / 2 + 0.01f, 0, 0.1f, Thick + 0.02f);
        var stub = Join((paint, [Part(-w / 2, w / 2, 0, StubHeight - 0.02f, Thick)]), (trim, [skirting]), (cut, [Part(-w / 2, w / 2, StubHeight - 0.02f, StubHeight, Thick)]));
        return WallMeshes[kind] = kind switch
        {
            WallKind.Door => (Join(
                (paint, [Part(-w / 2, w / 2, DoorHeight, WallHeight, Thick)]),
                (frame, [Part(-w / 2, -0.44f, 0, DoorHeight, Thick + 0.02f), Part(0.44f, w / 2, 0, DoorHeight, Thick + 0.02f), Part(-0.5f, 0.5f, DoorHeight - 0.05f, DoorHeight, Thick + 0.04f)]),
                (trim, [Part(-0.44f, 0.44f, 0, 0.006f, 0.3f)])),
                Join((frame, [Part(-w / 2, -0.44f, 0, StubHeight, Thick + 0.02f), Part(0.44f, w / 2, 0, StubHeight, Thick + 0.02f)]), (trim, [Part(-0.44f, 0.44f, 0, 0.006f, 0.3f)]))),
            WallKind.Window => (Join(
                (paint, [Part(-w / 2, w / 2, 0, Sill, Thick), Part(-w / 2, w / 2, Lintel, WallHeight, Thick)]),
                (trim, [skirting, Part(-w / 2, w / 2, Sill - 0.03f, Sill + 0.02f, 0.22f), Part(-0.53f, -0.47f, Sill, Lintel, 0.08f), Part(0.47f, 0.53f, Sill, Lintel, 0.08f)])), stub),
            _ => (Join((paint, [Part(-w / 2, w / 2, 0, WallHeight, Thick)]), (trim, [skirting])), stub),
        };
    }

    /// <summary>Splits an uneven surface into few rectangles.</summary>
    private static List<Rect2I> Areas(int size, Func<int, int, bool> has)
    {
        var left = new bool[size, size];
        for (var x = 0; x < size; x++) for (var z = 0; z < size; z++) left[x, z] = has(x, z);
        List<Rect2I> all = new();
        for (var z = 0; z < size; z++)
            for (var x = 0; x < size; x++)
            {
                if (!left[x, z]) continue;
                var (w, d) = (1, 1);
                while (x + w < size && left[x + w, z]) w++;
                while (z + d < size && Enumerable.Range(x, w).All(i => left[i, z + d])) d++;
                for (var i = x; i < x + w; i++) for (var j = z; j < z + d; j++) left[i, j] = false;
                all.Add(new(x, z, w, d));
            }
        return all;
    }

    // ---- what is in view -------------------------------------------------------------------------

    public void ShowGrid(bool on)
    {
        _gridOn = on;
        DrawGrid();
    }

    /// <summary>Lines where the user can build on this storey.</summary>
    private void DrawGrid()
    {
        _grid?.QueueFree();
        _grid = null;
        if (!_gridOn) return;
        _grid = new Node3D { Position = new(0, ViewLevel * StoreyHeight + 0.004f, 0) };
        AddChild(_grid);
        foreach (var a in Areas(Tiles, (x, z) => ViewLevel == 0 || HasTile(ViewLevel - 1, new(x, z)) || HasTile(ViewLevel, new(x, z))))
            Catalog.Shape(_grid, new PlaneMesh { Size = new(a.Size.X, a.Size.Y) }, new(a.Position.X + a.Size.X / 2f, 0, a.Position.Y + a.Size.Y / 2f), _lines).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
    }

    /// <summary>True for a storey that can be seen now.</summary>
    public bool IsShown(int level) => _shown < 0 || level <= _shown;

    private void Show(Furniture f)
    {
        f.SetShown(IsShown(f.Level));
        if (f.Upper != null) f.Upper.Visible = IsShown(f.Level + 1);
    }

    /// <summary>
    /// Like in a doll's house, the storeys above the one in view are left out, and walls that would hide a
    /// room from the camera are cut down. Pass null when the camera is inside.
    /// </summary>
    public void CutAway(Vector3? camera)
    {
        var shown = camera == null ? Levels - 1 : ViewLevel;
        if (shown != _shown)
        {
            _shown = shown;
            foreach (var f in Items.Values) Show(f);
        }
        // A painting goes with its wall when that is cut down in front of the camera, except while building.
        foreach (var f in Items.Values.Where(f => f.Kind.IsHanging))
            f.SetShown(IsShown(f.Level) && (camera is not { } from || f.Level < shown || _gridOn || f.Faces(from)));
        for (var level = 0; level < Levels; level++)
        {
            if (_storeys[level] is not { } storey) continue;
            storey.Node.Visible = level <= shown;
            storey.Ground.CollisionLayer = level <= shown ? GroundLayer : 0;
            storey.Roof.Visible = camera == null || level < shown;
            foreach (var wall in storey.Walls)
            {
                var whole = true;
                if (camera is { } eye && level == shown)
                {
                    var behind = (eye - wall.At.Middle).Dot(wall.At.Normal) > 0 ? wall.At.Tiles.Before : wall.At.Tiles.After;
                    whole = !HasTile(level, behind);
                }
                if (wall.State == (whole, whole && level <= shown)) continue;
                wall.State = (whole, whole && level <= shown);
                (wall.Full.Visible, wall.Stub.Visible) = (whole, !whole);
                if (wall.Body != null) wall.Body.CollisionLayer = whole && level <= shown ? Furniture.SolidLayer : 0;
            }
        }
    }
}
