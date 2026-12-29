using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>Where robots go when they are let go.</summary>
public partial class Shredding : OfficeTest
{
    private Robot[] OnTheirWay => _office.GetChildren().OfType<Robot>().Where(r => r.Leaving).ToArray();

    protected override async Task Run()
    {
        var plan = _office.Plan;
        await Until("robots arrive", () => Kind("watched").Length == 1 && Kind("sub").Length == 2, 20);
        var shredder = plan.Items.Values.Single(f => f.Shredder != null);
        var works = shredder.Shredder!;
        Check(plan.WayToShredder(Plan.Arrival) != null && plan.Balance == Plan.StartingMoney + (plan.Earned ?? 0), "an older office gets a shredder within reach, for nothing");
        plan.Save();
        plan.Remove(shredder);
        plan.Save();
        plan.Load();
        Check(plan.Items.Values.All(f => f.Shredder == null), "but only once");
        shredder = plan.Add("shredder", shredder.Cell, shredder.Turns);
        works = shredder.Shredder!;

        // ---- a robot is let go ----
        var mine = _office.Crew["4"];
        _office.Bridge.Send(new { t = "dismiss", id = "4" });
        await Until("a robot is let go", () => _office.Crew.Count == 3);
        var robot = mine.Robot;
        Check(robot.Leaving && robot.Fate == shredder && !works.Running, "it heads for the shredder");
        Engine.TimeScale = 3;
        await Until("it gets there and jumps", () => robot.Leaping, 15);
        Engine.TimeScale = 1;
        var (highest, last, widest) = (0f, 0f, 0f);
        var parts = works.FindChildren("*", "CPUParticles3D", true, false).Cast<CpuParticles3D>().ToList();
        while (IsInstanceValid(robot) && !robot.IsQueuedForDeletion())
        {
            highest = MathF.Max(highest, robot.Top);
            last = robot.Top;
            if (robot.Shredding)
            {
                var off = robot.Position - shredder.Position;
                widest = MathF.Max(widest, MathF.Max(MathF.Abs(off.X), MathF.Abs(off.Z)));
                if (robot.Top < 1.2f && parts.Count(p => p.Emitting) == 0) Check(false, "smoke and sparks fly");
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        GD.Print($"     up to {highest:0.00} m, gone at {last:0.00} m, at most {widest:0.000} m off the middle");
        Check(highest is > 1.9f and < Plan.StoreyHeight - 0.2f, "it jumps in from above, and stays below the ceiling");
        Check(last < Shredder.Cabinet, "nothing sticks out when it vanishes");
        Check(widest < 0.06f, "it goes down in the middle of the hopper");
        await Pause(0.1);
        Check(!IsInstanceValid(robot) && works.Line.Count == 0, "and is gone");
        Check(parts.Count(p => p.OneShot && p.Emitting) == 2, "with a bang");
        await Pause(4);
        Check(!works.Running && parts.All(p => !p.Emitting), "then the machine comes to rest");

        // ---- several at once ----
        var together = new[] { "a", "b", "c" }.Select(id =>
        {
            var r = Robot.Create(id, Colors.Orange);
            _office.AddChild(r);
            r.StandAt(Plan.Arrival);
            r.Left += r.QueueFree;
            r.Leave(plan.WayToShredder(Plan.Arrival)!.Value.Route, shredder);
            return r;
        }).ToList();
        var (most, queued) = (0, false);
        Engine.TimeScale = 3;
        await Until("three robots all get shredded", () =>
        {
            together.RemoveAll(r => !IsInstanceValid(r) || r.IsQueuedForDeletion());
            most = Math.Max(most, together.Count(r => r.Leaping));
            queued |= together.Any(r => r.Queuing);
            return together.Count == 0;
        }, 20);
        Engine.TimeScale = 1;
        Check(most == 1 && queued, "one after the other");

        // ---- no shredder ----
        _office.ShowOutside(false);
        Check(OnTheirWay.Length == 0 && _office.Crew.Count == 3, "nobody leaves when sessions are only hidden");
        var late = Robot.Create("late", Colors.Orange);
        _office.AddChild(late);
        late.StandAt(Plan.Arrival);
        late.Leave(plan.WayToShredder(Plan.Arrival)!.Value.Route, shredder);
        _office.SetMode(Mode.Build);
        _office.Builder.Delete(shredder);
        Check(late.Fate == null && late.Walking, "when the shredder is sold on the way, a robot takes the door too");
        _office.Builder.Undo();
        Check(plan.WayToShredder(Plan.Arrival) != null, "undo brings the shredder back");
        _office.SetMode(Mode.View);
    }
}
