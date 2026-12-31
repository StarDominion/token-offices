using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace AiOffice;

[JsonConverter(typeof(JsonStringEnumConverter<WallKind>))]
public enum WallKind { Wall, Window, Door }

/// <summary>The saved form of the office.</summary>
public sealed class Layout
{
    /// <summary>Only in files from when the office was one room at the top of a tower: its size in cells.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Width { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Depth { get; set; }

    /// <summary>Tokens spent so far. Below zero while some of the starting money is left.</summary>
    public long Spent { get; set; }
    /// <summary>False only in files from before there were shredders.</summary>
    public bool KnowsShredders { get; set; }
    public List<FloorArea>? Floors { get; set; }
    public List<PlacedWall> Walls { get; set; } = new();
    public List<PlacedItem> Items { get; set; } = new();
}

/// <summary>A piece of floor, in tiles.</summary>
public sealed record FloorArea(int Level, int X, int Z, int Width, int Depth);
public sealed record PlacedWall(int Level, int X, int Z, bool AlongX, WallKind Kind);
/// <summary>A piece of furniture, in cells.</summary>
public sealed record PlacedItem(string Id, string Type, int X, int Z, int Turns, string Robot = "", int Level = 0, string Picture = "");

/// <summary>A place for one metre of wall: from a corner of the tile grid along x, or else along z.</summary>
public readonly record struct Edge(int Level, int X, int Z, bool AlongX)
{
    public Vector3 Middle => new(X + (AlongX ? 0.5f : 0), Level * Plan.StoreyHeight, Z + (AlongX ? 0 : 0.5f));
    /// <summary>The tiles on both sides. The normal of the edge points from the first to the second.</summary>
    public (Vector2I Before, Vector2I After) Tiles => (AlongX ? new(X, Z - 1) : new(X - 1, Z), new(X, Z));
    public Vector3 Normal => AlongX ? Vector3.Back : Vector3.Right;

    /// <summary>True when a wall here would cut through an area of cells, rather than run beside it.</summary>
    public bool Cuts(Rect2I cells) => AlongX
        ? cells.Position.Y < Z * 2 && Z * 2 < cells.End.Y && cells.Position.X < X * 2 + 2 && X * 2 < cells.End.X
        : cells.Position.X < X * 2 && X * 2 < cells.End.X && cells.Position.Y < Z * 2 + 2 && Z * 2 < cells.End.Y;
}

/// <summary>Building work that could be done, with what it costs (or brings in) and what is wrong with it.</summary>
public sealed record Work(long Cost, string? Problem, Action Do)
{
    public static Work Not(string why) => new(0, why, () => { });
}

/// <summary>
/// The office: storeys of floor and walls on a plot of land, what stands where, and the saved layout.
/// Furniture snaps to cells of half a metre, floors and walls to tiles of one metre. See Walking.cs for
/// finding the way through it and Shell.cs for what it looks like.
/// </summary>
public partial class Plan : Node3D
{
    public const float CellSize = 0.5f;
    /// <summary>The size of the plot in tiles, which are metres, and in cells.</summary>
    public const int Tiles = 40, Cells = Tiles * 2;
    public const int Levels = 5;
    /// <summary>From one floor to the next. The slab of the floor above takes the last 0.2 m.</summary>
    public const float StoreyHeight = 3;

    /// <summary>What a new office can spend before any tokens have come in.</summary>
    public const long StartingMoney = 125_000;
    /// <summary>For one tile. Every storey costs twice as much as the one below it.</summary>
    public static long FloorPrice(int level) => 2_500L << level;
    public static long PriceOf(WallKind kind) => kind switch { WallKind.Door => 10_000, WallKind.Window => 3_000, _ => 2_000 };

    public Dictionary<string, Furniture> Items { get; } = new();
    public IReadOnlyDictionary<Edge, WallKind> Walls => _walls;
    public IEnumerable<Furniture> Desks => Items.Values.Where(f => f.IsDesk);
    public static string LayoutFile => Path.Combine(Bridge.Home, "layout.json");
    public static string BoardsFile => Path.Combine(Bridge.Home, "boards.json");

    /// <summary>
    /// In Monitor, building costs nothing. Its offices are not those of Play, so that nothing can be built for
    /// free there and sold here.
    /// </summary>
    public bool IsMonitor;
    /// <summary>Where the save that is open keeps its files.</summary>
    public string Folder = Bridge.Home;
    private string Own(string file) => Path.Combine(Folder, Path.GetFileName(file));

    private readonly bool[,,] _tiles = new bool[Levels, Tiles, Tiles];
    private readonly Dictionary<Edge, WallKind> _walls = new();
    /// <summary>
    /// The notes on every whiteboard that has any, by the id of the board. They are not part of the layout, so
    /// undoing building work leaves them alone. Notes of a board that was sold stay until the office is closed,
    /// in case that is undone.
    /// </summary>
    private readonly Dictionary<string, Sheet> _boards = new();
    private int _nextId = 1;

    /// <summary>Tokens written by Claude Code and Codex so far, or null before the bridge has said so.</summary>
    public long? Earned;
    public long Spent { get; private set; } = -StartingMoney;
    /// <summary>What the robots cost that are here now. The bridge keeps them, so undoing building work leaves this alone.</summary>
    public long CrewCost;
    /// <summary>What is left to spend, or in Monitor simply all that was earned.</summary>
    public long? Balance => IsMonitor ? Earned : Earned - Spent - CrewCost;
    public bool CanPay(long cost) => IsMonitor || cost <= 0 || Balance >= cost;
    public void Pay(long cost)
    {
        if (!IsMonitor) Spent += cost;
    }

    // ---- floors ----------------------------------------------------------------------------------

    private static readonly Rect2I Plot = new(0, 0, Cells, Cells);

    public static int LevelOf(float y) => Mathf.Clamp(Mathf.FloorToInt(y / StoreyHeight + 0.1f), 0, Levels - 1);
    public static Vector2I CellAt(Vector3 p) => new(Mathf.FloorToInt(p.X / CellSize), Mathf.FloorToInt(p.Z / CellSize));

    /// <summary>True where floor was built, even if stairs cut a hole in it.</summary>
    public bool HasTile(int level, Vector2I tile) =>
        level is >= 0 and < Levels && tile.X is >= 0 and < Tiles && tile.Y is >= 0 and < Tiles && _tiles[level, tile.X, tile.Y];

    /// <summary>True for a cell with floor to stand on.</summary>
    public bool HasFloor(int level, Vector2I cell, Furniture? ignore = null) =>
        HasTile(level, new(cell.X >> 1, cell.Y >> 1)) && !StairsBelow(level).Any(s => s != ignore && s.Area.HasPoint(cell));

    private IEnumerable<Furniture> On(int level) => Items.Values.Where(f => f.Level == level);
    /// <summary>The stairs that come up to a floor, and leave a hole in it.</summary>
    private IEnumerable<Furniture> StairsBelow(int level) => On(level - 1).Where(f => f.Kind.IsStairs);

    /// <summary>The highest storey with any floor.</summary>
    public int HighestLevel
    {
        get
        {
            for (var level = Levels - 1; level > 0; level--) if (TilesOn(level).Any()) return level;
            return 0;
        }
    }

    private IEnumerable<Vector2I> TilesOn(int level) =>
        from x in Enumerable.Range(0, Tiles) from z in Enumerable.Range(0, Tiles) where _tiles[level, x, z] select new Vector2I(x, z);

    /// <summary>The smallest area that holds the whole ground floor, in metres.</summary>
    public Rect2 Extent
    {
        get
        {
            var all = TilesOn(0).ToList();
            if (all.Count == 0) return new(Tiles / 2f - 4, Tiles / 2f - 4, 8, 8);
            var from = new Vector2(all.Min(t => t.X), all.Min(t => t.Y));
            return new(from, new Vector2(all.Max(t => t.X) + 1, all.Max(t => t.Y) + 1) - from);
        }
    }

    public Work Floor(int level, Rect2I tiles)
    {
        tiles = tiles.Intersection(new(0, 0, Tiles, Tiles));
        var wanted = Each(tiles).Where(t => !HasTile(level, t)).ToList();
        if (wanted.Count == 0) return Work.Not(tiles.HasArea() ? "There is a floor here already" : "This is outside your plot");
        var held = wanted.Where(t => level == 0 || HasTile(level - 1, t)).ToList();
        if (held.Count == 0) return Work.Not("It needs a room underneath to rest on");
        return new(held.Count * FloorPrice(level), null, () => { foreach (var t in held) _tiles[level, t.X, t.Y] = true; });
    }

    /// <summary>Takes floor away, along with walls that no longer stand beside any.</summary>
    public Work TakeUp(int level, Rect2I tiles)
    {
        var gone = Each(tiles).Where(t => HasTile(level, t)).ToHashSet();
        if (gone.Count == 0) return Work.Not("There is no floor here");
        bool Touches(Rect2I cells) => gone.Any(t => cells.Intersects(new(t * 2, 2, 2)));
        if (On(level).Any(f => Touches(f.Area))) return Work.Not("Something stands on it. Move it first.");
        if (gone.Any(t => HasTile(level + 1, t))) return Work.Not("The floor above rests on it");
        bool Stays(Vector2I t) => HasTile(level, t) && !gone.Contains(t);
        var walls = _walls.Where(w => w.Key.Level == level && !Stays(w.Key.Tiles.Before) && !Stays(w.Key.Tiles.After)).ToList();
        return new(-gone.Count * FloorPrice(level) - walls.Sum(w => PriceOf(w.Value)), null, () =>
        {
            foreach (var t in gone) _tiles[level, t.X, t.Y] = false;
            foreach (var w in walls) _walls.Remove(w.Key);
        });
    }

    private static IEnumerable<Vector2I> Each(Rect2I area) =>
        from x in Enumerable.Range(area.Position.X, area.Size.X) from z in Enumerable.Range(area.Position.Y, area.Size.Y) select new Vector2I(x, z);

    // ---- walls -----------------------------------------------------------------------------------

    /// <summary>Puts walls, windows or doors on these edges in place of what is there, or with null takes it away.</summary>
    public Work Wall(IReadOnlyCollection<Edge> edges, WallKind? kind)
    {
        if (kind is not { } wanted)
        {
            var old = edges.Where(_walls.ContainsKey).ToList();
            if (old.Any(HasHanging)) return Work.Not(TakeDown);
            return old.Count == 0 ? Work.Not("There is no wall here") : new(-old.Sum(e => PriceOf(_walls[e])), null, () => { foreach (var e in old) _walls.Remove(e); });
        }
        var beside = edges.Where(e => HasTile(e.Level, e.Tiles.Before) || HasTile(e.Level, e.Tiles.After)).ToList();
        if (beside.Count == 0) return Work.Not("Walls need a floor beside them");
        var changed = beside.Where(e => !_walls.TryGetValue(e, out var now) || now != wanted).ToList();
        if (changed.Count == 0) return Work.Not("That is here already");
        if (wanted != WallKind.Wall && changed.Any(HasHanging)) return Work.Not(TakeDown);
        foreach (var e in changed)
        {
            if (On(e.Level).Any(f => e.Cuts(f.Area))) return Work.Not("Something stands in the way. Move it first.");
            if (On(e.Level).Any(f => f.Kind.IsStairs && e.Cuts(f.Area.Merge(f.Foot))) || StairsBelow(e.Level).Any(f => e.Cuts(f.Area.Merge(f.Head))))
                return Work.Not("That would block the stairs");
            if (wanted == WallKind.Door && On(e.Level).Any(f => f.Kind.Blocks && f.Area.Intersects(Threshold(e)))) return Work.Not("Something stands in front of it. Move it first.");
        }
        return new(changed.Sum(e => PriceOf(wanted) - (_walls.TryGetValue(e, out var now) ? PriceOf(now) : 0)), null,
            () => { foreach (var e in changed) _walls[e] = wanted; });
    }

    private const string TakeDown = "Something hangs there. Move it first.";
    private bool HasHanging(Edge e) => On(e.Level).Any(f => f.Kind.IsHanging && EdgesBehind(f.Area, f.Turns, f.Level).Contains(e));

    /// <summary>The places for walls along the back of an area. A null means that no wall can be there.</summary>
    private static IEnumerable<Edge?> EdgesBehind(Rect2I area, int turns, int level)
    {
        var back = Furniture.BackOf(turns);
        foreach (var c in Each(Furniture.Beyond(area, turns)))
        {
            // The line between the cell behind and the piece. Walls stand on every second line of cells.
            var line = back.X + back.Y > 0 ? c : c - back;
            yield return ((back.X != 0 ? line.X : line.Y) & 1) != 0 ? null : new Edge(level, line.X >> 1, line.Y >> 1, back.X == 0);
        }
    }

    /// <summary>
    /// The metre of wall that the mouse points at, as a place for something to hang: either the wall itself,
    /// or the floor in front of it, since walls may be cut down.
    /// </summary>
    public (Vector2I Cell, int Turns)? WallSpot(Vector3 eye, Vector3 look, Vector3? floor)
    {
        (float Rank, Vector2I Cell, int Turns)? best = null;
        foreach (var e in _walls.Where(w => w.Key.Level == ViewLevel && w.Value == WallKind.Wall).Select(w => w.Key))
            foreach (var (inside, outside, front) in new[] { (e.Tiles.Before, e.Tiles.After, -e.Normal), (e.Tiles.After, e.Tiles.Before, e.Normal) })
            {
                if (!HasTile(ViewLevel, inside)) continue;
                var rank = float.PositiveInfinity;
                bool Beside(Vector3 p) => MathF.Abs(e.AlongX ? p.X - e.Middle.X : p.Z - e.Middle.Z) <= 0.5f;
                if (!HasTile(ViewLevel, outside) && look.Dot(front) < 0)
                {
                    // Outer walls that face the camera are whole.
                    var distance = (e.Middle - eye).Dot(front) / look.Dot(front);
                    var hit = eye + look * distance;
                    if (distance > 0 && Beside(hit) && hit.Y >= e.Middle.Y && hit.Y <= e.Middle.Y + WallHeight) rank = distance - 1000;
                }
                if (floor is { } p && Beside(p) && (p - e.Middle).Dot(front) is >= 0 and < 1.25f and var away) rank = MathF.Min(rank, away);
                if (rank >= (best?.Rank ?? float.PositiveInfinity)) continue;
                var turns = Enumerable.Range(0, 4).First(t => Furniture.BackOf(t) == new Vector2I(-Mathf.RoundToInt(front.X), -Mathf.RoundToInt(front.Z)));
                best = (rank, new Vector2I(e.X * 2, e.Z * 2) - (inside == e.Tiles.Before ? e.AlongX ? Vector2I.Down : Vector2I.Right : Vector2I.Zero), turns);
            }
        return best is { } b ? (b.Cell, b.Turns) : null;
    }

    /// <summary>The cells just inside and outside a door.</summary>
    private static Rect2I Threshold(Edge e) => e.AlongX ? new(e.X * 2, e.Z * 2 - 1, 2, 2) : new(e.X * 2 - 1, e.Z * 2, 2, 2);

    /// <summary>Cells that must stay free so that everyone can get through doors and up and down stairs.</summary>
    private IEnumerable<Rect2I> KeepClear(int level, Furniture? ignore) =>
        _walls.Where(w => w.Key.Level == level && w.Value == WallKind.Door).Select(w => Threshold(w.Key))
            .Concat(On(level).Where(f => f.Kind.IsStairs && f != ignore).Select(f => f.Foot))
            .Concat(StairsBelow(level).Where(f => f != ignore).Select(f => f.Head));

    // ---- furniture -------------------------------------------------------------------------------

    public Furniture Add(string type, Vector2I cell, int turns, int level = 0, string id = "")
    {
        if (id == "")
        {
            while (Items.ContainsKey(_nextId.ToString()) || _boards.ContainsKey(_nextId.ToString())) _nextId++;
            id = _nextId.ToString();
        }
        var f = Furniture.Create(type);
        f.Id = id;
        AddChild(f);
        f.Place(cell, turns, level);
        Items[id] = f;
        f.PutUp(_boards.GetValueOrDefault(id) ?? Sheet.Empty);
        if (f.Board is { } board) board.Changed += () => SaveNotes(id, board.Sheet);
        Show(f);
        return f;
    }

    public void Remove(Furniture f)
    {
        Items.Remove(f.Id);
        f.QueueFree();
    }

    public bool Fits(string type, Vector2I cell, int turns, int level = 0, Furniture? ignore = null)
    {
        var area = new Rect2I(cell, Furniture.SizeOf(type, turns));
        var kind = Catalog.Items[type];
        var others = Items.Values.Where(f => f != ignore).ToList();
        if (!Plot.Encloses(area) || !Each(area).All(c => HasFloor(level, c, ignore))) return false;
        // Rugs, furniture and things on the wall can share a spot. Two on the wall only on different walls of a corner.
        bool Shares(Furniture f) => f.Kind.IsHanging && kind.IsHanging ? f.Turns != turns
            : f.Kind.IsHanging || kind.IsHanging ? !f.Kind.IsStairs && !kind.IsStairs
            : f.Kind.IsFlat != kind.IsFlat;
        if (others.Any(f => f.Level == level && area.Intersects(f.Area) && !Shares(f))) return false;
        if (kind.IsHanging && !EdgesBehind(area, turns, level).All(e => e is { } at && _walls.TryGetValue(at, out var wall) && wall == WallKind.Wall)) return false;
        if (kind.Blocks && KeepClear(level, ignore).Any(area.Intersects)) return false;
        if (!kind.IsStairs) return !_walls.Keys.Any(e => e.Level == level && e.Cuts(area));

        // Stairs also need free space at both ends, and the floor above gets a hole.
        var (foot, head) = (Furniture.Beyond(area, turns), Furniture.Beyond(area, turns + 2));
        return level + 1 < Levels
            && !others.Any(f => f.Kind.Blocks && (f.Level == level && foot.Intersects(f.Area) || f.Level == level + 1 && head.Intersects(f.Area)))
            && !others.Any(f => f.Level == level && f.Kind.IsFlat && area.Intersects(f.Area))
            && !others.Any(f => f.Level == level + 1 && area.Intersects(f.Area))
            && !_walls.Keys.Any(e => e.Level == level && e.Cuts(area.Merge(foot)) || e.Level == level + 1 && e.Cuts(area.Merge(head)));
    }

    // ---- saving ----------------------------------------------------------------------------------

    /// <summary>
    /// A small room with a few desks, where everything else has to be earned. In Monitor a big one, since a
    /// session can bring many robots at once.
    /// </summary>
    private Layout Starter => IsMonitor
        ? Room(18, 13,
        [
            ("desk", 8, 4, 0), ("desk", 14, 4, 0), ("desk", 20, 4, 0), ("desk", 26, 4, 0), ("desk", 8, 11, 0), ("desk", 14, 11, 0), ("desk", 20, 11, 0), ("desk", 26, 11, 0),
            ("small_desk", 13, 19, 0), ("small_desk", 17, 19, 0), ("small_desk", 21, 19, 0), ("small_desk", 25, 19, 0),
            ("shelf", 9, 0, 2), ("board", 14, 0, 2), ("coffee", 21, 0, 2), ("cooler", 25, 0, 2), ("rug", 2, 19, 0), ("sofa", 3, 22, 0), ("table", 4, 19, 0),
            ("lamp", 1, 22, 0), ("tree", 0, 12, 0), ("tree", 34, 24, 0), ("plant", 12, 4, 0), ("plant", 24, 4, 0), ("divider", 10, 20, 1),
        ])
        : Room(9, 8,
        [
            ("desk", 7, 4, 0), ("desk", 12, 4, 0), ("small_desk", 7, 10, 0),
            ("cooler", 8, 0, 2), ("plant", 0, 0, 0), ("plant", 17, 15, 0), ("lamp", 0, 15, 0), ("table", 2, 11, 0), ("shredder", 0, 3, 1),
        ]);

    private static Layout Room(int width, int depth, (string Type, int X, int Z, int Turns)[] items) => new()
    {
        Spent = -StartingMoney, Floors = [new(0, 0, 0, width, depth)], Walls = WallsAround(width, depth),
        Items = items.Select((e, i) => new PlacedItem((i + 1).ToString(), e.Type, e.X, e.Z, e.Turns)).ToList(),
    };

    /// <summary>Walls around a room on the ground floor, with windows in them and an entrance on the street side.</summary>
    private static List<PlacedWall> WallsAround(int width, int depth)
    {
        static WallKind Kind(int i, int length) => i % 3 == 0 || i == length - 1 ? WallKind.Wall : WallKind.Window;
        List<PlacedWall> all = new();
        for (var x = 0; x < width; x++)
        {
            all.Add(new(0, x, 0, true, x is 1 or 2 ? WallKind.Door : Kind(x, width)));
            all.Add(new(0, x, depth, true, Kind(x, width)));
        }
        for (var z = 0; z < depth; z++)
            foreach (var x in new[] { 0, width }) all.Add(new(0, x, z, false, Kind(z, depth)));
        return all;
    }

    public Layout Snapshot() => new()
    {
        Spent = Spent, KnowsShredders = true,
        Floors = Enumerable.Range(0, Levels).SelectMany(l => Areas(Tiles, (x, z) => _tiles[l, x, z]).Select(a => new FloorArea(l, a.Position.X, a.Position.Y, a.Size.X, a.Size.Y))).ToList(),
        Walls = _walls.Select(w => new PlacedWall(w.Key.Level, w.Key.X, w.Key.Z, w.Key.AlongX, w.Value)).ToList(),
        Items = Items.Values.Select(f => new PlacedItem(f.Id, f.Type, f.Cell.X, f.Cell.Y, f.Turns, f.Robot, f.Level, f.Picture)).ToList(),
    };

    /// <summary>
    /// Makes the office match a snapshot. Pieces that stay keep their identity, so agents stay seated.
    /// Agents whose desk is gone have to be given another one.
    /// </summary>
    public void Restore(Layout layout)
    {
        Spent = layout.Spent;
        Array.Clear(_tiles);
        foreach (var a in layout.Floors ?? [])
            if (a.Level is >= 0 and < Levels)
                foreach (var t in Each(new Rect2I(a.X, a.Z, Math.Max(0, a.Width), Math.Max(0, a.Depth)).Intersection(new(0, 0, Tiles, Tiles)))) _tiles[a.Level, t.X, t.Y] = true;
        _walls.Clear();
        foreach (var w in layout.Walls.Where(w => w.Level is >= 0 and < Levels)) _walls[new(w.Level, w.X, w.Z, w.AlongX)] = w.Kind;

        var wanted = layout.Items.Where(i => Catalog.Items.ContainsKey(i.Type)).ToDictionary(i => i.Id);
        foreach (var f in Items.Values.Where(f => !wanted.TryGetValue(f.Id, out var i) || i.Type != f.Type).ToList()) Remove(f);
        foreach (var item in wanted.Values)
        {
            var (cell, turns, level) = (new Vector2I(item.X, item.Z), Mathf.PosMod(item.Turns, 4), Mathf.Clamp(item.Level, 0, Levels - 1));
            if (Items.TryGetValue(item.Id, out var f)) f.Place(cell, turns, level);
            else f = Add(item.Type, cell, turns, level, item.Id);
            f.Robot = item.Robot ?? "";
            if (f.IsPainting && f.Picture != (item.Picture ?? "")) f.Hang(item.Picture ?? "");
        }
        BuildShell();
    }

    public void StartOver() => Restore(Starter);

    public void Save()
    {
        try
        {
            Write(Own(LayoutFile), Snapshot());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"The layout could not be saved: {e.Message}");
        }
    }

    private static void Write(string file, object what)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // Write beside the old file first, so that a crash cannot leave half of it behind.
        var next = file + ".new";
        File.WriteAllText(next, JsonSerializer.Serialize(what, new JsonSerializerOptions(Bridge.Json) { WriteIndented = true }));
        File.Move(next, file, overwrite: true);
    }

    private void SaveNotes(string id, Sheet notes)
    {
        if (notes.IsEmpty) _boards.Remove(id);
        else _boards[id] = notes;
        try
        {
            Write(Own(BoardsFile), _boards);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"The notes could not be saved: {e.Message}");
        }
    }

    private void LoadNotes()
    {
        var file = Own(BoardsFile);
        try
        {
            if (!File.Exists(file)) return;
            var all = JsonSerializer.Deserialize<Dictionary<string, Sheet?>>(File.ReadAllText(file), Bridge.Json) ?? throw new JsonException("empty");
            foreach (var (id, notes) in all) if (notes?.Cleaned() is { IsEmpty: false } sheet) _boards[id] = sheet;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // As with the layout, keep what we could not read.
            GD.PushWarning($"The notes could not be read: {e.Message}");
            try { File.Move(file, file + ".unreadable", overwrite: true); } catch (Exception f) when (f is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Load()
    {
        LoadNotes();
        var file = Own(LayoutFile);
        try
        {
            if (File.Exists(file))
            {
                var layout = JsonSerializer.Deserialize<Layout>(File.ReadAllText(file), Bridge.Json) ?? throw new JsonException("empty");
                if (layout.Floors == null) BringDown(layout);
                Restore(layout);
                foreach (var sold in _boards.Keys.Where(id => Items.GetValueOrDefault(id)?.Board == null).ToList()) _boards.Remove(sold);
                if (!layout.KnowsShredders) GiveShredder();
                return;
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Keep a layout we could not read rather than overwriting it.
            GD.PushWarning($"The layout could not be read: {e.Message}");
            try { File.Move(file, file + ".unreadable", overwrite: true); } catch (IOException) { }
        }
        Restore(Starter);
    }

    /// <summary>
    /// An older office gets a shredder for nothing, as a new one has: with its back to a wall and free floor in
    /// front, as near to the entrance as possible. When there is no such place, the user can still buy one.
    /// </summary>
    private void GiveShredder()
    {
        static Vector3 Middle(Vector2I tile) => new(tile.X + 0.5f, 0, tile.Y + 0.5f);
        if (Items.Values.Any(f => f.Shredder != null)) return;
        foreach (var tile in TilesOn(0).OrderBy(t => Middle(t).DistanceTo(Arrival)).ToList())
            for (var turns = 0; turns < 4; turns++)
            {
                var back = Furniture.BackOf(turns);
                var front = new Rect2I((tile - back) * 2, 2, 2);
                if (!WallBetween(Middle(tile), Middle(tile + back)) || WallBetween(Middle(tile), Middle(tile - back))) continue;
                if (!Each(front).All(c => HasFloor(0, c)) || On(0).Any(f => f.Kind.Blocks && f.Area.Intersects(front)) || KeepClear(0, null).Any(front.Intersects)) continue;
                if (!Fits("shredder", tile * 2, turns)) continue;
                Add("shredder", tile * 2, turns);
                return;
            }
    }

    /// <summary>Turns the room at the top of the tower into the same room on the ground, and keeps a copy of the old file.</summary>
    private static void BringDown(Layout layout)
    {
        File.Copy(LayoutFile, LayoutFile + ".tower", overwrite: true);
        var (width, depth) = (Mathf.Clamp((layout.Width + 1) / 2, 4, Tiles), Mathf.Clamp((layout.Depth + 1) / 2, 4, Tiles));
        layout.Floors = [new(0, 0, 0, width, depth)];
        layout.Walls = WallsAround(width, depth);
        layout.Spent = -StartingMoney;
        (layout.Width, layout.Depth) = (0, 0);
    }
}
