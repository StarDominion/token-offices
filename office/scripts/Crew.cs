using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>The robots, their desks, and the sessions and subagents they work on. In Play they were hired, in Monitor each came with its agent.</summary>
public partial class Main
{
    /// <summary>A robot. It stays whether or not there is something to do.</summary>
    public sealed class Worker
    {
        public required RobotData Data;
        public required Robot Robot;
        public Furniture? Desk;
        /// <summary>A desk that it was hired for.</summary>
        public string Wanted = "";
        /// <summary>What it has on its screen, one tab for each.</summary>
        public List<Agent> Tasks { get; } = new();
        public Agent? Showing;
        /// <summary>Seconds until it turns to the next tab.</summary>
        public double SwitchIn;
        /// <summary>The bridge was told that it has arrived.</summary>
        public bool Reported;
    }

    /// <summary>A session or subagent: a task of some robot.</summary>
    public sealed class Agent
    {
        public required AgentData Data;
        public required TerminalView View;
        public required Worker Worker;
        public Robot Robot => Worker.Robot;
        public Furniture? Desk => Worker.Desk;
    }

    private static readonly Color[] Paints =
    [
        new("e08a5b"), new("5b9be0"), new("63b07c"), new("b57fd6"), new("dfb64c"), new("e0708f"), new("4fb3b3"), new("8a93e6"),
    ];

    public Dictionary<string, Worker> Crew { get; } = new();
    /// <summary>All robots that the bridge knows about. In Monitor, those of hidden agents are not in the office.</summary>
    private List<RobotData> _staff = new();
    /// <summary>What the next robot costs, or null before the bridge has said so.</summary>
    private long? _robotPrice;
    /// <summary>The desk that a robot is being hired for.</summary>
    private string _deskForNew = "";

    // ---- hiring ----------------------------------------------------------------------------------

    private void ShowCrew(List<RobotData> robots, long price, bool atOnce)
    {
        _staff = robots;
        if (Plan.IsMonitor) robots = robots.Where(r => _known.TryGetValue(r.Agent, out var agent) && IsShown(agent)).ToList();
        _robotPrice = price;
        Plan.CrewCost = robots.Sum(r => r.Paid);
        foreach (var gone in Crew.Values.Where(w => robots.All(r => r.Id != w.Data.Id)).ToList()) LetGo(gone);
        foreach (var data in robots)
        {
            if (Crew.TryGetValue(data.Id, out var w))
            {
                var before = w.Data;
                w.Data = data;
                if ((data.Prestige, data.Level).CompareTo((before.Prestige, before.Level)) > 0)
                {
                    Hud.Toast(data.Prestige > before.Prestige ? $"{data.Name} has earned prestige {data.Prestige} and a new crown!" : $"{data.Name} has reached level {data.Level}");
                    w.Robot.Rise(data.Rank, Robot.CrownColor(data.Prestige));
                }
            }
            else w = Enter(data, atOnce);
            w.Desk?.ShowPapers(data.Ended);
            Refresh(w);
            UpdateCard(w);
        }
        if (Agents.TryGetValue(Current, out var here)) Hud.ShowDesk(here.Data, here.Worker.Data);
        Hud.ShowRobotPrice(price);
        Hud.ShowMoney(Plan.Balance);
        _rosterDirty = true;
    }

    private Worker Enter(RobotData data, bool atOnce)
    {
        var w = new Worker { Data = data, Robot = Robot.Create(data.Id, Paints[Mathf.PosMod(data.Id.ToInt() - 1, Paints.Length)]), Wanted = _deskForNew };
        _deskForNew = "";
        Crew[data.Id] = w;
        AddChild(w.Robot);
        w.Robot.StandAt(Plan.Arrival);
        w.Robot.FindErrand = tired => FindErrand(w, tired);
        w.Robot.HeadBack = () => WalkToDesk(w);
        if (!TakeDesk(w, atOnce))
        {
            Post(w, atOnce);
            Hud.Toast($"{data.Name} has no desk to go to, and is not happy about it. Build one (B).", 6);
        }
        return w;
    }

    /// <summary>A robot leaves for good. The bridge has given its tasks to others by now.</summary>
    private void LetGo(Worker w)
    {
        // In Monitor its agent may still be on its screen.
        foreach (var task in w.Tasks.ToList()) PutAway(task.Data.Id);
        Crew.Remove(w.Data.Id);
        Hud.CloseCard(w.Data.Id);
        w.Robot.Left += w.Robot.QueueFree;
        SeeOff(w.Robot);
        if (w.Desk is not { } desk) return;
        Clear(desk);
        desk.Robot = "";
        if (desk == Builder.Held) Builder.Cancel();
        Plan.Save();
        Rehouse();
    }

    /// <summary>To the shredder, if there is one. In Monitor nobody was let go: they are done, and leave by the door.</summary>
    private void SeeOff(Robot robot)
    {
        if (!Plan.IsMonitor && Plan.WayToShredder(robot.Floor) is var (shredder, route)) robot.Leave(route, shredder);
        else robot.Leave(Plan.Route(robot.Floor, Plan.Arrival, out _));
    }

    /// <summary>Offers to hire a robot, for a desk that was clicked or for the nearest free one.</summary>
    private void AskToHire(string desk)
    {
        if (!Bridge.IsOpen || _robotPrice is not { } price)
        {
            Hud.Toast("Still connecting. Try again in a moment.");
            return;
        }
        if (!Plan.CanPay(price))
        {
            Hud.Toast($"A robot costs {Money.Text(price)} tokens and you have {Money.Text(Plan.Balance ?? 0)}. Robots earn more by working.");
            return;
        }
        if (Mode == Mode.Walk) SetMode(Mode.View);
        var standing = Plan.Desks.All(d => d.Occupant != "") ? " There is no free desk, so it has to stand until you build one." : "";
        Hud.Ask($"Hire a robot for {Money.Text(price)} tokens? The more robots there are, the fewer tasks each has to switch between, and the fewer tokens are lost.{standing}", ("Hire", () =>
        {
            _deskForNew = desk;
            Bridge.Send(new { t = "hire" });
        }));
    }

    private void AskToLetGo(string id)
    {
        if (!Crew.TryGetValue(id, out var w)) return;
        var refund = w.Data.Paid > 0 ? $" You get back the {Money.Text(w.Data.Paid)} tokens it cost." : "";
        Hud.Ask($"Let {w.Data.Name} go? Its level and its papers are lost for good, and the others take over its tasks.{refund}",
            ("Let go", () => Bridge.Send(new { t = "dismiss", id })));
    }

    private void ShowCard(string id)
    {
        if (!Crew.TryGetValue(id, out var w)) return;
        if (Mode == Mode.Walk) SetMode(Mode.View);
        Hud.ShowCard(w.Data, Crew.Count > 1);
        UpdateCard(w);
    }

    private void UpdateCard(Worker w) => Hud.UpdateCard(w.Data, w.Tasks.FirstOrDefault()?.Data);

    /// <summary>Goes to what the robot at a desk is working on, or shows how it is doing when it is free.</summary>
    private void Visit(Worker w)
    {
        if (w.Showing is { } task) GoTo(task.Data.Id);
        else ShowCard(w.Data.Id);
    }

    // ---- tasks -----------------------------------------------------------------------------------

    private bool IsShown(AgentData data) => data.Kind switch
    {
        "watched" => _showOutside,
        "sub" => _known.TryGetValue(data.Parent, out var boss) && IsShown(boss),
        _ => true,
    };

    private void Update(AgentData data, bool atOnce)
    {
        var before = _known.GetValueOrDefault(data.Id)?.State;
        _known[data.Id] = data;
        _rosterDirty = true;
        if (!IsShown(data)) return;
        if (Plan.IsMonitor && !Crew.ContainsKey(data.Robot)) ShowCrew(_staff, 0, atOnce); // now that its agent is known, it can come in
        if (!Crew.TryGetValue(data.Robot, out var worker)) return;
        if (!Agents.TryGetValue(data.Id, out var a))
        {
            a = Agents[data.Id] = new Agent { Data = data, View = new TerminalView(), Worker = worker };
            AddChild(a.View);
            if (_hiddenFrames.Remove(data.Id, out var frame)) a.View.Apply(frame);
            worker.Tasks.Add(a);
        }
        a.Data = data;
        if (a.Worker != worker) HandOver(a, worker);
        Refresh(worker);
        UpdateCard(worker);
        if (data.Id == Current) Hud.ShowDesk(data, worker.Data);
        else if (data.State == "attention" && before != "attention" && !atOnce && !data.IsSub)
        {
            Hud.Toast($"{data.Project}: {Hud.Describe(data)}");
            if (!GetWindow().HasFocus()) GetWindow().RequestAttention();
        }
    }

    private void HandOver(Agent a, Worker to)
    {
        var from = a.Worker;
        from.Tasks.Remove(a);
        a.Worker = to;
        to.Tasks.Add(a);
        if (a.Data.Id == Current)
        {
            from.Robot.Unseen = from.Robot.Attended = false;
            GoTo(Current);
        }
        Refresh(from);
    }

    private void Gone(string id)
    {
        _known.Remove(id);
        PutAway(id);
        _hiddenFrames.Remove(id);
        _rosterDirty = true;
    }

    /// <summary>Takes a task off the screen of its robot.</summary>
    private void PutAway(string id)
    {
        if (!Agents.TryGetValue(id, out var a)) return;
        if (Current == id)
        {
            if (Agents.ContainsKey(a.Data.Parent)) GoTo(a.Data.Parent);
            else SetMode(Mode.View);
        }
        Agents.Remove(id);
        a.Worker.Tasks.Remove(a);
        Refresh(a.Worker);
        a.View.QueueFree();
    }

    /// <summary>Decides which tab a robot has open: the one the user looks at, else one that needs the user, else one with work.</summary>
    private void Refresh(Worker w)
    {
        if (w.Showing != null && !w.Tasks.Contains(w.Showing)) w.Showing = null;
        w.Showing = w.Tasks.Find(t => t.Data.Id == Current) ?? w.Tasks.Find(t => t.Data.State == "attention")
            ?? (w.Showing is { Data.Works: true } ? w.Showing : w.Tasks.Find(t => t.Data.Works) ?? w.Showing ?? w.Tasks.LastOrDefault());
        ShowTask(w);
    }

    private void ShowTask(Worker w)
    {
        w.Desk?.ShowConsole(w.Showing?.View);
        w.Desk?.ShowTabs(w.Tasks.Select(t => Robot.ColorOf(t.Data.State)).ToList(), w.Showing == null ? -1 : w.Tasks.IndexOf(w.Showing));
        w.Robot.ShowConsole(w.Showing?.View);
        // It dresses for the task on its screen, and keeps that on when there is nothing left to do.
        if (w.Showing is { } shown) w.Robot.Wear(RobotModel.LookFor(shown.Data.Harness));
        w.Robot.ShowRank(w.Data.Running > 1 ? $"{w.Data.Rank}  ·  {w.Data.Load}" : w.Data.Rank, w.Data.Prestige);
        // What needs the user goes first, whatever is on the screen.
        if ((w.Tasks.Find(t => t.Data.State == "attention") ?? w.Showing)?.Data is { } data && (data.State != "idle" || !WorksUnseen(w)))
        {
            w.Robot.SetState(data.State, data.Asks, data.Thinks);
            w.Robot.SetText($"{w.Data.Name}  ·  {(data.IsSub ? data.Type : data.Project)}", Hud.Describe(data));
            return;
        }
        w.Robot.SetState(WorksUnseen(w) ? "working" : "idle");
        w.Robot.SetText(w.Data.Name, WorksUnseen(w) ? "Working outside the office" : w.Data.Arriving ? "On its way" : "Nothing to do");
    }

    /// <summary>True for a robot that is busy with a session which the user has chosen not to see.</summary>
    private bool WorksUnseen(Worker w) => !_showOutside && w.Data.Running > w.Tasks.Count(t => t.Data.Works);

    /// <summary>
    /// Tells the bridge about new robots that have reached their desks, which then take over tasks from others.
    /// Without a desk they start from wherever they have to stand.
    /// </summary>
    private void ReportArrivals()
    {
        foreach (var w in Crew.Values.Where(w => w.Data.Arriving && !w.Reported && (w.Desk == null ? !w.Robot.Walking : w.Robot.Seated)))
        {
            w.Reported = true;
            Bridge.Send(new { t = "ready", id = w.Data.Id });
        }
    }

    /// <summary>Robots with more than one task keep turning from one to the next.</summary>
    private void SwitchTabs(double delta)
    {
        foreach (var w in Crew.Values)
        {
            var running = w.Tasks.Where(t => t.Data.Works).ToList();
            if (running.Count < 2 || w.Robot.Attended || w.Tasks.Any(t => t.Data.State == "attention") || (w.SwitchIn -= delta) > 0) continue;
            w.SwitchIn = GD.RandRange(2.5, 6);
            w.Showing = running[(running.IndexOf(w.Showing!) + 1) % running.Count];
            ShowTask(w);
        }
    }

    /// <summary>
    /// While a robot types, new text on its screen is written out as if by its fists. Not on the console that the
    /// user types into, which has to answer at once.
    /// </summary>
    private void ShowTyping(Agent a)
    {
        a.View.TypesOut = a.Worker.Showing == a && a.Robot.Typing && a.Robot.Visible && !(a.Data.IsManaged && a.Data.Id == Current);
        a.View.Near = Rig.Camera.GlobalPosition.DistanceTo(a.Robot.GlobalPosition) < 4;
    }

    // ---- desks -----------------------------------------------------------------------------------

    /// <summary>Gives a robot the best free desk it can get to. Returns false when there is none.</summary>
    private bool TakeDesk(Worker w, bool atOnce = false)
    {
        var (desk, route) = FindDesk(w);
        if (desk == null) return false;
        (w.Desk, w.Robot.Desk, desk.Occupant) = (desk, desk, w.Data.Id);
        desk.ShowPapers(w.Data.Ended);
        ShowTask(w);
        if (atOnce) w.Robot.Sit();
        else WalkToDesk(w, route);
        if (desk.Robot != w.Data.Id)
        {
            Claim(w);
            Plan.Save();
        }
        if (w.Showing is { } task && task.Data.Id == Current) GoTo(Current);
        return true;
    }

    /// <summary>Notes whose desk it is, so that robots return to their own when the office is opened again.</summary>
    private void Claim(Worker w)
    {
        foreach (var other in Plan.Desks.Where(d => d.Robot == w.Data.Id)) other.Robot = "";
        w.Desk!.Robot = w.Data.Id;
    }

    private static void Clear(Furniture desk)
    {
        desk.Occupant = "";
        desk.ShowConsole(null);
        desk.ShowTabs([], -1);
        desk.ShowPapers(0);
    }

    private void LoseDesk(Worker w)
    {
        if (w.Desk is not { } desk) return;
        Clear(desk);
        w.Robot.StandAt(w.Robot.Floor);
        w.Desk = w.Robot.Desk = null;
        if (w.Showing is { } task && task.Data.Id == Current) GoTo(Current);
    }

    /// <summary>
    /// The desk that the robot was hired for, else its own, else one that nobody has claimed. Any other free desk
    /// is better than none.
    /// </summary>
    private (Furniture? Desk, List<Vector3> Route) FindDesk(Worker w)
    {
        var from = w.Robot.Floor;
        int Rank(Furniture d) => d.Id == w.Wanted ? 0 : d.Robot == w.Data.Id ? 1 : d.Robot == "" ? 2 : 3;
        foreach (var desk in Plan.Desks.Where(d => d.Occupant == "").OrderBy(Rank).ThenBy(d => d.GlobalPosition.DistanceTo(from)))
        {
            var route = Plan.Route(from, desk.Approach, out var arrives);
            if (arrives) return (desk, route);
        }
        return (null, []);
    }

    /// <summary>Sends a robot without a desk to stand somewhere, inside if possible.</summary>
    private void Post(Worker w, bool atOnce = false)
    {
        bool Crowded(Vector3 p) => Crew.Values.Any(o => o != w && o.Desk == null && o.Robot.Destination.DistanceTo(p) < 1.2f);
        for (var tries = 0; tries < 12; tries++)
        {
            if (Plan.OpenFloor() is not { } spot || Crowded(spot)) continue;
            var route = Plan.Route(w.Robot.Floor, spot, out var arrives);
            if (!arrives) continue;
            if (atOnce) w.Robot.StandAt(route[^1]);
            else w.Robot.Walk(route);
            return;
        }
        // The pavement is always free.
        var outside = Plan.Arrival;
        for (var tries = 0; tries < 30 && Crowded(outside); tries++) outside = Plan.Arrival + new Vector3(GD.RandRange(-6, 20), 0, 0);
        if (atOnce) w.Robot.StandAt(outside);
        else w.Robot.Walk(Plan.Route(w.Robot.Floor, outside, out _));
    }

    private void WalkToDesk(Worker w, List<Vector3>? route = null)
    {
        var arrives = true;
        route ??= Plan.Route(w.Robot.Floor, w.Desk!.Approach, out arrives);
        if (arrives)
        {
            route.Add(w.Desk!.SeatTransform.Origin with { Y = w.Desk.GlobalPosition.Y });
            w.Robot.Walk(route);
            return;
        }
        // Walled in. That desk is of no use.
        LoseDesk(w);
        if (!TakeDesk(w)) Post(w);
    }

    /// <summary>Everyone who is not at their desk goes there, or looks for the way again.</summary>
    private void CallBack()
    {
        foreach (var w in Crew.Values.Where(w => !w.Robot.Seated && w.Desk != null).ToList()) WalkToDesk(w);
    }

    /// <summary>Those without a desk get one that has become free.</summary>
    private void Rehouse()
    {
        foreach (var w in Crew.Values.Where(w => w.Desk == null).ToList())
            if (!TakeDesk(w) && !w.Robot.Walking && Plan.IsBlocked(w.Robot.Floor)) Post(w);
    }

    private void OnLayoutChanged()
    {
        // Desks may have been sold, or be gone after an undo. Anyone on the way may have lost their path, or their desk may have moved.
        foreach (var w in Crew.Values.Where(w => w.Desk != null && Plan.Items.GetValueOrDefault(w.Desk.Id) != w.Desk)) LoseDesk(w);
        CallBack();
        Rehouse();
        foreach (var w in Crew.Values.Where(w => w.Desk != null)) Claim(w);
        Plan.Save();
        foreach (var robot in GetChildren().OfType<Robot>().Where(r => r is { Fate: not null, Leaping: false }).ToList()) SeeOff(robot);
        ShowState();
    }

    /// <summary>Something for an idle robot to do, at a place it can reach and that nobody else is using.</summary>
    private Errand? FindErrand(Worker w, bool tired)
    {
        if (Mode == Mode.Build) return null;
        var others = Crew.Values.Where(o => o != w).ToList();
        var taken = others.Where(o => o.Robot.Errand != null).Select(o => o.Robot.Errand!.At).Append(w.Robot.Errand?.At ?? Vector3.Inf).ToList();
        var colleagues = others.Where(o => o.Robot.Seated && o.Desk != null).Select(o => o.Desk!);
        foreach (var idea in Errands.Ideas(Plan, colleagues, tired))
        {
            if (taken.Any(t => t.DistanceTo(idea.At) < 0.7f)) continue;
            var route = Plan.Route(w.Robot.Floor, idea.Stand, out var arrives);
            if (arrives) return idea with { Route = route };
        }
        return null;
    }
}
