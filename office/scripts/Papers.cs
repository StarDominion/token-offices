using System;
using Godot;

namespace AiOffice;

/// <summary>The paperwork of a robot: one sheet for every task it has finished.</summary>
public static partial class Catalog
{
    /// <summary>More than this many are not shown, or the pile would hide the screen.</summary>
    public const int MostPapers = 599;

    private static readonly Color[] Sheets = [new("fbfaf5"), new("e9e6dc")];
    private static readonly Color[] Folders = [new("e3c27a"), new("d9a95f"), new("ecd49a")];
    private static readonly Color[] Binders = [new("b5473f"), new("3f6fa8"), new("4f8f5b")];

    /// <summary>
    /// Builds a pile. Every ten sheets are put in a folder, and every ten folders in a binder. Returns what
    /// lies on top, if anything.
    /// </summary>
    public static MeshInstance3D? Pile(Node3D tray, int count)
    {
        count = Math.Min(count, MostPapers);
        var height = 0f;
        MeshInstance3D? top = null;
        void Put(int many, Vector3 size, Color[] colors)
        {
            for (var i = 0; i < many; i++)
            {
                top = Box(tray, size, new(0, height + size.Y / 2, 0), Paint(colors[i % colors.Length], 0.9f));
                // Nobody stacks paper perfectly.
                top.Rotation = new(0, 0.02f * (i * 5 % 7 - 3), 0);
                height += size.Y;
            }
        }
        Put(count / 100, new(0.16f, 0.02f, 0.23f), Binders);
        Put(count / 10 % 10, new(0.155f, 0.008f, 0.225f), Folders);
        Put(count % 10, new(0.145f, 0.0025f, 0.205f), Sheets);
        return top;
    }
}
