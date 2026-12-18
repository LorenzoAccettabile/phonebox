using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// The first-run Linux settings file keeps only the default shortcut keys whose program is installed. Works on the text
/// of config.default.linux.json, so its // comments and layout stay as they are.
/// </summary>
internal static partial class LinuxDefaultShortcuts
{
    [GeneratedRegex("""^\s*"shortcuts"\s*:\s*\[""")]
    private static partial Regex ShortcutsStart();

    [GeneratedRegex("""^\s*\]""")]
    private static partial Regex ShortcutsEnd();

    [GeneratedRegex("""^\s*\{""")]
    private static partial Regex Entry();

    [GeneratedRegex("\"cmd\"\\s*:\\s*\"([^\"]*)\"")]
    private static partial Regex CmdValue();

    /// <summary>
    /// Returns <paramref name="text"/> with the shortcut lines removed whose program neither <paramref name="programExists"/>
    /// finds nor any of the run-time stand-ins (<see cref="Shortcuts.TerminalStandIns"/>, the same list the launcher falls
    /// back to). Kept without a check: a <c>builtin:</c> key, a key whose cmd is an http or https URL, and a line this
    /// function does not understand. Commas between the remaining entries are put right, so the last entry has none.
    /// Text without a "shortcuts" array is returned unchanged.
    /// </summary>
    internal static string Filter(string text, Func<string, bool> programExists, string? terminalEnv = null)
    {
        var lines = text.Split('\n');
        var start = Array.FindIndex(lines, l => ShortcutsStart().IsMatch(l));
        if (start < 0 || lines[start].Contains(']')) return text;
        var end = Array.FindIndex(lines, start + 1, l => ShortcutsEnd().IsMatch(l));
        if (end < 0) return text;

        var output = new List<string>(lines[..(start + 1)]);
        var entries = new List<int>(); // positions in output of the kept entry lines
        for (var i = start + 1; i < end; i++)
        {
            var line = lines[i];
            if (!Entry().IsMatch(line))
            {
                output.Add(line);
                continue;
            }

            var cmd = CmdValue().Match(line);
            if (!cmd.Success)
            {
                entries.Add(output.Count);
                output.Add(line);
                continue;
            }

            if (!Keep(cmd.Groups[1].Value, programExists, terminalEnv)) continue;

            entries.Add(output.Count);
            output.Add(line);
        }

        for (var k = 0; k < entries.Count; k++)
            output[entries[k]] = WithComma(output[entries[k]], k < entries.Count - 1);
        output.AddRange(lines[end..]);
        return string.Join('\n', output);
    }

    private static bool Keep(string command, Func<string, bool> programExists, string? terminalEnv) =>
        command.StartsWith("builtin:", StringComparison.Ordinal)
        || command.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || command.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || command == "xdg-open" // opens whatever the desktop uses, so the Files key always stays
        || programExists(command)
        || Shortcuts.TerminalStandIns(command, terminalEnv).Any(programExists);

    /// <summary>Puts or takes away the comma that follows an entry's closing brace, keeping anything after it.</summary>
    private static string WithComma(string line, bool comma)
    {
        var close = line.LastIndexOf('}');
        if (close < 0) return line;
        var head = line[..(close + 1)];
        var tail = line[(close + 1)..];
        if (tail.TrimStart().StartsWith(',')) tail = tail[(tail.IndexOf(',') + 1)..];
        return head + (comma ? "," : "") + tail;
    }
}
