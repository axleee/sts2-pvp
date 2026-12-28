using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyTitle("Slay the Spire 2 PvP installer")]
[assembly: AssemblyProduct("Slay the Spire 2 PvP")]
// Targeting 4.8 turns off legacy path handling, so \\?\ paths (needed for the game's deep shader cache) work.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

// Installs the PvP launcher and mod into <Steam game>\StsPvp\. The release zip holds this installer
// next to a "files" folder: files\Slay the Spire 2 PvP.exe and files\mod\StsPvpTest.{dll,json}.
//
//   (no arguments)                      window with Install / Uninstall
//   --install [--game <dir>] [--no-shortcuts] [--quiet]
//   --uninstall [--game <dir>] [--quiet]
internal static class Installer
{
    public const string FolderName = "StsPvp";
    public const string LauncherName = "Slay the Spire 2 PvP.exe";
    public const string ShortcutName = "Slay the Spire 2 PvP.lnk";
    public static readonly string Payload = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "files");

    [STAThread]
    private static int Main(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        try
        {
            string game = ArgumentAfter(args, "--game");
            if (args.Contains("--install"))
            {
                game = game ?? RequireGame();
                Install(game, !args.Contains("--no-shortcuts"));
                Report("Installed into " + Path.Combine(game, FolderName), quiet, false);
                return 0;
            }
            if (args.Contains("--uninstall"))
            {
                game = game ?? RequireGame();
                Uninstall(game);
                Report("Removed " + Path.Combine(game, FolderName), quiet, false);
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm(SteamGameLocator.Find(SteamGameLocator.AppId, SteamGameLocator.IsGameFolder)));
            return 0;
        }
        catch (UnauthorizedAccessException ex)
        {
            Report(ex.Message + "\n\nWindows denied access to the game folder. Right-click the installer and choose \"Run as administrator\".", quiet, true);
            return 1;
        }
        catch (Exception ex)
        {
            Report(ex.Message, quiet, true);
            return 1;
        }
    }

    private static string ArgumentAfter(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string RequireGame()
    {
        string game = SteamGameLocator.Find(SteamGameLocator.AppId, SteamGameLocator.IsGameFolder);
        if (game == null)
        {
            throw new DirectoryNotFoundException("Slay the Spire 2 was not found in your Steam libraries. Pass --game <folder>.");
        }
        return game;
    }

    private static void Report(string message, bool quiet, bool error)
    {
        if (quiet)
        {
            // A windowed exe has no console; scripted runs read the exit code and this log.
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "StsPvp-installer.log"),
                DateTimeOffset.Now.ToString("O") + (error ? " ERROR " : " ") + message + Environment.NewLine);
        }
        else
        {
            MessageBox.Show(message, "Slay the Spire 2 PvP", MessageBoxButtons.OK, error ? MessageBoxIcon.Error : MessageBoxIcon.Information);
        }
    }

    public static string InstallFolder(string game)
    {
        return Path.Combine(game, FolderName);
    }

    public static void Install(string game, bool shortcuts)
    {
        if (!SteamGameLocator.IsGameFolder(game))
        {
            throw new DirectoryNotFoundException("This folder does not contain Slay the Spire 2: " + game);
        }
        string launcher = Path.Combine(Payload, LauncherName);
        string mod = Path.Combine(Payload, "mod");
        if (!File.Exists(launcher) || !File.Exists(Path.Combine(mod, "StsPvpTest.dll")))
        {
            throw new FileNotFoundException("The installer's files folder is incomplete. Extract the whole zip and run the installer from there.");
        }
        string target = InstallFolder(game);
        EnsureNotRunning(target);
        Directory.CreateDirectory(target);
        // Replace the launcher and mod; keep the runtime folder and the private profile.
        string targetMod = Path.Combine(target, "mod");
        if (Directory.Exists(targetMod))
        {
            Directory.Delete(targetMod, true);
        }
        CopyTree(Payload, target);
        if (shortcuts)
        {
            string exe = Path.Combine(target, LauncherName);
            string icon = Path.Combine(game, "SlayTheSpire2.exe") + ",0";
            foreach (string folder in ShortcutFolders())
            {
                CreateShortcut(Path.Combine(folder, ShortcutName), exe, target, icon);
            }
        }
    }

    public static void Uninstall(string game)
    {
        string target = InstallFolder(game);
        EnsureNotRunning(target);
        if (Directory.Exists(target))
        {
            // The runtime game folder holds hardlinks of Steam's files: deleting removes only these names.
            DeleteTree(@"\\?\" + Path.GetFullPath(target));
        }
        foreach (string folder in ShortcutFolders())
        {
            string shortcut = Path.Combine(folder, ShortcutName);
            if (File.Exists(shortcut))
            {
                File.Delete(shortcut);
            }
        }
    }

    private static IEnumerable<string> ShortcutFolders()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    }

    private static void EnsureNotRunning(string target)
    {
        string prefix = Path.GetFullPath(target).TrimEnd('\\') + "\\";
        foreach (Process process in Process.GetProcesses())
        {
            string path = null;
            try
            {
                path = process.MainModule == null ? null : process.MainModule.FileName;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Protected or 32/64-bit mismatched process: not ours.
            }
            catch (InvalidOperationException)
            {
                // Exited meanwhile.
            }
            finally
            {
                process.Dispose();
            }
            if (path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Close Slay the Spire 2 PvP first (" + Path.GetFileName(path) + " is running).");
            }
        }
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            string copy = Path.Combine(destination, Path.GetFileName(file));
            File.Copy(file, copy, true);
            Unblock(copy);
        }
        foreach (string folder in Directory.EnumerateDirectories(source))
        {
            CopyTree(folder, Path.Combine(destination, Path.GetFileName(folder)));
        }
    }

    private static void DeleteTree(string folder)
    {
        foreach (string file in Directory.EnumerateFiles(folder))
        {
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
        }
        foreach (string child in Directory.EnumerateDirectories(folder))
        {
            DeleteTree(child);
        }
        Directory.Delete(folder, false);
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool DeleteFile(string path);

    // Files extracted from a downloaded zip carry the internet zone mark; drop it from installed copies.
    private static void Unblock(string path)
    {
        DeleteFile(path + ":Zone.Identifier");
    }

    private static void CreateShortcut(string path, string target, string workingDirectory, string icon)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(shellType);
        try
        {
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            try
            {
                Type type = shortcut.GetType();
                type.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
                type.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory });
                type.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { icon });
                type.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Slay the Spire 2 with the PvP mod" });
                type.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                Marshal.FinalReleaseComObject(shortcut);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }
}

internal sealed class InstallerForm : Form
{
    private readonly TextBox gamePath = new TextBox { Dock = DockStyle.Fill };
    private readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(520, 0) };
    private readonly Button install = new Button { Text = "Install", AutoSize = true };
    private readonly Button uninstall = new Button { Text = "Uninstall", AutoSize = true };
    private readonly CheckBox shortcuts = new CheckBox { Text = "Create Desktop and Start menu shortcuts", Checked = true, AutoSize = true };

    public InstallerForm(string detected)
    {
        Text = "Slay the Spire 2 PvP installer";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(14);
        Font = new Font("Segoe UI", 10f);

        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 440));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var intro = new Label
        {
            Text = "Installs the PvP launcher into the game's StsPvp folder. Launching Slay the Spire 2 from Steam stays unmodded.",
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Margin = new Padding(0, 0, 0, 10),
        };
        layout.Controls.Add(intro, 0, 0);
        layout.SetColumnSpan(intro, 2);
        layout.Controls.Add(new Label { Text = "Slay the Spire 2 folder", AutoSize = true }, 0, 1);
        layout.SetColumnSpan(layout.GetControlFromPosition(0, 1), 2);
        gamePath.Text = detected ?? "";
        layout.Controls.Add(gamePath, 0, 2);
        var browse = new Button { Text = "Browse...", AutoSize = true };
        browse.Click += (sender, e) => Browse();
        layout.Controls.Add(browse, 1, 2);
        layout.Controls.Add(shortcuts, 0, 3);
        layout.SetColumnSpan(shortcuts, 2);
        layout.Controls.Add(status, 0, 4);
        layout.SetColumnSpan(status, 2);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (sender, e) => Close();
        buttons.Controls.Add(close);
        buttons.Controls.Add(uninstall);
        buttons.Controls.Add(install);
        layout.Controls.Add(buttons, 0, 5);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);
        AcceptButton = install;
        CancelButton = close;
        ActiveControl = install;

        install.Click += (sender, e) => Run(true);
        uninstall.Click += (sender, e) => Run(false);
        gamePath.TextChanged += (sender, e) => Refresh();
        Refresh();
    }

    private new void Refresh()
    {
        string game = gamePath.Text.Trim();
        bool valid = game.Length > 0 && SteamGameLocator.IsGameFolder(game);
        bool installed = valid && Directory.Exists(Installer.InstallFolder(game));
        install.Enabled = valid;
        install.Text = installed ? "Update" : "Install";
        uninstall.Enabled = installed;
        status.Text = game.Length == 0 ? "Slay the Spire 2 was not found automatically. Choose its folder (it contains SlayTheSpire2.exe)."
            : !valid ? "This folder does not contain Slay the Spire 2."
            : installed ? "Installed. Update replaces the launcher and mod and keeps your PvP profile."
            : "Ready to install.";
    }

    private void Browse()
    {
        using (var dialog = new FolderBrowserDialog { Description = "Choose the Slay the Spire 2 folder (it contains SlayTheSpire2.exe)." })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                gamePath.Text = dialog.SelectedPath;
            }
        }
    }

    private void Run(bool installing)
    {
        string game = gamePath.Text.Trim();
        try
        {
            UseWaitCursor = true;
            if (installing)
            {
                Installer.Install(game, shortcuts.Checked);
                string launcher = Path.Combine(Installer.InstallFolder(game), Installer.LauncherName);
                var answer = MessageBox.Show(this, "Installed. Start Slay the Spire 2 PvP now?\n\nOn the first start, allow mods in the game's prompt; the game then restarts by itself.",
                    "Slay the Spire 2 PvP", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (answer == DialogResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(launcher) { WorkingDirectory = Path.GetDirectoryName(launcher) });
                    Close();
                    return;
                }
            }
            else
            {
                if (MessageBox.Show(this, "Remove Slay the Spire 2 PvP and its private profile? The game itself is not affected.",
                    "Slay the Spire 2 PvP", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                {
                    return;
                }
                Installer.Uninstall(game);
                MessageBox.Show(this, "Removed.", "Slay the Spire 2 PvP", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            MessageBox.Show(this, ex.Message + "\n\nWindows denied access to the game folder. Close this window, right-click the installer and choose \"Run as administrator\".",
                "Slay the Spire 2 PvP", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Slay the Spire 2 PvP", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            UseWaitCursor = false;
            Refresh();
        }
    }
}
