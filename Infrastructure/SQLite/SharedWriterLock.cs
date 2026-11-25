using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    // The live handle denies competing writers and deletion throughout the session.
    internal sealed class SharedWriterLock : IDisposable
    {
        private readonly FileStream stream;
        private readonly string identity;
        private SharedWriterLock(FileStream stream)
        {
            this.stream = stream;
            using (var p = Process.GetCurrentProcess())
                identity = "Owner=" + Environment.UserName + "\nMachine=" + Environment.MachineName
                    + "\nSessionId=" + Guid.NewGuid().ToString("N") + "\nProcessId=" + p.Id
                    + "\nProcessStartUtc=" + p.StartTime.ToUniversalTime().ToString("O")
                    + "\nAcquiredAtUtc=" + DateTime.UtcNow.ToString("O") + "\nHeartbeatUtc=";
        }

        internal static SharedWriterLock Acquire(string database)
        {
            var path = DatabaseStorageResolver.GetLockFilePath(database);
            FileStream handle;
            bool existing = false;
            try { handle = Open(path, FileMode.CreateNew); }
            catch (IOException e) when ((e.HResult & 65535) == 80 || (e.HResult & 65535) == 183)
            {
                existing = true;
                handle = Open(path, FileMode.Open);
            }
            try
            {
                if (existing) CheckPrevious(Read(handle));
                var result = new SharedWriterLock(handle);
                result.Beat();
                return result;
            }
            catch { handle.Dispose(); throw; }
        }

        private static FileStream Open(string path, FileMode mode) =>
            new FileStream(path, mode, FileAccess.ReadWrite, FileShare.Read, 4096, FileOptions.WriteThrough);

        private static string Read(FileStream handle)
        {
            if (handle.Length > 8192) throw new InvalidDataException("Invalid writer lock record.");
            handle.Position = 0;
            using (var reader = new StreamReader(handle, Encoding.UTF8, true, 1024, true))
                return reader.ReadToEnd();
        }

        internal static string Describe(string database)
        {
            try
            {
                using (var file = new FileStream(DatabaseStorageResolver.GetLockFilePath(database),
                    FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var lines = Read(file).Split('\n');
                    return Value(lines, "Owner") + " (" + Value(lines, "Machine") + ")";
                }
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
            catch (InvalidDataException) { return ""; }
        }

        private static string Value(string[] lines, string key) =>
            lines.FirstOrDefault(x => x.StartsWith(key + "=", StringComparison.Ordinal))?.Substring(key.Length + 1).Trim() ?? "";

        private static void CheckPrevious(string record)
        {
            if (record == "Released") return;
            var lines = record.Split('\n');
            var machine = Value(lines, "Machine");
            if (!Guid.TryParse(Value(lines, "SessionId"), out _) || machine.Length == 0
                || Value(lines, "Owner").Length == 0 || !Time(lines, "AcquiredAtUtc", out var acquired)
                || !Time(lines, "HeartbeatUtc", out var heartbeat) || heartbeat < acquired || heartbeat > DateTime.UtcNow.AddMinutes(1))
                throw new InvalidDataException("Invalid writer lock or clock mismatch. Check storage and owner clocks.");
            if (!int.TryParse(Value(lines, "ProcessId"), out var pid) || pid <= 0 || !Time(lines, "ProcessStartUtc", out var start))
                throw new InvalidDataException("Unknown writer identity. Close all writers before clearing the legacy lock.");
            if (string.Equals(machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using (var process = Process.GetProcessById(pid))
                        if (process.StartTime.ToUniversalTime() == start)
                            throw new IOException("The owning process is still running.");
                }
                catch (ArgumentException) { /* PID no longer exists. */ }
            }
            else if (DateTime.UtcNow - heartbeat <= DatabaseStorageResolver.StaleLockTimeout)
                throw new IOException("The remote writer heartbeat is still recent.");
        }

        private static bool Time(string[] lines, string key, out DateTime value) =>
            DateTime.TryParseExact(Value(lines, key), "O", CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out value) && value.Kind == DateTimeKind.Utc;

        private void Write(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            stream.Position = 0;
            stream.Write(bytes, 0, bytes.Length);
            stream.SetLength(bytes.Length);
            stream.Flush(true);
        }
        internal void Beat() => Write(identity + DateTime.UtcNow.ToString("O"));
        internal void Abandon() => stream.Dispose();
        public void Dispose()
        {
            try { Write("Released"); }
            finally { stream.Dispose(); }
        }
    }
}
