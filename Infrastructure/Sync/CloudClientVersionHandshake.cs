using System;
using System.Globalization;
using System.Net.Http;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    internal enum CloudClientUpdateStatus
    {
        UpToDate,
        UpdateRecommended,
        UpdateRequired
    }

    internal static class CloudClientVersionHandshake
    {
#if BIM_REVIT_ADDIN
        internal const string ClientHost = "Revit";
#else
        internal const string ClientHost = "Navisworks";
#endif
        internal static readonly string ClientVersion = Normalize(typeof(CloudClientVersionHandshake).Assembly.GetName().Version);
        internal static int SchemaVersion => IssueDatabase.CurrentSchemaVersion;

        private static string Normalize(Version version) =>
            version == null ? "0.0.0.0" : new Version(version.Major, version.Minor,
                Math.Max(0, version.Build), Math.Max(0, version.Revision)).ToString(4);

        private static Version Parse(string value)
        {
            var parts = value?.Trim().Split('.');
            if (parts == null || parts.Length != 4) return null;
            foreach (var part in parts)
            {
                if (part.Length == 0 || part.Length > 10 ||
                    !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    return null;
            }
            return Version.TryParse(value.Trim(), out var parsed) ? parsed : null;
        }

        internal static int CompareVersions(string a, string b)
        {
            var left = Parse(a) ?? throw new ArgumentException("Expected a four-part version.", nameof(a));
            var right = Parse(b) ?? throw new ArgumentException("Expected a four-part version.", nameof(b));
            return left.CompareTo(right);
        }

        internal static CloudClientUpdateStatus Evaluate(string clientVersion, int schemaVersion, CloudPingResponseDto ping)
        {
            if (ping == null || !ping.Ok) return CloudClientUpdateStatus.UpToDate;
            var client = Parse(clientVersion);
            bool OlderThan(string other)
            {
                var target = Parse(other);
                return client != null && target != null && client < target;
            }

            if (string.Equals(ping.ClientUpdateStatus, "update_required", StringComparison.OrdinalIgnoreCase) ||
                OlderThan(ping.MinSupportedClientVersion) || (schemaVersion > 0 && schemaVersion < ping.MinSupportedSchemaVersion))
                return CloudClientUpdateStatus.UpdateRequired;
            if (string.Equals(ping.ClientUpdateStatus, "update_recommended", StringComparison.OrdinalIgnoreCase) ||
                OlderThan(ping.LatestClientVersion) || (schemaVersion > 0 && schemaVersion < ping.LatestSchemaVersion))
                return CloudClientUpdateStatus.UpdateRecommended;
            return CloudClientUpdateStatus.UpToDate;
        }

        internal static void AddHeaders(HttpRequestMessage request)
        {
            SetHeader(request, "X-BIM-Client-Version", ClientVersion);
            SetHeader(request, "X-BIM-Schema-Version", SchemaVersion.ToString(CultureInfo.InvariantCulture));
            SetHeader(request, "X-BIM-Client-Host", ClientHost);
        }

        private static void SetHeader(HttpRequestMessage request, string name, string value)
        {
            request.Headers.Remove(name);
            request.Headers.TryAddWithoutValidation(name, value);
        }
    }
}
