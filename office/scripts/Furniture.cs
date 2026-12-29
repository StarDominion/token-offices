using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>One placed piece. Desks also carry a screen and a seat for one agent.</summary>
public partial class Furniture : Node3D
{
    public const uint SolidLayer = 1;
    public const uint RugLayer = 4;
    /// <summary>Everything that the mouse can point at.</summary>
    public const uint AnyLayer = SolidLayer | RugLayer | Plan.GroundLayer;

    public static readonly StandardMaterial3D ScreenOff = new() { AlbedoColor = new("0b0d12"), Roughness = 0.15f };
    private static readonly Shader ScreenShader = GD.Load<Shader>("res://shaders/screen.gdshader"), BoardShader = GD.Load<Shader>("res://shaders/board.gdshader");

    public string Id = "";
    public string Type { get; private set; } = "";
    public Vector2I Cell { get; private set; }
    public int Turns { get; private set; }
    public int Level { get; private set; }

    /// <summary>The id of the robot whose desk this is, also while the office is closed.</summary>
    public string Robot = "";
    /// <summary>The id of the robot that has taken its place here.</summary>
    public string Occupant = "";

    /// <summary>On a painting, the address of the picture, or nothing for the one it comes with.</summary>
    public string Picture { get; private set; } = "";
    public MeshInstance3D? Canvas, Frame;
    /// <summary>How far the frame of a painting reaches beyond the picture.</summary>
    public const float FrameWidth = 0.04f;
    /// <summary>True for paintings, but not for other things on a wall.</summary>
    public bool IsPainting => Canvas != null;
    /// <summary>The picture that a painting comes with. It fills the frame, except that the nearly square ones have it lying down.</summary>
    public Texture2D OwnPicture => Pictures.Sunset(Kind.Picture.Aspect() is > 0.7f and < 1 ? 4 / 3f : Kind.Picture.Aspect());

    public MeshInstance3D? Screen;
    /// <summary>On a desk, the part that jumps when a robot types.</summary>
    public Node3D? Keyboard;
    /// <summary>The seat and back of the chair, which turn and tilt around <see cref="Seat"/>.</summary>
    public Node3D? Chair;
    public Vector2 ScreenSize;
    /// <summary>On a desk, the place on the table where papers are piled up.</summary>
    public Vector3 Tray;
    public Vector3 Seat;
    /// <summary>On stairs, the railing around the hole in the floor above. It belongs to that storey.</summary>
    public Node3D? Upper;

    /// <summary>On a shredder, its works.</summary>
    public Shredder? Shredder;
    /// <summary>In the hands of the user, and so not where the layout says.</summary>
    public bool Held => _held;

    /// <summary>The white part of a whiteboard, and the scribbles that stand in for notes until it is put up.</summary>
    public MeshInstance3D? Surface;
    public Node3D? Sample;
    /// <summary>The notes on a whiteboard that has been put up.</summary>
    public BoardView? Board { get; private set; }

    private StaticBody3D _body = null!;
    private bool _held, _shown = true;
    private TerminalView? _console;
    private Node3D? _tabs, _pile;
    private int _sheets;

    public ItemKind Kind => Catalog.Items[Type];
    public bool IsDesk => Kind.IsDesk;
    public Vector2I Footprint => SizeOf(Type, Turns);
    public Rect2I Area => new(Cell, Footprint);

    /// <summary>The direction on the grid of the end that the piece has its back to.</summary>
    public Vector2I Back => BackOf(Turns);
    public static Vector2I BackOf(int turns) => Mathf.PosMod(turns, 4) switch { 0 => new(0, 1), 1 => new(-1, 0), 2 => new(0, -1), _ => new(1, 0) };

    /// <summary>The row of cells just outside an area, at the back of a piece that is turned like this.</summary>
    public static Rect2I Beyond(Rect2I area, int turns)
    {
        var back = BackOf(turns);
        var size = back.X == 0 ? new Vector2I(area.Size.X, 1) : new(1, area.Size.Y);
        return new(back.X + back.Y > 0 ? area.Position + back * area.Size : area.Position + back, size);
    }

    /// <summary>Where stairs start, on their own floor, and where they come out, on the floor above.</summary>
    public Rect2I Foot => Beyond(Area, Turns);
    public Rect2I Head => Beyond(Area, Turns + 2);
    /// <summary>The last row of cells in a desk's own space.</summary>
    public Rect2I BehindChair => new(Foot.Position - Back, Foot.Size);

    public static Vector2I SizeOf(string type, int turns)
    {
        var s = Catalog.Items[type].Size;
        return turns % 2 == 0 ? s : new(s.Y, s.X);
    }

    public static Furniture Create(string type)
    {
        var f = new Furniture { Type = type };
        var solids = Catalog.Build(type, f);
        f._body = new StaticBody3D { CollisionLayer = f.Kind.IsStairs ? Plan.GroundLayer : f.Kind.IsFlat ? RugLayer : SolidLayer, CollisionMask = 0 };
        if (f.Kind.IsStairs)
        {
            // A ramp, so that one can walk up.
            var (x, z) = (f.Kind.Size.X * Plan.CellSize / 2, f.Kind.Size.Y * Plan.CellSize / 2);
            const float top = Plan.StoreyHeight;
            f._body.AddChild(new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = [new(-x, 0, z), new(x, 0, z), new(-x, 0, -z), new(x, 0, -z), new(-x, top, -z), new(x, top, -z)] } });
        }
        else if (solids.Length == 0)
        {
            var s = f.Footprint;
            solids = [new(new(s.X * 0.5f, 0.02f, s.Y * 0.5f), new(0, 0.01f, 0))];
        }
        foreach (var solid in solids)
            f._body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = solid.Size }, Position = solid.Center });
        f.AddChild(f._body);
        return f;
    }

    public void Place(Vector2I cell, int turns, int level)
    {
        (Cell, Turns, Level) = (cell, turns, level);
        var s = Footprint;
        Position = new((cell.X + s.X * 0.5f) * Plan.CellSize, level * Plan.StoreyHeight, (cell.Y + s.Y * 0.5f) * Plan.CellSize);
        Rotation = new(0, -turns * Mathf.Pi / 2, 0);
    }

    public Transform3D SeatTransform => GlobalTransform * new Transform3D(Basis.Identity, Seat);

    /// <summary>A spot behind the chair, still in the desk's own space, where its user stops before sitting down.</summary>
    public Vector3 Approach => BehindBy(-0.25f);
    /// <summary>A spot for someone else to stand and look over the shoulder of whoever sits here.</summary>
    public Vector3 Behind => BehindBy(0.25f);
    private Vector3 BehindBy(float distance) => GlobalTransform * new Vector3(0, 0, Kind.Size.Y * Plan.CellSize / 2 + distance);

    /// <summary>Spots on the floor beside the piece: in front of it, then at its other sides.</summary>
    public IEnumerable<Vector3> Sides
    {
        get
        {
            for (var side = 0; side < 4; side++)
            {
                var depth = side % 2 == 0 ? Kind.Size.Y : Kind.Size.X;
                yield return GlobalTransform * new Vector3(0, 0, -depth * Plan.CellSize / 2 - 0.25f).Rotated(Vector3.Up, side * Mathf.Pi / 2);
            }
        }
    }

    public void ShowConsole(TerminalView? view)
    {
        if (Screen == null || view == _console) return;
        _console = view;
        Screen.MaterialOverride = ConsoleOf(view);
    }

    /// <summary>A row of tabs over the screen when there is more than one, in the colours of their states. The open one is bright.</summary>
    public void ShowTabs(IReadOnlyList<Color> colors, int open)
    {
        if (Screen == null) return;
        if (_tabs == null) Screen.AddChild(_tabs = new Node3D());
        foreach (var old in _tabs.GetChildren()) old.Free();
        if (colors.Count < 2) return;
        var step = MathF.Min(0.13f, ScreenSize.X / colors.Count);
        for (var i = 0; i < colors.Count; i++)
        {
            var tall = i == open ? 0.034f : 0.022f;
            Catalog.Box(_tabs, new(step - 0.012f, tall, 0.008f), new(-ScreenSize.X / 2 + step * (i + 0.5f), ScreenSize.Y / 2 + 0.012f + tall / 2, 0.012f),
                Catalog.Paint(i == open ? colors[i] : colors[i].Darkened(0.55f), 0.5f, 0, i == open ? 1.2f : 0.1f));
        }
    }

    /// <summary>Piles up a sheet of paper for every finished task. When there is one more than before, it drops onto the pile.</summary>
    public void ShowPapers(int count)
    {
        if (count == _sheets) return;
        var added = count == _sheets + 1;
        _sheets = count;
        _pile?.Free();
        AddChild(_pile = new Node3D { Position = Tray });
        if (Catalog.Pile(_pile, count) is not { } top || !added) return;
        var rest = top.Position;
        top.Position += new Vector3(0, 0.35f, 0);
        top.CreateTween().TweenProperty(top, "position", rest, 0.7).SetTrans(Tween.TransitionType.Bounce).SetEase(Tween.EaseType.Out);
    }

    /// <summary>Makes a whiteboard one that can be written on, with these notes. It must be in the office by now.</summary>
    public void PutUp(Sheet notes)
    {
        if (Surface == null) return;
        AddChild(Board = new BoardView());
        Board.Load(notes);
        var material = new ShaderMaterial { Shader = BoardShader };
        material.SetShaderParameter("notes", Board.GetTexture());
        Surface.MaterialOverride = material;
        Surface.Visible = true;
        Sample!.Visible = false;
    }

    /// <summary>What a screen that shows this console looks like, or one that is switched off.</summary>
    public static Material ConsoleOf(TerminalView? view)
    {
        if (view == null) return ScreenOff;
        var material = new ShaderMaterial { Shader = ScreenShader };
        material.SetShaderParameter("console", view.GetTexture());
        return material;
    }

    /// <summary>Puts a picture into a painting.</summary>
    public void Hang(string url, Texture2D picture)
    {
        Picture = url;
        ShowPicture(picture);
    }

    /// <summary>Finds the picture at an address and puts it into a painting as soon as it is there.</summary>
    public async void Hang(string url)
    {
        Hang(url, OwnPicture);
        if (url == "") return;
        try
        {
            var picture = await Pictures.Get(url);
            if (IsInstanceValid(this) && Picture == url) ShowPicture(picture);
        }
        catch (PictureException e)
        {
            GD.PushWarning($"The picture at {url} is missing: {e.Message}");
        }
    }

    /// <summary>Fits canvas and frame around a picture, whatever its shape.</summary>
    public void ShowPicture(Texture2D picture)
    {
        var (size, room) = (picture.GetSize(), Kind.Picture);
        size *= MathF.Min(room.X / size.X, room.Y / size.Y);
        // Extremely long pictures are squeezed a little rather than shown as a line.
        size = size.Max(new Vector2(0.1f, 0.1f));
        ((QuadMesh)Canvas!.Mesh).Size = size;
        ((BoxMesh)Frame!.Mesh).Size = new(size.X + FrameWidth * 2, size.Y + FrameWidth * 2, 0.04f);
        ((StandardMaterial3D)Canvas.MaterialOverride).AlbedoTexture = picture;
    }

    /// <summary>True when the front of a hanging piece can be seen from somewhere, and not just the back of its wall.</summary>
    public bool Faces(Vector3 eye) => (GlobalTransform.AffineInverse() * eye).Z < Kind.Size.Y * Plan.CellSize / 2;

    /// <summary>Tints the whole piece: green or red while placing, blue under the mouse, null for none.</summary>
    public void Tint(Color? color)
    {
        StandardMaterial3D? overlay = color is { } c
            ? new() { AlbedoColor = c, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded }
            : null;
        foreach (var mesh in FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()) mesh.MaterialOverlay = overlay;
    }

    /// <summary>A piece in the user's hand must not be in the way of the mouse.</summary>
    public void SetHeld(bool on)
    {
        _held = on;
        UpdateSolid();
    }

    /// <summary>Pieces on storeys that are left out of the view cannot be clicked either.</summary>
    public void SetShown(bool on)
    {
        if (on == _shown) return;
        Visible = _shown = on;
        UpdateSolid();
    }

    private void UpdateSolid()
    {
        foreach (var shape in _body.GetChildren().Cast<CollisionShape3D>()) shape.Disabled = _held || !_shown;
    }
}
