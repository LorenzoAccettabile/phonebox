using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>File locations. The install folder is replaced on update; settings and logs are kept.</summary>
public static class AppPaths
{
    public const string AppName = "PhoneBox";

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify);
    private static string Xdg(string variable, string fallback) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } v ? v : Path.Combine(Home, fallback);

    /// <summary>%APPDATA%\PhoneBox — user settings (config.json).</summary>
    /// <summary>Windows: %APPDATA%\PhoneBox. Linux: ~/.config/PhoneBox. macOS: ~/Library/Application Support/PhoneBox.</summary>
    public static readonly string ConfigDir = Path.Combine(
        OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        : OperatingSystem.IsMacOS() ? Path.Combine(Home, "Library", "Application Support")
        : Xdg("XDG_CONFIG_HOME", ".config"), AppName);

    /// <summary>%LOCALAPPDATA%\PhoneBox — logs and the installed binaries.</summary>
    /// <summary>Windows: %LOCALAPPDATA%\PhoneBox. Linux: ~/.local/share/PhoneBox. macOS: same folder as the settings.</summary>
    public static readonly string LocalDir = Path.Combine(
        OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        : OperatingSystem.IsMacOS() ? Path.Combine(Home, "Library", "Application Support")
        : Xdg("XDG_DATA_HOME", Path.Combine(".local", "share")), AppName);

    public static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");
    public static readonly string LogPath = Path.Combine(LocalDir, "agent.log");

    /// <summary>Where install scripts put the agent; self-update only works for this copy.</summary>
    public static readonly string InstallDir = Path.Combine(LocalDir, "app");

    internal static bool TryWriteIgnoredUsb(string outputPath, string? configPath = null)
    {
        try
        {
            string[] ignored;
            try
            {
                var config = JsonSerializer.Deserialize<AgentConfig>(File.ReadAllText(configPath ?? ConfigPath), ConfigStore.ReadOpts)
                    ?? throw new JsonException();
                ignored = config.IgnoredDeviceSerials ?? [];
            }
            catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                ignored = [];
            }

            using var output = new StreamWriter(new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write));
            foreach (var serial in ignored.Select(s => s?.Trim()).OfType<string>()
                .Where(s => s.Length > 0 && !s.Any(char.IsWhiteSpace)).Distinct(StringComparer.Ordinal))
                output.WriteLine(serial);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>"windows", "linux" or "macos".</summary>
    public static string Os => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

    /// <summary>Release asset suffix for this machine: win-x64, win-arm64, linux-x64, linux-arm64, osx-arm64 or osx-x64.</summary>
    public static string Rid =>
        (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux") + "-" +
        (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64");

    public static readonly string StartupShortcut =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), AppName + ".lnk");

    public static string Version =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    /// <summary>Writes the default settings file on first run.</summary>
    public static void EnsureConfig() => EnsureConfig(ConfigPath);

    /// <summary>
    /// Writes the default settings to <paramref name="configPath"/> if it does not exist. On Linux the default shortcut keys
    /// whose program is not found are left out (see <see cref="LinuxDefaultShortcuts"/>); <paramref name="programExists"/>
    /// defaults to a lookup on PATH.
    /// </summary>
    internal static void EnsureConfig(string configPath, Func<string, bool>? programExists = null)
    {
        if (File.Exists(configPath)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        var name = OperatingSystem.IsMacOS() ? "config.default.macos.json" : OperatingSystem.IsLinux() ? "config.default.linux.json" : "config.default.json";
        using var src = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
        if (!OperatingSystem.IsLinux())
        {
            using var dst = CreatePrivate(configPath);
            src.CopyTo(dst);
            return;
        }
        // look for the programs before the file exists, so an interrupted lookup leaves no empty settings file behind
        var text = LinuxDefaultShortcuts.Filter(new StreamReader(src).ReadToEnd(),
            programExists ?? (program => ShortcutValues.Program(program) is not null),
            Environment.GetEnvironmentVariable("TERMINAL"));
        // create-if-absent: another start (the installer saving a port, say) may have written the file during the lookup,
        // and its settings win
        FileStream file;
        try { file = CreateNewPrivate(configPath); }
        catch (IOException) when (File.Exists(configPath)) { return; }
        using (file)
        using (var writer = new StreamWriter(file, new System.Text.UTF8Encoding(false)))
            writer.Write(text);
    }

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Tightens the settings file in use and its backup to owner only on macOS/Linux: older versions wrote them with the
    /// umask (often 0644), and they hold the Wi-Fi, webhook and Home Assistant keys. Also for a <c>--config</c> path.
    /// </summary>
    public static void RestrictConfig(string configPath)
    {
        RestrictToOwner(configPath);
        RestrictToOwner(configPath + ".bak");
    }

    /// <summary>
    /// Creates a file only its owner can read on macOS/Linux (0600), replacing any file at <paramref name="path"/>;
    /// Windows keeps the profile ACLs. On Unix an existing file is removed first and the new one is created exclusively,
    /// so the content never lands in a file with another owner or mode (a leftover or planted .tmp).
    /// </summary>
    public static FileStream CreatePrivate(string path)
    {
        if (OperatingSystem.IsWindows())
            return new FileStream(path, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None });
        File.Delete(path);
        return CreateNewPrivate(path);
    }

    /// <summary>Create an owner-only file without replacing an existing one, even in a shared config directory.</summary>
    internal static FileStream CreateNewPrivate(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            var owner = identity.User ?? throw new UnauthorizedAccessException();
            var acl = new FileSecurity();
            acl.SetOwner(owner);
            acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            acl.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
            return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadPermissions,
                FileShare.None, 4096, FileOptions.None, acl);
        }
        return new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, UnixCreateMode = OwnerOnly,
        });
    }

    /// <summary>Copies a file into a new owner-only file (see <see cref="CreatePrivate"/>), unlike File.Copy, which keeps the source's mode.</summary>
    public static void CopyPrivate(string source, string destination)
    {
        using var src = File.OpenRead(source);
        using var dst = CreatePrivate(destination);
        src.CopyTo(dst);
    }

    /// <summary><see cref="File.WriteAllText(string, string?)"/> into a file only its owner can read (see <see cref="CreatePrivate"/>).</summary>
    public static void WriteAllTextPrivate(string path, string text)
    {
        using var stream = CreatePrivate(path);
        using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
        writer.Write(text);
    }

    /// <summary>Sets an existing file to 0600 on macOS/Linux; no-op on Windows or when the file is missing.</summary>
    public static void RestrictToOwner(string path)
    {
        if (OperatingSystem.IsWindows() || !File.Exists(path)) return;
        try { if (File.GetUnixFileMode(path) != OwnerOnly) File.SetUnixFileMode(path, OwnerOnly); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static Stream? Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

    /// <summary>Neutral working directory for child processes, so they never lock the install folder.</summary>
    public static string NeutralCwd => Path.GetTempPath();
}
