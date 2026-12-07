using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace BIMIssueManager.AddIn.Domain
{
    /// <summary>
    /// Built-in permanently locked system-owner Super Admin registry shared across Navisworks and Revit.
    /// Actual privilege elevation requires a cryptographically/server-verified DesktopAuthSession;
    /// manually typing an email into AppSettings alone must NEVER elevate permissions.
    /// </summary>
    public static class BuiltinSuperAdminRegistry
    {
        public static readonly string[] LockedOwnerEmails = new[]
        {
            "thanakorn.boonlar@gmail.com",
            "bol1.2@hotmail.com",
            "thanakbo@cn-thai.co.th"
        };

        public static string NormalizeEmail(string email)
        {
            return (email ?? string.Empty).Trim().ToLowerInvariant();
        }

        public static bool IsLockedOwnerSuperAdmin(string email)
        {
            var clean = NormalizeEmail(email);
            if (string.IsNullOrEmpty(clean))
            {
                return false;
            }

            for (var i = 0; i < LockedOwnerEmails.Length; i++)
            {
                if (string.Equals(LockedOwnerEmails[i], clean, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    [DataContract]
    public sealed class DesktopProjectRoleEntry
    {
        [DataMember(Name = "projectId")]
        public string ProjectId { get; set; } = string.Empty;

        [DataMember(Name = "role")]
        public string Role { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class DesktopAuthSession
    {
        public const int OfflineGraceDays = 14;

        [DataMember(Name = "portalBaseUrl")]
        public string PortalBaseUrl { get; set; } = string.Empty;

        [DataMember(Name = "desktopToken")]
        public string DesktopToken { get; set; } = string.Empty;

        [DataMember(Name = "userId")]
        public string UserId { get; set; } = string.Empty;

        [DataMember(Name = "email")]
        public string Email { get; set; } = string.Empty;

        [DataMember(Name = "displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [DataMember(Name = "provider")]
        public string Provider { get; set; } = "email";

        [DataMember(Name = "providerLabel")]
        public string ProviderLabel { get; set; } = "Email OTP";

        [DataMember(Name = "isSuperAdmin")]
        public bool IsSuperAdmin { get; set; }

        [DataMember(Name = "isLockedOwner")]
        public bool IsLockedOwner { get; set; }

        [DataMember(Name = "projectRoles")]
        public List<DesktopProjectRoleEntry> ProjectRoles { get; set; } = new List<DesktopProjectRoleEntry>();

        [DataMember(Name = "signedInAtUtc")]
        public string SignedInAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "lastVerifiedAtUtc")]
        public string LastVerifiedAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "expiresAtUtc")]
        public string ExpiresAtUtc { get; set; } = string.Empty;

        public bool IsSignedIn =>
            !string.IsNullOrWhiteSpace(DesktopToken)
            && !string.IsNullOrWhiteSpace(Email);

        public bool EffectiveIsSuperAdmin =>
            IsSignedIn && (IsSuperAdmin || IsLockedOwner || BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin(Email));

        public bool EffectiveIsLockedOwner =>
            IsSignedIn && (IsLockedOwner || BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin(Email));

        public bool IsWithinOfflineGrace(DateTime utcNow)
        {
            if (!IsSignedIn)
            {
                return false;
            }

            if (DateTime.TryParse(
                ExpiresAtUtc,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var tokenExpiry) && tokenExpiry <= utcNow)
            {
                return false;
            }

            var anchorStr = !string.IsNullOrWhiteSpace(LastVerifiedAtUtc) ? LastVerifiedAtUtc : SignedInAtUtc;
            if (!DateTime.TryParse(
                anchorStr,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var lastVerified))
            {
                return false;
            }

            return utcNow <= lastVerified.AddDays(OfflineGraceDays);
        }

        public string GetProjectRole(string projectId)
        {
            if (EffectiveIsSuperAdmin)
            {
                return "TeamAdmin";
            }

            if (string.IsNullOrWhiteSpace(projectId) || ProjectRoles == null)
            {
                return string.Empty;
            }

            var match = ProjectRoles.FirstOrDefault(r =>
                r != null && string.Equals(r.ProjectId, projectId.Trim(), StringComparison.OrdinalIgnoreCase));
            return match?.Role ?? string.Empty;
        }

        public bool CanWriteProject(string projectId)
        {
            if (EffectiveIsSuperAdmin)
            {
                return true;
            }

            var role = GetProjectRole(projectId);
            return string.Equals(role, "TeamAdmin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "Assignee", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsSamePortalOrigin(string urlA, string urlB)
        {
            var cleanA = (urlA ?? string.Empty).Trim();
            var cleanB = (urlB ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cleanA) || string.IsNullOrEmpty(cleanB))
            {
                return false;
            }

            if (!Uri.TryCreate(cleanA, UriKind.Absolute, out var uriA)
                || !Uri.TryCreate(cleanB, UriKind.Absolute, out var uriB))
            {
                return false;
            }

            if (!IsHttpOrHttps(uriA) || !IsHttpOrHttps(uriB))
            {
                return false;
            }

            return string.Equals(uriA.Scheme, uriB.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(uriA.Host, uriB.Host, StringComparison.OrdinalIgnoreCase)
                && uriA.Port == uriB.Port;
        }

        public bool MatchesPortalOrigin(string targetUrl)
        {
            return IsSamePortalOrigin(PortalBaseUrl, targetUrl);
        }

        public static bool IsAllowedPortalUrl(string url)
        {
            var clean = (url ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean))
            {
                return false;
            }

            if (!Uri.TryCreate(clean, UriKind.Absolute, out var uri))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(uri.Host))
            {
                return false;
            }

            if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && uri.IsLoopback;
        }

        public static bool TryValidateVerificationUrl(
            string portalBaseUrl,
            string verificationUrl,
            out string safeVerificationUrl)
        {
            safeVerificationUrl = string.Empty;
            if (!IsAllowedPortalUrl(portalBaseUrl) || !IsAllowedPortalUrl(verificationUrl))
            {
                return false;
            }

            if (!IsSamePortalOrigin(portalBaseUrl, verificationUrl))
            {
                return false;
            }

            if (!Uri.TryCreate(verificationUrl.Trim(), UriKind.Absolute, out var verifiedUri))
            {
                return false;
            }

            safeVerificationUrl = verifiedUri.AbsoluteUri;
            return true;
        }

        private static bool IsHttpOrHttps(Uri uri)
        {
            return uri != null
                && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
        }
    }

    [DataContract]
    internal sealed class DesktopAuthStartRequest
    {
        [DataMember(Name = "hostApp")]
        public string HostApp { get; set; } = "Navisworks";

        [DataMember(Name = "machineName")]
        public string MachineName { get; set; } = string.Empty;

        [DataMember(Name = "windowsUser")]
        public string WindowsUser { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class DesktopAuthStartResponse
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "deviceCode")]
        public string DeviceCode { get; set; } = string.Empty;

        [DataMember(Name = "userCode")]
        public string UserCode { get; set; } = string.Empty;

        [DataMember(Name = "verificationUrl")]
        public string VerificationUrl { get; set; } = string.Empty;

        [DataMember(Name = "expiresAtUtc")]
        public string ExpiresAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "pollIntervalSeconds")]
        public int PollIntervalSeconds { get; set; } = 2;

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class DesktopAuthPollRequest
    {
        [DataMember(Name = "deviceCode")]
        public string DeviceCode { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class DesktopAuthUserDto
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "email")]
        public string Email { get; set; } = string.Empty;

        [DataMember(Name = "displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [DataMember(Name = "provider")]
        public string Provider { get; set; } = string.Empty;

        [DataMember(Name = "providerLabel")]
        public string ProviderLabel { get; set; } = string.Empty;

        [DataMember(Name = "isSuperAdmin")]
        public bool IsSuperAdmin { get; set; }

        [DataMember(Name = "isLockedOwner")]
        public bool IsLockedOwner { get; set; }

        [DataMember(Name = "projectRoles")]
        public List<DesktopProjectRoleEntry> ProjectRoles { get; set; } = new List<DesktopProjectRoleEntry>();
    }

    [DataContract]
    internal sealed class DesktopAuthPollResponse
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "status")]
        public string Status { get; set; } = string.Empty;

        [DataMember(Name = "desktopToken")]
        public string DesktopToken { get; set; } = string.Empty;

        [DataMember(Name = "expiresAtUtc")]
        public string ExpiresAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "user")]
        public DesktopAuthUserDto User { get; set; }

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }

    [DataContract]
    internal sealed class DesktopAuthMeResponse
    {
        [DataMember(Name = "ok")]
        public bool Ok { get; set; }

        [DataMember(Name = "user")]
        public DesktopAuthUserDto User { get; set; }

        [DataMember(Name = "expiresAtUtc")]
        public string ExpiresAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "error")]
        public string Error { get; set; } = string.Empty;
    }
}
