using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>
/// Something to do away from the desk. The robot walks to Stand on the floor, then settles at At facing
/// Yaw. When SeatHeight is set, At is a place to sit that high above the floor. Of is the middle of the
/// thing it is about.
/// </summary>
public sealed record Errand(Act Act, Vector3 Stand, Vector3 At, float Yaw, Vector3 Of, float SeatHeight = 0)
{
    public List<Vector3> Route { get; init; } = new();
}

/// <summary>Finds things in the room for a bored robot to do.</summary>
public static class Errands
{
    private const float Gap = 0.3f;

    /// <summary>One errand of every kind that the room allows, in random order. Tired robots look for somewhere soft first.</summary>
    public static IEnumerable<Errand> Ideas(Plan plan, IEnumerable<Furniture> colleagues, bool tired) =>
        All(plan, colleagues, tired).Where(e => plan.IsFree(e.Stand) && !plan.WallBetween(e.Stand, e.Of))
            .GroupBy(e => e.Act).OrderBy(g => g.Key == Act.Nap ? -1 : GD.Randf())
            .Select(g => g.OrderBy(_ => GD.Randf()).First());

    private static IEnumerable<Errand> All(Plan plan, IEnumerable<Furniture> colleagues, bool tired)
    {
        foreach (var f in plan.Items.Values)
        {
            switch (f.Type)
            {
                case "coffee": yield return InFront(f, Act.Drink, -0.42f); break;
                case "cooler": yield return InFront(f, Act.Drink); break;
                case "board": yield return InFront(f, Act.Ponder, Between(-0.6f, 0.6f)); break;
                case "shelf": yield return InFront(f, Act.Read, Between(-0.45f, 0.45f)); break;
                case "rack": yield return InFront(f, Act.Inspect); break;
                case "arcade": yield return InFront(f, Act.Play); break;
                case "aquarium" or "sculpture" or "fireplace": yield return InFront(f, Act.Admire); break;
                case "plant" or "tree" or "cactus" or "planter" or "flowers":
                    for (var side = 0; side < 4; side++) yield return InFront(f, Act.Water, 0, side);
                    break;
                case "sofa":
                    foreach (var x in new[] { -0.39f, 0.39f }) yield return On(f, tired, 0.51f, x);
                    break;
                case "armchair": yield return On(f, tired, 0.51f); break;
                case "beanbag": yield return On(f, tired, 0.46f); break;
            }
        }
        foreach (var (at, outward) in plan.Windows) yield return new(Act.Gaze, at, at, YawTo(outward), at);
        foreach (var desk in colleagues)
            yield return new(Act.Visit, desk.Behind, desk.Behind, desk.GlobalRotation.Y, desk.GlobalPosition);
        foreach (var act in new[] { Act.Dance, Act.JumpingJacks, Act.PushUps, Act.Bored })
            if (plan.OpenFloor() is { } spot) yield return new(act, spot, spot, Between(0, Mathf.Tau), spot);
    }

    /// <summary>In front of a piece and facing it, or at another of its sides.</summary>
    private static Errand InFront(Furniture f, Act act, float x = 0, int side = 0)
    {
        var turned = f.GlobalTransform * new Transform3D(new Basis(Vector3.Up, side * Mathf.Pi / 2), Vector3.Zero);
        var depth = side % 2 == 0 ? f.Kind.Size.Y : f.Kind.Size.X;
        var at = turned * new Vector3(x, 0, -depth * Plan.CellSize / 2 - Gap);
        return new(act, at, at, YawTo(turned.Basis.Z), f.GlobalPosition);
    }

    /// <summary>Sitting on a piece, with a seat this high.</summary>
    private static Errand On(Furniture f, bool tired, float height, float x = 0)
    {
        var stand = f.GlobalTransform * new Vector3(x, 0, -f.Kind.Size.Y * Plan.CellSize / 2 - Gap);
        return new(tired ? Act.Nap : Act.Lounge, stand, f.GlobalTransform * new Vector3(x, 0, -0.08f), f.GlobalRotation.Y, f.GlobalPosition, height);
    }

    /// <summary>The rotation that makes something facing -Z look along a direction.</summary>
    private static float YawTo(Vector3 d) => Mathf.Atan2(-d.X, -d.Z);

    private static float Between(float a, float b) => (float)GD.RandRange(a, b);
}
