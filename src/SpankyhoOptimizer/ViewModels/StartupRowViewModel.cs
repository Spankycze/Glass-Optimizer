using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer.ViewModels;

public sealed partial class StartupRowViewModel : INotifyPropertyChanged
{
    private StartupEntry _source;
    private bool _enabled;
    private bool _canEdit;
    private bool _canDelete;
    private bool _busy;
    private bool _suppress;
    private bool _insightReady;
    private bool _insightProtected;
    private bool _cachedOrphanState;
    private DateTime _orphanCheckedUtc;
    private static readonly TimeSpan OrphanCheckTtl = TimeSpan.FromSeconds(20);
    private readonly Action<StartupRowViewModel, bool> _changed;
    private readonly Func<StartupRowViewModel, Task>? _delete;

    public StartupRowViewModel(
        StartupEntry source,
        StartupInsight? insight,
        Action<StartupRowViewModel, bool> changed,
        Func<StartupRowViewModel, Task>? delete = null)
    {
        _source = source;
        _enabled = source.Enabled;
        _insightReady = insight != null;
        _insightProtected = insight?.Protected == true;
        _canEdit = source.CanToggle && _insightReady && !_insightProtected;
        _changed = changed;
        _delete = delete;
        _canDelete = delete != null && IsDeletable(source) && !_insightProtected;
        DeleteCommand = new AsyncCommand(
            () => _delete!(this), () => CanDelete);
        Impact = insight?.Impact ?? "Unknown";
    }

    private static bool IsDeletable(StartupEntry source)
    {
        if (!source.CanToggle) return false;
        if (source.SourceKind.Equals("Registry", StringComparison.OrdinalIgnoreCase) ||
            source.SourceKind.Equals("StartupFolder", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!source.SourceKind.Equals("ScheduledTask", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(source.SourceId))
            return false;
        // Deleting a Windows component or our own maintenance task would break
        // the OS or the optimizer. Only non-critical third-party tasks qualify.
        return !source.SourceId.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase) &&
            !source.SourceId.StartsWith(@"\SpankyhoOptimizer-", StringComparison.OrdinalIgnoreCase) &&
            TaskSafetyService.CanDisable(source.SourceId);
    }

    public ICommand DeleteCommand { get; }

    public bool CanDelete => _canDelete && !_busy;

    public Microsoft.UI.Xaml.Visibility DeleteVisibility =>
        CanDelete ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    public StartupEntry Source => _source;
    public string Name => _source.Name;
    public string FilePath => _source.FilePath ?? string.Empty;
    public bool IsOrphaned
    {
        get
        {
            if (string.IsNullOrWhiteSpace(FilePath)) return false;
            DateTime now = DateTime.UtcNow;
            if (_orphanCheckedUtc != default && now - _orphanCheckedUtc < OrphanCheckTtl)
                return _cachedOrphanState;
            string expanded = Environment.ExpandEnvironmentVariables(FilePath).Trim().Trim('"');
            _cachedOrphanState = !File.Exists(expanded);
            _orphanCheckedUtc = now;
            return _cachedOrphanState;
        }
    }
    public string Subtitle => IsOrphaned
        ? $"{_source.Publisher} • {_source.SourceKind} • CHYBÍ SOUBOR"
        : $"{_source.Publisher} • {_source.SourceKind} • {Impact} impact";
    public string Impact { get; private set; }
    public string StateText => _enabled ? "AKTIVNÍ" : "VYPNUTO";
    public bool HasFilePath => !string.IsNullOrWhiteSpace(FilePath);
    public bool CanEdit => _canEdit && !_busy;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            OnChanged();
            OnChanged(nameof(StateText));
            if (!_suppress) _changed(this, value);
        }
    }

    public void BeginBusy()
    {
        if (_busy) return;
        _busy = true;
        OnChanged(nameof(CanEdit));
        OnChanged(nameof(CanDelete));
        OnChanged(nameof(DeleteVisibility));
    }

    public void ApplyInsight(StartupInsight? insight)
    {
        string impact = insight?.Impact ?? "Unknown";
        bool protectedState = insight?.Protected == true;
        bool impactChanged = !string.Equals(Impact, impact, StringComparison.Ordinal);
        bool canEditBefore = CanEdit;

        Impact = impact;
        _insightReady = insight != null;
        _insightProtected = protectedState;
        _canEdit = _source.CanToggle && _insightReady && !_insightProtected;
        _canDelete = _delete != null && IsDeletable(_source) && !_insightProtected;

        if (impactChanged)
        {
            OnChanged(nameof(Impact));
            OnChanged(nameof(Subtitle));
        }
        if (CanEdit != canEditBefore)
            OnChanged(nameof(CanEdit));
        OnChanged(nameof(CanDelete));
        OnChanged(nameof(DeleteVisibility));
    }

    public void Confirm(StartupEntry source)
    {
        _source = source;
        _orphanCheckedUtc = default; // toggles may move a startup file
        _suppress = true;
        _enabled = source.Enabled;
        _suppress = false;
        _busy = false;
        _canEdit = source.CanToggle && _insightReady && !_insightProtected;
        _canDelete = _delete != null && IsDeletable(source) && !_insightProtected;
        OnChanged(nameof(Enabled));
        OnChanged(nameof(StateText));
        OnChanged(nameof(FilePath));
        OnChanged(nameof(HasFilePath));
        OnChanged(nameof(IsOrphaned));
        OnChanged(nameof(Subtitle));
        OnChanged(nameof(CanEdit));
        OnChanged(nameof(CanDelete));
        OnChanged(nameof(DeleteVisibility));
    }

    public void Revert(bool enabled)
    {
        _suppress = true;
        _enabled = enabled;
        _suppress = false;
        _busy = false;
        OnChanged(nameof(Enabled));
        OnChanged(nameof(StateText));
        OnChanged(nameof(CanEdit));
        OnChanged(nameof(CanDelete));
        OnChanged(nameof(DeleteVisibility));
    }

    internal static string RunOrphanPathReadOnlyBenchmark()
    {
        return RunOrphanPathReadOnlyBenchmarkPhase();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

}
