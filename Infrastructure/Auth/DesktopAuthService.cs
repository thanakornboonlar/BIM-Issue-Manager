using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Auth
{
    internal static class DesktopAuthService
    {
        private static readonly object Gate = new object();
        private static DesktopAuthSession _cachedSession;
        private static bool _initialized;
        private static bool _hasTestOverride;
        private static DesktopAuthSession _testSessionOverride;

        public static event EventHandler SessionChanged;

        public static void Initialize()
        {
            lock (Gate)
            {
                if (_hasTestOverride)
                {
                    _cachedSession = _testSessionOverride;
                    _initialized = true;
                    return;
                }

                _cachedSession = DesktopAuthStore.Load();
                _initialized = true;
            }
        }

        public static void ReloadFromDisk()
        {
            DesktopAuthSession snapshot;
            lock (Gate)
            {
                if (_hasTestOverride)
                {
                    return;
                }

                _cachedSession = DesktopAuthStore.Load();
                _initialized = true;
                snapshot = _cachedSession;
            }

            if (snapshot != null)
            {
                SessionChanged?.Invoke(null, EventArgs.Empty);
            }
        }

        public static bool TryGetActiveSession(out DesktopAuthSession session)
        {
            lock (Gate)
            {
                if (_hasTestOverride)
                {
                    session = _testSessionOverride;
                    return session != null && session.IsWithinOfflineGrace(DateTime.UtcNow);
                }

                if (!_initialized)
                {
                    _cachedSession = DesktopAuthStore.Load();
                    _initialized = true;
                }

                if (_cachedSession != null && _cachedSession.IsWithinOfflineGrace(DateTime.UtcNow))
                {
                    session = _cachedSession;
                    return true;
                }

                session = null;
                return false;
            }
        }

        public static bool TryGetActiveSessionForPortal(string targetUrl, out DesktopAuthSession session)
        {
            if (TryGetActiveSession(out var active)
                && active != null
                && active.MatchesPortalOrigin(targetUrl))
            {
                session = active;
                return true;
            }

            session = null;
            return false;
        }

        public static DesktopAuthSession GetCurrentSessionSnapshot()
        {
            TryGetActiveSession(out var session);
            return session;
        }

        public static void SaveSession(DesktopAuthSession session)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (string.IsNullOrWhiteSpace(session.SignedInAtUtc))
            {
                session.SignedInAtUtc = DateTime.UtcNow.ToString("O");
            }

            if (string.IsNullOrWhiteSpace(session.LastVerifiedAtUtc))
            {
                session.LastVerifiedAtUtc = DateTime.UtcNow.ToString("O");
            }

            session.Email = BuiltinSuperAdminRegistry.NormalizeEmail(session.Email);
            session.IsLockedOwner = session.IsLockedOwner
                || BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin(session.Email);
            session.IsSuperAdmin = session.IsSuperAdmin || session.IsLockedOwner;

            lock (Gate)
            {
                _cachedSession = session;
                _initialized = true;
                if (!_hasTestOverride)
                {
                    DesktopAuthStore.Save(session);
                }
            }

            SyncIdentityIntoAppSettings(session);
            SessionChanged?.Invoke(null, EventArgs.Empty);
        }

        public static bool RefreshCurrentSessionSafe(out string errorMessage)
        {
            errorMessage = string.Empty;
            if (!TryGetActiveSession(out var current))
            {
                errorMessage = "No active desktop session.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(current.PortalBaseUrl))
            {
                errorMessage = "Portal URL is missing.";
                return false;
            }

            var me = DesktopAuthClient.RefreshProfile(current.PortalBaseUrl, current.DesktopToken);
            if (me == null || !me.Ok || me.User == null)
            {
                errorMessage = me?.Error ?? "Failed to refresh session.";
                if (!string.IsNullOrWhiteSpace(errorMessage)
                    && (errorMessage.Contains("401") || errorMessage.IndexOf("revoked", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    SignOutLocalOnly();
                }

                return false;
            }

            var updated = new DesktopAuthSession
            {
                PortalBaseUrl = DesktopAuthClient.NormalizePortalBaseUrl(current.PortalBaseUrl),
                DesktopToken = current.DesktopToken,
                UserId = me.User.Id ?? current.UserId,
                Email = BuiltinSuperAdminRegistry.NormalizeEmail(me.User.Email ?? current.Email),
                DisplayName = !string.IsNullOrWhiteSpace(me.User.DisplayName) ? me.User.DisplayName : current.DisplayName,
                Provider = !string.IsNullOrWhiteSpace(me.User.Provider) ? me.User.Provider : current.Provider,
                ProviderLabel = !string.IsNullOrWhiteSpace(me.User.ProviderLabel) ? me.User.ProviderLabel : current.ProviderLabel,
                IsSuperAdmin = me.User.IsSuperAdmin || me.User.IsLockedOwner,
                IsLockedOwner = me.User.IsLockedOwner || BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin(me.User.Email),
                ProjectRoles = me.User.ProjectRoles ?? new List<DesktopProjectRoleEntry>(),
                SignedInAtUtc = current.SignedInAtUtc,
                LastVerifiedAtUtc = DateTime.UtcNow.ToString("O"),
                ExpiresAtUtc = !string.IsNullOrWhiteSpace(me.ExpiresAtUtc) ? me.ExpiresAtUtc : current.ExpiresAtUtc
            };

            SaveSession(updated);
            return true;
        }

        public static Task<bool> RefreshCurrentSessionAsync()
        {
            return Task.Run(() => RefreshCurrentSessionSafe(out _));
        }

        public static void SignOut()
        {
            DesktopAuthSession existing;
            lock (Gate)
            {
                existing = _cachedSession;
            }

            if (existing != null && !string.IsNullOrWhiteSpace(existing.PortalBaseUrl) && !string.IsNullOrWhiteSpace(existing.DesktopToken))
            {
                DesktopAuthClient.Logout(existing.PortalBaseUrl, existing.DesktopToken);
            }

            SignOutLocalOnly();
        }

        private static void SignOutLocalOnly()
        {
            lock (Gate)
            {
                _cachedSession = null;
                _initialized = true;
                if (!_hasTestOverride)
                {
                    DesktopAuthStore.Delete();
                }
            }

            SessionChanged?.Invoke(null, EventArgs.Empty);
        }

        public static string ResolveDefaultPortalUrl()
        {
            if (TryGetActiveSession(out var session) && !string.IsNullOrWhiteSpace(session.PortalBaseUrl))
            {
                return DesktopAuthClient.NormalizePortalBaseUrl(session.PortalBaseUrl);
            }

            var settings = Loc.GetCurrentSettings();
            if (!string.IsNullOrWhiteSpace(settings?.CloudPortalUrl))
            {
                return DesktopAuthClient.NormalizePortalBaseUrl(settings.CloudPortalUrl);
            }

            var cloudUrl = settings?.CloudSyncBindings?
                .FirstOrDefault(b => b != null && !string.IsNullOrWhiteSpace(b.ApiBaseUrl))
                ?.ApiBaseUrl;
            if (!string.IsNullOrWhiteSpace(cloudUrl))
            {
                return DesktopAuthClient.NormalizePortalBaseUrl(cloudUrl);
            }

            return string.Empty;
        }

        private static void SyncIdentityIntoAppSettings(DesktopAuthSession session)
        {
            try
            {
                var settings = Loc.GetCurrentSettings();
                var changed = false;

                var normalizedUrl = DesktopAuthClient.NormalizePortalBaseUrl(session.PortalBaseUrl);
                if (!string.IsNullOrWhiteSpace(normalizedUrl)
                    && !string.Equals(settings.CloudPortalUrl, normalizedUrl, StringComparison.OrdinalIgnoreCase))
                {
                    settings.CloudPortalUrl = normalizedUrl;
                    changed = true;
                }

                if (!string.IsNullOrWhiteSpace(session.DisplayName)
                    && !string.Equals(settings.UserDisplayName, session.DisplayName, StringComparison.Ordinal))
                {
                    settings.UserDisplayName = session.DisplayName;
                    changed = true;
                }

                if (!string.IsNullOrWhiteSpace(session.Email)
                    && !string.Equals(settings.UserEmail, session.Email, StringComparison.OrdinalIgnoreCase))
                {
                    settings.UserEmail = session.Email;
                    changed = true;
                }

                if (changed)
                {
                    Loc.ApplySettings(settings, persist: true);
                }
            }
            catch
            {
                // Do not break auth flow if settings write is temporarily blocked
            }
        }

        internal static void SetSessionOverrideForTest(DesktopAuthSession session, bool enableOverride = true)
        {
            lock (Gate)
            {
                _hasTestOverride = enableOverride;
                _testSessionOverride = session;
                _cachedSession = session;
                _initialized = true;
            }
        }
    }
}
