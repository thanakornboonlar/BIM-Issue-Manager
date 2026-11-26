using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Viewpoints
{
    internal enum NwfDocumentSaveEligibility
    {
        UntitledOrUnavailable = 0,
        EligibleNwf = 1,
        ReadOnlyOrNwd = 2
    }

    /// <summary>
    /// Tracks Navisworks document mutations (Saved Viewpoints, Clash Status syncs)
    /// that require saving the host .nwf file, and coordinates optional debounced auto-save.
    /// </summary>
    internal sealed class NwfAutoSaveCoordinator : IDisposable
    {
        private readonly Func<AppSettings> _settingsProvider;
        private readonly Func<string> _documentPathProvider;
        private readonly Func<bool> _canAutoSaveNowProvider;
        private readonly Func<bool> _saveDocumentAction;
        private readonly HashSet<Guid> _pendingIssueIds = new HashSet<Guid>();
        private readonly Timer _countdownTimer;

        private bool _hasUnscopedPendingMutation;
        private int _batchDepth;
        private bool _batchTouched;
        private bool _isPaused;
        private bool _isSaving;
        private int _countdownSecondsRemaining;
        private string _lastSaveError = string.Empty;
        private DateTime? _lastSavedLocalTime;
        private NwfDocumentSaveEligibility _eligibility = NwfDocumentSaveEligibility.UntitledOrUnavailable;
        private bool _disposed;

        public NwfAutoSaveCoordinator(
            Func<AppSettings> settingsProvider,
            Func<string> documentPathProvider,
            Func<bool> canAutoSaveNowProvider,
            Func<bool> saveDocumentAction,
            bool enableUiTimer = true)
        {
            _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
            _documentPathProvider = documentPathProvider ?? throw new ArgumentNullException(nameof(documentPathProvider));
            _canAutoSaveNowProvider = canAutoSaveNowProvider ?? (() => true);
            _saveDocumentAction = saveDocumentAction ?? throw new ArgumentNullException(nameof(saveDocumentAction));

            if (enableUiTimer)
            {
                _countdownTimer = new Timer
                {
                    Interval = 1000,
                    Enabled = false
                };
                _countdownTimer.Tick += (sender, args) => OnTimerTick();
            }
        }

        public event EventHandler StateChanged;

        public int PendingCount => _pendingIssueIds.Count > 0
            ? _pendingIssueIds.Count
            : (_hasUnscopedPendingMutation ? 1 : 0);

        public bool HasPendingChanges => _pendingIssueIds.Count > 0 || _hasUnscopedPendingMutation;

        public bool IsCountingDown => _countdownSecondsRemaining > 0;

        public int CountdownSecondsRemaining => _countdownSecondsRemaining;

        public bool IsPaused => _isPaused;

        public string LastSaveError => _lastSaveError ?? string.Empty;

        public DateTime? LastSavedLocalTime => _lastSavedLocalTime;

        public NwfDocumentSaveEligibility Eligibility => _eligibility;

        public bool IsIssuePending(Guid issueId)
        {
            return issueId != Guid.Empty && _pendingIssueIds.Contains(issueId);
        }

        public static NwfDocumentSaveEligibility EvaluateDocumentEligibility(
            string filePath,
            bool isReadOnlyOverride = false)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return NwfDocumentSaveEligibility.UntitledOrUnavailable;
            }

            string ext;
            try
            {
                ext = Path.GetExtension(filePath.Trim());
            }
            catch (ArgumentException)
            {
                return NwfDocumentSaveEligibility.UntitledOrUnavailable;
            }

            if (!string.Equals(ext, ".nwf", StringComparison.OrdinalIgnoreCase))
            {
                return NwfDocumentSaveEligibility.ReadOnlyOrNwd;
            }

            if (isReadOnlyOverride)
            {
                return NwfDocumentSaveEligibility.ReadOnlyOrNwd;
            }

            try
            {
                if (File.Exists(filePath)
                    && (File.GetAttributes(filePath) & FileAttributes.ReadOnly) != 0)
                {
                    return NwfDocumentSaveEligibility.ReadOnlyOrNwd;
                }
            }
            catch (IOException)
            {
                return NwfDocumentSaveEligibility.ReadOnlyOrNwd;
            }
            catch (UnauthorizedAccessException)
            {
                return NwfDocumentSaveEligibility.ReadOnlyOrNwd;
            }

            return NwfDocumentSaveEligibility.EligibleNwf;
        }

        public void RefreshDocumentContext(string filePath, bool isReadOnlyOverride = false)
        {
            if (_disposed)
            {
                return;
            }

            var nextEligibility = EvaluateDocumentEligibility(filePath, isReadOnlyOverride);
            if (_eligibility != nextEligibility)
            {
                _eligibility = nextEligibility;
                if (_eligibility != NwfDocumentSaveEligibility.EligibleNwf)
                {
                    StopCountdown();
                }

                RaiseStateChanged();
            }
        }

        public void MarkIssuePending(Guid issueId)
        {
            if (_disposed)
            {
                return;
            }

            if (issueId != Guid.Empty)
            {
                _pendingIssueIds.Add(issueId);
            }
            else
            {
                _hasUnscopedPendingMutation = true;
            }

            _lastSaveError = string.Empty;
            if (_batchDepth > 0)
            {
                _batchTouched = true;
                return;
            }

            ScheduleOrResetDebounce();
            RaiseStateChanged();
        }

        public void MarkIssuesPending(IEnumerable<Guid> issueIds)
        {
            if (_disposed || issueIds == null)
            {
                return;
            }

            var added = false;
            foreach (var id in issueIds)
            {
                if (id != Guid.Empty && _pendingIssueIds.Add(id))
                {
                    added = true;
                }
            }

            if (!added)
            {
                return;
            }

            _lastSaveError = string.Empty;
            if (_batchDepth > 0)
            {
                _batchTouched = true;
                return;
            }

            ScheduleOrResetDebounce();
            RaiseStateChanged();
        }

        public void MarkUnscopedPending()
        {
            if (_disposed)
            {
                return;
            }

            _hasUnscopedPendingMutation = true;
            _lastSaveError = string.Empty;
            if (_batchDepth > 0)
            {
                _batchTouched = true;
                return;
            }

            ScheduleOrResetDebounce();
            RaiseStateChanged();
        }

        public void BeginBatch()
        {
            if (_disposed)
            {
                return;
            }

            _batchDepth++;
            StopCountdown();
        }

        public void EndBatch(bool allowBatchAutoSave = true)
        {
            if (_disposed)
            {
                return;
            }

            if (_batchDepth > 0)
            {
                _batchDepth--;
            }

            if (_batchDepth > 0)
            {
                return;
            }

            if (!_batchTouched)
            {
                return;
            }

            _batchTouched = false;
            var settings = SafeGetSettings();
            RefreshDocumentContext(_documentPathProvider());

            if (allowBatchAutoSave
                && HasPendingChanges
                && !_isPaused
                && _eligibility == NwfDocumentSaveEligibility.EligibleNwf
                && settings.AutoSaveNwfEnabled
                && settings.AutoSaveNwfMode == NwfAutoSaveMode.BatchOnly
                && SafeCanAutoSaveNow())
            {
                TrySaveNow(out _);
                return;
            }

            ScheduleOrResetDebounce();
            RaiseStateChanged();
        }

        public void PauseAutoSave()
        {
            if (_disposed)
            {
                return;
            }

            _isPaused = true;
            StopCountdown();
            RaiseStateChanged();
        }

        public void ResumeAutoSave()
        {
            if (_disposed)
            {
                return;
            }

            _isPaused = false;
            _lastSaveError = string.Empty;
            ScheduleOrResetDebounce();
            RaiseStateChanged();
        }

        public void RefreshFromSettings()
        {
            if (_disposed)
            {
                return;
            }

            RefreshDocumentContext(_documentPathProvider());
            var settings = SafeGetSettings();
            if (!settings.AutoSaveNwfEnabled || settings.AutoSaveNwfMode == NwfAutoSaveMode.BatchOnly)
            {
                StopCountdown();
            }
            else if (HasPendingChanges && !_isPaused)
            {
                ScheduleOrResetDebounce();
            }

            RaiseStateChanged();
        }

        public bool TrySaveNow(out string error)
        {
            error = string.Empty;
            if (_disposed || _isSaving)
            {
                return false;
            }

            var path = _documentPathProvider();
            _eligibility = EvaluateDocumentEligibility(path);
            if (_eligibility != NwfDocumentSaveEligibility.EligibleNwf)
            {
                StopCountdown();
                error = _eligibility == NwfDocumentSaveEligibility.ReadOnlyOrNwd
                    ? "Active document is read-only or not an .nwf file."
                    : "Active document is not saved to disk yet.";
                RaiseStateChanged();
                return false;
            }

            _isSaving = true;
            StopCountdown();
            try
            {
                var saved = _saveDocumentAction();
                if (!saved)
                {
                    _lastSaveError = "Save was declined or skipped.";
                    error = _lastSaveError;
                    RaiseStateChanged();
                    return false;
                }

                ClearPendingState();
                _lastSavedLocalTime = DateTime.Now;
                _lastSaveError = string.Empty;
                RaiseStateChanged();
                return true;
            }
            catch (Exception ex) when (IsRecoverableSaveException(ex))
            {
                _lastSaveError = ex.Message;
                error = ex.Message;
                RaiseStateChanged();
                return false;
            }
            finally
            {
                _isSaving = false;
            }
        }

        public void MarkDocumentSavedExternally()
        {
            if (_disposed)
            {
                return;
            }

            ClearPendingState();
            StopCountdown();
            _lastSaveError = string.Empty;
            _lastSavedLocalTime = DateTime.Now;
            RefreshDocumentContext(_documentPathProvider());
            RaiseStateChanged();
        }

        public void Reset()
        {
            if (_disposed)
            {
                return;
            }

            StopCountdown();
            ClearPendingState();
            _batchDepth = 0;
            _batchTouched = false;
            _isPaused = false;
            _lastSaveError = string.Empty;
            _lastSavedLocalTime = null;
            _eligibility = NwfDocumentSaveEligibility.UntitledOrUnavailable;
            RaiseStateChanged();
        }

        internal void SimulateTickForTest()
        {
            OnTimerTick();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_countdownTimer != null)
            {
                try
                {
                    _countdownTimer.Stop();
                    _countdownTimer.Dispose();
                }
                catch
                {
                }
            }
        }

        private void OnTimerTick()
        {
            if (_disposed || _isSaving)
            {
                return;
            }

            var settings = SafeGetSettings();
            if (!settings.AutoSaveNwfEnabled
                || settings.AutoSaveNwfMode == NwfAutoSaveMode.BatchOnly
                || _isPaused
                || !HasPendingChanges
                || _eligibility != NwfDocumentSaveEligibility.EligibleNwf)
            {
                StopCountdown();
                RaiseStateChanged();
                return;
            }

            if (_countdownSecondsRemaining > 1)
            {
                _countdownSecondsRemaining--;
                RaiseStateChanged();
                return;
            }

            if (!SafeCanAutoSaveNow())
            {
                // Hold at 1 second while a modal dialog or edit operation is active.
                _countdownSecondsRemaining = 1;
                RaiseStateChanged();
                return;
            }

            TrySaveNow(out _);
        }

        private void ScheduleOrResetDebounce()
        {
            if (!HasPendingChanges)
            {
                StopCountdown();
                return;
            }

            var settings = SafeGetSettings();
            RefreshDocumentContext(_documentPathProvider());
            if (!settings.AutoSaveNwfEnabled
                || _isPaused
                || _eligibility != NwfDocumentSaveEligibility.EligibleNwf)
            {
                StopCountdown();
                return;
            }

            var delaySeconds = settings.GetAutoSaveNwfDelaySeconds();
            if (delaySeconds <= 0)
            {
                StopCountdown();
                return;
            }

            _countdownSecondsRemaining = delaySeconds;
            if (_countdownTimer != null && !_countdownTimer.Enabled)
            {
                _countdownTimer.Start();
            }
        }

        private void StopCountdown()
        {
            _countdownSecondsRemaining = 0;
            if (_countdownTimer != null && _countdownTimer.Enabled)
            {
                _countdownTimer.Stop();
            }
        }

        private void ClearPendingState()
        {
            _pendingIssueIds.Clear();
            _hasUnscopedPendingMutation = false;
            _isPaused = false;
        }

        private AppSettings SafeGetSettings()
        {
            try
            {
                return _settingsProvider() ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }

        private bool SafeCanAutoSaveNow()
        {
            try
            {
                return _canAutoSaveNowProvider();
            }
            catch
            {
                return false;
            }
        }

        private void RaiseStateChanged()
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        private static bool IsRecoverableSaveException(Exception ex)
        {
            return ex is IOException
                || ex is UnauthorizedAccessException
                || ex is ExternalException
                || ex is InvalidOperationException
                || ex is NotSupportedException;
        }
    }
}
