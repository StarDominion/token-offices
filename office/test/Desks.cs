using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>Every kind of desk: robots can type at it, and nothing hides its console.</summary>
public partial class Desks : OfficeTest
{
    protected override async Task Run()
    {
        await CheckHighDesk();
        var stand = new Node3D { Position = new(200, 0, 200) };
        AddChild(stand);
        foreach (var (type, kind) in Catalog.Items.Where(i => i.Value.IsDesk))
        {
            var desk = Furniture.Create(type);
            stand.AddChild(desk);
            desk.ShowTabs([Colors.Red, Colors.Green, Colors.Blue], 1);
            desk.ShowPapers(Catalog.MostPapers);
            await Pause(0.05);
            CheckPapers(desk, kind);
            CheckShape(desk, kind);
            await CheckView(desk, kind);
            desk.QueueFree();
        }
    }

    private static IEnumerable<MeshInstance3D> MeshesOf(Node node) => node.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>();

    /// <summary>The space that meshes take up, seen from the desk.</summary>
    private static Aabb SpaceOf(Furniture desk, IEnumerable<MeshInstance3D> meshes) =>
        meshes.Select(m => desk.GlobalTransform.AffineInverse() * m.GlobalTransform * m.GetAabb()).Aggregate((a, b) => a.Merge(b));

    /// <summary>The highest pile of papers must lie on the table, and not in something else.</summary>
    private void CheckPapers(Furniture desk, ItemKind kind)
    {
        var tray = desk.GetChildren().OfType<Node3D>().Single(n => n.Position == desk.Tray);
        var pile = SpaceOf(desk, MeshesOf(tray));
        var others = MeshesOf(desk).Where(m => !tray.IsAncestorOf(m)).ToList();
        // Mats and leather are allowed under it.
        var inside = new Aabb(pile.Position + new Vector3(0, 0.012f, 0), pile.Size - new Vector3(0, 0.012f, 0));
        // Upright lines through the pile, which must not meet the surface of anything.
        var lines = Enumerable.Range(0, 7 * 9).Select(i => inside.Position + new Vector3(inside.Size.X * (i % 7) / 6, 0, inside.Size.Z * (i / 7) / 8)).ToArray();
        var inWay = others.Where(m => SpaceOf(desk, [m]).Intersects(inside)).Where(m =>
        {
            var (into, faces) = (m.GlobalTransform.AffineInverse() * desk.GlobalTransform, m.Mesh.GetFaces());
            return lines.Any(l => Enumerable.Range(0, faces.Length / 3).Any(i => Geometry3D.SegmentIntersectsTriangle(into * l, into * (l + new Vector3(0, inside.Size.Y, 0)),
                faces[i * 3], faces[i * 3 + 1], faces[i * 3 + 2]).VariantType != Variant.Type.Nil));
        }).ToList();
        foreach (var m in inWay) GD.Print($"     in the papers: {SpaceOf(desk, [m])}, papers {pile}");
        Check(inWay.Count == 0, $"{kind.Name}: there is room for papers");
        // Planks may have gaps between them.
        const float gap = 0.012f;
        var tops = others.Select(m => SpaceOf(desk, [m])).Where(b => MathF.Abs(b.End.Y - desk.Tray.Y) < 0.012f).Select(b => b.Grow(gap)).ToList();
        Check(new[] { pile.Position.X, pile.End.X }.All(x => new[] { pile.Position.Z, pile.End.Z }.All(z => tops.Any(b => b.Position.X <= x && b.End.X >= x && b.Position.Z <= z && b.End.Z >= z))), $"{kind.Name}: and they lie on the table");
    }

    private void CheckShape(Furniture desk, ItemKind kind)
    {
        var keys = SpaceOf(desk, MeshesOf(desk.Keyboard!));
        var top = keys.GetCenter() with { Y = keys.End.Y };
        Check(desk.Screen != null && desk.Chair != null && top.DistanceTo(desk.Seat + Catalog.Reach) < 0.005f, $"{kind.Name}: the keyboard is where the fists of a robot land");
        var (all, room) = (SpaceOf(desk, MeshesOf(desk)), new Vector2(kind.Size.X, kind.Size.Y) * Plan.CellSize / 2);
        Check(all.Position.X > -room.X && all.End.X < room.X && all.Position.Z > -room.Y && all.End.Z < room.Y && all.Position.Y > -0.02f, $"{kind.Name}: it keeps to its own space ({all.Position} to {all.End})");
        // Only the chair may stand in the row that people walk through.
        var others = MeshesOf(desk).Where(m => !desk.Chair!.IsAncestorOf(m)).Select(m => SpaceOf(desk, [m]));
        Check(others.All(b => b.End.Z < room.Y - Plan.CellSize + 0.01f || b.Position.X > -0.35f && b.End.X < 0.35f), $"{kind.Name}: there is a way behind the chair");
    }

    /// <summary>Goes up to the screen like a user, and looks for things on the way from the camera to the picture.</summary>
    private async Task CheckView(Furniture desk, ItemKind kind)
    {
        _office.Rig.GoToScreen(desk.Screen!, desk.ScreenSize);
        Engine.TimeScale = 4;
        await Pause(0.8);
        Engine.TimeScale = 1;
        var eye = _office.Rig.Camera.GlobalPosition;
        var spots = Enumerable.Range(0, 13 * 9)
            .Select(i => desk.Screen!.GlobalTransform * new Vector3((i % 13 / 12f - 0.5f) * desk.ScreenSize.X, (i / 13 / 8f - 0.5f) * desk.ScreenSize.Y, 0.001f)).ToArray();
        var inWay = MeshesOf(desk).Where(m =>
        {
            if (m == desk.Screen) return false;
            var into = m.GlobalTransform.AffineInverse();
            var near = spots.Where(s => m.GetAabb().IntersectsSegment(into * eye, into * s)).ToArray();
            if (near.Length == 0) return false;
            var faces = m.Mesh.GetFaces();
            return Enumerable.Range(0, faces.Length / 3).Any(i => near.Any(s =>
                Geometry3D.SegmentIntersectsTriangle(into * eye, into * s, faces[i * 3], faces[i * 3 + 1], faces[i * 3 + 2]).VariantType != Variant.Type.Nil));
        }).ToList();
        foreach (var m in inWay) GD.Print($"     in the way: {SpaceOf(desk, [m])}");
        Check(eye.DistanceTo(desk.Screen!.GlobalPosition) < 1.3f && inWay.Count == 0, $"{kind.Name}: the console is in full view");
    }

    /// <summary>A new agent works at a desk that is higher than the rest.</summary>
    private async Task CheckHighDesk()
    {
        var plan = _office.Plan;
        await Until("robots arrive", () => plan.Balance != null && Kind("sub").Length == 2, 20);
        plan.Earned += 5_000_000;
        Press(Key.B, 'b');
        await ZoomOut(6);
        _office.Builder.Take("standing_desk");
        await PointAt(new(13.75f, 0, 10.5f));
        Check(_office.Builder.Drop(false), "a standing desk can be placed");
        Press(Key.Escape);
        Press(Key.Escape);
        _office.SetMode(Mode.View);
        var desk = plan.Items.Values.Single(f => f.Type == "standing_desk");
        await Pause(0.8);
        await PointAt(desk.Screen!.GlobalPosition);
        foreach (var pressed in new[] { true, false })
            GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = _office.Rig.Pointer, GlobalPosition = _office.Rig.Pointer });
        Check(_office.Hud.DialogOpen, "clicking it offers to hire a robot");
        PressButton("Hire");
        await Until("who takes that desk", () => _office.Crew.Count == 5 && _office.Crew.Values.Last().Desk == desk);
        await Pause(0.1);
        foreach (var pressed in new[] { true, false })
            GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = _office.Rig.Pointer, GlobalPosition = _office.Rig.Pointer });
        PressButton("New task");
        await Until("clicking it again offers a task", () => _office.Hud.ProjectCount > 0);
        await Pause(0.3);
        _office.Hud.Submit();
        await Until("which goes to that robot", () => Kind("managed") is [{ } a] && a.Desk == desk);
        var mine = Kind("managed")[0];
        Engine.TimeScale = 4;
        await Until("and climbs onto the stool", () => mine.Robot.Seated && mine.Robot.Unseen && !mine.Worker.Data.Arriving, 20);
        mine.Robot.SetState("working");
        var (low, end) = (9f, Time.GetTicksMsec() + 1500);
        while (Time.GetTicksMsec() < end)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            for (var i = 0; i < 2; i++) low = MathF.Min(low, mine.Robot.Fist(i).Y - 0.06f - 1.087f);
        }
        Check(low is > -0.03f and < 0.015f, $"it hammers on the higher keyboard ({low:0.000} m above it)");

        // It thinks for as long as it takes to lean back or spin, which the chair does along with it at other times.
        mine.Robot.SetState("working", thinks: true);
        var (body, turned) = (mine.Robot.GetChild<Node3D>(0), 0f);
        Engine.TimeScale = 6;
        await Until("it turns while it thinks", () =>
        {
            // The session itself starts to wait for the user at some point.
            mine.Robot.SetState("working", thinks: true);
            turned = MathF.Max(turned, desk.Chair!.Rotation.Length());
            return mine.Robot.Musing && body.Rotation.Length() > 0.15f;
        }, 12);
        Check(mine.Robot.Unseen && turned == 0, $"but its seat stays out of the user's view of the console ({turned:0.00})");
        Engine.TimeScale = 1;
    }
}
