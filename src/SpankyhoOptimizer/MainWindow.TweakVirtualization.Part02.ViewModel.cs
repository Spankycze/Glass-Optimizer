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

    private sealed partial class TweakVirtualRowViewModel
    {
        public void Refresh(TweakViewMode mode, bool force = false)
        {
            if (_source == null) return;
            _mode = mode;
            int sourceRevision = _source.Revision;
            int revalidationRevision = WindowsBuildRevalidationService.Revision;
            if (!force && _refreshInitialized && _lastRefreshMode == mode && _lastSourceRevision == sourceRevision && _lastRevalidationRevision == revalidationRevision)
                return;

            _refreshInitialized = true;
            _lastRefreshMode = mode;
            _lastSourceRevision = sourceRevision;
            _lastRevalidationRevision = revalidationRevision;

            var policy = TweakPolicyService.Evaluate(_source, mode);
            string newVerdict = policy.Verdict;
            string newPolicyDetail = policy.Detail;
            bool newCanEdit = policy.CanEdit && !_source.IsBusy;
            string newMeta = mode == TweakViewMode.Diagnostics || !_source.IsLoaded
                ? policy.Detail
                : TweakVerificationMeta(_source);

            bool verdictChanged = !string.Equals(_verdict, newVerdict, StringComparison.Ordinal);
            bool detailChanged = !string.Equals(_policyDetail, newPolicyDetail, StringComparison.Ordinal);
            bool canEditChanged = _canEdit != newCanEdit;
            bool metaChanged = !string.Equals(_meta, newMeta, StringComparison.Ordinal);

            if (verdictChanged || force)
            {
                _verdict = newVerdict;
                // A forced row refresh may follow a theme change even when
                // the verdict text is identical. Rebind its current brush.
                _badgeBrush = UiBrush(newVerdict == "Recommended"
                    ? "SpankySuccessBrush"
                    : newVerdict is "Advanced" or "Needs attention" or "Requires elevation" or "Requires restart"
                        ? "SpankyWarningBrush" : "SpankyAccentBrush");
            }
            if (detailChanged) _policyDetail = newPolicyDetail;
            if (canEditChanged) _canEdit = newCanEdit;
            if (metaChanged) _meta = newMeta;

            var uiState = TweakUiState(_source);
            string newStatusText = uiState.Text;
            bool statusChanged = !string.Equals(_statusText, newStatusText, StringComparison.Ordinal);
            bool statusBrushChanged = !string.Equals(_statusBrushResource, uiState.Resource,
                StringComparison.Ordinal);
            if (statusChanged) _statusText = newStatusText;
            if (statusBrushChanged || force || _statusBrush == null)
            {
                // A policy can change semantic color WITHOUT changing the
                // Czech status string. Also refresh theme resources on a
                // forced row repaint without performing a brush lookup on
                // every otherwise unchanged row.
                _statusBrushResource = uiState.Resource;
                _statusBrush = UiBrush(uiState.Resource);
            }

            bool pendingChanged = _pending != _source.Pending;
            if (pendingChanged)
            {
                _suppress = true;
                _pending = _source.Pending;
                _suppress = false;
            }

            if (verdictChanged) OnChanged(nameof(Verdict));
            if (verdictChanged || force) OnChanged(nameof(BadgeBrush));
            if (detailChanged) OnChanged(nameof(PolicyDetail));
            if (detailChanged || metaChanged || statusChanged) OnChanged(nameof(RowDetail));
            if (canEditChanged) OnChanged(nameof(CanEdit));
            if (metaChanged) OnChanged(nameof(Meta));
            if (statusChanged) OnChanged(nameof(StatusText));
            if (statusChanged || statusBrushChanged || force) OnChanged(nameof(StatusBrush));
            if (pendingChanged) { OnChanged(nameof(Pending)); OnChanged(nameof(ToggleStateText)); OnChanged(nameof(DisplayPending)); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnChanged([CallerMemberName] string? name = null)
        {
            var handlers = PropertyChanged;
            if (handlers == null) return;

            var args = new PropertyChangedEventArgs(name);
            foreach (PropertyChangedEventHandler handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(this, args);
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    // WinUI virtualization can leave a native binding delegate attached
                    // briefly after its element has been recycled. Drop only that stale
                    // subscriber instead of aborting the whole row refresh.
                    PropertyChanged -= handler;
                }
                catch (ObjectDisposedException)
                {
                    PropertyChanged -= handler;
                }
            }
        }
    }
}

