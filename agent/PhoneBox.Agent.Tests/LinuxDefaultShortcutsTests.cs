using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>The first-run Linux settings keep only the default shortcut keys whose program is installed (#1898).</summary>
public class LinuxDefaultShortcutsTests
{
    // The same shape as config.default.linux.json: comments, one shortcut per line, the last line without a comma.
    private const string Defaults = """
        {
          // PhoneBox settings. Easiest to edit at http://127.0.0.1:8765.
          "deviceSerial": null,
          // Shortcut keys. The phone only sends the "id"; commands live in this file only.
          "shortcuts": [
            { "id": "terminal", "label": "Terminal", "icon": "T", "color": "#4b5563", "cmd": "x-terminal-emulator" },
            { "id": "files", "label": "Files", "icon": "F", "color": "#e5b84b", "cmd": "xdg-open", "args": "~" },
            { "id": "vscode", "label": "VS Code", "icon": "V", "color": "#2f80ed", "cmd": "code" },
            { "id": "browser", "label": "Browser", "icon": "B", "color": "#0ea5e9", "cmd": "https://github.com" },
            { "id": "spotify", "label": "Spotify", "icon": "S", "color": "#1db954", "cmd": "spotify" },
            { "id": "calc", "label": "Calculator", "icon": "C", "color": "#64748b", "cmd": "gnome-calculator" },
            { "id": "settings", "label": "Settings", "icon": "G", "color": "#94a3b8", "cmd": "gnome-control-center" },
            { "id": "monitor", "label": "System Monitor", "icon": "M", "color": "#22c55e", "cmd": "gnome-system-monitor" },
            { "id": "mute", "label": "Mute", "icon": "U", "color": "#f59e0b", "cmd": "builtin:mute" },
            { "id": "monitoroff", "label": "Screen Off", "icon": "O", "color": "#6366f1", "cmd": "builtin:monitor-off" },
            { "id": "lock", "label": "Lock", "icon": "L", "color": "#ef4444", "cmd": "builtin:lock" }
          ]
        }
        """;

    private static Func<string, bool> Installed(params string[] programs) => program => programs.Contains(program);

    private static AgentConfig Read(string json) => JsonSerializer.Deserialize<AgentConfig>(json, ConfigStore.ReadOpts)!;

    private static List<(string Id, string Cmd)> Keys(string json) =>
        Read(json).Shortcuts.Select(s => (s.Id, s.Cmd)).ToList();

    [Fact]
    public void A_missing_program_drops_its_key_and_an_installed_one_stays()
    {
        var keys = Keys(LinuxDefaultShortcuts.Filter(Defaults, Installed("code", "gnome-calculator")));

        Assert.Contains(("vscode", "code"), keys);
        Assert.Contains(("calc", "gnome-calculator"), keys);
        Assert.DoesNotContain(keys, k => k.Id == "spotify");
        Assert.DoesNotContain(keys, k => k.Id == "settings");
        Assert.DoesNotContain(keys, k => k.Id == "monitor");
    }

    [Fact]
    public void Builtin_and_URL_keys_stay_even_with_nothing_installed()
    {
        var keys = Keys(LinuxDefaultShortcuts.Filter(Defaults, _ => false));

        Assert.Equal(new[] { "files", "browser", "mute", "monitoroff", "lock" }, keys.Select(k => k.Id).ToArray());
    }

    [Fact]
    public void Files_key_stays_when_xdg_open_exists()
    {
        var keys = Keys(LinuxDefaultShortcuts.Filter(Defaults, Installed("xdg-open")));

        Assert.Contains(("files", "xdg-open"), keys);
    }

    [Fact]
    public void Terminal_is_kept_when_any_run_time_stand_in_is_installed_and_keeps_its_command()
    {
        var keys = Keys(LinuxDefaultShortcuts.Filter(Defaults, Installed("kitty")));

        Assert.Contains(("terminal", "x-terminal-emulator"), keys);
    }

    [Fact]
    public void Terminal_is_dropped_when_no_terminal_is_installed()
    {
        var keys = Keys(LinuxDefaultShortcuts.Filter(Defaults, Installed("code")));

        Assert.DoesNotContain(keys, k => k.Id == "terminal");
    }

    [Fact]
    public void Terminal_env_counts_as_a_stand_in()
    {
        var keys = Keys(LinuxDefaultShortcuts.Filter(Defaults, Installed("my-term"), "my-term"));

        Assert.Contains(keys, k => k.Id == "terminal");
    }

    [Fact]
    public void Gnome_defaults_are_kept_through_their_run_time_stand_ins()
    {
        var keys = Keys(LinuxDefaultShortcuts.Filter(Defaults, Installed("kcalc", "systemsettings", "plasma-systemmonitor")));

        Assert.Contains(("calc", "gnome-calculator"), keys);
        Assert.Contains(("settings", "gnome-control-center"), keys);
        Assert.Contains(("monitor", "gnome-system-monitor"), keys);
    }

    [Fact]
    public void Last_key_removed_leaves_the_array_valid()
    {
        const string lastMissing = """
            {
              "shortcuts": [
                { "id": "mute", "label": "Mute", "cmd": "builtin:mute" },
                { "id": "calc", "label": "Calculator", "cmd": "gnome-calculator" }
              ]
            }
            """;

        var config = Read(LinuxDefaultShortcuts.Filter(lastMissing, _ => false));

        Assert.Equal(new[] { "mute" }, config.Shortcuts.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void Text_without_a_shortcuts_array_is_unchanged()
    {
        const string text = "{ \"port\": 8765 }\n";

        Assert.Equal(text, LinuxDefaultShortcuts.Filter(text, _ => false));
    }

    [Fact]
    public void Existing_config_is_not_touched()
    {
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.json");
        Directory.CreateDirectory(dir);
        try
        {
            const string saved = "{ \"shortcuts\": [ { \"id\": \"mine\", \"cmd\": \"my-app\" } ] }";
            File.WriteAllText(path, saved);

            AppPaths.EnsureConfig(path, _ => false);

            Assert.Equal(saved, File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_failed_lookup_leaves_no_settings_file_behind()
    {
        if (!OperatingSystem.IsLinux()) return;
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.json");
        try
        {
            Assert.Throws<InvalidOperationException>(() => AppPaths.EnsureConfig(path, _ => throw new InvalidOperationException("interrupted")));

            Assert.False(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_file_written_during_the_lookup_is_kept()
    {
        if (!OperatingSystem.IsLinux()) return;
        var dir = Path.Combine(Path.GetTempPath(), "phonebox-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.json");
        const string saved = "{ \"shortcuts\": [ { \"id\": \"mine\", \"cmd\": \"my-app\" } ] }";
        try
        {
            AppPaths.EnsureConfig(path, _ =>
            {
                Directory.CreateDirectory(dir);
                if (!File.Exists(path)) File.WriteAllText(path, saved); // another start finishes first
                return false;
            });

            Assert.Equal(saved, File.ReadAllText(path));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
