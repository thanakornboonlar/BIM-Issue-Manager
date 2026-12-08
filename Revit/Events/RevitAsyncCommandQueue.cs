using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Autodesk.Revit.UI;

namespace BIMIssueManager.AddIn.Revit.Events
{
    /// <summary>
    /// Marshals WinForms UI actions safely onto Revit's API idle thread via ExternalEvent.
    /// </summary>
    internal sealed class RevitAsyncCommandQueue : IExternalEventHandler
    {
        private readonly ConcurrentQueue<Action<UIApplication>> _queue = new ConcurrentQueue<Action<UIApplication>>();
        private ExternalEvent _externalEvent;
        private readonly object _initLock = new object();

        public bool IsInitialized => _externalEvent != null;

        public void Initialize()
        {
            EnsureExternalEvent();
            if (_externalEvent != null && !_queue.IsEmpty)
            {
                TryRaise();
            }
        }

        public void Enqueue(Action<UIApplication> work)
        {
            if (work == null)
            {
                return;
            }

            EnsureExternalEvent();
            _queue.Enqueue(work);
            TryRaise();
        }

        public void Clear()
        {
            while (_queue.TryDequeue(out _))
            {
            }
        }

        private void TryRaise()
        {
            try
            {
                _externalEvent?.Raise();
            }
            catch
            {
            }
        }

        public Task<T> EnqueueAsync<T>(Func<UIApplication, T> work)
        {
            if (work == null)
            {
                throw new ArgumentNullException(nameof(work));
            }

            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Enqueue(uiApp =>
            {
                try
                {
                    tcs.TrySetResult(work(uiApp));
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
            return tcs.Task;
        }

        public void Execute(UIApplication app)
        {
            while (_queue.TryDequeue(out var work))
            {
                try
                {
                    work(app);
                }
                catch
                {
                    // Individual callbacks handle reporting via TaskCompletionSource or Action<HostJumpResult>.
                }
            }
        }

        public string GetName() => "BIM Issue Manager Revit Command Queue";

        private void EnsureExternalEvent()
        {
            if (_externalEvent != null)
            {
                return;
            }

            lock (_initLock)
            {
                if (_externalEvent == null)
                {
                    try
                    {
                        _externalEvent = ExternalEvent.Create(this);
                    }
                    catch
                    {
                        // ExternalEvent.Create throws outside a valid Revit API context;
                        // queued work will be raised once Initialize() succeeds inside API context.
                    }
                }
            }
        }
    }
}
