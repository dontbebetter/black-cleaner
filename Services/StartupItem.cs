using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BlackCleaner.Services;

public enum StartupSource { UserRegistry, MachineRegistry, StartupFolder }

public sealed class StartupItem : INotifyPropertyChanged
{
    public required string Name { get; init; }
    public required string Command { get; init; }
    public required StartupSource Source { get; init; }
    public bool NeedsAdmin { get; init; }

    /// <summary>For StartupFolder items: the current file path (enabled or disabled location).</summary>
    public string? FilePath { get; set; }

    private bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        set { if (_enabled != value) { _enabled = value; On(); } }
    }

    public string SourceText => Source switch
    {
        StartupSource.UserRegistry => "Registry · user",
        StartupSource.MachineRegistry => "Registry · system",
        StartupSource.StartupFolder => "Startup folder",
        _ => ""
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void On([CallerMemberName] string? n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
