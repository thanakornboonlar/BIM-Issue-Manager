using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Xml;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    internal static class CloudSyncQuarantinePolicy
    {
        internal const int Threshold = 3;

        internal static bool IsPermanentPackageError(Exception error)
        {
            if (error is CloudPackageHttpException httpError)
                return httpError.StatusCode == 400 || httpError.StatusCode == 404 ||
                    httpError.StatusCode == 410 || httpError.StatusCode == 422;
            return error is InvalidDataException || error is XmlException || error is FormatException;
        }
    }

    internal sealed class CloudPackageHttpException : InvalidOperationException
    {
        internal int StatusCode { get; }

        internal CloudPackageHttpException(int statusCode, string reason)
            : base("R2 package download failed: HTTP " + statusCode + " " + reason)
        {
            StatusCode = statusCode;
        }
    }

    internal sealed class CloudSyncQuarantineStore
    {
        private readonly string _path;
        private readonly string _mutexName;

        internal CloudSyncQuarantineStore(string path, Guid scopeId)
        {
            _path = path;
            _mutexName = @"Local\BIMIssueManager.CloudQuarantine." + scopeId.ToString("N");
        }

        internal IReadOnlyList<CloudSyncQuarantineEntry> Read()
        {
            try
            {
                return Load();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException || ex is XmlException)
            {
                return Array.Empty<CloudSyncQuarantineEntry>();
            }
        }

        internal bool IsQuarantined(string packageId) =>
            Read().Any(item => item.IsQuarantined && SamePackage(item, packageId));

        internal CloudSyncQuarantineEntry RecordPermanentFailure(string packageId, DateTime? createdAtUtc, string error, DateTime nowUtc)
        {
            return Update(items =>
            {
                var entry = items.Find(item => SamePackage(item, packageId));
                if (entry == null)
                {
                    entry = new CloudSyncQuarantineEntry { PackageId = packageId, CreatedAtUtc = createdAtUtc, FirstFailedAtUtc = nowUtc };
                    items.Add(entry);
                }
                entry.CreatedAtUtc = entry.CreatedAtUtc ?? createdAtUtc;
                entry.FailureCount = Math.Min(entry.FailureCount + 1, CloudSyncQuarantinePolicy.Threshold);
                entry.LastFailedAtUtc = nowUtc;
                entry.LastError = error ?? string.Empty;
                if (entry.FailureCount >= CloudSyncQuarantinePolicy.Threshold)
                {
                    entry.IsQuarantined = true;
                    entry.QuarantinedAtUtc = entry.QuarantinedAtUtc ?? nowUtc;
                }
                return entry;
            });
        }

        internal void ClearPackage(string packageId)
        {
            if (Read().Any(item => SamePackage(item, packageId)))
                Update(items => items.RemoveAll(item => SamePackage(item, packageId)));
        }

        internal bool ClearQuarantine(Action<DateTime?> rewind)
        {
            if (!Read().Any(item => item.IsQuarantined))
                return false;
            return Update(items =>
            {
                var quarantined = items.Where(item => item.IsQuarantined).ToList();
                if (quarantined.Count == 0) return false;
                var earliest = quarantined.Min(item => item.CreatedAtUtc ?? DateTime.MinValue);
                rewind(earliest.Ticks >= TimeSpan.TicksPerMillisecond ? earliest.AddMilliseconds(-1) : (DateTime?)null);
                items.RemoveAll(item => item.IsQuarantined);
                return true;
            });
        }

        private static bool SamePackage(CloudSyncQuarantineEntry item, string id) =>
            string.Equals(item.PackageId, id, StringComparison.OrdinalIgnoreCase);

        private List<CloudSyncQuarantineEntry> Load()
        {
            try
            {
                using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return (List<CloudSyncQuarantineEntry>)new DataContractJsonSerializer(typeof(List<CloudSyncQuarantineEntry>)).ReadObject(stream)
                    ?? new List<CloudSyncQuarantineEntry>();
            }
            catch (FileNotFoundException) { return new List<CloudSyncQuarantineEntry>(); }
            catch (DirectoryNotFoundException) { return new List<CloudSyncQuarantineEntry>(); }
        }

        private T Update<T>(Func<List<CloudSyncQuarantineEntry>, T> mutate)
        {
            using var mutex = new Mutex(false, _mutexName);
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(5)))
                    throw new IOException("Timed out waiting for the Cloud quarantine store.");
            }
            catch (AbandonedMutexException) { }
            try
            {
                var items = Load();
                var result = mutate(items);
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        new DataContractJsonSerializer(typeof(List<CloudSyncQuarantineEntry>)).WriteObject(stream, items);
                        stream.Flush(true);
                    }
                    if (File.Exists(_path)) File.Replace(temporary, _path, null);
                    else File.Move(temporary, _path);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
                return result;
            }
            finally { mutex.ReleaseMutex(); }
        }
    }
}
