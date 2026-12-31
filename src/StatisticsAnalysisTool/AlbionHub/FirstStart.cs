using Microsoft.Win32;
using Serilog;
using StatisticsAnalysisTool.Enumerations;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// What the first-start guide begins with, so that a player of the Asia server only has to go on: Chinese on a Chinese
/// Windows, the Asia server, the game's folder. The folder is looked for where Steam and the game's own installer put it;
/// the running game is not touched.
/// </summary>
internal static class FirstStart
{
    public const ServerLocation Server = ServerLocation.Asia;

    private static readonly string[] Folders =
    [
        @"Program Files (x86)\AlbionOnline", @"Program Files\AlbionOnline", "AlbionOnline", "Albion Online", @"Games\AlbionOnline", @"Games\Albion Online", @"Game\AlbionOnline"
    ];

    /// <summary>zh-CN or zh-TW for a Chinese Windows, else "" (the guide keeps English).</summary>
    public static string Language(string windows)
    {
        if (string.IsNullOrEmpty(windows) || !windows.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return Regex.IsMatch(windows, "Hant|TW|HK|MO", RegexOptions.IgnoreCase) ? "zh-TW" : "zh-CN";
    }

    /// <summary>The first place that holds the game's files, or "".</summary>
    public static string GameFolder(Func<string, bool> isGameFolder)
    {
        try
        {
            return Places().FirstOrDefault(isGameFolder) ?? string.Empty;
        }
        catch (Exception e)
        {
            Log.Warning(e, "AlbionHub could not look for the game's folder");
            return string.Empty;
        }
    }

    private static IEnumerable<string> Places()
    {
        var steam = Value(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath") ?? Value(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        if (!string.IsNullOrEmpty(steam))
        {
            foreach (var library in SteamLibraries(ReadText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"))).Prepend(steam))
            {
                yield return Path.GetFullPath(Path.Combine(library, "steamapps", "common", "Albion Online"));
            }
        }

        foreach (var installed in Installed(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")
                     .Concat(Installed(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                     .Concat(Installed(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")))
        {
            yield return installed;
        }

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            foreach (var folder in Folders)
            {
                yield return Path.Combine(drive.RootDirectory.FullName, folder);
            }
        }
    }

    /// <summary>The folders in Steam's libraryfolders.vdf.</summary>
    internal static IReadOnlyList<string> SteamLibraries(string vdf) =>
        Regex.Matches(vdf ?? string.Empty, @"""path""\s+""((?:[^""\\]|\\.)*)""").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).ToArray();

    private static IEnumerable<string> Installed(RegistryKey root, string path)
    {
        using var all = root.OpenSubKey(path);
        foreach (var name in all?.GetSubKeyNames() ?? [])
        {
            using var one = all.OpenSubKey(name);
            if (one?.GetValue("DisplayName") is string shown && shown.Contains("Albion", StringComparison.OrdinalIgnoreCase) && one.GetValue("InstallLocation") is string { Length: > 0 } folder)
            {
                yield return folder.Trim('"');
            }
        }
    }

    private static string Value(RegistryKey root, string path, string name)
    {
        using var key = root.OpenSubKey(path);
        return key?.GetValue(name) as string;
    }

    private static string ReadText(string file) => File.Exists(file) ? File.ReadAllText(file) : string.Empty;
}
