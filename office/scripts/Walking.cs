using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>Finding the way through the office, and places in it to be.</summary>
public partial class Plan
{
    /// <summary>Everyone comes and goes over the pavement in front of the plot.</summary>
    public static readonly Vector3 Arrival = new(5.25f, 0, -3.75f);

    // The map covers the plot and a strip of land around it, storey by storey. A wall is noted at the
    // cell behind it.
    private const int Margin = 8, Wide = Cells + 2 * Margin, Spots = Wide * Wide * Levels;
    private const byte Solid = 1, NorthWall = 2, WestWall = 4;
    private readonly byte[] _map = new byte[Spots];
    private readonly float[] _cost = new float[Spots];
    private readonly int[] _cameFrom = new int[Spots];

    private static int SpotAt(int level, Vector2I cell) => (level * Wide + cell.Y + Margin) * Wide + cell.X + Margin;
    private static Vector2I CellOf(int spot) => new(spot % Wide - Margin, spot / Wide % Wide - Margin);
    private static int LevelOfSpot(int spot) => spot / (Wide * Wide);
    private static Vector3 MiddleOf(int spot)
    {
        var cell = CellOf(spot);
        return new((cell.X + 0.5f) * CellSize, LevelOfSpot(spot) * StoreyHeight, (cell.Y + 0.5f) * CellSize);
    }

    private void DrawMap()
    {
        for (var level = 0; level < Levels; level++)
        {
            Array.Fill(_map, level == 0 ? (byte)0 : Solid, level * Wide * Wide, Wide * Wide);
            if (level > 0) foreach (var t in TilesOn(level)) Mark(level, new(t * 2, 2, 2), 0);
        }
        foreach (var f in Items.Values.Where(f => f.Kind.Blocks))
        {
            Mark(f.Level, f.Area, Solid);
            // There is room to walk between the chair and the end of a desk's space.
            if (f.IsDesk) Mark(f.Level, f.BehindChair, 0);
            if (f.Kind.IsStairs && f.Level + 1 < Levels) Mark(f.Level + 1, f.Area, Solid);
        }
        foreach (var (e, kind) in _walls)
        {
            if (kind == WallKind.Door) continue;
            var first = SpotAt(e.Level, new(e.X * 2, e.Z * 2));
            var bit = e.AlongX ? NorthWall : WestWall;
            _map[first] |= bit;
            _map[first + (e.AlongX ? 1 : Wide)] |= bit;
        }
    }

    private void Mark(int level, Rect2I cells, byte what)
    {
        foreach (var c in Each(cells.Intersection(Plot))) _map[SpotAt(level, c)] = what;
    }

    /// <summary>
    /// The way from one place to another, up and down stairs if need be. When there is none,
    /// <paramref name="arrives"/> is false and the route ends as near as one can get.
    /// </summary>
    public List<Vector3> Route(Vector3 from, Vector3 to, out bool arrives)
    {
        DrawMap();
        var links = new Dictionary<int, List<(int To, Vector3 Here, Vector3 There)>>();
        void Link(int a, int b, Vector3 here, Vector3 there)
        {
            if (!links.TryGetValue(a, out var list)) links[a] = list = new();
            list.Add((b, here, there));
        }
        foreach (var f in Items.Values.Where(f => f.Kind.IsStairs && f.Level + 1 < Levels))
        {
            var up = new Vector3(-f.Back.X, 0, -f.Back.Y) * CellSize / 2;
            foreach (var (low, high) in Each(f.Foot).Zip(Each(f.Head)))
            {
                var (a, b) = (SpotAt(f.Level, low), SpotAt(f.Level + 1, high));
                var (bottom, top) = (MiddleOf(a) + up, MiddleOf(b) - up);
                Link(a, b, bottom, top);
                Link(b, a, top, bottom);
            }
        }

        var (start, goal) = (Snap(from), Snap(to));
        // Both ends may be inside furniture, such as a chair.
        _map[start] &= unchecked((byte)~Solid);
        _map[goal] &= unchecked((byte)~Solid);
        var target = MiddleOf(goal);
        float Left(int spot)
        {
            var d = (MiddleOf(spot) - target).Abs() / CellSize;
            return MathF.Max(d.X, d.Z) + 0.414f * MathF.Min(d.X, d.Z);
        }

        Array.Fill(_cost, float.PositiveInfinity);
        var open = new PriorityQueue<int, float>();
        _cost[start] = 0;
        _cameFrom[start] = -1;
        open.Enqueue(start, Left(start));
        var (nearest, nearestLeft) = (start, float.PositiveInfinity);
        arrives = false;
        while (open.TryDequeue(out var here, out var estimate))
        {
            var left = Left(here);
            if (estimate > _cost[here] + left + 0.001f) continue; // a better way here was found since
            if (here == goal)
            {
                (nearest, arrives) = (goal, true);
                break;
            }
            // Being on another storey is as bad as being across the plot.
            var off = left + MathF.Abs(MiddleOf(here).Y - target.Y) * 30;
            if (off < nearestLeft) (nearest, nearestLeft) = (here, off);
            for (var dx = -1; dx <= 1; dx++)
                for (var dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0 || !Leads(here, dx, dz, out var next)) continue;
                    Consider(here, next, dx != 0 && dz != 0 ? 1.414f : 1);
                }
            if (links.TryGetValue(here, out var stairs)) foreach (var (next, _, _) in stairs) if ((_map[next] & Solid) == 0) Consider(here, next, 10);
        }

        void Consider(int here, int next, float step)
        {
            var cost = _cost[here] + step;
            if (cost >= _cost[next]) return;
            _cost[next] = cost;
            _cameFrom[next] = here;
            open.Enqueue(next, cost + Left(next));
        }

        var route = new List<Vector3>();
        for (var spot = nearest; spot >= 0; spot = _cameFrom[spot])
        {
            route.Add(MiddleOf(spot));
            var before = _cameFrom[spot];
            if (before < 0 || LevelOfSpot(before) == LevelOfSpot(spot)) continue;
            var (_, foot, head) = links[before].First(l => l.To == spot);
            route.Add(head);
            route.Add(foot);
        }
        route.Reverse();
        return route;
    }

    /// <summary>The nearest shredder that one can get to and jump into, and the way there.</summary>
    public (Furniture Shredder, List<Vector3> Route)? WayToShredder(Vector3 from)
    {
        foreach (var f in Items.Values.Where(f => f.Shredder != null && !f.Held).OrderBy(f => f.GlobalPosition.DistanceTo(from)))
            foreach (var side in f.Sides)
            {
                if (!IsFree(side) || WallBetween(side, f.GlobalPosition)) continue;
                var route = Route(from, side, out var arrives);
                if (arrives) return (f, route);
            }
        return null;
    }

    /// <summary>One step to a neighbouring cell. Corners are not cut, neither around furniture nor around walls.</summary>
    private bool Leads(int from, int dx, int dz, out int to)
    {
        to = from + dz * Wide + dx;
        var (x, z) = (from % Wide + dx, from / Wide % Wide + dz);
        if (x is < 0 or >= Wide || z is < 0 or >= Wide || (_map[to] & Solid) != 0) return false;
        if (dx == 0) return ((dz < 0 ? _map[from] : _map[to]) & NorthWall) == 0;
        if (dz == 0) return ((dx < 0 ? _map[from] : _map[to]) & WestWall) == 0;
        return Leads(from, dx, 0, out var beside) && Leads(beside, 0, dz, out _) && Leads(from, 0, dz, out beside) && Leads(beside, dx, 0, out _);
    }

    private int Snap(Vector3 p)
    {
        // Someone on the stairs goes on from the nearer end.
        var cell = CellAt(p);
        var stairs = Items.Values.FirstOrDefault(f => f.Kind.IsStairs && f.Area.HasPoint(cell) && p.Y > f.Level * StoreyHeight + 0.05f && p.Y < (f.Level + 1) * StoreyHeight - 0.05f);
        if (stairs != null)
        {
            var up = p.Y / StoreyHeight - stairs.Level > 0.5f;
            return SpotAt(stairs.Level + (up ? 1 : 0), (up ? stairs.Head : stairs.Foot).Position);
        }
        return SpotAt(LevelOf(p.Y), cell.Clamp(Vector2I.One * -Margin, Vector2I.One * (Cells + Margin - 1)));
    }

    // ---- places to be ----------------------------------------------------------------------------

    /// <summary>True for a spot on a floor where nothing stands.</summary>
    public bool IsFree(Vector3 p)
    {
        var (level, cell) = (LevelOf(p.Y), CellAt(p));
        return HasFloor(level, cell) && !On(level).Any(f => f.Kind.Blocks && f.Area.HasPoint(cell));
    }

    /// <summary>True for a spot with something solid on it, or with nothing under it.</summary>
    public bool IsBlocked(Vector3 p)
    {
        DrawMap();
        return (_map[Snap(p)] & Solid) != 0;
    }

    /// <summary>A random spot with free floor around it and out of the way of doors and stairs, if there is one.</summary>
    public Vector3? OpenFloor()
    {
        var tiles = Enumerable.Range(0, Levels).SelectMany(l => TilesOn(l).Select(t => (Level: l, Tile: t))).ToList();
        for (var tries = 0; tries < 20 && tiles.Count > 0; tries++)
        {
            var (level, tile) = tiles[GD.RandRange(0, tiles.Count - 1)];
            var area = new Rect2I(tile * 2 + new Vector2I(GD.RandRange(-1, 0), GD.RandRange(-1, 0)), 3, 3);
            if (!Each(area).All(c => HasFloor(level, c)) || On(level).Any(f => f.Kind.Blocks && area.Intersects(f.Area))) continue;
            if (KeepClear(level, null).Any(area.Intersects) || _walls.Keys.Any(e => e.Level == level && e.Cuts(area))) continue;
            return new Vector3(area.Position.X + 1.5f, 0, area.Position.Y + 1.5f) * CellSize + new Vector3(0, level * StoreyHeight, 0);
        }
        return null;
    }

    /// <summary>Spots in front of the windows that look outside, with the direction to look in.</summary>
    public IEnumerable<(Vector3 At, Vector3 Outward)> Windows
    {
        get
        {
            foreach (var (e, _) in _walls.Where(w => w.Value == WallKind.Window))
            {
                var (before, after) = (HasTile(e.Level, e.Tiles.Before), HasTile(e.Level, e.Tiles.After));
                if (before == after) continue;
                var outward = before ? e.Normal : -e.Normal;
                yield return (e.Middle - outward * 0.35f, outward);
            }
        }
    }

    /// <summary>True when a wall, but not a door, stands between two spots on the same floor.</summary>
    public bool WallBetween(Vector3 a, Vector3 b)
    {
        var level = LevelOf(a.Y);
        foreach (var (e, kind) in _walls)
        {
            if (e.Level != level || kind == WallKind.Door) continue;
            // Sides holds the distance to the wall, along holds the position in its direction.
            var (sideA, sideB) = e.AlongX ? (a.Z - e.Z, b.Z - e.Z) : (a.X - e.X, b.X - e.X);
            if (sideA < 0 == sideB < 0) continue;
            var t = sideA / (sideA - sideB);
            var along = e.AlongX ? Mathf.Lerp(a.X, b.X, t) - e.X : Mathf.Lerp(a.Z, b.Z, t) - e.Z;
            if (along is >= 0 and <= 1) return true;
        }
        return false;
    }
}
