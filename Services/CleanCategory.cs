using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BlackCleaner.Services;

public sealed class CleanCategory : INotifyPropertyChanged
{
    public required string Id { get; init; }
    public required string Group { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }

    /// <summary>Segoe MDL2 Assets glyph.</summary>
    public required string Glyph { get; init; }

    /// <summary>Returns the folders whose contents should be removed.</summary>
    public Func<IEnumerable<string>> ResolvePaths { get; init; } = () => Array.Empty<string>();

    /// <summary>When set, only top-level files matching these patterns are removed
    /// (instead of clearing the whole folder). e.g. "thumbcache_*.db".</summary>
    public string[]? FilePatterns { get; init; }

    /// <summary>Special handling via the shell (recycle bin).</summary>
    public bool IsRecycleBin { get; init; }

    /// <summary>Needs elevation to fully clean (system folders).</summary>
    public bool NeedsAdmin { get; init; }

    private bool _isSelected = true;
    public bool IsSelected
    {
        get => _isSelected;
        set { if (_isSelected != value) { _isSelected = value; OnChanged(); } }
    }

    private long _sizeBytes;
    public long SizeBytes
    {
        get => _sizeBytes;
        set { if (_sizeBytes != value) { _sizeBytes = value; OnChanged(); OnChanged(nameof(SizeText)); OnChanged(nameof(HasData)); } }
    }

    private int _fileCount;
    public int FileCount
    {
        get => _fileCount;
        set { if (_fileCount != value) { _fileCount = value; OnChanged(); OnChanged(nameof(CountText)); } }
    }

    private bool _scanned;
    public bool Scanned
    {
        get => _scanned;
        set { if (_scanned != value) { _scanned = value; OnChanged(); OnChanged(nameof(SizeText)); } }
    }

    public bool HasData => _sizeBytes > 0 || (_fileCount > 0);

    public string SizeText => !_scanned ? "—" : Format.Size(_sizeBytes);

    public string CountText => _fileCount == 1 ? "1 file" : $"{_fileCount:N0} files";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public static class Format
{
    public static string Size(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i <= 1 ? $"{v:0} {u[i]}" : $"{v:0.0} {u[i]}";
    }
}
