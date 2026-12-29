using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>
/// Small pictures of everything that can be built, for the build bar. Each is a photo of the real piece,
/// taken once in a little studio of its own, so pictures never go out of date.
/// </summary>
public partial class Preview : Node
{
    /// <summary>Twice the size it is shown at, so that it stays sharp on dense screens.</summary>
    private static readonly Vector2I Size = new(264, 168);
    private const float Fov = 24;

    /// <summary>Takes a picture of a piece of furniture, or of what a tool does, and shows it when it is ready.</summary>
    public async void Draw(string type, Tool tool, TextureRect target)
    {
        var model = tool == Tool.None ? Furniture.Create(type) : ModelOf(tool);
        var studio = new SubViewport
        {
            Size = Size, OwnWorld3D = true, TransparentBg = true, Msaa3D = Viewport.Msaa.Msaa4X, HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
        };
        AddChild(studio);
        studio.AddChild(model);
        studio.AddChild(new DirectionalLight3D { RotationDegrees = new(-50, FacesUser(type) ? 30 : 210, 0), LightColor = new("fff1dc"), LightEnergy = 0.95f, ShadowEnabled = true });
        studio.AddChild(new Camera3D
        {
            Transform = ViewOf(model, FacesUser(type)), Fov = Fov, Current = true,
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.ClearColor, AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new("cdd6ea"), AmbientLightEnergy = 0.75f,
            },
        });
        // The picture is there after the next frame. Without a display there are none.
        if (DisplayServer.GetName() != "headless")
        {
            for (var i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInstanceValid(studio) || !IsInstanceValid(target)) return;
            if (studio.GetTexture().GetImage() is { } image) target.Texture = ImageTexture.CreateFromImage(image);
        }
        studio.QueueFree();
    }

    /// <summary>Desks and stairs are used from behind, everything else has its front at -Z.</summary>
    private static bool FacesUser(string type) => type != "" && (Catalog.Items[type].IsDesk || Catalog.Items[type].IsStairs);

    /// <summary>A place for the camera from which the whole piece just fits into the picture.</summary>
    public static Transform3D ViewOf(Node3D model, bool fromBehind)
    {
        var box = Bounds(model, Transform3D.Identity) ?? new Aabb(-Vector3.One, Vector3.One * 2);
        // Paintings are all seen from equally far away, to show which are bigger.
        if (model is Furniture { IsPainting: true }) box = box.Merge(new(new(-1.3f, 0.75f, 0), new(2.6f, 1.6f, 0.1f)));
        var direction = new Vector3(0.62f, 0.55f, fromBehind ? 1 : -1).Normalized();
        var basis = Basis.LookingAt(-direction, Vector3.Up);
        var (slope, distance) = (MathF.Tan(Mathf.DegToRad(Fov / 2)), 0f);
        for (var i = 0; i < 8; i++)
        {
            var corner = basis.Inverse() * (box.GetEndpoint(i) - box.GetCenter());
            var across = MathF.Max(MathF.Abs(corner.Y), MathF.Abs(corner.X) * Size.Y / Size.X);
            distance = MathF.Max(distance, across / slope + corner.Z);
        }
        return new(basis, box.GetCenter() + direction * distance * 1.03f);
    }

    private static Aabb? Bounds(Node3D node, Transform3D at)
    {
        Aabb? all = node is MeshInstance3D { Mesh: { } mesh } ? at * mesh.GetAabb() : null;
        foreach (var child in node.GetChildren().OfType<Node3D>())
            if (Bounds(child, at * child.Transform) is { } more) all = all?.Merge(more) ?? more;
        return all;
    }

    // ---- what tools do ---------------------------------------------------------------------------

    public static Node3D ModelOf(Tool tool)
    {
        var model = new Node3D();
        switch (tool)
        {
            case Tool.Floor:
                Tiles(model, _ => true);
                break;
            case Tool.TakeUp:
                // One tile comes loose.
                Tiles(model, t => t != new Vector2I(1, 0));
                var loose = new Node3D { Position = new(0, 0.5f, -1.1f), Rotation = new(0.5f, 0.2f, 0.12f) };
                model.AddChild(loose);
                Tile(loose, Vector3.Zero);
                break;
            case Tool.KnockDown:
                Wall(model, WallKind.Wall, 1.5f);
                Wall(model, WallKind.Wall, 0.5f, low: true);
                Wall(model, WallKind.Wall, -0.5f, low: true);
                var hammer = new Node3D { Position = new(-0.35f, 0.75f, -0.3f), Rotation = new(0, 0, -0.65f) };
                model.AddChild(hammer);
                Catalog.Cylinder(hammer, 0.055f, 1.7f, new(0, 0.3f, 0), Catalog.Paint(new("b98a5e"), 0.6f));
                Catalog.Box(hammer, new(0.72f, 0.34f, 0.34f), new(0, 1.2f, 0), Catalog.Paint(new("c8503f"), 0.4f, 0.2f));
                break;
            default:
                var kind = tool switch { Tool.Window => WallKind.Window, Tool.Door => WallKind.Door, _ => WallKind.Wall };
                Wall(model, WallKind.Wall, -1);
                Wall(model, kind, 0);
                Wall(model, tool == Tool.Window ? kind : WallKind.Wall, 1);
                break;
        }
        return model;
    }

    private static void Wall(Node3D model, WallKind kind, float x, bool low = false)
    {
        var piece = Plan.WallModel(kind, low);
        piece.Position = new(x, 0, 0);
        model.AddChild(piece);
    }

    private static void Tiles(Node3D model, Func<Vector2I, bool> has)
    {
        for (var x = 0; x < 3; x++) for (var z = 0; z < 3; z++) if (has(new(x, z))) Tile(model, new(x - 1, 0, z - 1));
    }

    private static void Tile(Node3D parent, Vector3 at)
    {
        var shade = ((int)(at.X + at.Z) & 1) == 0 ? new Color("6b7484") : new("7b8596");
        Catalog.Box(parent, new(0.97f, 0.12f, 0.97f), at, Catalog.Paint(shade, 0.9f));
    }
}
