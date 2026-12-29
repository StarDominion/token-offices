using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>How robots pass the time, and how they get back to work.</summary>
public partial class Idle : OfficeTest
{
    protected override async Task Run()
    {
        await Until("robots arrive", () => Kind("watched").Length == 1 && Kind("sub").Length == 2, 20);
        var big = Kind("watched")[0];
        Engine.TimeScale = 4;
        await Until("they sit down", () => _office.Agents.Values.All(a => a.Robot.Seated), 15);
        await Until("and are all at work", () => _office.Crew.Values.Sum(w => w.Data.Running) == 3);
        Engine.TimeScale = 1;

        // Free time, sped up. What they do is up to chance, so watch for at least two minutes and until
        // everything has been seen, but for no more than seven.
        var team = _office.Agents.Values.ToList();
        var seen = new HashSet<Act>();
        var (blocked, crowded, held) = (0, 0, 0);
        foreach (var a in team) a.Robot.SetState("idle");
        Engine.TimeScale = 10;
        bool Amused() => seen.Count(a => a is > Act.None and < Act.Yawn) >= 4;
        bool Wandered() => seen.Count(a => a >= Act.Drink) >= 4;
        bool Dozed() => seen.Contains(Act.Sleep) || seen.Contains(Act.Nap);
        var start = Time.GetTicksMsec();
        double Watched() => (Time.GetTicksMsec() - start) / 1000.0;
        while (Watched() < 12 || Watched() < 42 && !(Amused() && Wandered() && Dozed()))
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            foreach (var r in team.Select(a => a.Robot))
            {
                seen.Add(r.Doing);
                if (r.Errand is not { } errand || r.Walking) continue;
                if (!_office.Plan.IsFree(errand.Stand)) blocked++;
                if (team.Any(o => o.Robot != r && o.Robot.Errand is { } other && other.At.DistanceTo(errand.At) < 0.5f)) crowded++;
                if (!r.Position.IsFinite()) held++;
            }
        }
        Engine.TimeScale = 1;
        GD.Print($"     seen: {string.Join(", ", seen.Order())}");
        Check(Amused(), "idle robots amuse themselves at their desks");
        Check(Wandered(), "and walk around to do things");
        Check(Dozed(), "and doze off");
        Check(blocked == 0 && crowded == 0 && held == 0, "nobody stands inside furniture or in someone else's spot");

        // Every piece that is there for fun, wherever there is room for it.
        var plan = _office.Plan;
        foreach (var (type, act) in new[] { ("arcade", Act.Play), ("aquarium", Act.Admire), ("sculpture", Act.Admire), ("fireplace", Act.Admire), ("cactus", Act.Water), ("planter", Act.Water), ("flowers", Act.Water), ("armchair", Act.Lounge), ("beanbag", Act.Lounge) })
        {
            var spots = from x in Enumerable.Range(0, 36) from z in Enumerable.Range(2, 24) select new Vector2I(x, z);
            var piece = plan.Add(type, spots.First(c => plan.Fits(type, c, 0) && plan.Fits(type, c + new Vector2I(0, -2), 0)), 0);
            Check(Enumerable.Range(0, 200).Any(_ => Errands.Ideas(plan, [], false).Any(e => e.Act == act && e.Of == piece.GlobalPosition)), $"robots have a use for the {piece.Kind.Name.ToLower()}");
            plan.Remove(piece);
        }

        // Called back to work from across the room.
        var away = big.Robot;
        for (var i = 0; i < 100 && away.Errand == null; i++) if (away.FindErrand!(false) is { } errand) away.SetOut(errand);
        Check(away.Errand != null && !away.Seated, "a robot sets out on an errand");
        await Pause(1.5);
        away.SetState("attention");
        Check(away.Errand == null && away.Walking, "it turns around when it needs the user");
        await Until("and gets back to its desk", () => away.Seated && away.Position.DistanceTo(big.Desk!.SeatTransform.Origin) < 0.05f, 12);


        away.SetState("idle");
        away.Begin(Act.Sleep);
        await Pause(1);
        Check(away.Asleep, "a robot sleeps at its desk");
        _office.GoTo(big.Data.Id);
        Check(!away.Asleep, "it wakes up when the user comes to its desk");
        _office.SetMode(Mode.View);

        away.SetOut(away.FindErrand!(false)!);
        _office.SetMode(Mode.Build);
        Check(away.Errand == null, "errands end when the user starts building");
        _office.SetMode(Mode.View);
    }
}
