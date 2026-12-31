using System;
using System.Globalization;

namespace AiOffice;

/// <summary>The currency of the office is the tokens that Claude Code and Codex write.</summary>
public static class Money
{
    /// <summary>An amount in three digits or so: 950, 12.4k, 300k, 1.25M.</summary>
    public static string Text(long tokens)
    {
        var size = Math.Abs((double)tokens);
        var (divisor, unit) = size < 1000 ? (1, "") : size < 999_500 ? (1e3, "k") : size < 999_500_000 ? (1e6, "M") : (1e9, "B");
        var n = tokens / divisor;
        return n.ToString(unit == "" ? "0" : Math.Abs(n) < 9.995 ? "0.##" : Math.Abs(n) < 99.95 ? "0.#" : "0", CultureInfo.InvariantCulture) + unit;
    }
}
