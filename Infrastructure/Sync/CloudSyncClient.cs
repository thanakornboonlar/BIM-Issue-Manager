using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    [DataContract]
    internal sealed class CloudPingResponseDto
    {
        [DataMember(Name = "minSupportedClientVersion")]
        public string MinSupportedClientVersion { get; set; }

        [DataMember(Name = "latestClientVersion")]
        public string LatestClientVersion { get; set; }

        [DataMember(Name = "minSupportedSchemaVersion")]
        public int MinSupportedSchemaVersion { get; set; }

        [DataMember(Name = "latestSchemaVersion")]
        public int LatestSchemaVersion { get; set; }

        [DataMember(Name = "clientUpdateStatus")]
        public string ClientUpdateStatus { get; set; }

        [DataMember(Name = "clientUpdateMessage")]
        public string ClientUpdateMessage { get; set; }

        [DataMember(Name = "clientDownloadUrl")]
        public string ClientDownloadUrl { get; set; }

        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = string.Empty;

        [DataMember(Name = "authKind")]
        public string AuthKind { get; set; } = string.Empty;

        [DataMember(Name = "projectId")]
        public string ProjectId { get; set; } = string.Empty;

        [DataMember(Name = "buildingId")]
        public string BuildingId { get; set; } = string.Empty;

        [DataMember(Name = "projectCode")]
        public string ProjectCode { get; set; } = string.Empty;

        [DataMember(Name = "projectName")]
        public string ProjectName { get; set; } = string.Empty;

        [DataMember(Name = "buildingCode")]
        public string BuildingCode { get; set; } = string.Empty;

        [DataMember(Name = "buildingName")]
        public string BuildingName { get; set; } = string.Empty;

        [DataMember(Name = "coordinateMode")]
        public string CoordinateMode { get; set; } = string.Empty;

        [DataMember(Name = "effectiveRole")]
        public string EffectiveRole { get; set; } = string.Empty;

        [DataMember(Name = "canWrite")]
        public bool? CanWrite { get; set; }

        [DataMember(Name = "label")]
        public string Label { get; set; } = string.Empty;

        [DataMember(Name = "verifiedUser")]
        public string VerifiedUser { get; set; } = string.Empty;

        [DataMember(Name = "supportsCloudDirect")]
        public bool SupportsCloudDirect { get; set; }

        [DataMember(Name = "serverTimeUtc")]
        public string ServerTimeUtc { get; set; } = string.Empty;

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudCatalogBuildingDto
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "buildingCode")]
        public string BuildingCode { get; set; } = string.Empty;

        [DataMember(Name = "buildingName")]
        public string BuildingName { get; set; } = string.Empty;

        [DataMember(Name = "coordinateMode")]
        public string CoordinateMode { get; set; } = "Shared";

        [DataMember(Name = "modelCount")]
        public int ModelCount { get; set; }

        [DataMember(Name = "issueCount")]
        public int IssueCount { get; set; }

        [DataMember(Name = "lastSyncAtUtc")]
        public string LastSyncAtUtc { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudCatalogProjectDto
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "projectCode")]
        public string ProjectCode { get; set; } = string.Empty;

        [DataMember(Name = "projectName")]
        public string ProjectName { get; set; } = string.Empty;

        [DataMember(Name = "status")]
        public string Status { get; set; } = string.Empty;

        [DataMember(Name = "effectiveRole")]
        public string EffectiveRole { get; set; } = string.Empty;

        [DataMember(Name = "canWrite")]
        public bool CanWrite { get; set; }

        [DataMember(Name = "buildings")]
        public List<CloudCatalogBuildingDto> Buildings { get; set; } = new List<CloudCatalogBuildingDto>();
    }

    [DataContract]
    internal sealed class CloudCatalogResponseDto
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = string.Empty;

        [DataMember(Name = "projects")]
        public List<CloudCatalogProjectDto> Projects { get; set; } = new List<CloudCatalogProjectDto>();

        [DataMember(Name = "verifiedUser")]
        public string VerifiedUser { get; set; } = string.Empty;

        [DataMember(Name = "supportsCloudDirect")]
        public bool SupportsCloudDirect { get; set; }

        [DataMember(Name = "serverTimeUtc")]
        public string ServerTimeUtc { get; set; } = string.Empty;

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudPresignRequestDto
    {
        [DataMember(Name = "projectId")]
        public string ProjectId { get; set; } = string.Empty;

        [DataMember(Name = "buildingId")]
        public string BuildingId { get; set; } = string.Empty;

        [DataMember(Name = "packageId")]
        public string PackageId { get; set; } = string.Empty;

        [DataMember(Name = "client")]
        public string Client { get; set; } = "navisworks";

        [DataMember(Name = "staged")]
        public bool Staged { get; set; } = true;
    }

    [DataContract]
    internal sealed class CloudPresignResponseDto
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "mode")]
        public string Mode { get; set; } = string.Empty;

        [DataMember(Name = "packageId")]
        public string PackageId { get; set; } = string.Empty;

        [DataMember(Name = "storageKey")]
        public string StorageKey { get; set; } = string.Empty;

        [DataMember(Name = "uploadUrl")]
        public string UploadUrl { get; set; } = string.Empty;

        [DataMember(Name = "uploadReceipt")]
        public string UploadReceipt { get; set; }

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

        [DataMember(Name = "sourceClient", EmitDefaultValue = false)]
        public string SourceClient { get; set; }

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

        [DataMember(Name = "storageProvider", EmitDefaultValue = false)]
        public string StorageProvider { get; set; }

        [DataMember(Name = "storageKey", EmitDefaultValue = false)]
        public string StorageKey { get; set; }

        [DataMember(Name = "uploadReceipt", EmitDefaultValue = false)]
        public string UploadReceipt { get; set; }

        [DataMember(Name = "byteSize", EmitDefaultValue = false)]
        public long ByteSize { get; set; }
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

        /// <summary>
        /// R2: optional server-canonical display ids (lowercase issue GUID -> "ISSUE-033").
        /// Absent from older portals and the Local Dev Store.
        /// </summary>
        [DataMember(Name = "canonicalDisplayIds", IsRequired = false, EmitDefaultValue = false)]
        public Dictionary<string, string> CanonicalDisplayIds { get; set; }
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

        [DataMember(Name = "storageProvider")]
        public string StorageProvider { get; set; } = string.Empty;

        [DataMember(Name = "storageKey")]
        public string StorageKey { get; set; } = string.Empty;

        [DataMember(Name = "byteSize")]
        public long ByteSize { get; set; }

        [DataMember(Name = "downloadUrl")]
        public string DownloadUrl { get; set; } = string.Empty;

        [DataMember(Name = "createdAtUtc")]
        public string CreatedAtUtc { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class CloudPullResponseDto
    {
        [DataMember(Name = "mode")]
        public string Mode { get; set; } = string.Empty;

        [DataMember(Name = "verifiedUser")]
        public string VerifiedUser { get; set; } = string.Empty;

        [DataMember(Name = "supportsCloudDirect")]
        public bool SupportsCloudDirect { get; set; }

        [DataMember(Name = "serverTimeUtc")]
        public string ServerTimeUtc { get; set; } = string.Empty;

        [DataMember(Name = "packages")]
        public List<CloudPullPackageDto> Packages { get; set; } = new List<CloudPullPackageDto>();

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;

        /// <summary>R2: optional server-canonical display ids; see <see cref="CloudPushResponseDto.CanonicalDisplayIds"/>.</summary>
        [DataMember(Name = "canonicalDisplayIds", IsRequired = false, EmitDefaultValue = false)]
        public Dictionary<string, string> CanonicalDisplayIds { get; set; }
    }

    /// <summary>
    /// HTTP client for direct Desktop (Navisworks / Revit) <-> Web Portal / Supabase Cloud Sync (/api/cloud-sync/*).
    /// Uses HttpClient + DataContractJsonSerializer + TLS 1.2.
    /// </summary>
    internal static class CloudSyncClient
    {
#if BIM_REVIT_ADDIN
        internal const string DefaultClientKind = "revit";
        internal const string DefaultHostAppName = "Autodesk Revit";
#else
        internal const string DefaultClientKind = "navisworks";
        internal const string DefaultHostAppName = "Autodesk Navisworks";
#endif

        private static readonly HttpClient SharedHttp;
        private static readonly HttpClient SharedTransferHttp;
        private static readonly HttpClient SharedNoRedirectHttp;

        static CloudSyncClient()
        {
#if !BIM_REVIT_ADDIN
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#endif
            SharedHttp = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            SharedTransferHttp = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(3)
            };
            SharedNoRedirectHttp = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false
            })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }

        public static CloudPingResponseDto Ping(string apiBaseUrl, string projectId, string buildingId, string token, CancellationToken cancellationToken = default)
        {
            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(apiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/ping?projectId=" + Uri.EscapeDataString(projectId ?? string.Empty)
                + "&buildingId=" + Uri.EscapeDataString(buildingId ?? string.Empty);

            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                ApplyAuth(req, token);
                using (var resp = SharedHttp.SendAsync(req, cancellationToken).GetAwaiter().GetResult())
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

        public static CloudCatalogResponseDto FetchCatalog(string apiBaseUrl)
        {
            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(apiBaseUrl);
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return new CloudCatalogResponseDto
                {
                    Ok = false,
                    Error = "Cloud Portal URL is missing."
                };
            }

            var url = baseUrl + "/api/cloud-sync/catalog";
            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    ApplyAuth(req, null);
                    using (var resp = SharedHttp.SendAsync(req).GetAwaiter().GetResult())
                    {
                        var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        var dto = TryDeserialize<CloudCatalogResponseDto>(body) ?? new CloudCatalogResponseDto();
                        if (dto.Projects == null)
                        {
                            dto.Projects = new List<CloudCatalogProjectDto>();
                        }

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
            catch (Exception ex)
            {
                return new CloudCatalogResponseDto
                {
                    Ok = false,
                    Error = ex.Message
                };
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
            string packageId,
            string clientKind = null,
            string sourceHostApp = null,
            CancellationToken cancellationToken = default)
        {
            if (binding == null)
            {
                throw new ArgumentNullException(nameof(binding));
            }

            if (string.IsNullOrWhiteSpace(packageFilePath) || !File.Exists(packageFilePath))
            {
                throw new FileNotFoundException("Cloud sync package not found.", packageFilePath);
            }

            var resolvedClient = string.IsNullOrWhiteSpace(clientKind) ? DefaultClientKind : clientKind.Trim();
            var resolvedHostApp = string.IsNullOrWhiteSpace(sourceHostApp) ? DefaultHostAppName : sourceHostApp.Trim();

            var bytes = File.ReadAllBytes(packageFilePath);
            var resolvedPackageId = (packageId ?? string.Empty).Trim();
            var presign = TryPresignUpload(binding, resolvedPackageId, resolvedClient, cancellationToken);

            string storageProvider = null;
            string storageKey = null;
            string packageBase64;
            long byteSize = bytes.LongLength;

            if (presign != null
                && presign.Ok
                && string.Equals(presign.Mode, "r2", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(presign.UploadUrl)
                && !string.IsNullOrWhiteSpace(presign.StorageKey))
            {
                if (!string.IsNullOrWhiteSpace(presign.PackageId))
                {
                    resolvedPackageId = presign.PackageId.Trim();
                }

                // Direct binary PUT to Cloudflare R2 presigned URL (no Bearer header — only host is signed)
                EnsureSecureEndpoint(presign.UploadUrl, "Cloud Sync R2 upload");
                using (var putReq = new HttpRequestMessage(HttpMethod.Put, presign.UploadUrl))
                using (var rawContent = new ByteArrayContent(bytes))
                {
                    rawContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    putReq.Content = rawContent;
                    using (var putResp = SharedTransferHttp.SendAsync(putReq, cancellationToken).GetAwaiter().GetResult())
                    {
                        if (!putResp.IsSuccessStatusCode)
                        {
                            var putErr = putResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                            throw new InvalidOperationException(
                                "R2 direct upload failed: HTTP " + (int)putResp.StatusCode + " " + putResp.ReasonPhrase
                                + (string.IsNullOrWhiteSpace(putErr) ? string.Empty : " - " + putErr));
                        }
                    }
                }

                storageProvider = "r2";
                storageKey = presign.StorageKey.Trim();
                packageBase64 = string.Empty;
            }
            else
            {
                packageBase64 = Convert.ToBase64String(bytes);
            }

            var payload = new CloudPushRequestDto
            {
                ProjectId = binding.ProjectId,
                BuildingId = binding.BuildingId,
                SourceClient = resolvedClient,
                SourceHostApp = resolvedHostApp,
                SourceModelName = sourceModelName ?? string.Empty,
                Actor = actor ?? "BIM Coordinator",
                IssueCount = issueCount,
                AfterCount = afterCount,
                Summary = summary ?? string.Empty,
                PackageId = resolvedPackageId,
                PackageBase64 = packageBase64,
                StorageProvider = storageProvider,
                StorageKey = storageKey,
                UploadReceipt = storageProvider == "r2" ? presign.UploadReceipt : null,
                ByteSize = byteSize
            };

            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/push";
            var json = Serialize(payload);

            using (var req = new HttpRequestMessage(HttpMethod.Post, url))
            {
                ApplyAuth(req, binding.Token);
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = SharedHttp.SendAsync(req, cancellationToken).GetAwaiter().GetResult())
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

        internal static CloudPresignResponseDto TryPresignUpload(CloudSyncBinding binding, string packageId, string clientKind = null, CancellationToken cancellationToken = default)
        {
            if (binding == null)
            {
                throw new ArgumentNullException(nameof(binding));
            }

            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/presign";
            var reqDto = new CloudPresignRequestDto
            {
                ProjectId = binding.ProjectId ?? string.Empty,
                BuildingId = binding.BuildingId ?? string.Empty,
                PackageId = packageId ?? string.Empty,
                Client = string.IsNullOrWhiteSpace(clientKind) ? DefaultClientKind : clientKind.Trim()
            };
            var json = Serialize(reqDto);

            using (var req = new HttpRequestMessage(HttpMethod.Post, url))
            {
                ApplyAuth(req, binding.Token);
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = SharedHttp.SendAsync(req, cancellationToken).GetAwaiter().GetResult())
                {
                    if (resp.StatusCode == HttpStatusCode.NotFound)
                    {
                        return null;
                    }

                    var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    var dto = TryDeserialize<CloudPresignResponseDto>(body);
                    if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                    {
                        var authErr = dto != null && !string.IsNullOrWhiteSpace(dto.Error)
                            ? dto.Error
                            : ("HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase);
                        throw new InvalidOperationException("Cloud presign unauthorized: " + authErr);
                    }

                    if (!resp.IsSuccessStatusCode)
                    {
                        return null;
                    }

                    return dto;
                }
            }
        }

        internal static byte[] ResolvePackageBytes(CloudPullPackageDto pkg, CancellationToken cancellationToken = default)
        {
            if (pkg == null)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(pkg.DownloadUrl))
            {
                EnsureSecureEndpoint(pkg.DownloadUrl, "Cloud Sync R2 download");
                using (var req = new HttpRequestMessage(HttpMethod.Get, pkg.DownloadUrl))
                using (var resp = SharedTransferHttp.SendAsync(req, cancellationToken).GetAwaiter().GetResult())
                {
                    if (!resp.IsSuccessStatusCode)
                    {
                        throw new CloudPackageHttpException((int)resp.StatusCode, resp.ReasonPhrase);
                    }

                    return resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                }
            }

            if (!string.IsNullOrWhiteSpace(pkg.PackageBase64))
            {
                return Convert.FromBase64String(pkg.PackageBase64);
            }

            return null;
        }

        public static CloudPullResponseDto PullPackages(
            CloudSyncBinding binding,
            DateTime? sinceUtc,
            string clientKind = null,
            bool includeSelf = true,
            CancellationToken cancellationToken = default)
        {
            if (binding == null)
            {
                throw new ArgumentNullException(nameof(binding));
            }

            var resolvedClient = string.IsNullOrWhiteSpace(clientKind) ? DefaultClientKind : clientKind.Trim();
            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/pull?projectId=" + Uri.EscapeDataString(binding.ProjectId ?? string.Empty)
                + "&buildingId=" + Uri.EscapeDataString(binding.BuildingId ?? string.Empty)
                + "&client=" + Uri.EscapeDataString(resolvedClient);
            if (includeSelf)
            {
                url += "&includeSelf=1";
            }
            if (sinceUtc.HasValue)
            {
                url += "&since=" + Uri.EscapeDataString(sinceUtc.Value.ToUniversalTime().ToString("o"));
            }

            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                ApplyAuth(req, binding.Token);
                using (var resp = SharedHttp.SendAsync(req, cancellationToken).GetAwaiter().GetResult())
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

        // ---------------- Cloud-Direct API Client Methods (v4.0) ----------------

        internal const long MaxDirectMediaDownloadBytes = 50L * 1024 * 1024;

        internal static CloudDirectSnapshotResponseDto FetchSnapshot(
            CloudSyncBinding binding,
            long? sinceRevision,
            string clientKind = null,
            CancellationToken cancellationToken = default)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            var resolvedClient = string.IsNullOrWhiteSpace(clientKind) ? DefaultClientKind : clientKind.Trim();
            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/snapshot?projectId=" + Uri.EscapeDataString(binding.ProjectId ?? string.Empty)
                + "&buildingId=" + Uri.EscapeDataString(binding.BuildingId ?? string.Empty)
                + "&client=" + Uri.EscapeDataString(resolvedClient);
            if (sinceRevision.HasValue && sinceRevision.Value > 0)
            {
                url += "&sinceRevision=" + sinceRevision.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyAuth(req, binding.Token);
            using var resp = SharedHttp.SendAsync(req, cancellationToken).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var dto = TryDeserialize<CloudDirectSnapshotResponseDto>(body) ?? new CloudDirectSnapshotResponseDto();
            if (!resp.IsSuccessStatusCode || !dto.Ok)
            {
                var err = !string.IsNullOrWhiteSpace(dto.Error)
                    ? dto.Error
                    : ("HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase);
                throw new InvalidOperationException("Cloud snapshot pull failed: " + err);
            }

            if (dto.Issues == null) dto.Issues = new List<CloudDirectIssueDto>();
            if (dto.DeletedIssueIds == null) dto.DeletedIssueIds = new List<string>();
            if (dto.CustomFields == null) dto.CustomFields = new List<CloudDirectCustomFieldDto>();
            return dto;
        }

        internal static CloudDirectMediaPresignResponseDto PresignMediaUploads(
            CloudSyncBinding binding,
            CloudDirectMediaPresignRequestDto request,
            CancellationToken cancellationToken = default)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (request == null) throw new ArgumentNullException(nameof(request));

            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/media-presign";
            var json = Serialize(request);

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            ApplyAuth(req, binding.Token);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = SharedHttp.SendAsync(req, cancellationToken).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var dto = TryDeserialize<CloudDirectMediaPresignResponseDto>(body) ?? new CloudDirectMediaPresignResponseDto();
            if (!resp.IsSuccessStatusCode || !dto.Ok)
            {
                var err = !string.IsNullOrWhiteSpace(dto.Error)
                    ? dto.Error
                    : ("HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase);
                throw new InvalidOperationException("Cloud media presign failed: " + err);
            }

            if (dto.Items == null) dto.Items = new List<CloudDirectMediaPresignItemDto>();
            return dto;
        }

        internal static void UploadMediaBytesToPresignedUrl(
            string uploadUrl,
            byte[] bytes,
            string contentType = "application/octet-stream",
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(uploadUrl)) throw new ArgumentException("Upload URL is required.", nameof(uploadUrl));
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            EnsureSecureEndpoint(uploadUrl, "Cloud Direct media R2 upload");

            using var putReq = new HttpRequestMessage(HttpMethod.Put, uploadUrl);
            using var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
            putReq.Content = content;
            using var resp = SharedTransferHttp.SendAsync(putReq, cancellationToken).GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode)
            {
                var errText = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                throw new InvalidOperationException(
                    "Cloud media upload failed: HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase
                    + (string.IsNullOrWhiteSpace(errText) ? string.Empty : " - " + errText));
            }
        }

        internal static CloudDirectMutateResponseDto MutateIssues(
            CloudSyncBinding binding,
            CloudDirectMutateRequestDto request,
            CancellationToken cancellationToken = default)
        {
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            if (request == null) throw new ArgumentNullException(nameof(request));

            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var url = baseUrl + "/api/cloud-sync/mutate";
            var json = Serialize(request);

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            ApplyAuth(req, binding.Token);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = SharedHttp.SendAsync(req, cancellationToken).GetAwaiter().GetResult();
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var dto = TryDeserialize<CloudDirectMutateResponseDto>(body) ?? new CloudDirectMutateResponseDto();
            dto.StatusCode = resp.StatusCode;
            if (!resp.IsSuccessStatusCode || !dto.Ok)
            {
                if (string.IsNullOrWhiteSpace(dto.Error))
                {
                    dto.Error = "HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase;
                }
                dto.Ok = false;
            }
            return dto;
        }

        internal static byte[] DownloadSignedMedia(
            CloudSyncBinding binding,
            string mediaUrl,
            CancellationToken cancellationToken = default)
        {
            if (binding == null || string.IsNullOrWhiteSpace(mediaUrl)) return null;
            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var resolvedUrl = mediaUrl.StartsWith("/", StringComparison.Ordinal)
                ? baseUrl + mediaUrl
                : mediaUrl;
            EnsureSecureEndpoint(resolvedUrl, "Cloud Direct media download");

            using var portalReq = new HttpRequestMessage(HttpMethod.Get, resolvedUrl);
            if (resolvedUrl.StartsWith(baseUrl, StringComparison.OrdinalIgnoreCase))
            {
                ApplyAuth(portalReq, binding.Token);
            }

            using var resp = SharedNoRedirectHttp.SendAsync(portalReq, HttpCompletionOption.ResponseHeadersRead, cancellationToken).GetAwaiter().GetResult();
            if (resp.StatusCode == HttpStatusCode.Found
                || resp.StatusCode == HttpStatusCode.MovedPermanently
                || resp.StatusCode == HttpStatusCode.TemporaryRedirect
                || (int)resp.StatusCode == 307
                || (int)resp.StatusCode == 308)
            {
                var location = resp.Headers.Location;
                if (location == null) return null;
                var redirectUrl = location.IsAbsoluteUri ? location.AbsoluteUri : new Uri(new Uri(resolvedUrl), location).AbsoluteUri;
                EnsureSecureEndpoint(redirectUrl, "Cloud Direct R2 media download");

                // Never forward Portal Bearer/Desktop tokens to redirected Cloudflare R2 presigned URLs.
                using var r2Req = new HttpRequestMessage(HttpMethod.Get, redirectUrl);
                using var r2Resp = SharedTransferHttp.SendAsync(r2Req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).GetAwaiter().GetResult();
                if (!r2Resp.IsSuccessStatusCode) return null;
                return ReadBoundedResponseBytes(r2Resp, MaxDirectMediaDownloadBytes, cancellationToken);
            }

            if (!resp.IsSuccessStatusCode) return null;
            return ReadBoundedResponseBytes(resp, MaxDirectMediaDownloadBytes, cancellationToken);
        }

        private static byte[] ReadBoundedResponseBytes(HttpResponseMessage resp, long maxBytes, CancellationToken cancellationToken)
        {
            if (resp.Content.Headers.ContentLength.HasValue && resp.Content.Headers.ContentLength.Value > maxBytes)
            {
                throw new InvalidDataException("Downloaded media file exceeds maximum allowed size.");
            }

            using var stream = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            long total = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0) break;
                total += read;
                if (total > maxBytes)
                {
                    throw new InvalidDataException("Downloaded media file exceeds maximum allowed size.");
                }
                ms.Write(buffer, 0, read);
            }
            return ms.ToArray();
        }

        public static TeamDirectoryDocument FetchTeamDirectory(CloudSyncBinding binding, CancellationToken cancellationToken = default)
        {
            return ExchangeTeamDirectory(binding, null, false, false, cancellationToken);
        }

        public static TeamDirectoryDocument PushTeamDirectory(CloudSyncBinding binding, TeamDirectoryDocument document,
            bool rulesOnly = false, bool includePresets = true, CancellationToken cancellationToken = default)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return ExchangeTeamDirectory(binding, document, rulesOnly, includePresets, cancellationToken);
        }

        private static TeamDirectoryDocument ExchangeTeamDirectory(CloudSyncBinding binding, TeamDirectoryDocument document,
            bool rulesOnly, bool includePresets, CancellationToken cancellationToken = default)
        {
            if (binding?.IsConfigured != true) throw new ArgumentException("Cloud binding is required.", nameof(binding));
            var baseUrl = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            var endpoint = baseUrl + "/api/cloud-sync/team-directory";
            using var request = new HttpRequestMessage(document == null ? HttpMethod.Get : HttpMethod.Put,
                document == null ? endpoint + "?projectId=" + Uri.EscapeDataString(binding.ProjectId) : endpoint);
            ApplyAuth(request, binding.Token);
            if (document != null)
                request.Content = new StringContent(TeamDirectoryService.SerializeJson(document, binding.ProjectId, rulesOnly, includePresets), Encoding.UTF8, "application/json");
            using var response = SharedHttp.SendAsync(request, cancellationToken).GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            return TeamDirectoryService.DeserializeJson(body, cloudResponse: true)
                ?? throw new InvalidDataException("Invalid cloud team directory response.");
        }

        internal static void EnsureSecureEndpoint(string url, string contextLabel)
        {
            if (!DesktopAuthSession.IsAllowedPortalUrl(url))
            {
                throw new InvalidOperationException(
                    (contextLabel ?? "Cloud Sync") + " requires an HTTPS URL (HTTP is only permitted for localhost).");
            }
        }

        internal static void ApplyAuth(HttpRequestMessage req, string token)
        {
            if (req == null) return;
            EnsureSecureEndpoint(req.RequestUri?.AbsoluteUri, "Cloud Sync");
            CloudClientVersionHandshake.AddHeaders(req);
            var clean = (token ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(clean))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", clean);
            }

            if (req.RequestUri != null
                && DesktopAuthService.TryGetActiveSessionForPortal(req.RequestUri.AbsoluteUri, out var session)
                && !string.IsNullOrWhiteSpace(session.DesktopToken))
            {
                req.Headers.TryAddWithoutValidation("X-BIM-Desktop-Token", session.DesktopToken.Trim());
            }
        }

        /// <summary>
        /// JSON objects map to <see cref="Dictionary{TKey,TValue}"/> (R2 <c>canonicalDisplayIds</c>);
        /// DTOs without dictionaries serialize exactly as before.
        /// </summary>
        private static readonly DataContractJsonSerializerSettings JsonSettings = new DataContractJsonSerializerSettings
        {
            UseSimpleDictionaryFormat = true
        };

        internal static string Serialize<T>(T value)
        {
            var serializer = new DataContractJsonSerializer(typeof(T), JsonSettings);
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
                var serializer = new DataContractJsonSerializer(typeof(T), JsonSettings);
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
