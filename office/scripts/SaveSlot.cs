using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AiOffice;

/// <summary>
/// One office that the user can go back to, in Play or in Monitor. The first of each mode has no id, and is where
/// everything was before there could be several. The others have a folder each, with a file that says what they are.
/// </summary>
public sealed record SaveSlot(string Id, string Name, bool IsMonitor)
{
    private sealed record About(string Name, string Mode);

    private static string Others => Path.Combine(Bridge.Home, "saves");

    public string Mode => IsMonitor ? "monitor" : "play";
    public string Folder => Id != "" ? Path.Combine(Others, Id) : IsMonitor ? Path.Combine(Bridge.Home, "monitor") : Bridge.Home;

    /// <summary>When something in it was last changed, in Unix time, or null for an office that was not used yet.</summary>
    public double? Changed
    {
        get
        {
            var file = Path.Combine(Folder, "layout.json");
            return File.Exists(file) ? new DateTimeOffset(File.GetLastWriteTimeUtc(file)).ToUnixTimeSeconds() : null;
        }
    }

    /// <summary>The first save of each mode, and then the others by name.</summary>
    public static List<SaveSlot> All()
    {
        List<SaveSlot> all = [new("", "First office", true), new("", "First office", false)];
        if (!Directory.Exists(Others)) return all;
        List<SaveSlot> more = new();
        foreach (var folder in Directory.GetDirectories(Others))
        {
            try
            {
                if (JsonSerializer.Deserialize<About>(File.ReadAllText(Path.Combine(folder, "save.json")), Bridge.Json) is { Name: { } name, Mode: "play" or "monitor" } about)
                    more.Add(new(Path.GetFileName(folder), name, about.Mode == "monitor"));
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { } // not one of ours
        }
        return [.. all, .. more.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Makes room for a new office. The bridge adds how many tokens there were by then, which do not count for it.</summary>
    public static SaveSlot Create(string name, bool isMonitor)
    {
        var save = new SaveSlot(Guid.NewGuid().ToString("N")[..12], name, isMonitor);
        Directory.CreateDirectory(save.Folder);
        File.WriteAllText(Path.Combine(save.Folder, "save.json"), JsonSerializer.Serialize(new About(name, save.Mode), Bridge.Json));
        return save;
    }
}
