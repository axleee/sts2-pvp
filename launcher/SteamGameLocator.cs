using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Finds an installed Steam app across Steam libraries. Shared with the installer.
internal static class SteamGameLocator
{
    public const string AppId = "2868840";

    public static bool IsGameFolder(string directory)
    {
        return File.Exists(Path.Combine(directory, "SlayTheSpire2.exe"))
            && File.Exists(Path.Combine(directory, "SlayTheSpire2.pck"))
            && File.Exists(Path.Combine(directory, "release_info.json"))
            && File.Exists(Path.Combine(directory, "data_sts2_windows_x86_64", "sts2.dll"));
    }

    public static string Find(string appId, Func<string, bool> looksLikeGame)
    {
        foreach (string steamRoot in SteamRoots())
        {
            string librariesPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            var libraryPaths = new List<string> { steamRoot };
            if (File.Exists(librariesPath))
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(librariesPath), @"""path""\s+""([^""]+)"""))
                {
                    libraryPaths.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
                }
            }
            foreach (string library in libraryPaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string apps = Path.Combine(library, "steamapps");
                string manifest = Path.Combine(apps, "appmanifest_" + appId + ".acf");
                if (!File.Exists(manifest))
                {
                    continue;
                }
                var install = Regex.Match(File.ReadAllText(manifest), @"""installdir""\s+""([^""]+)""");
                if (!install.Success || Path.GetFileName(install.Groups[1].Value) != install.Groups[1].Value)
                {
                    continue;
                }
                string game = Path.Combine(apps, "common", install.Groups[1].Value);
                if (looksLikeGame(game))
                {
                    return Path.GetFullPath(game);
                }
            }
        }
        return null;
    }

    private static IEnumerable<string> SteamRoots()
    {
        using (var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
        {
            string userPath = steam == null ? null : steam.GetValue("SteamPath") as string;
            if (!String.IsNullOrWhiteSpace(userPath))
            {
                yield return userPath;
            }
        }

        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
        using (var steam = machine.OpenSubKey(@"Software\Valve\Steam"))
        {
            string installPath = steam == null ? null : steam.GetValue("InstallPath") as string;
            if (!String.IsNullOrWhiteSpace(installPath))
            {
                yield return installPath;
            }
        }

        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
    }
}
