using System;
using System.Diagnostics;
using System.IO;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private sealed class Checkpoints : IDisposable
        {
            private readonly Action<string> previousMedia = MediaJournal.TestCheckpoint;
            private readonly Action<string> previousStorage = StorageRecovery.TestCheckpoint;

            internal Checkpoints(Action<string> media, Action<string> storage = null)
            {
                MediaJournal.TestCheckpoint = media;
                StorageRecovery.TestCheckpoint = storage;
            }

            public void Dispose()
            {
                MediaJournal.TestCheckpoint = previousMedia;
                StorageRecovery.TestCheckpoint = previousStorage;
            }
        }

        private static Process StartWorker(Scope scope, string mode, string argument)
        {
            var info = new ProcessStartInfo(typeof(Program).Assembly.Location,
                mode + " \"" + scope.Root + "\" " + argument) { UseShellExecute = false, CreateNoWindow = true };
            var scratch = Path.Combine(scope.Root, "worker-temp");
            Directory.CreateDirectory(scratch);
            info.EnvironmentVariables["TEMP"] = scratch;
            info.EnvironmentVariables["TMP"] = scratch;
            info.EnvironmentVariables["BIM_REGRESSION_WORKER_ROOT"] = scope.Root;
            return Process.Start(info);
        }

        private static void StopWorker(Process child)
        {
            try
            {
                if (!child.HasExited) child.Kill();
            }
            catch (InvalidOperationException) when (child.HasExited)
            {
                // A worker released by the parent can exit between the check and Kill.
            }
            if (!child.WaitForExit(5000)) throw new TimeoutException("Worker did not exit, PID " + child.Id);
        }
    }
}
