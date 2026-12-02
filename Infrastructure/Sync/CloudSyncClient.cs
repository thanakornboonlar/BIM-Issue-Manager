using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    [DataContract]
    internal sealed class CloudPingResponseDto
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = string.Empty;

        [DataMember(Name = "projectId")]
        public string ProjectId { get; set; } = string.Empty;

        [DataMember(Name = "buildingId")]
        public string BuildingId { get; set; } = string.Empty;

        [DataMember(Name = "label")]
        public string Label { get; set; } = string.Empty;

        [DataMember(Name = "serverTimeUtc")]
        public string ServerTimeUtc { get; set; } = string.Empty;

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudPushRequestDto
    {
        [DataMember(Name = "projectId")]
        public string ProjectId { get; set; } = string.Empty;

        [DataMember(Name = "buildingId")]
        public string BuildingId { get; set; } = string.Empty;

        [DataMember(Name = "sourceHostApp")]
        public string SourceHostApp { get; set; } = "Autodesk Navisworks";

        [DataMember(Name = "sourceModelName")]
        public string SourceModelName { get; set; } = string.Empty;

        [DataMember(Name = "actor")]
        public string Actor { get; set; } = string.Empty;

        [DataMember(Name = "issueCount")]
        public int IssueCount { get; set; }

        [DataMember(Name = "afterCount")]
        public int AfterCount { get; set; }

        [DataMember(Name = "summary")]
        public string Summary { get; set; } = string.Empty;

        [DataMember(Name = "packageId")]
        public string PackageId { get; set; } = string.Empty;

        [DataMember(Name = "packageBase64")]
        public string PackageBase64 { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudPushResponseDto
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = string.Empty;

        [DataMember(Name = "packageId")]
        public string PackageId { get; set; } = string.Empty;

        [DataMember(Name = "createdAtUtc")]
        public string CreatedAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudPullPackageDto
    {
        [DataMember(Name = "packageId")]
        public string PackageId { get; set; } = string.Empty;

        [DataMember(Name = "projectId")]
        public string ProjectId { get; set; } = string.Empty;

        [DataMember(Name = "buildingId")]
        public string BuildingId { get; set; } = string.Empty;

        [DataMember(Name = "sourceClient")]
        public string SourceClient { get; set; } = string.Empty;

        [DataMember(Name = "sourceHostApp")]
        public string SourceHostApp { get; set; } = string.Empty;

        [DataMember(Name = "sourceModelName")]
        public string SourceModelName { get; set; } = string.Empty;

        [DataMember(Name = "actor")]
        public string Actor { get; set; } = string.Empty;

        [DataMember(Name = "issueCount")]
        public int IssueCount { get; set; }

        [DataMember(Name = "summary")]
        public string Summary { get; set; } = string.Empty;

        [DataMember(Name = "packageBase64")]
        public string PackageBase64 { get; set; } = string.Empty;

        [DataMember(Name = "createdAtUtc")]
        public string CreatedAtUtc { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudPullResponseDto
    {
        [DataMember(Name = "mode")]
        public string Mode { get; set; } = string.Empty;

        [DataMember(Name = "serverTimeUtc")]
        public string ServerTimeUtc { get; set; } = string.Empty;

        [DataMember(Name = "packages")]
        public List<CloudPullPackageDto> Packages { get; set; } = new List<CloudPullPackageDto>();

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    /// <summary>
    /// HTTP client for direct Navisworks Desktop <-> Web Portal / Supabase Cloud Sync (/api/cloud-sync/*).
    /// Targets .NET Framework 4.8 using HttpClient + DataContractJsonSerializer + TLS 1.2.
    /// </summary>
    internal static class CloudSyncClient
    {
        private static readonly HttpClient SharedHttp;

        static CloudSyncClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            SharedHttp = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }

        public static CloudPingResponseDto Ping(string apiBaseUrl, string projectId, string buildingId, string token)
        {
            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(apiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/ping?projectId=" + Uri.EscapeDataString(projectId ?? string.Empty)
                + "&buildingId=" + Uri.EscapeDataString(buildingId ?? string.Empty);

            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                ApplyAuth(req, token);
                using (var resp = SharedHttp.SendAsync(req).GetAwaiter().GetResult())
                {
                    var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    var dto = TryDeserialize<CloudPingResponseDto>(body) ?? new CloudPingResponseDto();
                    if (!resp.IsSuccessStatusCode)
                    {
                        dto.Ok = false;
                        if (string.IsNullOrWhiteSpace(dto.Error))
                        {
                            dto.Error = "HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase;
                        }
                    }

                    return dto;
                }
            }
        }

        public static CloudPushResponseDto PushPackage(
            CloudSyncBinding binding,
            string packageFilePath,
            string sourceModelName,
            string actor,
            int issueCount,
            int afterCount,
            string summary,
            string packageId)
        {
            if (binding == null)
            {
                throw new ArgumentNullException(nameof(binding));
            }

            if (string.IsNullOrWhiteSpace(packageFilePath) || !File.Exists(packageFilePath))
            {
                throw new FileNotFoundException("Cloud sync package not found.", packageFilePath);
            }

            var bytes = File.ReadAllBytes(packageFilePath);
            var payload = new CloudPushRequestDto
            {
                ProjectId = binding.ProjectId,
                BuildingId = binding.BuildingId,
                SourceHostApp = "Autodesk Navisworks",
                SourceModelName = sourceModelName ?? string.Empty,
                Actor = actor ?? "BIM Coordinator",
                IssueCount = issueCount,
                AfterCount = afterCount,
                Summary = summary ?? string.Empty,
                PackageId = packageId ?? string.Empty,
                PackageBase64 = Convert.ToBase64String(bytes)
            };

            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/push";
            var json = Serialize(payload);

            using (var req = new HttpRequestMessage(HttpMethod.Post, url))
            {
                ApplyAuth(req, binding.Token);
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = SharedHttp.SendAsync(req).GetAwaiter().GetResult())
                {
                    var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    var dto = TryDeserialize<CloudPushResponseDto>(body) ?? new CloudPushResponseDto();
                    if (!resp.IsSuccessStatusCode || !dto.Ok)
                    {
                        var err = !string.IsNullOrWhiteSpace(dto.Error)
                            ? dto.Error
                            : ("HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase);
                        throw new InvalidOperationException("Cloud push failed: " + err);
                    }

                    return dto;
                }
            }
        }

        public static CloudPullResponseDto PullPackages(CloudSyncBinding binding, DateTime? sinceUtc)
        {
            if (binding == null)
            {
                throw new ArgumentNullException(nameof(binding));
            }

            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/pull?projectId=" + Uri.EscapeDataString(binding.ProjectId ?? string.Empty)
                + "&buildingId=" + Uri.EscapeDataString(binding.BuildingId ?? string.Empty)
                + "&client=navisworks";
            if (sinceUtc.HasValue)
            {
                url += "&since=" + Uri.EscapeDataString(sinceUtc.Value.ToUniversalTime().ToString("o"));
            }

            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                ApplyAuth(req, binding.Token);
                using (var resp = SharedHttp.SendAsync(req).GetAwaiter().GetResult())
                {
                    var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    var dto = TryDeserialize<CloudPullResponseDto>(body) ?? new CloudPullResponseDto();
                    if (!resp.IsSuccessStatusCode)
                    {
                        var err = !string.IsNullOrWhiteSpace(dto.Error)
                            ? dto.Error
                            : ("HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase);
                        throw new InvalidOperationException("Cloud pull failed: " + err);
                    }

                    if (dto.Packages == null)
                    {
                        dto.Packages = new List<CloudPullPackageDto>();
                    }

                    return dto;
                }
            }
        }

        private static void ApplyAuth(HttpRequestMessage req, string token)
        {
            var clean = (token ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(clean))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", clean);
            }
        }

        internal static string Serialize<T>(T value)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, value);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        internal static T TryDeserialize<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                var serializer = new DataContractJsonSerializer(typeof(T));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    return serializer.ReadObject(ms) as T;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
