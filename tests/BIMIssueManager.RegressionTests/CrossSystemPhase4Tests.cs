using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunCrossSystemPhase4Tests()
        {
            RunPure("R10 compares desktop versions numerically across all four parts", () =>
            {
                True(CloudClientVersionHandshake.CompareVersions("3.4.1.10", "3.4.1.2") > 0, "Numeric Build comparison");
                True(CloudClientVersionHandshake.CompareVersions("3.9.9.99", "4.0.0.0") < 0, "Major comparison");
                True(CloudClientVersionHandshake.CompareVersions("3.9.9.99", "3.10.0.0") < 0, "Minor comparison");
                True(CloudClientVersionHandshake.CompareVersions("3.9.10.1", "3.9.9.99") > 0, "Patch comparison");
                Equal(0, CloudClientVersionHandshake.CompareVersions("3.4.1.1", "3.4.1.1"));
                Throws<ArgumentException>(() => CloudClientVersionHandshake.CompareVersions("3.4.1", "3.4.1.1"));
            });

            RunPure("R10 evaluates installed schema and client compatibility without requiring metadata from older portals", () =>
            {
                var schema = IssueDatabase.CurrentSchemaVersion;
                Equal(schema, CloudClientVersionHandshake.SchemaVersion);
                var limits = new CloudPingResponseDto
                {
                    Ok = true,
                    MinSupportedClientVersion = "3.4.1.1", LatestClientVersion = "3.9.0.10",
                    MinSupportedSchemaVersion = schema - 1, LatestSchemaVersion = schema
                };
                CloudClientUpdateStatus Evaluate(string version, int versionOfSchema) =>
                    CloudClientVersionHandshake.Evaluate(version, versionOfSchema, limits);

                Equal(CloudClientUpdateStatus.UpToDate, Evaluate("3.9.0.10", schema));
                Equal(CloudClientUpdateStatus.UpdateRecommended, Evaluate("3.9.0.9", schema));
                Equal(CloudClientUpdateStatus.UpdateRequired, Evaluate("3.4.1.0", schema));
                Equal(CloudClientUpdateStatus.UpdateRecommended, Evaluate("3.9.0.10", schema - 1));
                Equal(CloudClientUpdateStatus.UpdateRequired, Evaluate("3.9.0.10", schema - 2));
                var legacy = CloudSyncClient.TryDeserialize<CloudPingResponseDto>("{\"ok\":true}");
                Equal(CloudClientUpdateStatus.UpToDate,
                    CloudClientVersionHandshake.Evaluate(CloudClientVersionHandshake.ClientVersion, schema, legacy));
                var server = CloudSyncClient.TryDeserialize<CloudPingResponseDto>(
                    "{\"ok\":true,\"clientUpdateStatus\":\"update_required\",\"clientDownloadUrl\":\"https://portal.example.test/download\"}");
                Equal(CloudClientUpdateStatus.UpdateRequired,
                    CloudClientVersionHandshake.Evaluate(CloudClientVersionHandshake.ClientVersion, schema, server));
                Equal("https://portal.example.test/download", server.ClientDownloadUrl);
            });

            RunPure("R10 Cloud Sync auth adds the assembly version, database schema, and host headers once", () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://handshake.example.test/api/cloud-sync/ping");
                CloudSyncClient.ApplyAuth(request, "test-token");
                CloudSyncClient.ApplyAuth(request, null);
                var version = request.Headers.GetValues("X-BIM-Client-Version").Single();
                Equal(typeof(CloudClientVersionHandshake).Assembly.GetName().Version.ToString(4), version);
                Equal(IssueDatabase.CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture),
                    request.Headers.GetValues("X-BIM-Schema-Version").Single());
                Equal("Navisworks", request.Headers.GetValues("X-BIM-Client-Host").Single());
                Equal("Bearer", request.Headers.Authorization?.Scheme);
                Equal("test-token", request.Headers.Authorization?.Parameter);
            });
        }
    }
}
