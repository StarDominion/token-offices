using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>
/// Draws the notes of one whiteboard into a texture, and lets the user work on them once the camera is in
/// front of it. The mouse arrives in board coordinates, which are millimetres.
/// </summary>
public partial class BoardView : SubViewport
{
    private enum Drag { None, Move, Resize, Connect, Text }

    /// <summary>The size of the white part.</summary>
    public static readonly Vector2 Area = new(1860, 1080);
    public static readonly Vector2 Smallest = new(140, 90);
    private static readonly Vector2 Usual = new(300, 190);
    /// <summary>Notes stay this far away from the frame.</summary>
    public const float Edge = 12;
    /// <summary>How near the mouse must be to a dot, a corner or an arrow to take it.</summary>
    private const float Reach = 18, Corner = 28;

    public static readonly Color[] Paints = [new("ffe27a"), new("ffc08f"), new("ffb0c6"), new("bbe7a6"), new("a9d6ff"), new("d6c6ff")];
    private static readonly Color White = new("fafbfc"), Ink = new("1f2430"), Line = new("4a5263"), Chosen = new("2f7de1");
    private static readonly Font Writing = new SystemFont { FontNames = ["Segoe UI", "SF Pro Text", "Noto Sans", "sans-serif"] };

    /// <summary>The notes are different from before and should be saved.</summary>
    public event Action? Changed;
    /// <summary>Something that the bar at the bottom shows is different.</summary>
    public event Action? Updated;

    public Sheet Sheet { get; private set; } = Sheet.Empty;
    /// <summary>The id of the note that is selected.</summary>
    public int? Selected { get; private set; }
    public Link? SelectedLink { get; private set; }
    public bool Editing => _typing != null;
    public bool Dragging => _drag != Drag.None;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    /// <summary>The colour of the selected note, or else of the next new one.</summary>
    public int Paint => Sheet.Find(Selected)?.Color ?? _paint;

    private int _paint;
    private int? _typing, _hover;
    private Drag _drag;
    private bool _moved, _open;
    private Vector2 _at, _start, _grab;
    /// <summary>What was on the board before the drag or the typing that is going on.</summary>
    private Sheet _before = Sheet.Empty;
    private readonly Stack<Sheet> _undo = new(), _redo = new();
    private int _fresh;

    private readonly Dictionary<int, Card> _cards = new();
    private readonly Control _papers = new() { Size = Area, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Layer _arrows, _marks;
    private readonly Label _hint = new()
    {
        Text = "Click the board, then double-click to write a note", Size = Area, MouseFilter = Control.MouseFilterEnum.Ignore,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    public BoardView()
    {
        Disable3D = true;
        TransparentBg = false;
        // More pixels on big displays, as for consoles.
        Size = (Vector2I)(Area * (DisplayServer.ScreenGetSize().Y >= 1300 ? 1.5f : 1));
        Size2DOverride = (Vector2I)Area;
        Size2DOverrideStretch = true;
        AddChild(new ColorRect { Color = White, Size = Area, MouseFilter = Control.MouseFilterEnum.Ignore });
        _hint.AddThemeFontOverride("font", Writing);
        _hint.AddThemeFontSizeOverride("font_size", 44);
        _hint.AddThemeColorOverride("font_color", new("a3abb8"));
        AddChild(_hint);
        AddChild(_arrows = new Layer { Paint = DrawArrows });
        AddChild(_papers);
        AddChild(_marks = new Layer { Paint = DrawMarks });
        Refresh();
    }

    /// <summary>Puts saved notes on the board.</summary>
    public void Load(Sheet sheet)
    {
        Sheet = sheet;
        Show();
    }

    public void Open()
    {
        _open = true;
        Notification((int)NotificationVpMouseEnter);
        Refresh();
    }

    public void Close()
    {
        CancelDrag();
        StopEditing();
        (Selected, SelectedLink, _hover) = (null, null, null);
        Notification((int)NotificationVpMouseExit);
        _open = false;
        Refresh();
    }

    // ---- drawing ---------------------------------------------------------------------------------

    /// <summary>The texture is only drawn while someone works on it, and for a moment after a change.</summary>
    private void Refresh()
    {
        _arrows.QueueRedraw();
        _marks.QueueRedraw();
        RenderTargetUpdateMode = UpdateMode.Always;
        _fresh = 3;
    }

    public override void _Process(double delta)
    {
        if (!_open && _fresh > 0 && --_fresh == 0) RenderTargetUpdateMode = UpdateMode.Disabled;
    }

    /// <summary>Makes the papers match the sheet.</summary>
    private void Show()
    {
        foreach (var id in _cards.Keys.Where(id => Sheet.Find(id) == null).ToList())
        {
            _papers.RemoveChild(_cards[id]);
            _cards[id].QueueFree();
            _cards.Remove(id);
        }
        for (var i = 0; i < Sheet.Notes.Count; i++)
        {
            var note = Sheet.Notes[i];
            if (!_cards.TryGetValue(note.Id, out var card)) _papers.AddChild(_cards[note.Id] = card = new Card());
            card.Show(note, note.Id == _typing);
            _papers.MoveChild(card, i);
        }
        _hint.Visible = Sheet.IsEmpty;
        if (Sheet.Find(Selected) == null) Selected = null;
        if (SelectedLink != null && !Sheet.Links.Contains(SelectedLink)) SelectedLink = null;
        Refresh();
    }

    private partial class Layer : Control
    {
        public Action<Control> Paint = null!;

        public Layer()
        {
            Size = BoardView.Area;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw() => Paint(this);
    }

    /// <summary>One piece of paper. It is a text field that only takes input while its note is being edited.</summary>
    private partial class Card : Panel
    {
        private const float Pad = 14;
        private const int Largest = 32, Least = 14;

        private readonly StyleBoxFlat _paper = new() { ShadowColor = new(0, 0, 0, 0.22f), ShadowSize = 7, ShadowOffset = new(0, 4) };
        public readonly TextEdit Field = new()
        {
            WrapMode = TextEdit.LineWrappingMode.Boundary, Editable = false, ContextMenuEnabled = false, DragAndDropSelectionEnabled = false,
            CaretBlink = true, MouseFilter = MouseFilterEnum.Ignore, FocusMode = FocusModeEnum.None, Position = new(Pad, Pad),
        };

        public Card()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            _paper.SetCornerRadiusAll(5);
            AddThemeStyleboxOverride("panel", _paper);
            foreach (var state in new[] { "normal", "focus", "read_only" }) Field.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
            foreach (var part in new[] { "font_color", "font_readonly_color", "caret_color" }) Field.AddThemeColorOverride(part, Ink);
            Field.AddThemeColorOverride("selection_color", new(0.18f, 0.49f, 0.88f, 0.35f));
            Field.AddThemeColorOverride("background_color", Colors.Transparent);
            Field.AddThemeFontOverride("font", Writing);
            Field.TextChanged += Fit;
            AddChild(Field);
        }

        /// <summary>Someone who types is ahead of the sheet, so their text is left alone.</summary>
        public void Show(Note note, bool typing)
        {
            (Position, _paper.BgColor) = (note.Area.Position, Paints[note.Color]);
            var fits = Size == note.Area.Size;
            Size = note.Area.Size;
            Field.Size = Size - Vector2.One * 2 * Pad;
            if (!typing && Field.Text != note.Text)
            {
                Field.Text = note.Text;
                fits = false;
            }
            if (!fits) Fit();
        }

        /// <summary>Writes as large as fits on the paper. What is too long even for small letters can be scrolled.</summary>
        private void Fit()
        {
            for (var size = Largest; size >= Least; size -= 2)
            {
                Field.AddThemeFontSizeOverride("font_size", size);
                if (Field.GetTotalVisibleLineCount() * Field.GetLineHeight() <= Field.Size.Y) break;
            }
        }

        public void SetTyping(bool on)
        {
            Field.Editable = on;
            Field.MouseFilter = on ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
            Field.FocusMode = on ? FocusModeEnum.All : FocusModeEnum.None;
            Field.Deselect();
            if (!on) return;
            Field.ClearUndoHistory();
            Field.GrabFocus();
            Field.SetCaretLine(Field.GetLineCount() - 1);
            Field.SetCaretColumn(Field.GetLine(Field.GetLineCount() - 1).Length);
        }
    }

    /// <summary>Where an arrow leaves the one note and reaches the other, or null when they overlap too much to see it.</summary>
    private (Vector2 From, Vector2 To)? Ends(Link link)
    {
        if (Sheet.Find(link.From) is not { } a || Sheet.Find(link.To) is not { } b) return null;
        var (from, to) = (a.Area.GetCenter(), b.Area.GetCenter());
        var (start, end) = (Border(a.Area, to), Border(b.Area.Grow(5), from));
        return (end - start).Dot(to - from) > 0 ? (start, end) : null;
    }

    /// <summary>The point where the line from the middle of an area towards another point crosses its border.</summary>
    private static Vector2 Border(Rect2 area, Vector2 towards)
    {
        var (middle, half) = (area.GetCenter(), area.Size / 2);
        var way = towards - middle;
        var most = MathF.Max(MathF.Abs(way.X) / half.X, MathF.Abs(way.Y) / half.Y);
        return most <= 1 ? towards : middle + way / most;
    }

    private static void DrawArrow(Control on, Vector2 from, Vector2 to, Color color, float width)
    {
        if (from.DistanceTo(to) < 1) return;
        var way = (to - from).Normalized();
        var (tip, side) = (MathF.Min(24, from.DistanceTo(to)), way.Orthogonal() * 11);
        on.DrawLine(from, to - way * tip * 0.8f, color, width, true);
        on.DrawColoredPolygon([to, to - way * tip + side, to - way * tip - side], color);
    }

    private void DrawArrows(Control on)
    {
        foreach (var link in Sheet.Links)
            if (Ends(link) is var (from, to)) DrawArrow(on, from, to, link == SelectedLink ? Chosen : Line, link == SelectedLink ? 8 : 5);
    }

    private static Vector2[] Dots(Rect2 a) =>
        [new(a.GetCenter().X, a.Position.Y), new(a.End.X, a.GetCenter().Y), new(a.GetCenter().X, a.End.Y), new(a.Position.X, a.GetCenter().Y)];

    private void DrawMarks(Control on)
    {
        if (!_open) return;
        if (_drag == Drag.Connect && Sheet.Find(Selected) is { } source)
        {
            var target = Target();
            if (target != null) on.DrawRect(target.Area.Grow(4), Chosen, false, 5);
            DrawArrow(on, Border(source.Area, _at), target == null ? _at : Border(target.Area.Grow(5), source.Area.GetCenter()), Chosen, 5);
            return;
        }
        if (Sheet.Find(Selected) is { } chosen) on.DrawRect(chosen.Area.Grow(2), Chosen, false, 4);
        foreach (var id in new[] { _hover, Selected }.Distinct())
        {
            if (id == _typing || Sheet.Find(id) is not { } note) continue;
            foreach (var dot in Dots(note.Area))
            {
                on.DrawCircle(dot, 10, Chosen, true, -1, true);
                on.DrawCircle(dot, 6, Colors.White, true, -1, true);
            }
            foreach (var step in new[] { 8, 15, 22 }) on.DrawLine(note.Area.End - new Vector2(step, 4), note.Area.End - new Vector2(4, step), new(Ink, 0.55f), 2.5f, true);
        }
    }

    // ---- mouse -----------------------------------------------------------------------------------

    /// <summary>The note whose dot or corner is at a point, and what dragging from there does.</summary>
    private (Note Note, Drag Drag)? GripAt(Vector2 at)
    {
        foreach (var note in Sheet.Notes.Reverse())
        {
            if (Dots(note.Area).Any(d => d.DistanceTo(at) < Reach)) return (note, Drag.Connect);
            if (new Rect2(note.Area.End - Vector2.One * Corner, Vector2.One * Corner).HasPoint(at)) return (note, Drag.Resize);
            if (note.Area.HasPoint(at)) return null;
        }
        return null;
    }

    private Link? LinkAt(Vector2 at) => Sheet.Links.LastOrDefault(l =>
        Ends(l) is var (from, to) && Geometry2D.GetClosestPointToSegment(at, from, to).DistanceTo(at) < Reach);

    /// <summary>The note that an arrow would go to if it was let go now.</summary>
    private Note? Target() => Sheet.At(_at) is { } note && note.Id != Selected ? note : null;

    public Input.CursorShape Cursor
    {
        get
        {
            if (_typing != null && Sheet.Find(_typing)!.Area.HasPoint(_at)) return Input.CursorShape.Ibeam;
            return (_drag != Drag.None ? _drag : GripAt(_at)?.Drag ?? (Sheet.At(_at) != null ? Drag.Move : Drag.None)) switch
            {
                Drag.Move => Input.CursorShape.Move,
                Drag.Resize => Input.CursorShape.Fdiagsize,
                Drag.Connect => Input.CursorShape.Cross,
                Drag.Text => Input.CursorShape.Ibeam,
                _ => LinkAt(_at) != null ? Input.CursorShape.PointingHand : Input.CursorShape.Arrow,
            };
        }
    }

    public void Point(InputEventMouse e, Vector2 at)
    {
        _at = at;
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click: Press(click, at); break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left }: Release(e, at); break;
            case InputEventMouseButton when _typing != null: Pass(e, at); break; // the wheel
            case InputEventMouseMotion: Move(e, at); break;
        }
        _hover = Sheet.Notes.LastOrDefault(n => n.Area.Grow(Reach).HasPoint(at))?.Id;
        _marks.QueueRedraw();
    }

    /// <summary>Hands the mouse to the text field.</summary>
    private void Pass(InputEventMouse e, Vector2 at)
    {
        var copy = (InputEventMouse)e.Duplicate();
        copy.Position = copy.GlobalPosition = at;
        PushInput(copy, true);
    }

    private void Press(InputEventMouseButton e, Vector2 at)
    {
        CancelDrag();
        if (_typing != null)
        {
            if (Sheet.Find(_typing)!.Area.HasPoint(at))
            {
                _drag = Drag.Text;
                Pass(e, at);
                return;
            }
            StopEditing();
        }
        (_before, _start, _moved) = (Sheet, at, false);
        if (GripAt(at) is var (held, grip))
        {
            Select(held.Id);
            (_drag, _grab) = (grip, held.Area.End - at);
        }
        else if (Sheet.At(at) is { } note)
        {
            Select(note.Id);
            if (e.DoubleClick) Edit(note.Id);
            else (_drag, _grab) = (Drag.Move, note.Area.Position - at);
        }
        else if (LinkAt(at) is { } link) Select(null, link);
        else
        {
            Select(null);
            if (e.DoubleClick && new Rect2(Vector2.Zero, Area).HasPoint(at)) Add(at);
        }
    }

    private void Move(InputEventMouse e, Vector2 at)
    {
        if (_drag == Drag.Text) Pass(e, at);
        if (_drag is not (Drag.Move or Drag.Resize) || Sheet.Find(Selected) is not { } note) return;
        // A hand that shakes while clicking moves nothing.
        if (!_moved && at.DistanceTo(_start) < 6) return;
        _moved = true;
        var (low, high) = (Vector2.One * Edge, Area - Vector2.One * Edge);
        if (_drag == Drag.Move)
        {
            var to = (at + _grab).Clamp(low, high - note.Area.Size);
            note = note with { X = to.X, Y = to.Y };
        }
        else
        {
            var size = (at + _grab - note.Area.Position).Clamp(Smallest, high - note.Area.Position);
            note = note with { Width = size.X, Height = size.Y };
        }
        Sheet = Sheet.Put(note);
        Show();
    }

    private void Release(InputEventMouse e, Vector2 at)
    {
        var drag = _drag;
        _drag = Drag.None;
        if (drag == Drag.Text) Pass(e, at);
        else if (drag == Drag.Connect && Target() is { } target) Change(Sheet.Join(Selected!.Value, target.Id));
        else if (drag is Drag.Move or Drag.Resize && _moved) Commit();
    }

    /// <summary>Puts back what is being dragged.</summary>
    private void CancelDrag()
    {
        if (_drag is Drag.Move or Drag.Resize && _moved)
        {
            Sheet = _before;
            Show();
        }
        _drag = Drag.None;
        _marks.QueueRedraw();
    }

    // ---- keys ------------------------------------------------------------------------------------

    /// <summary>Returns false for Escape when there is nothing here to stop, which means that the user wants to leave.</summary>
    public bool Type(InputEventKey e)
    {
        if (e.Keycode == Key.Escape)
        {
            if (_drag is not (Drag.None or Drag.Text)) CancelDrag();
            else if (_typing != null) StopEditing();
            else return false;
            return true;
        }
        if (_typing != null)
        {
            PushInput(e, true);
            return true;
        }
        if (_drag != Drag.None) return true;
        var command = e.CtrlPressed || e.MetaPressed;
        switch (e.Keycode)
        {
            case Key.Delete or Key.Backspace: Delete(); break;
            case Key.Enter or Key.KpEnter or Key.F2 when Selected is { } id: Edit(id); break;
            case Key.N when !command: Add(); break;
            case Key.D when command: Duplicate(); break;
            case Key.Y when command: Redo(); break;
            case Key.Z when command && e.ShiftPressed: Redo(); break;
            case Key.Z when command: Undo(); break;
        }
        return true;
    }

    // ---- what one can do with notes --------------------------------------------------------------

    private void Select(int? note, Link? link = null)
    {
        if (note == Selected && link == SelectedLink) return;
        (Selected, SelectedLink) = (note, link);
        Refresh();
        Updated?.Invoke();
    }

    private void Change(Sheet next)
    {
        _before = Sheet;
        Sheet = next;
        Commit();
    }

    /// <summary>Makes everything since <see cref="_before"/> one step that can be undone.</summary>
    private void Commit()
    {
        if (ReferenceEquals(Sheet, _before)) return;
        _undo.Push(_before);
        _redo.Clear();
        Show();
        Changed?.Invoke();
        Updated?.Invoke();
    }

    /// <summary>Starts a new note around a point, or where there is room for one.</summary>
    public void Add(Vector2? middle = null)
    {
        CancelDrag();
        StopEditing();
        _before = Sheet;
        var at = (middle - Usual / 2 ?? FreeSpot()).Clamp(Vector2.One * Edge, Area - Vector2.One * Edge - Usual);
        var note = new Note(Sheet.NextId, at.X, at.Y, Usual.X, Usual.Y, _paint);
        Sheet = Sheet.Put(note);
        StartTyping(note.Id);
    }

    private Vector2 FreeSpot()
    {
        for (var y = 50f; y + Usual.Y < Area.Y - Edge; y += 40)
            for (var x = 50f; x + Usual.X < Area.X - Edge; x += 40)
                if (!Sheet.Notes.Any(n => n.Area.Grow(30).Intersects(new(x, y, Usual)))) return new(x, y);
        return (Area - Usual) / 2 + Vector2.One * 30 * (Sheet.Notes.Count % 10);
    }

    public void Edit(int id)
    {
        CancelDrag();
        StopEditing();
        if (Sheet.Find(id) is not { } note) return;
        _before = Sheet;
        Sheet = Sheet.Put(note);
        StartTyping(id);
    }

    private void StartTyping(int id)
    {
        (Selected, SelectedLink, _typing) = (id, null, id);
        Show();
        _cards[id].SetTyping(true);
        Updated?.Invoke();
    }

    /// <summary>Keeps what was typed. A new note that stayed empty goes away again.</summary>
    public void StopEditing()
    {
        if (_typing is not { } id) return;
        if (_drag == Drag.Text) _drag = Drag.None;
        _typing = null;
        _cards[id].SetTyping(false);
        var note = Sheet.Find(id)! with { Text = _cards[id].Field.Text.TrimEnd() };
        var old = _before.Find(id);
        if (old == null ? note.Text != "" : note != old)
        {
            Sheet = Sheet.Put(note);
            Commit();
            return;
        }
        Sheet = _before;
        Show();
        Updated?.Invoke();
    }

    /// <summary>Gives the selected note a colour, and every new one after it. One can go on typing meanwhile.</summary>
    public void Recolour(int paint)
    {
        CancelDrag();
        _paint = paint;
        if (Sheet.Find(Selected) is { } note && note.Color != paint)
        {
            var next = Sheet.Put(note with { Color = paint });
            if (_typing == null) Change(next);
            else
            {
                Sheet = next;
                Show();
            }
        }
        Updated?.Invoke();
    }

    public void Delete()
    {
        CancelDrag();
        StopEditing();
        if (Selected is { } id) Change(Sheet.Without(id));
        else if (SelectedLink is { } link) Change(Sheet.Without(link));
    }

    private void Duplicate()
    {
        if (Sheet.Find(Selected) is not { } note) return;
        var at = (note.Area.Position + Vector2.One * 36).Clamp(Vector2.One * Edge, Area - Vector2.One * Edge - note.Area.Size);
        var copy = note with { Id = Sheet.NextId, X = at.X, Y = at.Y };
        Change(Sheet.Put(copy));
        Select(copy.Id);
    }

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    private void Step(Stack<Sheet> from, Stack<Sheet> to)
    {
        CancelDrag();
        StopEditing();
        if (!from.TryPop(out var sheet)) return;
        to.Push(Sheet);
        Sheet = sheet;
        Show();
        Changed?.Invoke();
        Updated?.Invoke();
    }
}
