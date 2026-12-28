using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: System.Reflection.AssemblyTitle("Slay the Spire 2 PvP")]
[assembly: System.Reflection.AssemblyProduct("Slay the Spire 2 PvP")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

// Runs the PvP mod against the installed Steam game without changing what a Steam launch does.
// The game loads mods only from the "mods" folder next to the running exe, so the launcher builds a
// separate game folder whose files are hardlinks of Steam's (a copy when linking is impossible) and
// stages the mod there. Steam's own folder never gets a mods folder.
//
// Layouts:
//   installed  <Steam game>\StsPvp\{StsPvp.exe, mod\StsPvpTest.dll|json, runtime\...}
//   dev        <repo>\launcher\PvP Test.exe, mod from <repo>\Mod, runtime in launcher\.runtime
internal static class Launcher
{
    private const string GameExecutable = "SlayTheSpire2.exe";
    private const string DataDirectory = "data_sts2_windows_x86_64";
    private const string ReleaseInfo = "release_info.json";
    private const string SteamAppId = "2868840";
    private const ulong SteamId64Base = 76561197960265728UL;
    private const string ModId = "StsPvpTest";
    private static readonly string LauncherDirectory = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly HashSet<string> GameFileExtensions = new HashSet<string>(
        new[] { ".exe", ".dll", ".pck" }, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> LauncherOwnedArguments = new HashSet<string>(
        new[] { "", "force-steam", "headless", "log-file", "path", "main-pack", "user-data-dir", "editor", "e", "nomods" },
        StringComparer.OrdinalIgnoreCase);
    private static readonly string[] LauncherOptions = { "--prepare-only", "--headless", "--offline" };

    private static string runtimeDirectory;
    private static string launcherLog;
    // "--instance N" (N >= 2): a second copy for local online tests with its own profile,
    // logs and session lock. Empty for the normal session.
    private static string instanceSuffix = "";

    [STAThread]
    private static int Main(string[] args)
    {
        int separator = Array.IndexOf(args, "--");
        string[] launcherArgs = separator < 0 ? args : args.Take(separator).ToArray();
        int instanceAt = Array.IndexOf(launcherArgs, "--instance");
        if (instanceAt >= 0)
        {
            int instance;
            if (instanceAt + 1 >= launcherArgs.Length || !int.TryParse(launcherArgs[instanceAt + 1], out instance) || instance < 2)
            {
                ShowError("--instance needs a number of 2 or more.", true);
                return 1;
            }
            instanceSuffix = "-" + instance;
            launcherArgs = launcherArgs.Where((arg, index) => index != instanceAt && index != instanceAt + 1).ToArray();
        }
        bool prepareOnly = launcherArgs.Contains("--prepare-only");
        bool headless = launcherArgs.Contains("--headless");
        bool offline = launcherArgs.Contains("--offline") || headless || prepareOnly;
        bool unattended = prepareOnly || headless;
        string mutexName = @"Local\StsPvpLauncher-" + Fingerprint(
            Encoding.UTF8.GetBytes(Path.GetFullPath(LauncherDirectory).ToUpperInvariant() + instanceSuffix));
        using (var mutex = new Mutex(false, mutexName))
        {
            bool ownsMutex = false;
            try
            {
                try
                {
                    ownsMutex = mutex.WaitOne(0);
                }
                catch (AbandonedMutexException)
                {
                    ownsMutex = true;
                }
                if (!ownsMutex)
                {
                    ShowError("The PvP launcher already has an active game session.", unattended);
                    return 1;
                }

                Layout layout = Layout.Detect();
                runtimeDirectory = layout.Runtime;
                launcherLog = Path.Combine(runtimeDirectory, "launcher" + instanceSuffix + ".log");
                Directory.CreateDirectory(runtimeDirectory);
                File.WriteAllText(launcherLog, "PvP launcher " + layout.Name + " layout" + Environment.NewLine);
                string[] gameArgs = ParseGameArgs(args, launcherArgs, separator);
                string source = layout.Game ?? LocateSteamGame();
                string staging = PrepareGame(source, layout, prepareOnly);
                if (prepareOnly)
                {
                    Log("Prepared " + staging);
                    return 0;
                }

                RequireSupportedGame(source, layout);
                return Play(staging, gameArgs, headless, offline);
            }
            catch (Exception ex)
            {
                if (ownsMutex)
                {
                    TryLog(ex.ToString());
                }
                ShowError(ex.Message, unattended);
                return 1;
            }
            finally
            {
                if (ownsMutex)
                {
                    mutex.ReleaseMutex();
                }
            }
        }
    }

    private sealed class Layout
    {
        public string Name;
        public string ModManifest;
        public string ModAssembly;
        public string Runtime;
        public string Game;

        public static Layout Detect()
        {
            string installedMod = Path.Combine(LauncherDirectory, "mod");
            if (File.Exists(Path.Combine(installedMod, ModId + ".dll")))
            {
                string parent = Path.GetFullPath(Path.Combine(LauncherDirectory, ".."));
                return new Layout
                {
                    Name = "installed",
                    ModManifest = Path.Combine(installedMod, ModId + ".json"),
                    ModAssembly = Path.Combine(installedMod, ModId + ".dll"),
                    Runtime = Path.Combine(LauncherDirectory, "runtime"),
                    Game = LooksLikeGame(parent) ? parent : null,
                };
            }
            string modRoot = Path.GetFullPath(Path.Combine(LauncherDirectory, "..", "Mod"));
            return new Layout
            {
                Name = "dev",
                ModManifest = Path.Combine(modRoot, ModId + ".json"),
                ModAssembly = Path.Combine(modRoot, "bin", "Release", "net9.0", ModId + ".dll"),
                Runtime = Path.Combine(LauncherDirectory, ".runtime"),
            };
        }
    }

    private static string[] ParseGameArgs(string[] args, string[] launcherArgs, int separator)
    {
        string invalid = launcherArgs.FirstOrDefault(arg => !LauncherOptions.Contains(arg));
        // (--instance was taken out before.)
        if (invalid != null)
        {
            throw new ArgumentException("Unknown launcher option " + invalid + ". Pass game arguments after --.");
        }
        string[] gameArgs = separator < 0 ? new string[0] : args.Skip(separator + 1).ToArray();
        string ownedArgument = gameArgs.FirstOrDefault(arg =>
            arg.StartsWith("-", StringComparison.Ordinal) && LauncherOwnedArguments.Contains(arg.TrimStart('-').Split('=')[0]));
        if (ownedArgument != null)
        {
            throw new ArgumentException("The launcher controls " + ownedArgument + " for its isolated test session.");
        }
        return gameArgs;
    }

    private static string LocateSteamGame()
    {
        string overrideFile = Path.Combine(LauncherDirectory, "game-path.txt");
        if (File.Exists(overrideFile))
        {
            string configuredGame = Environment.ExpandEnvironmentVariables(
                File.ReadAllText(overrideFile).Trim().Trim('"'));
            if (!Path.IsPathRooted(configuredGame) || !LooksLikeGame(configuredGame))
            {
                throw new InvalidOperationException("Set game-path.txt to the full path to the installed game folder.");
            }
            return Path.GetFullPath(configuredGame);
        }

        string found = SteamGameLocator.Find(SteamAppId, LooksLikeGame);
        if (found != null)
        {
            return found;
        }
        throw new DirectoryNotFoundException(
            "Slay the Spire 2 was not found in the Steam libraries. Add its full folder path to game-path.txt next to the launcher.");
    }

    private static bool LooksLikeGame(string directory)
    {
        return SteamGameLocator.IsGameFolder(directory);
    }

    // ---- Runtime game folder -------------------------------------------------------------------

    private static string PrepareGame(string source, Layout layout, bool prepareOnly)
    {
        bool hasMod = File.Exists(layout.ModManifest) && File.Exists(layout.ModAssembly);
        if (!hasMod && !prepareOnly)
        {
            throw new FileNotFoundException(layout.Name == "dev"
                ? "Build the PvP mod in Release before launching."
                : "The PvP mod files are missing. Run the installer again.");
        }

        Log("Steam source " + source);
        byte[] release = File.ReadAllBytes(Path.Combine(source, ReleaseInfo));
        string runtime = Path.Combine(runtimeDirectory, "game");
        var counts = new int[3];
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            string name = Path.GetFileName(file);
            if (GameFileExtensions.Contains(Path.GetExtension(file)) || name.Equals(ReleaseInfo, StringComparison.OrdinalIgnoreCase))
            {
                Mirror(file, Path.Combine(runtime, name), counts);
                expected.Add(name);
            }
        }
        MirrorDirectory(Path.Combine(source, DataDirectory), Path.Combine(runtime, DataDirectory), counts);
        expected.Add(DataDirectory);
        expected.Add("mods");
        if (!File.ReadAllBytes(Path.Combine(source, ReleaseInfo)).SequenceEqual(release))
        {
            throw new IOException("Steam updated the game while the launcher was preparing it. Launch again after the update finishes.");
        }
        foreach (string entry in Directory.EnumerateFileSystemEntries(runtime))
        {
            if (!expected.Contains(Path.GetFileName(entry)))
            {
                DeleteEntry(entry);
            }
        }
        Log(String.Format("Runtime game {0}: {1} linked, {2} copied, {3} unchanged", runtime, counts[0], counts[1], counts[2]));

        if (hasMod)
        {
            string stagedMod = Path.Combine(runtime, "mods", ModId);
            Directory.CreateDirectory(stagedMod);
            // Another running copy (--instance) holds the staged DLL open: replace it only when it changed.
            StageIfChanged(layout.ModManifest, Path.Combine(stagedMod, ModId + ".json"));
            StageIfChanged(layout.ModAssembly, Path.Combine(stagedMod, ModId + ".dll"));
        }
        return runtime;
    }

    // The mod's card capture is pinned to one game build and switches itself off on any other, so a
    // different version would start but play wrong. Stop with an explanation instead.
    private static void RequireSupportedGame(string source, Layout layout)
    {
        string installed = JsonText(Path.Combine(source, ReleaseInfo), "version");
        string supported = JsonText(layout.ModManifest, "min_game_version");
        if (!String.Equals(installed, supported, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This PvP version (" + JsonText(layout.ModManifest, "version")
                + ") needs Slay the Spire 2 " + supported + ", but " + (installed ?? "an unknown version") + " is installed.\n\n"
                + "If your game is older, switch to the public beta in Steam (Properties > Betas). "
                + "If it is newer, look for a newer PvP release.");
        }
    }

    private static string JsonText(string file, string key)
    {
        var values = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(file)) as IDictionary<string, object>;
        object value;
        return values != null && values.TryGetValue(key, out value) ? value as string : null;
    }

    private static void StageIfChanged(string source, string destination)
    {
        if (File.Exists(destination) && File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(destination)))
        {
            return;
        }
        File.Copy(source, destination, true);
    }

    private static void MirrorDirectory(string source, string destination, int[] counts)
    {
        Directory.CreateDirectory(destination);
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            Mirror(file, Path.Combine(destination, Path.GetFileName(file)), counts);
            expected.Add(Path.GetFileName(file));
        }
        foreach (string folder in Directory.EnumerateDirectories(source))
        {
            MirrorDirectory(folder, Path.Combine(destination, Path.GetFileName(folder)), counts);
            expected.Add(Path.GetFileName(folder));
        }
        foreach (string entry in Directory.EnumerateFileSystemEntries(destination))
        {
            if (!expected.Contains(Path.GetFileName(entry)))
            {
                DeleteEntry(entry);
            }
        }
    }

    // A runtime file is either the very same file as Steam's (a hardlink) or a private copy.
    // Never write into an existing runtime file: it may be a link to a Steam file. Replace it instead.
    private static void Mirror(string source, string destination, int[] counts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        if (File.Exists(destination) && NativeFiles.SameFile(source, destination))
        {
            counts[2]++;
            return;
        }
        string pending = destination + ".pending";
        if (File.Exists(pending))
        {
            File.Delete(pending);
        }
        if (NativeFiles.CreateHardLink(pending, source, IntPtr.Zero))
        {
            Replace(pending, destination);
            counts[0]++;
            return;
        }
        var original = new FileInfo(source);
        var copy = new FileInfo(destination);
        if (copy.Exists && copy.Length == original.Length && copy.LastWriteTimeUtc == original.LastWriteTimeUtc
            && NativeFiles.LinkCount(destination) == 1)
        {
            counts[2]++;
            return;
        }
        File.Copy(source, pending, false);
        Replace(pending, destination);
        counts[1]++;
    }

    private static void Replace(string pending, string destination)
    {
        if (File.Exists(destination))
        {
            File.Delete(destination);
        }
        File.Move(pending, destination);
    }

    // Deleting a hardlink removes only this folder's name for the file; Steam's file stays.
    private static void DeleteEntry(string entry)
    {
        if (Directory.Exists(entry))
        {
            Directory.Delete(entry, true);
        }
        else
        {
            File.Delete(entry);
        }
    }

    // ---- Steam, consent and launch -------------------------------------------------------------

    private enum Consent { Missing, Agreed, Disabled }

    private static int Play(string game, string[] args, bool headless, bool offline)
    {
        string saves = Path.Combine(runtimeDirectory, (headless ? "userdata-headless" : "userdata") + instanceSuffix);
        string profile = Path.Combine(saves, "SlayTheSpire2");
        string offlineSettings = Path.Combine(profile, "default", "1", "settings.save");
        ulong steamUser;
        if (offline || !SteamLoggedIn(out steamUser))
        {
            Log(offline ? "Offline by request" : "Steam is not running or not logged in; starting offline");
            return RunGame(game, args, headless, false);
        }

        string steamSettings = Path.Combine(profile, "steam", steamUser.ToString(), "settings.save");
        if (ReadConsent(steamSettings) != Consent.Agreed)
        {
            if (ReadConsent(offlineSettings) != Consent.Agreed)
            {
                // The game asks to allow mods and closes once the choice is saved. Ask offline, so a
                // profile without the mod can never start the native Steam Cloud sync.
                Log("No mod consent yet; asking offline first");
                int code = RunGame(game, args, false, false);
                if (code != 0 || ReadConsent(offlineSettings) != Consent.Agreed)
                {
                    Log("Mod consent was not given; stopping");
                    return code;
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(steamSettings));
            File.Copy(offlineSettings, steamSettings, true);
            Log("Copied mod consent to the Steam profile " + steamUser);
        }
        return RunGame(game, args, false, true);
    }

    private static Consent ReadConsent(string settingsFile)
    {
        if (!File.Exists(settingsFile))
        {
            return Consent.Missing;
        }
        try
        {
            var settings = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(settingsFile)) as IDictionary<string, object>;
            object modSettingsValue;
            if (settings == null || !settings.TryGetValue("mod_settings", out modSettingsValue))
            {
                return Consent.Missing;
            }
            var modSettings = modSettingsValue as IDictionary<string, object>;
            object enabled;
            if (modSettings == null || !modSettings.TryGetValue("mods_enabled", out enabled) || !(enabled is bool) || !(bool)enabled)
            {
                return Consent.Missing;
            }
            object list;
            if (modSettings.TryGetValue("mod_list", out list) && list is IEnumerable)
            {
                foreach (object item in (IEnumerable)list)
                {
                    var mod = item as IDictionary<string, object>;
                    object id, isEnabled;
                    if (mod != null && mod.TryGetValue("id", out id) && ModId.Equals(id as string)
                        && mod.TryGetValue("is_enabled", out isEnabled) && isEnabled is bool && !(bool)isEnabled)
                    {
                        return Consent.Disabled;
                    }
                }
            }
            return Consent.Agreed;
        }
        catch (Exception ex)
        {
            Log("Could not read " + settingsFile + ": " + ex.Message);
            return Consent.Missing;
        }
    }

    private static bool SteamLoggedIn(out ulong steamId64)
    {
        steamId64 = 0;
        using (var active = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess"))
        {
            if (active == null)
            {
                return false;
            }
            int pid = Convert.ToInt32(active.GetValue("pid") ?? 0);
            uint user = unchecked((uint)Convert.ToInt32(active.GetValue("ActiveUser") ?? 0));
            if (pid == 0 || user == 0)
            {
                return false;
            }
            try
            {
                using (Process.GetProcessById(pid))
                {
                }
            }
            catch (ArgumentException)
            {
                return false;
            }
            steamId64 = SteamId64Base + user;
            return true;
        }
    }

    private static int RunGame(string game, string[] args, bool headless, bool online)
    {
        string saves = Path.Combine(runtimeDirectory, (headless ? "userdata-headless" : "userdata") + instanceSuffix);
        string cache = Path.Combine(runtimeDirectory, (headless ? "cache-headless" : "cache") + instanceSuffix);
        Directory.CreateDirectory(saves);
        Directory.CreateDirectory(cache);
        string gameLog = Path.Combine(runtimeDirectory, (headless ? "game-headless" : "game") + instanceSuffix + ".log");
        var gameArgs = new List<string>();
        if (headless)
        {
            gameArgs.Add("--headless");
        }
        if (!online)
        {
            gameArgs.Add("--force-steam=off");
        }
        gameArgs.Add("--log-file");
        gameArgs.Add(QuoteArgument(gameLog));
        gameArgs.AddRange(args.Select(QuoteArgument));
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(game, GameExecutable),
            WorkingDirectory = game,
            Arguments = String.Join(" ", gameArgs),
            UseShellExecute = false,
        };
        start.EnvironmentVariables["STSPVP_TEST"] = "1";
        start.EnvironmentVariables["APPDATA"] = saves;
        start.EnvironmentVariables["LOCALAPPDATA"] = cache;
        if (online)
        {
            // Steamworks reads the app id from the environment when the game is not started by Steam.
            start.EnvironmentVariables["SteamAppId"] = SteamAppId;
            start.EnvironmentVariables["SteamGameId"] = SteamAppId;
        }
        else
        {
            start.EnvironmentVariables.Remove("SteamAppId");
            start.EnvironmentVariables.Remove("SteamGameId");
        }
        Log("Launching " + start.FileName + (online ? " with Steam" : " offline"));
        using (var process = Process.Start(start))
        {
            process.WaitForExit();
            Log("Game exit code " + process.ExitCode);
            if (process.ExitCode != 0)
            {
                ShowError("The PvP game exited with code " + process.ExitCode + ". See " + gameLog, headless);
            }
            return process.ExitCode;
        }
    }

    private static string QuoteArgument(string argument)
    {
        return "\"" + Regex.Replace(argument, @"(\\*)(""|$)", match =>
            new string('\\', match.Groups[1].Length * 2 + (match.Groups[2].Length == 0 ? 0 : 1))
            + match.Groups[2].Value) + "\"";
    }

    private static string Fingerprint(byte[] data)
    {
        using (var sha = SHA256.Create())
        {
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").Substring(0, 16);
        }
    }

    private static void ShowError(string message, bool unattended)
    {
        if (!unattended)
        {
            MessageBox.Show(message, "Slay the Spire 2 PvP", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void TryLog(string message)
    {
        try
        {
            Log(message);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void Log(string message)
    {
        if (launcherLog != null)
        {
            File.AppendAllText(launcherLog, DateTimeOffset.Now.ToString("O") + " " + message + Environment.NewLine);
        }
    }
}

internal static class NativeFiles
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    public static bool SameFile(string first, string second)
    {
        FileInformation a, b;
        return TryInfo(first, out a) && TryInfo(second, out b) && a.VolumeSerialNumber == b.VolumeSerialNumber
            && a.FileIndexHigh == b.FileIndexHigh && a.FileIndexLow == b.FileIndexLow;
    }

    public static uint LinkCount(string path)
    {
        FileInformation info;
        return TryInfo(path, out info) ? info.NumberOfLinks : 0;
    }

    private static bool TryInfo(string path, out FileInformation information)
    {
        information = default(FileInformation);
        try
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                return GetFileInformationByHandle(stream.SafeFileHandle, out information);
            }
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
