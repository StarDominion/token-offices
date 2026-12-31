using System.Collections.Generic;
using System.Text.Json;

namespace AiOffice;

/// <summary>The programs that agents run in, by the names that the bridge has for them.</summary>
public static class Harness
{
    public static readonly string[] All = ["claude", "codex"];
    public static string Name(string id) => id == "codex" ? "Codex" : "Claude Code";
}

/// <summary>What the bridge says about one agent.</summary>
public sealed class AgentData
{
    public string Id { get; set; } = "";
    /// <summary>"managed" runs in the office, "watched" runs elsewhere, "sub" is a subagent of either.</summary>
    public string Kind { get; set; } = "";
    /// <summary>What it runs in, see <see cref="AiOffice.Harness"/>.</summary>
    public string Harness { get; set; } = "claude";
    public string Parent { get; set; } = "";
    public string Cwd { get; set; } = "";
    public string Project { get; set; } = "";
    public string Title { get; set; } = "";
    public string Type { get; set; } = "";
    /// <summary>The id of the robot that works on it.</summary>
    public string Robot { get; set; } = "";
    public string State { get; set; } = "";
    public string Activity { get; set; } = "";
    public string Session { get; set; } = "";

    /// <summary>Waits for an answer or a permission, rather than having stopped on an error.</summary>
    public bool Asks => State == "attention" && !Activity.StartsWith("Stopped");
    public bool Works => State == "working";
    public bool Thinks => State == "working" && Activity == "Thinking";
    public bool IsManaged => Kind == "managed";
    public bool IsWatched => Kind == "watched";
    public bool IsSub => Kind == "sub";
}

/// <summary>What the bridge says about one robot, and what it has done so far.</summary>
public sealed class RobotData
{
    public string Id { get; set; } = "";
    /// <summary>In Monitor, the one agent that it is there for. What it has done is then what that agent did, and it has no rank.</summary>
    public string Agent { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>What it cost. The first one came with the office.</summary>
    public long Paid { get; set; }
    /// <summary>Sessions and subagents.</summary>
    public int Started { get; set; }
    public int Ended { get; set; }
    public long Commands { get; set; }
    public long Lines { get; set; }
    public long Tokens { get; set; }
    /// <summary>Goes up by one after the last level, when levels begin again.</summary>
    public int Prestige { get; set; }
    public int Level { get; set; }
    /// <summary>Gained on this level, and needed for the next.</summary>
    public long Experience { get; set; }
    public long Needed { get; set; }
    /// <summary>How many tasks it is doing at the same time, and the part of the tokens that is left for it.</summary>
    public int Running { get; set; }
    public double Share { get; set; }
    /// <summary>Hired, and not at its desk yet. It gets work once it is.</summary>
    public bool Arriving { get; set; }

    /// <summary>What it has to show for its work, in a few words.</summary>
    public string Rank => Agent != "" ? $"{Money.Text(Tokens)} tokens" : Prestige > 0 ? $"Prestige {Prestige}, level {Level}" : $"Level {Level}";
    public string Load => Running switch { 0 when Arriving => "On its way", 0 => "Free", 1 => "1 task", _ => $"{Running} tasks at once, keeps {Share * 100:0}%" };
}

public sealed class ProjectData
{
    public string Cwd { get; set; } = "";
    public string Name { get; set; } = "";
    public double Time { get; set; }
    public List<SessionData> Sessions { get; set; } = new();
}

public sealed class SessionData
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public double Time { get; set; }
    public string Harness { get; set; } = "claude";
}

/// <summary>Neighbouring characters with the same look. Width is the number of cells each one takes.</summary>
public readonly record struct Run(int X, string Text, int Foreground, int Background, int Flags, int Width);

/// <summary>The rows of a console that changed.</summary>
public sealed class Frame
{
    public int Cols, Rows, Back, CursorX, CursorY;
    public bool Full;
    public Dictionary<int, Run[]> Lines = new();

    public static Frame Parse(JsonElement m)
    {
        var frame = new Frame
        {
            Cols = m.GetProperty("cols").GetInt32(),
            Rows = m.GetProperty("rows").GetInt32(),
            Back = m.GetProperty("back").GetInt32(),
            CursorX = m.GetProperty("cursor")[0].GetInt32(),
            CursorY = m.GetProperty("cursor")[1].GetInt32(),
            Full = m.GetProperty("full").GetBoolean(),
        };
        foreach (var line in m.GetProperty("lines").EnumerateObject())
        {
            var runs = new Run[line.Value.GetArrayLength()];
            var i = 0;
            foreach (var r in line.Value.EnumerateArray())
                runs[i++] = new Run(r[0].GetInt32(), r[1].GetString() ?? "", r[2].GetInt32(), r[3].GetInt32(), r[4].GetInt32(), r[5].GetInt32());
            frame.Lines[int.Parse(line.Name)] = runs;
        }
        return frame;
    }

    /// <summary>Lays a newer frame over this one.</summary>
    public void Merge(Frame newer)
    {
        (Cols, Rows, Back, CursorX, CursorY) = (newer.Cols, newer.Rows, newer.Back, newer.CursorX, newer.CursorY);
        foreach (var (y, runs) in newer.Lines) Lines[y] = runs;
    }
}
