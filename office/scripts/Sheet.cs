using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Godot;

namespace AiOffice;

/// <summary>One note on a whiteboard. Places and sizes are in millimetres from the board's top left corner.</summary>
public sealed record Note(int Id, float X, float Y, float Width, float Height, int Color = 0, string Text = "")
{
    [JsonIgnore] public Rect2 Area => new(X, Y, Width, Height);
}

/// <summary>An arrow from one note to another.</summary>
public sealed record Link(int From, int To);

/// <summary>
/// What is on a whiteboard, from the note at the back to the one in front. A sheet never changes: every
/// change makes a new one, so undo only has to remember the old ones.
/// </summary>
public sealed record Sheet(IReadOnlyList<Note> Notes, IReadOnlyList<Link> Links)
{
    public static readonly Sheet Empty = new([], []);

    [JsonIgnore] public bool IsEmpty => Notes.Count == 0;
    [JsonIgnore] public int NextId => Notes.Count == 0 ? 1 : Notes.Max(n => n.Id) + 1;

    public Note? Find(int? id) => Notes.FirstOrDefault(n => n.Id == id);
    public Note? At(Vector2 p) => Notes.LastOrDefault(n => n.Area.HasPoint(p));

    /// <summary>Adds a note or replaces the one with its id. Either way it comes to the front.</summary>
    public Sheet Put(Note note) => this with { Notes = [.. Notes.Where(n => n.Id != note.Id), note] };

    /// <summary>Takes a note away, with everything that connects it.</summary>
    public Sheet Without(int id) => new([.. Notes.Where(n => n.Id != id)], [.. Links.Where(l => l.From != id && l.To != id)]);

    public Sheet Without(Link link) => this with { Links = [.. Links.Where(l => l != link)] };

    /// <summary>Connects two notes. There is one arrow between them at most, so drawing it the other way turns it round.</summary>
    public Sheet Join(int from, int to)
    {
        var link = new Link(from, to);
        if (from == to || Links.Contains(link)) return this;
        return this with { Links = [.. Links.Where(l => l != new Link(to, from)), link] };
    }

    /// <summary>The same sheet without anything a board cannot show, for files that were edited by hand.</summary>
    public Sheet Cleaned()
    {
        var notes = (Notes ?? []).Where(n => n != null).DistinctBy(n => n.Id).Select(n =>
        {
            static float Fit(float value, float low, float high) => float.IsFinite(value) ? Mathf.Clamp(value, low, high) : low;
            var (edge, least, most) = (BoardView.Edge, BoardView.Smallest, BoardView.Area - Vector2.One * 2 * BoardView.Edge);
            var (width, height) = (Fit(n.Width, least.X, most.X), Fit(n.Height, least.Y, most.Y));
            return n with
            {
                Width = width, Height = height, X = Fit(n.X, edge, BoardView.Area.X - edge - width), Y = Fit(n.Y, edge, BoardView.Area.Y - edge - height),
                Color = Math.Clamp(n.Color, 0, BoardView.Paints.Length - 1), Text = n.Text ?? "",
            };
        }).ToList();
        var ids = notes.Select(n => n.Id).ToHashSet();
        return new(notes, (Links ?? []).Where(l => l != null && l.From != l.To && ids.Contains(l.From) && ids.Contains(l.To)).Distinct().ToList());
    }
}
