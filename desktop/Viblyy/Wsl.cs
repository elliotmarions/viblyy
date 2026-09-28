using Microsoft.Win32;

namespace Viblyy;

/// <summary>
/// Claude Code in WSL: the Linux inside Windows. Run there, Claude Code reads the Linux
/// home's <c>~/.claude/settings.json</c>, not the Windows one that "Connect" writes, so it
/// called nothing and Viblyy heard nothing of it. Found in the launch review, 2026-09-27.
///
/// A program started from WSL can start a Windows exe (WSL's interop), and that exe runs as
/// the Windows user, so <c>viblyy signal</c> reaches the same pipe as from any Windows
/// terminal. What is needed is the hooks in each distribution's settings, calling Viblyy by
/// its path as Linux sees it, and a translation back for the one path the app reads: the
/// transcript, for "As it arrives".
///
/// Claude Code over SSH or in a container runs on another machine as far as the pipe is
/// concerned, and stays out of reach.
/// </summary>
public static class Wsl
{
    /// <summary>Where WSL keeps its distributions, one subkey each, for the current user.</summary>
    private const string LxssKey = @"Software\Microsoft\Windows\CurrentVersion\Lxss";

    /// <summary>
    /// The installed distributions, by name, from the registry: reading it starts nothing,
    /// where <c>wsl.exe --list</c> or a look at the files would boot the Linux behind it.
    /// </summary>
    public static IReadOnlyList<string> Distros()
    {
        try
        {
            using var lxss = Registry.CurrentUser.OpenSubKey(LxssKey);
            if (lxss is null) return [];
            var names = new List<string>();
            foreach (var id in lxss.GetSubKeyNames())
            {
                using var distro = lxss.OpenSubKey(id);
                if (distro?.GetValue("DistributionName") is string name && IsForPeople(name)) names.Add(name);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    /// <summary>
    /// Docker Desktop and Rancher Desktop install distributions of their own to run their
    /// engines. Nobody runs Claude Code in them, and they are not theirs to be written into.
    /// </summary>
    public static bool IsForPeople(string name) =>
        !name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase) &&
        !name.StartsWith("rancher-desktop", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The distribution's files, from Windows. <c>\\wsl$</c> works on every WSL; the newer
    /// <c>\\wsl.localhost</c> is the same place. Opening it starts the distribution.
    /// </summary>
    public static string Root(string distro) => $@"\\wsl$\{distro}";

    /// <summary>
    /// Where Claude Code's settings are in the distribution: the home of its default user,
    /// the one a terminal opens as. Null when that user cannot be told. Reads files inside
    /// the distribution, so it starts it: only for a Connect, never for a look.
    /// </summary>
    public static string? SettingsPath(string distro) =>
        Home(distro) is { } home ? ToWindows(home + "/.claude/settings.json", distro) : null;

    /// <summary>
    /// Where Codex's hooks go in the distribution, <c>~/.codex/hooks.json</c>, or null when
    /// Codex has no folder there: a distribution without Codex gets no file of its own.
    /// Starts the distribution, as <see cref="SettingsPath"/> does.
    /// </summary>
    public static string? CodexHooksPath(string distro)
    {
        if (Home(distro) is not { } home) return null;
        var folder = ToWindows(home + "/.codex", distro);
        try { return Directory.Exists(folder) ? Path.Combine(folder, "hooks.json") : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The default user's home, as Linux writes it, or null when it cannot be told.</summary>
    private static string? Home(string distro)
    {
        var root = Root(distro);
        var passwd = ReadOrNull(Path.Combine(root, "etc", "passwd"));
        if (passwd is null) return null;
        // No DefaultUid in the registry is root, as for WSL itself.
        return HomeOf(passwd, DefaultUser(ReadOrNull(Path.Combine(root, "etc", "wsl.conf"))), DefaultUid(distro) ?? 0);
    }

    /// <summary>Where Windows' drives are mounted: <c>/mnt/</c> unless wsl.conf moves them.</summary>
    public static string MountRoot(string distro) => MountRootIn(ReadOrNull(Path.Combine(Root(distro), "etc", "wsl.conf")));

    /// <summary>
    /// The home of the default user, from <c>/etc/passwd</c>: by the name wsl.conf gives when
    /// it gives one, which newer distributions use, and otherwise by the uid the registry
    /// keeps. Root has a home too, and it counts.
    /// </summary>
    public static string? HomeOf(string passwd, string? user, int? uid)
    {
        foreach (var line in passwd.Split('\n'))
        {
            // name:password:uid:gid:gecos:home:shell
            var fields = line.TrimEnd('\r').Split(':');
            if (fields.Length < 7 || fields[5].Length == 0) continue;
            if (user is not null ? fields[0] == user : int.TryParse(fields[2], out var u) && u == uid) return fields[5];
        }
        return null;
    }

    /// <summary><c>[user] default = name</c> in wsl.conf, or null.</summary>
    public static string? DefaultUser(string? wslConf) => Setting(wslConf, "user", "default");

    /// <summary><c>[automount] root = /path/</c> in wsl.conf, always ending in a slash; <c>/mnt/</c> by default.</summary>
    public static string MountRootIn(string? wslConf)
    {
        var root = Setting(wslConf, "automount", "root");
        if (string.IsNullOrWhiteSpace(root)) return "/mnt/";
        return root.EndsWith('/') ? root : root + "/";
    }

    /// <summary>
    /// A Windows path as WSL sees it: <c>C:\Users\a\x.exe</c> is <c>/mnt/c/Users/a/x.exe</c>,
    /// the drive in lower case under the mount root.
    /// </summary>
    public static string ToLinux(string windowsPath, string mountRoot = "/mnt/")
    {
        if (windowsPath.Length < 3 || windowsPath[1] != ':' || !char.IsAsciiLetter(windowsPath[0])) return windowsPath.Replace('\\', '/');
        return mountRoot + char.ToLowerInvariant(windowsPath[0]) + windowsPath[2..].Replace('\\', '/');
    }

    /// <summary>
    /// A path from inside the distribution as Windows reaches it: under <c>\\wsl$</c>. A
    /// path on a Windows drive is left as it is; the transcript, the one path read, is in the
    /// Linux home and never there.
    /// </summary>
    public static string ToWindows(string linuxPath, string distro) =>
        linuxPath.StartsWith('/') ? Root(distro) + linuxPath.Replace('/', '\\') : linuxPath;

    private static string? Setting(string? ini, string section, string name)
    {
        if (ini is null) return null;
        var inSection = false;
        foreach (var raw in ini.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (line[0] == '[')
            {
                inSection = line.TrimEnd(']').TrimStart('[').Trim().Equals(section, StringComparison.OrdinalIgnoreCase);
                continue;
            }
            var eq = line.IndexOf('=');
            if (!inSection || eq < 0 || !line[..eq].Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            var value = line[(eq + 1)..].Trim().Trim('"');
            return value.Length == 0 ? null : value;
        }
        return null;
    }

    private static int? DefaultUid(string distro)
    {
        try
        {
            using var lxss = Registry.CurrentUser.OpenSubKey(LxssKey);
            if (lxss is null) return null;
            foreach (var id in lxss.GetSubKeyNames())
            {
                using var key = lxss.OpenSubKey(id);
                if (key?.GetValue("DistributionName") as string == distro) return key.GetValue("DefaultUid") is int uid ? uid : null;
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return null;
    }

    private static string? ReadOrNull(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
