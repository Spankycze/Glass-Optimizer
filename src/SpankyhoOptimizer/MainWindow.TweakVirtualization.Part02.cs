using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{


    private sealed partial class TweakVirtualRowViewModel : INotifyPropertyChanged
    {
        private readonly TweakDefinition? _source;
        private readonly Action<TweakDefinition>? _changed;
        private TweakViewMode _mode;
        private bool _pending;
        private readonly bool _glassFeatured;
        private readonly bool _invertDisplay;
        private bool _suppress;
        private string _verdict = string.Empty;
        private string _meta = string.Empty;
        private string _policyDetail = string.Empty;
        private bool _canEdit;
        // Native WinUI brush resource lookups should not run for every
        // deferred tweak row during the cold page-root build. Materialize
        // defaults only when a visible template actually binds them.
        private Brush? _badgeBrush;
        private string _statusText = string.Empty;
        private string _statusBrushResource = string.Empty;
        private Brush? _statusBrush;
        private int _lastSourceRevision = -1;
        private int _lastRevalidationRevision = -1;
        private TweakViewMode _lastRefreshMode;
        private bool _refreshInitialized;

        private TweakVirtualRowViewModel(string header)
        {
            HeaderText = header.ToUpperInvariant();
            HeaderVisibility = Visibility.Visible;
            CardVisibility = Visibility.Collapsed;
        }

        public TweakVirtualRowViewModel(TweakDefinition source, TweakViewMode mode, Action<TweakDefinition> changed, ImageSource iconSource, bool deferInitialRefresh = false)
        {
            _source = source; _changed = changed; _mode = mode;
            _glassFeatured = _themeSection == "system" && GlassSystemOrder(source) < 8;
            _invertDisplay = _glassFeatured && (source.Id is "ui.taskanim" or "ui.transparency" or "sys.gamedvr");
            HeaderVisibility = Visibility.Collapsed;
            CardVisibility = Visibility.Visible;
            Name = source.Name; Description = source.Description;
            RestartVisibility = source.RestartRequired ? Visibility.Visible : Visibility.Collapsed;
            IconSource = iconSource;
            if (!deferInitialRefresh) Refresh(mode);
        }

        public static TweakVirtualRowViewModel Header(string text) => new(text);
        public TweakDefinition? Source => _source;
        public string HeaderText { get; } = string.Empty;
        public Visibility HeaderVisibility { get; }
        public Visibility CardVisibility { get; }
        public string Name { get; } = string.Empty;
        public string Description { get; } = string.Empty;
        public string DisplayName => !_glassFeatured ? Name : _source?.Id switch
        {
            "ui.taskanim" => "Animace taskbaru", "ui.transparency" => "Průhlednost",
            "sys.gamedvr" => "Záznam na pozadí",
            "privacy.telemetry" => "Omezit telemetrii", "privacy.adid" => "Vypnout reklamní ID",
            "privacy.tailored" => "Vypnout přizpůsobený obsah", "privacy.activity" => "Vypnout historii aktivit", _ => Name
        };
        public string DisplayDescription => !_glassFeatured ? Description : _source?.Id switch
        {
            "ui.taskanim" => "Zapne nebo vypne animace hlavního panelu Windows.",
            "ui.transparency" => "Povolí průhledné efekty v prostředí Windows.",
            "sys.gamedvr" => "Povolí nebo zakáže záznam herních klipů na pozadí.",
            "privacy.telemetry" => "Omezí odesílání diagnostických dat společnosti Microsoft.",
            "privacy.adid" => "Zakáže používání reklamního identifikátoru pro personalizaci reklam.",
            "privacy.tailored" => "Vypne přizpůsobený obsah založený na diagnostických datech.",
            "privacy.activity" => "Zabrání odesílání historie vaší aktivity do cloudu.", _ => Description
        };
        public bool DisplayPending { get => _invertDisplay ? !Pending : Pending; set => Pending = _invertDisplay ? !value : value; }
        public Visibility RestartVisibility { get; }
        public ImageSource? IconSource { get; }
        public Brush CardBackground => _darkTheme && (_glassFeatured || _source?.Section is "system" or "privacy") ? ThemeColor(0,0,0,0) : SectionCardBackgroundBrush();
        public Brush CardBorder => SectionBorderBrush();
        public Brush TextPrimary => TextPrimaryBrush();
        public Brush TextSecondary => TextSecondaryBrush();
        public Brush Accent => AccentBrush();
        public Brush AccentSoft => AccentSoftBrush();
        public string Verdict => _verdict;
        public string Meta => _meta;
        public string PolicyDetail => _policyDetail;
        public Brush BadgeBrush => _badgeBrush ??= AccentBrush();
        public string StatusText => _statusText;
        public Brush StatusBrush => _statusBrush ??= AccentBrush();
        public bool CanEdit => _canEdit;
        public Visibility DetailVisibility => _darkTheme && (_glassFeatured || _source?.Section is "system" or "privacy") ? Visibility.Collapsed : Visibility.Visible;
        public string RowDetail => $"{StatusText}\n{Meta}\n{PolicyDetail}";
        public string ToggleStateText => DisplayPending ? "ON" : "OFF";

        public bool Pending
        {
            get => _pending;
            set
            {
                if (_pending == value) return;
                _pending = value; OnChanged(); OnChanged(nameof(ToggleStateText)); OnChanged(nameof(DisplayPending));
                if (_suppress || _source == null) return;
                var live = TweakPolicyService.Evaluate(_source, _mode);
                if (!live.CanEdit || !_source.IsLoaded || _source.IsBusy)
                {
                    // An async policy/working-state update can invalidate a
                    // click after WinUI toggles visually. Roll back every
                    // bound representation, including the ON/OFF label.
                    _pending = _source.Pending;
                    OnChanged();
                    OnChanged(nameof(ToggleStateText));
                    OnChanged(nameof(DisplayPending));
                    return;
                }
                _source.Pending = value;
                _changed?.Invoke(_source);
            }
        }
    }
}

