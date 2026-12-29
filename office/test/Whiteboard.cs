using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>Writing notes on a whiteboard, moving, resizing and connecting them, and finding them again later.</summary>
public partial class Whiteboard : OfficeTest
{
    private Furniture _piece = null!;
    private BoardView Board => _piece.Board!;
    private Sheet Sheet => Board.Sheet;

    /// <summary>Where a point of the board, in millimetres from its top left corner, is in the world.</summary>
    private Vector3 Spot(float x, float y) => _piece.Surface!.GlobalTransform * new Vector3((x - BoardView.Area.X / 2) / 1000, (BoardView.Area.Y / 2 - y) / 1000, 0);
    private Vector3 Spot(Vector2 p) => Spot(p.X, p.Y);

    private async Task Click(Vector3 world, bool twice = false)
    {
        await PointAt(world);
        var at = _office.Rig.Camera.UnprojectPosition(world);
        for (var i = 0; i < (twice ? 2 : 1); i++)
            foreach (var pressed in new[] { true, false })
                GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, DoubleClick = pressed && i == 1, Position = at, GlobalPosition = at });
        await Pause(0.05);
    }

    /// <summary>Text fields only select while the events say that the button is down.</summary>
    private async Task SelectText(Vector2 from, Vector2 to)
    {
        var (a, b) = (_office.Rig.Camera.UnprojectPosition(Spot(from)), _office.Rig.Camera.UnprojectPosition(Spot(to)));
        await PointAt(Spot(from));
        GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left, Position = a, GlobalPosition = a });
        GetTree().Root.PushInput(new InputEventMouseMotion { ButtonMask = MouseButtonMask.Left, Position = b, GlobalPosition = b });
        await Pause(0.1);
        GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = b, GlobalPosition = b });
        await Pause(0.05);
    }

    private void Write(string text)
    {
        foreach (var c in text) Press(c == ' ' ? Key.Space : Key.A + (char.ToLower(c) - 'a'), c);
    }

    private Button BarButton(string text) => _office.Hud.FindChildren("*", "Button", true, false).Cast<Button>().Single(b => b.Text == text && b.IsVisibleInTree());

    protected override async Task Run()
    {
        var plan = _office.Plan;
        _piece = plan.Items.Values.Single(f => f.Type == "board");
        Check(_piece.Board != null && Sheet.IsEmpty && _piece.Surface!.Visible && !_piece.Sample!.Visible, "a whiteboard starts out empty");
        await Pause(0.5);
        await Click(Spot(930, 200));
        Check(_office.Mode == Mode.Board, "clicking it goes to the board");
        await Pause(0.8);
        var rig = _office.Rig;
        var corner = rig.ScreenPoint(rig.Camera.UnprojectPosition(Spot(0, 0)))!.Value;
        Check(corner.Length() < 0.01f && rig.Camera.IsPositionInFrustum(Spot(0, 0)) && rig.Camera.IsPositionInFrustum(Spot(BoardView.Area)), "all of it is in view, and the mouse finds its way on it");
        Check(rig.Camera.Near > 1 && rig.Camera.Near < rig.Camera.GlobalPosition.DistanceTo(Spot(930, 540)), "nobody can stand in front of it");
        var bar = BarButton("Leave board").GetParent().GetParent<Control>().GetGlobalRect();
        Check(bar.Position.X >= 0 && bar.End.X <= 1600 && bar.End.Y <= 900 && rig.Camera.UnprojectPosition(Spot(0, 1080)).Y <= bar.Position.Y, $"the bar fits below it ({bar.Size.X:0} x {bar.Size.Y:0})");

        // ---- writing ----
        await Click(Spot(400, 300), twice: true);
        Check(Board.Editing && Sheet.Notes.Count == 1, "a double-click starts a note");
        Write("buy new plants");
        Press(Key.Enter);
        Write("soon");
        Check(_office.Mode == Mode.Board, "shortcuts do not fire while writing");
        Press(Key.Escape);
        Check(!Board.Editing && _office.Mode == Mode.Board && Sheet.Notes[0].Text == "buy new plants\nsoon", "Escape finishes the note and keeps its text");
        var first = Sheet.Notes[0].Id;
        Note First() => Sheet.Find(first)!;
        Check(First().Area.GetCenter().DistanceTo(new(400, 300)) < 5, "it is where the mouse was");
        await Click(Spot(1500, 800), twice: true);
        Press(Key.Escape);
        Check(Sheet.Notes.Count == 1, "a new note that stays empty goes away");

        await Click(Spot(First().Area.GetCenter()), twice: true);
        Write(" please");
        await Click(Spot(1500, 900));
        Check(!Board.Editing && First().Text == "buy new plants\nsoon please", "a double-click edits it again, and a click beside it finishes");
        await Click(Spot(First().Area.GetCenter()), twice: true);
        await SelectText(First().Area.Position + new Vector2(16, 30), First().Area.Position + new Vector2(290, 30));
        Write("X");
        Press(Key.Escape);
        Check(First().Text == "X\nsoon please", $"text can be selected with the mouse ({First().Text.Replace("\n", "|")})");
        Press(Key.Z, 'z', ctrl: true);
        Check(First().Text == "buy new plants\nsoon please", "Ctrl+Z brings the text back");

        // ---- moving ----
        var from = First().Area.GetCenter();
        await Drag(Spot(from), Spot(from + new Vector2(300, 250)));
        Check(First().Area.GetCenter().DistanceTo(from + new Vector2(300, 250)) < 5, "a note can be dragged");
        await Drag(Spot(First().Area.GetCenter()), Spot(-100, -50));
        Check(First().Area.Position == Vector2.One * BoardView.Edge, "but not off the board");
        Check(!Board.Dragging, "letting go beside the board ends the drag");
        await Drag(Spot(First().Area.End - Vector2.One * 8), Spot(First().Area.End + new Vector2(92, 52)));
        Check((First().Area.Size - new Vector2(400, 250)).Length() < 5, $"dragging the corner resizes it ({First().Area.Size})");
        Press(Key.Z, 'z', ctrl: true);
        Check(First().Area.Size == new Vector2(300, 190), "which can be undone");
        Press(Key.Y, 'y', ctrl: true);
        Check(First().Width > 390, "and done again");

        // ---- colours, long text and the bar ----
        async Task ClickButton(Button b)
        {
            var at = b.GetGlobalRect().GetCenter();
            foreach (var pressed in new[] { true, false })
                GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });
            await Pause(0.05);
        }
        await ClickButton(BarButton("Add note"));
        Check(Board.Editing && Sheet.Notes.Count == 2 && !Sheet.Notes[1].Area.Intersects(First().Area), "the button adds a note where there is room");
        var second = Board.Selected!.Value;
        var swatches = BarButton("Add note").GetParent().GetChildren().OfType<HBoxContainer>().First().GetChildren().Cast<Button>().ToList();
        await ClickButton(swatches[3]);
        Check(Board.Editing, "choosing a colour does not interrupt the writing");
        var field = Board.FindChildren("*", "TextEdit", true, false).Cast<TextEdit>().Single(t => t.Editable);
        var large = field.GetThemeFontSize("font_size");
        for (var i = 0; i < 12; i++) Write("many words ");
        await Pause(0.1); // the field reports changes a moment later
        var small = field.GetThemeFontSize("font_size");
        Check(small < large && field.GetTotalVisibleLineCount() * field.GetLineHeight() <= field.Size.Y, $"long text is written smaller so that it fits ({large} to {small})");
        Press(Key.Escape);
        Check(Sheet.Find(second) is { Color: 3 } n && n.Text.StartsWith("many words many"), "colour and text are both kept");

        // ---- connecting ----
        await Drag(Spot(Sheet.Find(second)!.Area.GetCenter()), Spot(1400, 700));
        Rect2 a = First().Area, b = Sheet.Find(second)!.Area;
        await Drag(Spot(a.End.X, a.GetCenter().Y), Spot(b.GetCenter()));
        Check(Sheet.Links is [var link] && link == new Link(first, second), "dragging a dot to another note connects them");
        await Drag(Spot(b.Position.X, b.GetCenter().Y), Spot(a.GetCenter()));
        Check(Sheet.Links is [var turned] && turned == new Link(second, first), "the other way turns the arrow round");
        await Drag(Spot(a.End.X, a.GetCenter().Y), Spot(900, 1000));
        Check(Sheet.Links.Count == 1 && Sheet.Notes.Count == 2, "letting go on nothing does nothing");
        await Click(Spot((a.GetCenter() + b.GetCenter()) / 2));
        Check(Board.SelectedLink != null, "an arrow can be selected");
        Press(Key.Delete);
        Check(Sheet.Links.Count == 0 && Sheet.Notes.Count == 2, "and deleted");
        Press(Key.Z, 'z', ctrl: true);
        await Click(Spot(b.GetCenter()));
        Press(Key.D, 'd', ctrl: true);
        Check(Sheet.Notes.Count == 3 && Sheet.Notes[2].Text == Sheet.Find(second)!.Text, "Ctrl+D copies a note");
        Press(Key.Delete);
        await Click(Spot(b.GetCenter()));
        Press(Key.Delete);
        Check(Sheet.Notes.Count == 1 && Sheet.Links.Count == 0, "deleting a note takes its arrows along");
        Press(Key.Z, 'z', ctrl: true);
        Check(Sheet.Notes.Count == 2 && Sheet.Links.Count == 1, "undo brings both back");

        // ---- keeping ----
        await Click(Spot(b.GetCenter()), twice: true);
        Write(" end");
        _office.SetMode(Mode.View);
        Check(Sheet.Find(second)!.Text.EndsWith(" end"), "leaving keeps what was being written");
        await Pause(0.8);
        Check(rig.Camera.Near < 0.1f && Board.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "and the board rests");
        var kept = Sheet;
        Sheet? Saved()
        {
            var again = new Plan();
            AddChild(again);
            again.Load();
            var sheet = again.Items.GetValueOrDefault(_piece.Id)?.Board?.Sheet;
            RemoveChild(again);
            again.QueueFree();
            return sheet;
        }
        bool Same(Sheet? s) => s != null && s.Notes.SequenceEqual(kept.Notes) && s.Links.SequenceEqual(kept.Links);
        Check(Same(Saved()), "notes and arrows are there when the office opens again");

        // ---- building ----
        var (builder, id) = (_office.Builder, _piece.Id);
        _office.SetMode(Mode.Build);
        builder.Take("board");
        Check(builder.Held!.Sample!.Visible && builder.Held.Board == null, "a new board shows what it is for");
        builder.Held.Place(new(20, 21), 0, 0);
        Check(builder.Drop(false), "a second board can be put up");
        var other = plan.Items.Values.Single(f => f.Type == "board" && f != _piece);
        Check(other.Board!.Sheet.IsEmpty, "and it has notes of its own");
        _office.GoToBoard(other);
        Press(Key.N, 'n');
        Write("mine");
        _office.SetMode(Mode.Build);
        builder.Undo();
        Check(plan.Items.ContainsKey(other.Id), "undo does not take away a board with notes");
        other.Board.Undo();
        builder.Undo();
        Check(!plan.Items.ContainsKey(other.Id), "only an empty one");
        builder.Delete(_piece);
        Check(!plan.Items.ContainsKey(id), "a board can be sold");
        builder.Take("board");
        builder.Held!.Place(new(20, 21), 0, 0);
        builder.Drop(false);
        Check(plan.Items.Values.Single(f => f.Type == "board") is { Board.Sheet.IsEmpty: true } fresh && fresh.Id != id, "a new one does not get the old notes");
        builder.Undo();
        builder.Undo();
        _piece = plan.Items[id];
        Check(Same(Sheet), "undo brings a sold board back with its notes");

        _office.SetMode(Mode.View);
        File.WriteAllText(Plan.BoardsFile, "{ \"" + id + "\": { \"notes\": [ { \"id\": 1, \"x\": 9999, \"y\": -5, \"width\": 1, \"height\": 100, \"color\": 77 }, null ], \"links\": [ { \"from\": 1, \"to\": 5 } ] } }");
        Check(Saved() is { Notes: [{ Text: "", Width: 140, Y: BoardView.Edge }], Links.Count: 0 }, "odd notes in the file are put right");
        File.WriteAllText(Plan.BoardsFile, "{ nonsense");
        Check(Saved() is { IsEmpty: true } && File.Exists(Plan.BoardsFile + ".unreadable"), "a file that cannot be read is kept aside");
    }
}
