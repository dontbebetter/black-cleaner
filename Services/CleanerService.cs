using System.IO;
using System.Security.Principal;

namespace BlackCleaner.Services;

public sealed record CleanResult(
    long FreedBytes, int DeletedFiles,
    long InUseBytes, int InUseFiles,
    long ScheduledBytes, int ScheduledFiles);

public sealed class CleanerService
{
    // Include hidden/system files, skip folders we can't open, and never follow junctions or
    // symlinks: they can point outside the cache folder, at files that are not junk.
    private static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };
    private static readonly EnumerationOptions TopOnly = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    // Single-file apps (including this one) extract native runtime libs to %TEMP%\.net while running.
    // Those are always locked by the running process — skip them so we never report our own runtime as junk.
    private static readonly string RuntimeExtractDir =
        Path.Combine(Path.GetTempPath().TrimEnd('\\'), ".net");
    private static bool IsRuntimeExtract(string file) =>
        file.StartsWith(RuntimeExtractDir + "\\", StringComparison.OrdinalIgnoreCase);

    public static bool IsAdmin()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string WinDir => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>Resolves browser cache folders across every profile.</summary>
    private static IEnumerable<string> BrowserCaches(string userDataRoot)
    {
        if (!Directory.Exists(userDataRoot)) yield break;
        string[] profiles;
        try
        {
            profiles = Directory.GetDirectories(userDataRoot)
                .Where(d =>
                {
                    var n = Path.GetFileName(d);
                    return n.Equals("Default", StringComparison.OrdinalIgnoreCase)
                        || n.StartsWith("Profile", StringComparison.OrdinalIgnoreCase)
                        || n.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase);
                })
                .ToArray();
        }
        catch { yield break; }

        string[] sub =
        {
            @"Cache\Cache_Data",
            "Code Cache",
            "GPUCache",
            @"Service Worker\CacheStorage",
            "ShaderCache",
        };
        foreach (var p in profiles)
            foreach (var s in sub)
            {
                var full = Path.Combine(p, s);
                if (Directory.Exists(full)) yield return full;
            }
    }

    private static IEnumerable<string> Exists(params string[] paths)
        => paths.Where(Directory.Exists);

    public List<CleanCategory> BuildCategories()
    {
        var cats = new List<CleanCategory>
        {
            // ---------- SYSTEM ----------
            new()
            {
                Id = "temp-user", Group = "System", Glyph = "",
                Name = "Temporary Files",
                Description = "Leftover files from programs & installers in your temp folder",
                ResolvePaths = () => Exists(Path.GetTempPath()),
            },
            new()
            {
                Id = "temp-win", Group = "System", Glyph = "", NeedsAdmin = true,
                Name = "Windows Temp",
                Description = "System temp folder (needs admin to clear fully)",
                ResolvePaths = () => Exists(Path.Combine(WinDir, "Temp")),
            },
            new()
            {
                Id = "winupdate", Group = "System", Glyph = "", NeedsAdmin = true,
                Name = "Windows Update Cache",
                Description = "Downloaded update packages that are no longer needed",
                ResolvePaths = () => Exists(Path.Combine(WinDir, "SoftwareDistribution", "Download")),
            },
            new()
            {
                Id = "crashdumps", Group = "System", Glyph = "",
                Name = "Crash Dumps & Error Reports",
                Description = "Crash logs from apps that stopped working",
                ResolvePaths = () => Exists(
                    Path.Combine(Local, "CrashDumps"),
                    Path.Combine(Roaming, "Microsoft", "Windows", "WER")),
            },
            new()
            {
                Id = "thumbs", Group = "System", Glyph = "",
                Name = "Thumbnail Cache",
                Description = "Thumbnail & icon cache (Windows rebuilds it)",
                FilePatterns = new[] { "thumbcache_*.db", "iconcache_*.db" },
                ResolvePaths = () => Exists(Path.Combine(Local, "Microsoft", "Windows", "Explorer")),
            },
            new()
            {
                Id = "recyclebin", Group = "System", Glyph = "",
                Name = "Recycle Bin",
                Description = "Permanently empty everything in the Recycle Bin",
                IsRecycleBin = true,
            },

            // ---------- BROWSER ----------
            new()
            {
                Id = "edge", Group = "Browser", Glyph = "",
                Name = "Microsoft Edge Cache",
                Description = "Cached web pages & images from Edge",
                ResolvePaths = () => BrowserCaches(Path.Combine(Local, "Microsoft", "Edge", "User Data")),
            },
            new()
            {
                Id = "chrome", Group = "Browser", Glyph = "",
                Name = "Google Chrome Cache",
                Description = "Cached web pages & images from Chrome",
                ResolvePaths = () => BrowserCaches(Path.Combine(Local, "Google", "Chrome", "User Data")),
            },
            new()
            {
                Id = "brave", Group = "Browser", Glyph = "",
                Name = "Brave Cache",
                Description = "Cached web pages & images from Brave",
                ResolvePaths = () => BrowserCaches(Path.Combine(Local, "BraveSoftware", "Brave-Browser", "User Data")),
            },

            // ---------- APPS ----------
            new()
            {
                Id = "discord", Group = "Apps & Gaming", Glyph = "",
                Name = "Discord Cache",
                Description = "Cache, code cache & GPU cache from Discord",
                ResolvePaths = () => DiscordCaches(),
            },
            new()
            {
                Id = "nvidia", Group = "Apps & Gaming", Glyph = "",
                Name = "NVIDIA Shader Cache",
                Description = "GPU DXCache & GLCache (rebuilt automatically)",
                ResolvePaths = () => Exists(
                    Path.Combine(Local, "NVIDIA", "DXCache"),
                    Path.Combine(Local, "NVIDIA", "GLCache"),
                    Path.Combine(Local, "NVIDIA", "ComputeCache")),
            },
            new()
            {
                Id = "d3d", Group = "Apps & Gaming", Glyph = "",
                Name = "DirectX Shader Cache",
                Description = "D3D shader cache from games (rebuilt automatically)",
                ResolvePaths = () => Exists(Path.Combine(Local, "D3DSCache")),
            },
            new()
            {
                Id = "steam", Group = "Apps & Gaming", Glyph = "",
                Name = "Steam Cache",
                Description = "Steam web & HTML cache (safe to clear)",
                ResolvePaths = SteamCaches,
            },
            new()
            {
                Id = "epic", Group = "Apps & Gaming", Glyph = "",
                Name = "Epic Games Cache",
                Description = "Epic Games Launcher web cache & logs",
                ResolvePaths = EpicCaches,
            },
            new()
            {
                Id = "spotify", Group = "Apps & Gaming", Glyph = "",
                Name = "Spotify Cache",
                Description = "Cached songs & data (offline downloads may need re-downloading)",
                ResolvePaths = () => Exists(
                    Path.Combine(Local, "Spotify", "Storage"),
                    Path.Combine(Local, "Spotify", "Data"),
                    Path.Combine(Local, "Spotify", "Browser")),
            },

            // ---------- more SYSTEM ----------
            new()
            {
                Id = "winlogs", Group = "System", Glyph = "", NeedsAdmin = true,
                Name = "Windows Logs",
                Description = "Old Windows log files (needs admin)",
                ResolvePaths = () => Exists(Path.Combine(WinDir, "Logs")),
            },
            new()
            {
                Id = "memdumps", Group = "System", Glyph = "", NeedsAdmin = true,
                Name = "Memory Dumps",
                Description = "Crash memory dumps from blue screens (needs admin)",
                ResolvePaths = () => Exists(
                    Path.Combine(WinDir, "Minidump"),
                    Path.Combine(WinDir, "LiveKernelReports")),
            },
        };
        return cats;
    }

    private static IEnumerable<string> SteamCaches()
    {
        string? steam = null;
        try { steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; }
        catch { }
        if (string.IsNullOrEmpty(steam)) return Array.Empty<string>();
        steam = steam.Replace('/', '\\');
        return Exists(
            Path.Combine(steam, "appcache", "httpcache"),
            Path.Combine(steam, "config", "htmlcache"));
    }

    private static IEnumerable<string> EpicCaches()
    {
        var root = Path.Combine(Local, "EpicGamesLauncher", "Saved");
        if (!Directory.Exists(root)) yield break;
        foreach (var d in Directory.EnumerateDirectories(root, "webcache*")) yield return d;
        var logs = Path.Combine(root, "Logs");
        if (Directory.Exists(logs)) yield return logs;
    }

    private static IEnumerable<string> DiscordCaches()
    {
        string[] roots =
        {
            Path.Combine(Roaming, "discord"),
            Path.Combine(Roaming, "discordcanary"),
            Path.Combine(Roaming, "discordptb"),
        };
        string[] sub = { "Cache", "Code Cache", "GPUCache" };
        foreach (var r in roots)
            foreach (var s in sub)
            {
                var full = Path.Combine(r, s);
                if (Directory.Exists(full)) yield return full;
            }
    }

    // ================= SCAN =================
    public Task ScanAsync(IReadOnlyList<CleanCategory> cats, IProgress<CleanCategory> report, CancellationToken ct)
        => Task.Run(() =>
        {
            foreach (var cat in cats)
            {
                ct.ThrowIfCancellationRequested();
                long size = 0; int count = 0;

                if (cat.IsRecycleBin)
                {
                    var (s, c) = NativeMethods.QueryRecycleBin();
                    size = s; count = (int)Math.Min(c, int.MaxValue);
                }
                else
                {
                    foreach (var path in SafePaths(cat))
                    {
                        var (s, c) = MeasureDir(path, cat.FilePatterns, ct);
                        size += s; count += c;
                    }
                }

                cat.SizeBytes = size;
                cat.FileCount = count;
                cat.Scanned = true;
                report.Report(cat);
            }
        }, ct);

    private static IEnumerable<string> SafePaths(CleanCategory cat)
    {
        try { return cat.ResolvePaths().ToList(); }
        catch { return Array.Empty<string>(); }
    }

    private static (long size, int count) MeasureDir(string path, string[]? patterns, CancellationToken ct)
    {
        long size = 0; int count = 0;
        try
        {
            if (patterns is { Length: > 0 })
            {
                foreach (var pat in patterns)
                    foreach (var f in Directory.EnumerateFiles(path, pat, TopOnly))
                    {
                        ct.ThrowIfCancellationRequested();
                        try { size += new FileInfo(f).Length; count++; } catch { }
                    }
            }
            else
            {
                foreach (var f in Directory.EnumerateFiles(path, "*", Walk))
                {
                    ct.ThrowIfCancellationRequested();
                    if (IsRuntimeExtract(f)) continue;
                    try { size += new FileInfo(f).Length; count++; } catch { }
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* access denied etc. */ }
        return (size, count);
    }

    // ================= CLEAN =================
    public Task<CleanResult> CleanAsync(
        IReadOnlyList<CleanCategory> cats,
        IProgress<(string log, double pct)> report,
        CancellationToken ct)
        => Task.Run(() =>
        {
            long freed = 0, inUseBytes = 0, schedBytes = 0;
            int deleted = 0, inUse = 0, sched = 0;
            var selected = cats.Where(c => c.IsSelected).ToList();
            int total = Math.Max(selected.Count, 1);
            int done = 0;
            bool admin = IsAdmin();

            foreach (var cat in selected)
            {
                ct.ThrowIfCancellationRequested();
                report.Report(($"Cleaning: {cat.Name} …", (double)done / total));

                if (cat.IsRecycleBin)
                {
                    long before = NativeMethods.QueryRecycleBin().size;
                    NativeMethods.EmptyRecycleBin();
                    freed += before;
                    cat.SizeBytes = 0; cat.FileCount = 0;
                    report.Report(($"  ✓ Recycle Bin emptied ({Format.Size(before)})", (double)done / total));
                }
                else
                {
                    var acc = new DirResult();
                    foreach (var path in SafePaths(cat))
                        ClearDirectory(path, cat.FilePatterns, admin, acc, ct);

                    freed += acc.Freed; deleted += acc.Deleted;
                    inUseBytes += acc.InUseBytes; inUse += acc.InUse;
                    schedBytes += acc.SchedBytes; sched += acc.Sched;

                    // what is genuinely left on disk right now = still-locked files
                    cat.SizeBytes = acc.InUseBytes;
                    cat.FileCount = acc.InUse;

                    var msg = $"  ✓ {cat.Name}: {Format.Size(acc.Freed)} freed";
                    if (acc.Sched > 0) msg += $" · {Format.Size(acc.SchedBytes)} on restart";
                    if (acc.InUse > 0) msg += $" · {acc.InUse} in use";
                    report.Report((msg, (double)done / total));
                }

                done++;
                report.Report(("", (double)done / total));
            }

            return new CleanResult(freed, deleted, inUseBytes, inUse, schedBytes, sched);
        }, ct);

    private sealed class DirResult
    {
        public long Freed, InUseBytes, SchedBytes;
        public int Deleted, InUse, Sched;
    }

    private static void ClearDirectory(string path, string[]? patterns, bool admin, DirResult r, CancellationToken ct)
    {
        if (!Directory.Exists(path)) return;

        List<string> files;
        try
        {
            files = (patterns is { Length: > 0 }
                ? patterns.SelectMany(p => Directory.EnumerateFiles(path, p, TopOnly))
                : Directory.EnumerateFiles(path, "*", Walk)).ToList();
        }
        catch { return; }

        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            if (IsRuntimeExtract(f)) continue;
            long len = 0;
            try { len = new FileInfo(f).Length; } catch { }
            try
            {
                var attr = File.GetAttributes(f);
                if ((attr & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(f, attr & ~FileAttributes.ReadOnly);
                File.Delete(f);
                r.Freed += len; r.Deleted++;
            }
            catch
            {
                // locked / in use — schedule removal on next reboot (needs admin), else count as in-use
                if (admin && NativeMethods.ScheduleDeleteOnReboot(f))
                { r.SchedBytes += len; r.Sched++; }
                else
                { r.InUseBytes += len; r.InUse++; }
            }
        }

        // remove now-empty subfolders, keep the cache root itself
        if (patterns is null or { Length: 0 })
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(path, "*", Walk)
                             .OrderByDescending(d => d.Length))
                {
                    try { Directory.Delete(dir, false); } catch { }
                }
            }
            catch { }
        }
    }
}
