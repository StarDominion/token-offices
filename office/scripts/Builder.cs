using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>Building work that is drawn on the ground by dragging the mouse.</summary>
public enum Tool { None, Floor, Wall, Window, Door, KnockDown, TakeUp }

/// <summary>Build mode: floors and walls on the metre grid, and furniture on the half-metre grid.</summary>
public partial class Builder : Node
{
    private static readonly Color Good = new(0.35f, 0.95f, 0.5f, 0.4f);
    private static readonly Color Bad = new(1, 0.25f, 0.25f, 0.5f);
    private static readonly Color Under = new(0.55f, 0.8f, 1, 0.25f);

    public event Action? Changed;
    public event Action<string>? Notice;
    public event Action? Finished;
    /// <summary>What is in hand now: a tool, a new piece of a type, or nothing.</summary>
    public event Action<Tool, string>? Chosen;

    /// <summary>A new painting was put up, and has no picture yet.</summary>
    public event Action<Furniture>? PaintingHung;

    public Plan Plan = null!;
    public CameraRig Rig = null!;

    /// <summary>The piece being placed or moved.</summary>
    public Furniture? Held { get; private set; }
    /// <summary>What dragging does. Only while no piece is held.</summary>
    public Tool Tool { get; private set; }

    private bool _active, _isNew, _asRoom;
    private Vector2I _homeCell;
    private int _homeTurns, _homeLevel;
    private Furniture? _hover;
    private Vector2 _pressedAt;
    private Vector3? _dragFrom;
    private readonly Stack<Layout> _undo = new();

    // What the work under way will look like, and its price.
    private readonly Node3D _sketch = new() { Visible = false };
    private readonly MeshInstance3D[] _boxes = new MeshInstance3D[4];
    private readonly StandardMaterial3D _ink = new() { Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    private readonly Label3D _price = new()
    {
        Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 46, PixelSize = 0.0011f, FixedSize = true, OutlineSize = 14,
        OutlineModulate = new(0.05f, 0.06f, 0.09f, 0.9f), NoDepthTest = true, RenderPriority = 6, OutlineRenderPriority = 5,
    };

    public override void _Ready()
    {
        AddChild(_sketch);
        for (var i = 0; i < _boxes.Length; i++)
        {
            _sketch.AddChild(_boxes[i] = new MeshInstance3D { Mesh = new BoxMesh(), MaterialOverride = _ink, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        AddChild(_price);
        _price.Visible = false;
    }

    public void Start()
    {
        _active = true;
        Plan.ShowGrid(true);
    }

    public void Stop()
    {
        Cancel();
        Hover(null);
        _active = false;
        Plan.ShowGrid(false);
    }

    /// <summary>Takes a new piece from the catalogue.</summary>
    public void Take(string type)
    {
        Cancel();
        Hover(null);
        Held = Furniture.Create(type);
        Held.SetHeld(true);
        Plan.AddChild(Held);
        _isNew = true;
        FollowMouse();
        Chosen?.Invoke(Tool.None, type);
    }

    public void PickUp(Furniture f)
    {
        Cancel();
        Hover(null);
        (Held, _isNew, _homeCell, _homeTurns, _homeLevel) = (f, false, f.Cell, f.Turns, f.Level);
        f.SetHeld(true);
    }

    public void Use(Tool tool)
    {
        Cancel();
        Hover(null);
        Tool = tool;
        Chosen?.Invoke(tool, "");
    }

    /// <summary>Puts a held piece back where it came from, and tools away.</summary>
    public void Cancel()
    {
        _dragFrom = null;
        _sketch.Visible = _price.Visible = false;
        if (Tool != Tool.None || Held != null) Chosen?.Invoke(Tool.None, "");
        Tool = Tool.None;
        if (Held == null) return;
        if (_isNew) Held.QueueFree();
        else
        {
            Held.Place(_homeCell, _homeTurns, _homeLevel);
            Held.SetHeld(false);
            Held.Tint(null);
        }
        Held = null;
    }

    public void Remember() => _undo.Push(Plan.Snapshot());

    public void Undo()
    {
        // Notes cannot be brought back by building again, so they are never lost this way.
        if (_undo.TryPeek(out var before) && Plan.Items.Values.Any(f => f.Board is { Sheet.IsEmpty: false } && !before.Items.Any(i => i.Id == f.Id && i.Type == f.Type)))
        {
            Notice?.Invoke("That would take away a whiteboard with notes on it. Delete its notes first.");
            return;
        }
        var tool = Tool;
        Cancel();
        if (!_undo.TryPop(out var layout))
        {
            Notice?.Invoke("Nothing to undo");
            return;
        }
        Hover(null);
        Plan.Restore(layout);
        Changed?.Invoke();
        if (tool != Tool.None) Use(tool);
    }

    public override void _Process(double delta)
    {
        if (!_active) return;
        if (Held != null) FollowMouse();
        else if (Tool != Tool.None) Sketch();
        else Hover(GetViewport().GuiGetHoveredControl() == null && Rig.Pick(Furniture.AnyLayer) is Furniture f && f.Level == Plan.ViewLevel ? f : null);
    }

    private void Hover(Furniture? f)
    {
        if (f == _hover) return;
        if (IsInstanceValid(_hover)) _hover!.Tint(null);
        _hover = f;
        f?.Tint(Under);
    }

    // ---- floors and walls ------------------------------------------------------------------------

    /// <summary>The work from where the drag began to where the mouse is, with boxes that show it.</summary>
    private (Work Work, List<(Vector3 Size, Vector3 At)> Boxes)? Draft()
    {
        if (Rig.FloorPoint() is not { } to) return null;
        var (from, level, ground) = (_dragFrom ?? to, Plan.ViewLevel, Plan.ViewLevel * Plan.StoreyHeight);
        if (Tool is Tool.Floor or Tool.TakeUp)
        {
            static Vector2I TileAt(Vector3 p) => new(Mathf.FloorToInt(p.X), Mathf.FloorToInt(p.Z));
            var (a, b) = (TileAt(from), TileAt(to));
            var low = new Vector2I(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
            var tiles = new Rect2I(low, new Vector2I(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)) - low + Vector2I.One);
            return (Tool == Tool.Floor ? Plan.Floor(level, tiles) : Plan.TakeUp(level, tiles),
                [(new(tiles.Size.X, 0.06f, tiles.Size.Y), new(low.X + tiles.Size.X / 2f, ground + 0.03f, low.Y + tiles.Size.Y / 2f))]);
        }
        var runs = Runs(from, to);
        var edges = runs.SelectMany(r => Enumerable.Range(0, r.Length).Select(i => new Edge(level, r.X + (r.AlongX ? i : 0), r.Z + (r.AlongX ? 0 : i), r.AlongX))).ToList();
        WallKind? kind = Tool switch { Tool.Wall => WallKind.Wall, Tool.Window => WallKind.Window, Tool.Door => WallKind.Door, _ => null };
        const float height = 1.2f;
        return (Plan.Wall(edges, kind), runs.Select(r => (r.AlongX ? new Vector3(r.Length, height, 0.18f) : new(0.18f, height, r.Length),
            new Vector3(r.X + (r.AlongX ? r.Length / 2f : 0), ground + height / 2, r.Z + (r.AlongX ? 0 : r.Length / 2f)))).ToList());
    }

    /// <summary>The nearest metre of the grid for a click, a straight line for a drag, or all four sides with Shift.</summary>
    private List<(int X, int Z, int Length, bool AlongX)> Runs(Vector3 from, Vector3 to)
    {
        var (x0, z0, x1, z1) = (Mathf.RoundToInt(from.X), Mathf.RoundToInt(from.Z), Mathf.RoundToInt(to.X), Mathf.RoundToInt(to.Z));
        var (left, top, width, depth) = (Math.Min(x0, x1), Math.Min(z0, z1), Math.Abs(x1 - x0), Math.Abs(z1 - z0));
        if (_dragFrom == null || width + depth == 0 || new Vector2(to.X - from.X, to.Z - from.Z).Length() < 0.6f)
        {
            var (x, z) = (from.X - MathF.Floor(from.X), from.Z - MathF.Floor(from.Z));
            var nearest = new[] { z, 1 - z, x, 1 - x }.Min();
            var (tileX, tileZ) = (Mathf.FloorToInt(from.X), Mathf.FloorToInt(from.Z));
            return nearest == z ? [(tileX, tileZ, 1, true)] : nearest == 1 - z ? [(tileX, tileZ + 1, 1, true)] : nearest == x ? [(tileX, tileZ, 1, false)] : [(tileX + 1, tileZ, 1, false)];
        }
        if (_asRoom && width > 0 && depth > 0) return [(left, top, width, true), (left, top + depth, width, true), (left, top, depth, false), (left + width, top, depth, false)];
        return width >= depth ? [(left, z0, width, true)] : [(x0, top, depth, false)];
    }

    private void Sketch()
    {
        var draft = _dragFrom != null || GetViewport().GuiGetHoveredControl() == null ? Draft() : null;
        _sketch.Visible = _price.Visible = draft != null;
        if (draft is not var (work, boxes)) return;
        _ink.AlbedoColor = work.Problem != null || !Plan.CanPay(work.Cost) ? Bad : Good;
        for (var i = 0; i < _boxes.Length; i++)
        {
            _boxes[i].Visible = i < boxes.Count;
            if (i < boxes.Count) (_boxes[i].Scale, _boxes[i].Position) = boxes[i];
        }
        _price.Position = boxes[0].At + new Vector3(0, 1.1f, 0);
        _price.Text = work.Problem ?? (Plan.IsMonitor ? "" : work.Cost < 0 ? $"+{Money.Text(-work.Cost)}" : Money.Text(work.Cost));
    }

    /// <summary>Does the work that is sketched, if it is possible and paid for.</summary>
    private void Finish()
    {
        var draft = Draft();
        _dragFrom = null;
        if (draft is not var (work, _)) return;
        if (work.Problem != null) Notice?.Invoke(work.Problem);
        else if (Afford(work.Cost))
        {
            Remember();
            work.Do();
            Plan.Pay(work.Cost);
            Plan.BuildShell();
            Changed?.Invoke();
        }
    }

    private bool Afford(long cost)
    {
        if (Plan.CanPay(cost)) return true;
        Notice?.Invoke(Plan.Balance is { } have
            ? $"This costs {Money.Text(cost)} tokens and you have {Money.Text(have)}. Robots earn more by working."
            : "Your tokens have not been counted yet. Try again in a moment.");
        return false;
    }

    // ---- furniture -------------------------------------------------------------------------------

    private void FollowMouse()
    {
        var (floor, ray) = (Rig.FloorPoint(), Rig.Ray);
        if (Held!.Kind.IsHanging && Plan.WallSpot(ray.From, ray.Direction, floor) is var (cell, turns)) Hang(Held, cell, turns);
        else if (floor is { } p)
        {
            var s = Held!.Footprint;
            Held.Place(new(Mathf.RoundToInt(p.X / Plan.CellSize - s.X / 2f), Mathf.RoundToInt(p.Z / Plan.CellSize - s.Y / 2f)), Held.Turns, Plan.ViewLevel);
        }
        Held!.Tint(HeldFits && (!_isNew || Plan.CanPay(Held.Kind.Price)) ? Good : Bad);
    }

    /// <summary>Holds a piece to the wall with its middle at the metre that starts at this cell, or a little to the side if it only fits there.</summary>
    private void Hang(Furniture f, Vector2I cell, int turns)
    {
        var (metres, along) = (f.Kind.Size.X / 2, turns % 2 == 0 ? new Vector2I(2, 0) : new(0, 2));
        var spots = Enumerable.Range(0, metres).OrderBy(i => Math.Abs(2 * i - metres + 1)).Select(i => cell - along * i).ToList();
        var fits = spots.FindIndex(s => Plan.Fits(f.Type, s, turns, Plan.ViewLevel, f));
        f.Place(spots[Math.Max(0, fits)], turns, Plan.ViewLevel);
    }

    private bool HeldFits => Plan.Fits(Held!.Type, Held.Cell, Held.Turns, Held.Level, Held);

    public bool Handle(InputEvent e)
    {
        if (!_active) return false;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
        {
            if (click.Pressed)
            {
                _pressedAt = click.Position;
                if (Tool != Tool.None) _dragFrom = Rig.FloorPoint();
                else if (Held != null) Drop(click.ShiftPressed);
                else if (_hover != null) PickUp(_hover);
            }
            else if (Tool != Tool.None)
            {
                _asRoom = click.ShiftPressed;
                if (_dragFrom != null) Finish();
            }
            // Picked up and dragged in one movement.
            else if (Held != null && !_isNew && click.Position.DistanceTo(_pressedAt) > 10) Drop(false);
            return true;
        }
        if (e is InputEventMouseMotion move) _asRoom = move.ShiftPressed;
        if (e is not InputEventKey { Pressed: true, Echo: false } key) return false;
        switch (key.Keycode)
        {
            case Key.Z when key.CtrlPressed:
                Undo();
                return true;
            case Key.R:
                if (Held != null) Held.Place(Held.Cell, Mathf.PosMod(Held.Turns + (key.ShiftPressed ? -1 : 1), 4), Held.Level);
                else if (_hover != null) TurnInPlace(_hover);
                return true;
            case Key.Delete or Key.Backspace or Key.X:
                if (Held != null && _isNew) Cancel();
                else if ((Held ?? _hover) is { } f) Delete(f);
                return true;
            case Key.Escape:
                if (Held != null || Tool != Tool.None) Cancel();
                else Finished?.Invoke();
                return true;
            default: return false;
        }
    }

    /// <summary>Puts the held piece down where it is. With <paramref name="again"/>, takes another one like it.</summary>
    public bool Drop(bool again)
    {
        if (Held == null) return false;
        if (!HeldFits)
        {
            Notice?.Invoke(Held.Kind.IsStairs ? "Stairs need free floor, and space at both ends and on the floor above"
                : Held.Kind.IsHanging ? $"It needs {(Held.Kind.Size.X > 2 ? $"{Held.Kind.Size.X / 2} metres" : "a metre")} of free wall without a window or a door" : "There is no room for it here");
            return false;
        }
        var (f, type, cell, turns, level, isNew) = (Held, Held.Type, Held.Cell, Held.Turns, Held.Level, _isNew);
        if (isNew)
        {
            if (!Afford(f.Kind.Price)) return false;
            Cancel();
            Remember();
            f = Plan.Add(type, cell, turns, level);
            Plan.Pay(f.Kind.Price);
            if (again)
            {
                Take(type);
                Held!.Place(Held.Cell, turns, level);
            }
            else if (f.Kind.IsStairs && !Plan.HasTile(level + 1, f.Head.Position / 2)) Notice?.Invoke("Page Up goes to the next storey. Build a floor there, up to the top of the stairs.");
        }
        else
        {
            Cancel();
            Remember();
            f.Place(cell, turns, level);
        }
        if (f.Kind.IsStairs) Plan.BuildShell();
        Changed?.Invoke();
        if (isNew && !again && f.IsPainting) PaintingHung?.Invoke(f);
        return true;
    }

    private void TurnInPlace(Furniture f)
    {
        for (var step = 1; step < 4; step++)
        {
            var turns = (f.Turns + step) % 4;
            if (!Plan.Fits(f.Type, f.Cell, turns, f.Level, f)) continue;
            Remember();
            f.Place(f.Cell, turns, f.Level);
            if (f.Kind.IsStairs) Plan.BuildShell();
            Changed?.Invoke();
            return;
        }
    }

    /// <summary>Sells a piece for what it costs, or in Monitor just takes it away. A robot whose desk is sold looks for another one.</summary>
    public void Delete(Furniture f)
    {
        Cancel();
        Hover(null);
        Remember();
        Plan.Remove(f);
        Plan.Pay(-f.Kind.Price);
        if (f.Board is { Sheet.IsEmpty: false }) Notice?.Invoke("The notes on it are gone too. Ctrl+Z brings both back, until you close the office.");
        if (f.Kind.IsStairs) Plan.BuildShell();
        Changed?.Invoke();
    }
}
