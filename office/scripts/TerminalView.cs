using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>Draws one console into a texture. Rows are separate nodes, so only changed rows are redrawn.</summary>
public partial class TerminalView : SubViewport
{
    public const int DefaultCols = 110, DefaultRows = 32;

    /// <summary>Bigger cells on big displays, so that text at the desk is about one texel per pixel.</summary>
    public static readonly Vector2I Cell = DisplayServer.ScreenGetSize().Y >= 1300 ? new(16, 32) : new(12, 24);

    private static readonly int FontSize = Cell.Y * 5 / 6;
    private static readonly float Baseline = Cell.Y * 0.75f;
    private static readonly Color Ground = Color.Color8(16, 19, 26);
    private static readonly Color Highlight = new(0.35f, 0.6f, 1f, 0.35f);
    private static readonly Font[] Fonts = [MakeFont(400), MakeFont(700)];
    private static readonly Dictionary<(string, int), (int Size, float Offset)> Fitted = new();

    private const int Bold = 1, Dim = 2, Underline = 8, Strike = 16;

    /// <summary>Which edges each line-drawing character reaches: left 1, right 2, up 4, down 8.</summary>
    private static readonly Dictionary<int, int> Lines = new()
    {
        [0x2500] = 3, [0x2501] = 3, [0x2502] = 12, [0x2503] = 12, [0x250C] = 10, [0x2510] = 9, [0x2514] = 6, [0x2518] = 5,
        [0x251C] = 14, [0x2524] = 13, [0x252C] = 11, [0x2534] = 7, [0x253C] = 15,
        [0x256D] = 10, [0x256E] = 9, [0x256F] = 5, [0x2570] = 6, [0x2574] = 1, [0x2575] = 4, [0x2576] = 2, [0x2577] = 8,
    };
    /// <summary>Quarters filled by U+2596..U+259F: top left 1, top right 2, bottom left 4, bottom right 8.</summary>
    private static readonly int[] Quadrants = [4, 8, 1, 13, 9, 7, 11, 2, 6, 14];

    public int Cols { get; private set; }
    public int Rows { get; private set; }

    private int _back;
    private Vector2I _cursor = new(-1, -1);
    private Vector2I _from = new(-1, -1), _to = new(-1, -1);
    private readonly List<Row> _rows = new();
    private Overlay _overlay = null!;

    private static SystemFont MakeFont(int weight) => new()
    {
        FontNames = ["Cascadia Mono", "Consolas", "DejaVu Sans Mono", "Menlo", "monospace"],
        FontWeight = weight,
        SubpixelPositioning = TextServer.SubpixelPositioning.Disabled,
    };

    public TerminalView()
    {
        Disable3D = true;
        TransparentBg = false;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        SetSize(DefaultCols, DefaultRows);
    }

    public void Apply(Frame frame)
    {
        // Text that was there before, or that the user scrolls to, is not being written now.
        var types = TypesOut && !frame.Full && frame.Back == 0 && _back == 0 && frame.Cols == Cols && frame.Rows == Rows;
        if (frame.Cols != Cols || frame.Rows != Rows) SetSize(frame.Cols, frame.Rows);
        var before = types ? _rows.Where(r => r.Length > 0).Select(r => new Written(r.Cells, r.Text, r.Length, r.Shown)).ToList() : [];
        var left = Unwritten;
        foreach (var (y, runs) in frame.Lines) _rows[y].Write(runs, Cols);
        _cursor = new(frame.CursorX, frame.CursorY);
        _back = frame.Back;
        if (types)
        {
            var now = _rows.Select(r => r.Text).ToHashSet();
            var gone = before.Where(b => !now.Contains(b.Text)).ToList();
            foreach (var y in frame.Lines.Keys) _rows[y].Shown = AlreadyShown(_rows[y], before, gone);
            // More text only ever makes it faster, or a steady stream of it would never be finished.
            _pace = MathF.Max(left > 0 ? _pace : SlowestPace, Unwritten / LongestWait);
        }
        else foreach (var row in _rows) row.Shown = row.Length;
        Refresh();
    }

    /// <summary>Everything on the screen as one frame.</summary>
    public Frame Capture() => new()
    {
        Cols = Cols, Rows = Rows, Back = _back, CursorX = _cursor.X, CursorY = _cursor.Y, Full = true,
        Lines = _rows.Select((row, y) => (row.Runs, y)).ToDictionary(r => r.y, r => r.Runs),
    };

    // ---- typing ----------------------------------------------------------------------------------

    /// <summary>In cells per second.</summary>
    private const float SlowestPace = 30;
    /// <summary>Seconds in which new text is written out, however much it is. A robot types for a little longer than this.</summary>
    private const float LongestWait = 2.5f;
    private const double Blink = 0.5;
    /// <summary>Seconds between two steps of the typing on a screen that is far away. Each step draws the whole screen again.</summary>
    private const double FarStep = 0.1;

    /// <summary>A row as it was before a frame changed it.</summary>
    private readonly record struct Written(string[] Cells, string Text, int Length, int Shown);

    private bool _typesOut;
    private float _pace = SlowestPace, _typed;
    private double _blink, _sinceStep;

    /// <summary>The camera is close enough to see every letter appear.</summary>
    public bool Near { get; set; }

    private bool CursorOff => TypesOut && _blink >= Blink;

    /// <summary>Cells of text that have arrived, but are still to be written on the screen.</summary>
    public int Unwritten => _rows.Sum(r => r.Length - r.Shown);

    /// <summary>Whether someone is typing here. New text then appears bit by bit instead of all at once.</summary>
    public bool TypesOut
    {
        get => _typesOut;
        set
        {
            if (value == _typesOut) return;
            _typesOut = value;
            (_typed, _blink) = (0, 0);
            if (!value) Finish();
        }
    }

    private void Finish()
    {
        foreach (var row in _rows) row.Shown = row.Length;
        Refresh();
    }

    public override void _Process(double delta)
    {
        if (!TypesOut) return;
        if (Unwritten == 0)
        {
            // Waits for what comes next with a blinking cursor. Programs that hide it show signs of life themselves.
            var off = CursorOff;
            _blink = (_blink + delta) % (2 * Blink);
            if (_cursor.X >= 0 && off != CursorOff) Refresh();
            return;
        }
        _blink = 0;
        _typed += _pace * (float)delta;
        _sinceStep += delta;
        var cells = (int)_typed;
        if (cells == 0 || !Near && _sinceStep < FarStep) return;
        _sinceStep = 0;
        _typed -= cells;
        foreach (var row in _rows)
        {
            var step = Math.Min(cells, row.Length - row.Shown);
            row.Shown += step;
            cells -= step;
        }
        Refresh();
    }

    /// <summary>
    /// How much of a changed row the user has seen before. Rows that only moved keep what they had. One that took the
    /// place of a similar row is a counter or a spinner and changes at once, and one that got longer goes on from there.
    /// </summary>
    private static int AlreadyShown(Row row, List<Written> before, List<Written> gone)
    {
        if (row.Length == 0) return 0;
        var same = before.Where(b => b.Text == row.Text).Select(b => b.Shown).DefaultIfEmpty(-1).Max();
        if (same >= 0) return same;
        var shown = Array.FindIndex(row.Cells, c => c != " "); // nobody types the indent
        foreach (var old in gone)
        {
            var longest = Math.Max(row.Length, old.Length);
            var different = Enumerable.Range(0, longest).Count(x => row.Cells[x] != old.Cells[x]);
            if (old.Length >= 3 && row.Text.StartsWith(old.Text, StringComparison.Ordinal)) shown = Math.Max(shown, old.Shown);
            else if (different * 4 <= longest) shown = Math.Max(shown, old.Shown == old.Length ? row.Length : Math.Min(old.Shown, row.Length));
        }
        return shown;
    }

    private void Refresh()
    {
        _overlay.QueueRedraw();
        RenderTargetUpdateMode = UpdateMode.Once;
    }

    private void SetSize(int cols, int rows)
    {
        (Cols, Rows) = (cols, rows);
        Size = new Vector2I(cols, rows) * Cell;
        foreach (var child in GetChildren()) child.QueueFree();
        _rows.Clear();
        AddChild(new ColorRect { Color = Ground, Size = Size });
        for (var y = 0; y < rows; y++)
        {
            var row = new Row { Position = new(0, y * Cell.Y), Size = new(Size.X, Cell.Y) };
            row.Write([], cols);
            AddChild(row);
            _rows.Add(row);
        }
        _overlay = new Overlay { View = this, Size = Size };
        AddChild(_overlay);
    }

    private partial class Row : Control
    {
        public Run[] Runs { get; private set; } = [];
        public string[] Cells { get; private set; } = [];
        public string Text { get; private set; } = "";
        /// <summary>Cells up to the end of the text, and how many of those have been typed.</summary>
        public int Length, Shown;

        public void Write(Run[] runs, int cols)
        {
            Runs = runs;
            Cells = CellsOf(runs, cols);
            Text = string.Concat(Cells).TrimEnd();
            Length = Array.FindLastIndex(Cells, c => c != " ") + 1;
            QueueRedraw();
        }

        public override void _Draw()
        {
            foreach (var run in Runs) DrawRun(this, run);
        }
    }

    private partial class Overlay : Control
    {
        public TerminalView View = null!;

        public override void _Draw()
        {
            // Text that is still to be typed is covered up, and the cursor is where the typing is.
            var cursor = View.CursorOff ? new(-1, -1) : View._cursor;
            for (var y = View.Rows - 1; y >= 0; y--)
            {
                var row = View._rows[y];
                if (row.Shown >= row.Length) continue;
                DrawRect(new Rect2(row.Shown * Cell.X, y * Cell.Y, Size.X - row.Shown * Cell.X, Cell.Y), Ground);
                cursor = new(row.Shown, y);
            }
            if (cursor.X >= 0) DrawRect(new Rect2(cursor * Cell, Cell), new Color(0.85f, 0.88f, 0.95f, 0.55f));
            for (var y = 0; y < View.Rows; y++)
            {
                var (first, end) = View.SelectedSpan(y);
                if (end > first) DrawRect(new Rect2(first * Cell.X, y * Cell.Y, (end - first) * Cell.X, Cell.Y), Highlight);
            }
            if (View._back <= 0) return;
            var note = $"{View._back} lines below";
            var width = (note.Length + 2) * Cell.X;
            DrawRect(new Rect2(Size.X - width, Size.Y - Cell.Y, width, Cell.Y), new Color(0.2f, 0.42f, 0.75f));
            DrawString(Fonts[1], new Vector2(Size.X - width + Cell.X, Size.Y - Cell.Y + Baseline), note, HorizontalAlignment.Left, -1, FontSize);
        }
    }

    // ---- drawing ---------------------------------------------------------------------------------

    private static Color ToColor(int rgb) => Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>The characters of a run as the terminal counts them: accents and emoji parts stay together.</summary>
    private static string[] Characters(string text)
    {
        var parts = new List<string>(text.Length);
        for (var e = StringInfo.GetTextElementEnumerator(text); e.MoveNext();) parts.Add(e.GetTextElement());
        return parts.ToArray();
    }

    private static void DrawRun(Control on, Run run)
    {
        var chars = Characters(run.Text);
        var width = run.Width * Cell.X;
        var left = run.X * Cell.X;
        var color = ToColor(run.Foreground);
        if (run.Background >= 0) on.DrawRect(new Rect2(left, 0, chars.Length * width, Cell.Y), ToColor(run.Background));
        if ((run.Flags & Dim) != 0) color.A = 0.6f;
        var font = Fonts[(run.Flags & Bold) != 0 ? 1 : 0];
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] == " ") continue;
            var at = new Vector2(left + i * width, 0);
            var code = char.ConvertToUtf32(chars[i], 0);
            if (code < 127) on.DrawChar(font, at + new Vector2(0, Baseline), chars[i], FontSize, color);
            else if (!DrawShape(on, code, at.X, color)) DrawSymbol(on, font, chars[i], at, width, color);
        }
        var line = MathF.Max(1, Cell.Y / 16);
        if ((run.Flags & Underline) != 0) on.DrawRect(new Rect2(left, Cell.Y * 0.88f, chars.Length * width, line), color);
        if ((run.Flags & Strike) != 0) on.DrawRect(new Rect2(left, Cell.Y * 0.5f, chars.Length * width, line), color);
    }

    /// <summary>Symbols often come from a fallback font with glyphs wider than a cell; those are shrunk to fit.</summary>
    private static void DrawSymbol(Control on, Font font, string symbol, Vector2 at, int width, Color color)
    {
        if (!Fitted.TryGetValue((symbol, width), out var fit))
        {
            float Measure(int size) => font.GetStringSize(symbol, HorizontalAlignment.Left, -1, size).X;
            var natural = Measure(FontSize);
            var size = natural <= width + 1 ? FontSize : Math.Max(8, (int)(FontSize * width / natural));
            Fitted[(symbol, width)] = fit = (size, MathF.Max(0, (width - Measure(size)) * 0.5f));
        }
        on.DrawString(font, at + new Vector2(fit.Offset, Baseline - (FontSize - fit.Size) * 0.3f), symbol, HorizontalAlignment.Left, -1, fit.Size, color);
    }

    /// <summary>Lines and blocks are drawn as shapes so that they join up between cells.</summary>
    private static bool DrawShape(Control on, int code, float x, Color color)
    {
        float w = Cell.X, h = Cell.Y;
        void Fill(float left, float top, float width, float height) => on.DrawRect(new Rect2(x + left, top, width, height), color);

        if (Lines.TryGetValue(code, out var arms))
        {
            var t = MathF.Round(h / (code is 0x2501 or 0x2503 ? 8 : 12));
            var (mx, my) = (MathF.Floor((w - t) / 2), MathF.Floor((h - t) / 2));
            var start = (arms & 1) != 0 ? 0 : mx;
            if ((arms & 3) != 0) Fill(start, my, ((arms & 2) != 0 ? w : mx + t) - start, t);
            start = (arms & 4) != 0 ? 0 : my;
            if ((arms & 12) != 0) Fill(mx, start, t, ((arms & 8) != 0 ? h : my + t) - start);
            return true;
        }
        switch (code)
        {
            case 0x2580: Fill(0, 0, w, h / 2); return true;
            case > 0x2580 and <= 0x2588: Fill(0, h - h * (code - 0x2580) / 8, w, h * (code - 0x2580) / 8); return true;
            case > 0x2588 and <= 0x258F: Fill(0, 0, w * (0x2590 - code) / 8, h); return true;
            case 0x2590: Fill(w / 2, 0, w / 2, h); return true;
            case > 0x2590 and <= 0x2593:
                color.A *= (code - 0x2590) * 0.25f;
                Fill(0, 0, w, h);
                return true;
            case >= 0x2596 and <= 0x259F:
                for (var q = 0; q < 4; q++)
                    if ((Quadrants[code - 0x2596] & 1 << q) != 0) Fill((q & 1) * w / 2, (q >> 1) * h / 2, w / 2, h / 2);
                return true;
            default: return false;
        }
    }

    // ---- text ------------------------------------------------------------------------------------

    public Vector2I SelectionStart => _from;

    public void Select(Vector2I from, Vector2I to)
    {
        if (from == _from && to == _to) return;
        (_from, _to) = (from, to);
        if (from.X >= 0) Finish(); // only what can be seen should be copied
        Refresh();
    }

    public void ClearSelection() => Select(new(-1, -1), new(-1, -1));

    private (int First, int End) SelectedSpan(int y)
    {
        if (_from.X < 0 || _from == _to) return (0, 0);
        var (a, b) = (_from.Y, _from.X).CompareTo((_to.Y, _to.X)) <= 0 ? (_from, _to) : (_to, _from);
        if (y < a.Y || y > b.Y) return (0, 0);
        return (y == a.Y ? a.X : 0, y == b.Y ? b.X + 1 : Cols);
    }

    public string SelectedText()
    {
        var lines = Enumerable.Range(0, Rows).Select(y => (y, span: SelectedSpan(y))).Where(l => l.span.End > l.span.First);
        return string.Join("\n", lines.Select(l => string.Concat(_rows[l.y].Cells[l.span.First..l.span.End]).TrimEnd()));
    }

    /// <summary>All that has arrived, typed out or not.</summary>
    public string AllText() => string.Join("\n", _rows.Select(r => r.Text));

    private static string[] CellsOf(Run[] runs, int cols)
    {
        var cells = Enumerable.Repeat(" ", cols).ToArray();
        foreach (var run in runs)
        {
            var x = run.X;
            foreach (var c in Characters(run.Text))
            {
                if (x < cols) cells[x] = c;
                for (var extra = 1; extra < run.Width && x + extra < cols; extra++) cells[x + extra] = "";
                x += run.Width;
            }
        }
        return cells;
    }
}
