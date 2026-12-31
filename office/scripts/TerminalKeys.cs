using System.Collections.Generic;
using Godot;

namespace AiOffice;

/// <summary>Translates key presses into the byte sequences a terminal sends.</summary>
public static class TerminalKeys
{
    private const string Esc = "\u001b";

    private static readonly Dictionary<Key, string> Plain = new()
    {
        [Key.Up] = "A", [Key.Down] = "B", [Key.Right] = "C", [Key.Left] = "D", [Key.End] = "F", [Key.Home] = "H",
    };
    private static readonly Dictionary<Key, int> Tilde = new()
    {
        [Key.Insert] = 2, [Key.Delete] = 3, [Key.Pageup] = 5, [Key.Pagedown] = 6, [Key.F5] = 15, [Key.F6] = 17,
        [Key.F7] = 18, [Key.F8] = 19, [Key.F9] = 20, [Key.F10] = 21, [Key.F11] = 23, [Key.F12] = 24,
    };
    private static readonly Dictionary<Key, string> Function = new()
    {
        [Key.F1] = "P", [Key.F2] = "Q", [Key.F3] = "R", [Key.F4] = "S",
    };

    public static string Sequence(InputEventKey e)
    {
        var ctrl = e.CtrlPressed || e.MetaPressed;
        var mods = 1 + (e.ShiftPressed ? 1 : 0) + (e.AltPressed ? 2 : 0) + (ctrl ? 4 : 0);
        switch (e.Keycode)
        {
            // Escape + return is how Claude Code and Codex recognise "new line, do not send yet".
            case Key.Enter or Key.KpEnter: return mods > 1 ? Esc + "\r" : "\r";
            case Key.Backspace: return ctrl ? "\u0017" : e.AltPressed ? Esc + "\u007f" : "\u007f";
            case Key.Tab: return e.ShiftPressed ? Esc + "[Z" : "\t";
            case Key.Backtab: return Esc + "[Z";
            case Key.Escape: return Esc;
        }
        if (Plain.TryGetValue(e.Keycode, out var letter)) return mods == 1 ? $"{Esc}[{letter}" : $"{Esc}[1;{mods}{letter}";
        if (Tilde.TryGetValue(e.Keycode, out var number)) return mods == 1 ? $"{Esc}[{number}~" : $"{Esc}[{number};{mods}~";
        if (Function.TryGetValue(e.Keycode, out letter)) return mods == 1 ? $"{Esc}O{letter}" : $"{Esc}[1;{mods}{letter}";

        var typed = e.Unicode > 31 ? char.ConvertFromUtf32((int)e.Unicode) : "";
        // AltGr arrives as Ctrl+Alt together with the character it types.
        if (typed != "" && ctrl == e.AltPressed) return typed;
        if (ctrl)
        {
            return e.Keycode switch
            {
                >= Key.A and <= Key.Z => ((char)(e.Keycode - Key.A + 1)).ToString(),
                Key.Bracketleft => Esc,
                Key.Backslash => "\u001c",
                Key.Bracketright => "\u001d",
                Key.Minus or Key.Slash => "\u001f",
                _ => "",
            };
        }
        return typed == "" ? "" : (e.AltPressed ? Esc : "") + typed;
    }
}
