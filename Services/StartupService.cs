using System.IO;
using Microsoft.Win32;

namespace BlackCleaner.Services;

/// <summary>
/// Reads and toggles Windows startup entries. Disabling is reversible:
/// registry values are moved to a BlackCleaner backup key, startup-folder
/// shortcuts are moved to a "Disabled" subfolder — nothing is deleted.
/// </summary>
public sealed class StartupService
{
    private const string RunPath   = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string BackupCU  = @"Software\BlackCleaner\DisabledRun";
    private const string BackupLM  = @"Software\BlackCleaner\DisabledRunLM";

    private static string StartupDir  => Environment.GetFolderPath(Environment.SpecialFolder.Startup);
    private static string DisabledDir => Path.Combine(StartupDir, "Disabled (Black Cleaner)");

    public List<StartupItem> List()
    {
        var items = new List<StartupItem>();

        AddReg(Registry.CurrentUser,  RunPath,  StartupSource.UserRegistry,    true,  false, items);
        AddReg(Registry.LocalMachine, RunPath,  StartupSource.MachineRegistry, true,  true,  items);
        AddReg(Registry.CurrentUser,  BackupCU, StartupSource.UserRegistry,    false, false, items);
        AddReg(Registry.LocalMachine, BackupLM, StartupSource.MachineRegistry, false, true,  items);

        AddFolder(StartupDir,  true,  items);
        AddFolder(DisabledDir, false, items);

        return items
            .GroupBy(i => (i.Name, i.Source))
            .Select(g => g.First())
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddReg(RegistryKey root, string path, StartupSource src,
                               bool enabled, bool admin, List<StartupItem> items)
    {
        try
        {
            using var k = root.OpenSubKey(path);
            if (k is null) return;
            foreach (var name in k.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                var cmd = k.GetValue(name)?.ToString() ?? "";
                items.Add(new StartupItem
                {
                    Name = name,
                    Command = cmd,
                    Source = src,
                    NeedsAdmin = admin,
                    Enabled = enabled,
                });
            }
        }
        catch { /* access denied */ }
    }

    private static void AddFolder(string dir, bool enabled, List<StartupItem> items)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is ".ini") continue;
                items.Add(new StartupItem
                {
                    Name = Path.GetFileNameWithoutExtension(f),
                    Command = f,
                    Source = StartupSource.StartupFolder,
                    Enabled = enabled,
                    FilePath = f,
                });
            }
        }
        catch { }
    }

    /// <summary>Enable or disable an entry. Returns false if it needs admin and we don't have it.</summary>
    public bool SetEnabled(StartupItem item, bool enable)
    {
        try
        {
            return item.Source switch
            {
                StartupSource.UserRegistry    => ToggleReg(Registry.CurrentUser, RunPath, BackupCU, item.Name, enable),
                StartupSource.MachineRegistry => ToggleReg(Registry.LocalMachine, RunPath, BackupLM, item.Name, enable),
                StartupSource.StartupFolder   => ToggleFolder(item, enable),
                _ => false,
            };
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (System.Security.SecurityException) { return false; }
        catch { return false; }
    }

    private static bool ToggleReg(RegistryKey root, string runPath, string backupPath, string name, bool enable)
    {
        string from = enable ? backupPath : runPath;
        string to   = enable ? runPath : backupPath;

        using var fromKey = root.OpenSubKey(from, writable: true);
        if (fromKey is null) return false;
        var value = fromKey.GetValue(name);
        if (value is null) return false;
        var kind = fromKey.GetValueKind(name);

        using (var toKey = root.CreateSubKey(to, writable: true))
        {
            if (toKey is null) return false;
            toKey.SetValue(name, value, kind);
        }
        fromKey.DeleteValue(name, throwOnMissingValue: false);
        return true;
    }

    private static bool ToggleFolder(StartupItem item, bool enable)
    {
        var current = item.FilePath;
        if (current is null || !File.Exists(current)) return false;

        var targetDir = enable ? StartupDir : DisabledDir;
        Directory.CreateDirectory(targetDir);
        var dest = Path.Combine(targetDir, Path.GetFileName(current));
        if (File.Exists(dest)) File.Delete(dest);
        File.Move(current, dest);
        item.FilePath = dest;
        return true;
    }
}
