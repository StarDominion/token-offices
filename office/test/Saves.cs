using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>Several saves in each mode, which leave each other alone.</summary>
public partial class Saves : OfficeTest
{
    protected override string OpensWith => "";

    /// <summary>The saves on the start screen. Monitor is on the left, Play on the right.</summary>
    private ItemList List(bool monitor) => _office.Hud.FindChildren("*", "ItemList", true, false).Cast<ItemList>().Where(l => l.IsVisibleInTree()).ElementAt(monitor ? 0 : 1);
    private string[] Names(bool monitor) => Enumerable.Range(0, List(monitor).ItemCount).Select(i => List(monitor).GetItemText(i).Split("   ")[0]).ToArray();
    private LineEdit NameField => _office.Hud.FindChildren("*", "LineEdit", true, false).Cast<LineEdit>().Single(l => l.IsVisibleInTree());

    private void NewSave(bool monitor) => Buttons("New save…")[monitor ? 0 : 1].EmitSignal(BaseButton.SignalName.Pressed);
    private void Choose(bool monitor, string name)
    {
        List(monitor).Select(Names(monitor).ToList().IndexOf(name));
        PressButton(monitor ? "Monitor" : "Play");
    }

    private Task Settled(string what) => Until(what, () => _office.Agents.Count == 3 && _office.Plan.Balance != null, 15);

    protected override async Task Run()
    {
        Check(Names(true) is ["First office"] && Names(false) is ["First office"], "each mode has one save to begin with");
        PressButton("Play");
        await Until("tokens are earned in the first", () => _office.Plan.Balance == Plan.StartingMoney + 2_500_000, 25);
        _office.Plan.Add("cactus", new(5, 14), 0);
        _office.Plan.Save();

        // ---- a new one in Play ----
        await Reopen();
        NewSave(false);
        Check(NameField.Text == "Office 2" && NameField.HasFocus() && Buttons("Play").Length == 0, "a new save asks for a name");
        Press(Key.Escape);
        Check(Buttons("Play").Length == 1 && !Directory.Exists(Path.Combine(Bridge.Home, "saves")), "Escape goes back without making it");
        NewSave(false);
        NameField.Text = "  ";
        PressButton("Create");
        Check(_office.Hud.DialogOpen, "it needs a name");
        NameField.Text = "Tower";
        PressButton("Create");
        Check(!_office.Hud.DialogOpen, "and opens at once");
        await Settled("the agents are there too");
        Check(_office.Plan.Balance == Plan.StartingMoney && _office.Crew.Count == 1 && _office.Crew["1"].Data.Tokens == 0, "it starts with the first money and one new robot");
        Check(_office.Plan.Items.Values.All(f => f.Type != "cactus") && _office.Plan.Items.Count == 9, "in a new small office");
        var plan = _office.Plan;
        plan.Remove(plan.Items.Values.First(f => f.Type == "table"));
        plan.Pay(-15_000);
        plan.Save();

        // ---- one in Monitor ----
        await Reopen();
        Check(Names(false) is ["First office", "Tower"] && List(false).GetSelectedItems() is [1] && Names(true).Length == 1, "it is listed in its own mode, and selected as the last one used");
        NewSave(true);
        NameField.Text = "Control room";
        Press(Key.Enter);
        await Settled("Enter makes one in Monitor");
        Check(_office.Plan.IsMonitor && _office.Plan.Balance == 0 && _office.Crew.Count == 3 && _office.Plan.Desks.Count() == 12, "with a robot for each agent, and a count from now on");

        // ---- back to each ----
        await Reopen();
        Check(Names(true) is ["First office", "Control room"] && Buttons("Monitor")[0].HasFocus(), "that is remembered as well");
        Choose(false, "Tower");
        await Settled("the second save of Play opens again");
        Check(_office.Plan.Balance == Plan.StartingMoney + 15_000 && _office.Plan.Items.Values.All(f => f.Type != "table"), "as it was left");
        await Reopen();
        Choose(false, "First office");
        await Settled("and so does the first");
        Check(_office.Plan.Balance == Plan.StartingMoney + 2_500_000 && _office.Plan.Items.Values.Any(f => f.Type == "cactus") && _office.Crew["1"].Data.Tokens == 2_500_000, "with all that was earned and built there");
    }
}
