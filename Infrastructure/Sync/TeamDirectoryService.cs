using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    internal static class TeamDirectoryService
    {
        internal const string DirectoryFileName = "team_directory.json";
        private const string CloudScopePrefix = "cloud-team:";

        private static readonly object FileGate = new object();

        public static string GetCurrentWindowsUser()
        {
            var user = (Environment.UserName ?? string.Empty).Trim();
            var machine = (Environment.UserDomainName ?? string.Empty).Trim();
            if (machine.Length == 0)
                machine = (Environment.MachineName ?? string.Empty).Trim();
            if (user.Length == 0)
            {
                return machine;
            }

            return machine.Length == 0 ? user : machine + "\\" + user;
        }

        public static string GetShortWindowsUser(string winUser)
        {
            if (string.IsNullOrWhiteSpace(winUser))
            {
                return string.Empty;
            }

            var trimmed = winUser.Trim();
            var sep = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
            return sep >= 0 && sep + 1 < trimmed.Length
                ? trimmed.Substring(sep + 1).Trim()
                : trimmed;
        }

        public static bool MatchesWindowsUser(string entryWinUser, string candidateWinUser)
        {
            var left = (entryWinUser ?? string.Empty).Trim();
            var right = (candidateWinUser ?? string.Empty).Trim();
            if (left.Length == 0 || right.Length == 0)
            {
                return false;
            }

            var normLeft = left.Replace('/', '\\');
            var normRight = right.Replace('/', '\\');
            if (string.Equals(normLeft, normRight, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // If either side omits domain/machine prefix, allow short-username matching.
            var leftHasSep = normLeft.IndexOf('\\') >= 0;
            var rightHasSep = normRight.IndexOf('\\') >= 0;
            if (!leftHasSep || !rightHasSep)
            {
                return string.Equals(
                    GetShortWindowsUser(normLeft),
                    GetShortWindowsUser(normRight),
                    StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        internal static string GetDirectoryScope(CloudSyncBinding binding, string oneDriveFolder = null)
        {
            if (binding?.IsConfigured != true)
                return oneDriveFolder;
            var origin = CloudSyncBinding.NormalizeApiBaseUrl(binding.ApiBaseUrl);
            if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                origin = uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped) + uri.AbsolutePath.TrimEnd('/');
            var key = ContentIdentity.Id("cloud-team-directory", origin, binding.ProjectId.Trim().ToLowerInvariant());
            return CloudScopePrefix + key.ToString("N");
        }

        internal static bool IsCloudScope(string scope) =>
            scope?.StartsWith(CloudScopePrefix, StringComparison.Ordinal) == true
            && Guid.TryParseExact(scope.Substring(CloudScopePrefix.Length), "N", out _);

        internal static CloudSyncBinding FindCloudBinding(string scope)
        {
            if (!IsCloudScope(scope)) return null;
            return Loc.GetCurrentSettings().CloudSyncBindings?.FirstOrDefault(binding =>
                string.Equals(GetDirectoryScope(binding), scope, StringComparison.Ordinal));
        }

        internal static string GetLocalCachePath(string explicitSyncFolder = null)
        {
            var settingsPath = AppSettingsService.GetSettingsFilePath();
            var dir = Path.GetDirectoryName(settingsPath);
            if (string.IsNullOrWhiteSpace(dir))
            {
                dir = Path.GetTempPath();
            }

            if (IsCloudScope(explicitSyncFolder))
            {
                dir = Path.Combine(dir, "cloud-team-directories", explicitSyncFolder.Substring(CloudScopePrefix.Length));
            }
            else if (!string.IsNullOrWhiteSpace(explicitSyncFolder) && Path.IsPathRooted(explicitSyncFolder))
            {
                var normalized = Path.GetFullPath(explicitSyncFolder.Trim()).TrimEnd('\\', '/').ToUpperInvariant();
                dir = Path.Combine(dir, "team-directories", ContentIdentity.Id("team-directory", normalized).ToString("N"));
            }
            return Path.Combine(dir, DirectoryFileName);
        }

        public static IList<string> ResolveSyncFolders(string explicitSyncFolder = null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = new List<string>();

            void AddCandidate(string candidate)
            {
                if (string.IsNullOrWhiteSpace(candidate) || IsCloudScope(candidate))
                {
                    return;
                }

                var trimmed = candidate.Trim();
                if (!Path.IsPathRooted(trimmed))
                {
                    return;
                }

                if (seen.Add(trimmed))
                {
                    folders.Add(trimmed);
                }
            }

            AddCandidate(explicitSyncFolder);

            return folders;
        }

        public static TeamDirectoryDocument Load(string explicitSyncFolder = null)
        {
            lock (FileGate)
            {
                var candidates = new List<TeamDirectoryDocument>();
                var localPath = GetLocalCachePath(explicitSyncFolder);
                if (IsCloudScope(explicitSyncFolder))
                {
                    var cached = TryReadFile(localPath, out var cloudDoc) ? cloudDoc : new TeamDirectoryDocument();
                    if (!cached.CloudSchemaReady && cached.RolePresets.Count == 0 && !cached.HasCustomRolePresets)
                        cached.RolePresets = MeetingStandardDirectory.CreateDefaultRolesDirectory();
                    return cached;
                }
                if (TryReadFile(localPath, out var localDoc))
                {
                    candidates.Add(localDoc);
                }

                foreach (var folder in ResolveSyncFolders(explicitSyncFolder))
                {
                    var remotePath = Path.Combine(folder, DirectoryFileName);
                    if (TryReadFile(remotePath, out var remoteDoc))
                    {
                        candidates.Add(remoteDoc);
                    }
                }

                var merged = MergeDocuments(candidates);
                EnsureNormalizedPresetsAndMembers(merged);
                return merged;
            }
        }

        internal static TeamDirectoryDocument ApplyCloudTeamDirectory(
            CloudSyncBinding binding, TeamDirectoryDocument directory, string previousFolder = null,
            IDictionary<string, string> machineBindingChanges = null, string verifiedEmail = null)
        {
            if (binding?.IsConfigured != true) throw new ArgumentException("Cloud binding is required.", nameof(binding));
            if (directory == null) throw new ArgumentNullException(nameof(directory));
            var scope = GetDirectoryScope(binding);
            lock (FileGate)
            {
                using var writer = AcquireDirectoryWriter(scope);
                var path = GetLocalCachePath(scope);
                var found = TryReadFile(path, out var previous);
                var local = found ? previous : Load(previousFolder);
                var machineDirectory = previous;
                if (!found && !TryReadFile(GetLocalCachePath(previousFolder), out machineDirectory))
                    TryReadFile(GetLocalCachePath(), out machineDirectory);
                var machineBindings = (machineDirectory?.Members ?? new List<TeamMemberEntry>())
                    .Where(m => !string.IsNullOrWhiteSpace(m.Email) && !string.IsNullOrWhiteSpace(m.WindowsUser))
                    .GroupBy(m => m.Email.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.First().WindowsUser, StringComparer.OrdinalIgnoreCase);
                var next = directory.Clone();
                if (!next.CloudSchemaReady)
                {
                    // Older portals provide a roster but have no project rules or presets to replace the cache.
                    next.HasCustomRolePresets = local.HasCustomRolePresets;
                    next.RolePresets = local.RolePresets;
                    next.AutoAssignRules = local.AutoAssignRules;
                }
                var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                next.Members.RemoveAll(m => string.IsNullOrWhiteSpace(m.Email) || !emails.Add(m.Email.Trim()));
                foreach (var member in next.Members)
                {
                    member.Email = member.Email.Trim().ToLowerInvariant();
                    machineBindings.TryGetValue(member.Email, out var bound);
                    if (!found && !string.IsNullOrWhiteSpace(verifiedEmail)
                        && string.Equals(member.Email, verifiedEmail.Trim(), StringComparison.OrdinalIgnoreCase))
                        bound = GetCurrentWindowsUser();
                    if (machineBindingChanges?.TryGetValue(member.Email, out var edited) == true)
                        bound = edited;
                    member.WindowsUser = bound ?? string.Empty;
                }
                next.Revision = (previous?.Revision ?? 0) + 1;
                next.UpdatedAtUtc = DateTime.UtcNow;
                TryWriteFile(path, next, throwOnFailure: true);
                return next;
            }
        }

        internal static TeamDirectoryDocument RefreshCloudTeamDirectory(CloudSyncBinding binding, string previousFolder = null)
        {
            using var requestLock = new DirectoryWriter(ContentIdentity.Id("cloud-team-request", GetLocalCachePath(GetDirectoryScope(binding))));
            var document = CloudSyncClient.FetchTeamDirectory(binding);
            DesktopAuthService.TryGetActiveSessionForPortal(binding.ApiBaseUrl, out var session);
            return ApplyCloudTeamDirectory(binding, document, previousFolder, verifiedEmail: session?.Email);
        }

        public static TeamDirectoryDocument SaveFullDirectoryFromNavisworks(
            TeamDirectoryDocument document,
            string explicitSyncFolder = null,
            string updatedByOverride = null,
            TeamDirectoryDocument cloudOriginal = null)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (IsCloudScope(explicitSyncFolder))
            {
                var binding = FindCloudBinding(explicitSyncFolder) ?? throw new InvalidOperationException("Cloud project is disconnected.");
                using var requestLock = new DirectoryWriter(ContentIdentity.Id("cloud-team-request", GetLocalCachePath(explicitSyncFolder)));
                var previous = (cloudOriginal ?? Load(explicitSyncFolder)).Members
                    .ToDictionary(member => member.Email, StringComparer.OrdinalIgnoreCase);
                var machineBindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var changes = document.Clone();
                changes.Members.Clear();
                foreach (var member in document.Members)
                {
                    if (!previous.TryGetValue(member.Email, out var original)) continue;
                    if (member.WindowsUser != original.WindowsUser)
                        machineBindings[member.Email] = member.WindowsUser;
                    if (member.DisplayName != original.DisplayName || member.Role != original.Role
                        || member.Department != original.Department || member.DisciplineCode != original.DisciplineCode)
                        changes.Members.Add(member.Clone());
                }
                var presetsChanged = cloudOriginal == null || !PresetsSequenceEqual(document.RolePresets, cloudOriginal.RolePresets);
                var updated = changes.Members.Count == 0 && !presetsChanged
                    ? CloudSyncClient.FetchTeamDirectory(binding)
                    : CloudSyncClient.PushTeamDirectory(binding, changes, includePresets: presetsChanged);
                return ApplyCloudTeamDirectory(binding, updated, machineBindingChanges: machineBindings);
            }

            lock (FileGate)
            {
                using var writer = AcquireDirectoryWriter(explicitSyncFolder);
                var current = Load(explicitSyncFolder);
                var now = DateTime.UtcNow;
                var next = document.Clone();
                next.Revision = Math.Max(current.Revision, next.Revision) + 1;
                next.UpdatedAtUtc = now;
                next.UpdatedBy = string.IsNullOrWhiteSpace(updatedByOverride)
                    ? Loc.ResolveActorName()
                    : updatedByOverride.Trim();

                if (next.RolePresets == null || next.RolePresets.Count == 0)
                {
                    next.RolePresets = MeetingStandardDirectory.CreateDefaultRolesDirectory();
                    next.HasCustomRolePresets = false;
                }
                else
                {
                    next.HasCustomRolePresets = !ArePresetsEqualToDefault(next.RolePresets);
                }

                EnsureNormalizedPresetsAndMembers(next);
                EnsureAtLeastOneAdmin(next, GetCurrentWindowsUser());
                PersistDocumentToTargets(next, explicitSyncFolder);
                ApplyMatchedSelfToSettings(next, GetCurrentWindowsUser());
                return next;
            }
        }

        private static bool PresetsSequenceEqual(IList<RoleDirectoryEntry> left, IList<RoleDirectoryEntry> right)
        {
            return left.Count == right.Count && left.Zip(right, (a, b) =>
                a.GroupTitle == b.GroupTitle && a.RoleName == b.RoleName && a.DepartmentName == b.DepartmentName
                && a.DisciplineCode == b.DisciplineCode && a.IsCore == b.IsCore).All(equal => equal);
        }

        public static TeamDirectoryDocument SaveAutoAssignRules(
            IList<ClashAutoAssignRule> rules,
            string explicitSyncFolder = null)
        {
            var current = Load(explicitSyncFolder);
            current.AutoAssignRules = (rules ?? Array.Empty<ClashAutoAssignRule>())
                .Where(r => r != null && (!string.IsNullOrWhiteSpace(r.Pattern) || !string.IsNullOrWhiteSpace(r.Assignee)))
                .Select(r => r.Clone())
                .ToList();
            if (IsCloudScope(explicitSyncFolder))
            {
                var binding = FindCloudBinding(explicitSyncFolder) ?? throw new InvalidOperationException("Cloud project is disconnected.");
                using var requestLock = new DirectoryWriter(ContentIdentity.Id("cloud-team-request", GetLocalCachePath(explicitSyncFolder)));
                return ApplyCloudTeamDirectory(binding, CloudSyncClient.PushTeamDirectory(binding, current, rulesOnly: true));
            }
            return SaveFullDirectoryFromNavisworks(current, explicitSyncFolder);
        }

        public static TeamDirectoryDocument UpsertSelfFromRevit(
            TeamMemberEntry selfEntry,
            string explicitSyncFolder = null)
        {
            return UpsertSelfInternal(selfEntry, "Revit", allowBootstrapAdmin: false, explicitSyncFolder, null, applyToSettings: true);
        }

        internal static TeamDirectoryDocument UpsertSelfFromRevit(
            TeamMemberEntry selfEntry,
            string explicitSyncFolder,
            string currentWindowsUserOverride,
            bool applyToSettings)
        {
            return UpsertSelfInternal(selfEntry, "Revit", allowBootstrapAdmin: false, explicitSyncFolder, currentWindowsUserOverride, applyToSettings);
        }

        public static TeamDirectoryDocument UpsertSelfFromNavisworks(
            TeamMemberEntry selfEntry,
            string explicitSyncFolder = null,
            string currentWindowsUserOverride = null,
            bool applyToSettings = true)
        {
            return UpsertSelfInternal(selfEntry, "Navisworks", allowBootstrapAdmin: true, explicitSyncFolder, currentWindowsUserOverride, applyToSettings);
        }

        private static TeamDirectoryDocument UpsertSelfInternal(
            TeamMemberEntry selfEntry,
            string registeredVia,
            bool allowBootstrapAdmin,
            string explicitSyncFolder,
            string currentWindowsUserOverride,
            bool applyToSettings)
        {
            if (selfEntry == null)
            {
                throw new ArgumentNullException(nameof(selfEntry));
            }

            lock (FileGate)
            {
                using var writer = AcquireDirectoryWriter(explicitSyncFolder);
                var targetWinUser = string.IsNullOrWhiteSpace(currentWindowsUserOverride)
                    ? GetCurrentWindowsUser()
                    : currentWindowsUserOverride.Trim();

                var doc = Load(explicitSyncFolder);
                var now = DateTime.UtcNow;
                var cleanName = (selfEntry.DisplayName ?? string.Empty).Trim();
                var cleanEmail = (selfEntry.Email ?? string.Empty).Trim();
                if (IsCloudScope(explicitSyncFolder))
                {
                    var binding = FindCloudBinding(explicitSyncFolder);
                    if (binding == null || !DesktopAuthService.TryGetActiveSessionForPortal(binding.ApiBaseUrl, out var session)
                        || !string.Equals(session.Email, cleanEmail, StringComparison.OrdinalIgnoreCase))
                        return doc;
                    var member = doc.Members.Find(m => string.Equals(m.Email, cleanEmail, StringComparison.OrdinalIgnoreCase));
                    if (member != null)
                    {
                        member.WindowsUser = targetWinUser;
                        TryWriteFile(GetLocalCachePath(explicitSyncFolder), doc, throwOnFailure: true);
                    }
                    return doc;
                }
                var cleanRole = (selfEntry.Role ?? string.Empty).Trim();
                var cleanDept = (selfEntry.Department ?? string.Empty).Trim();
                var cleanCode = string.IsNullOrWhiteSpace(selfEntry.DisciplineCode)
                    ? MeetingStandardDirectory.InferDisciplineCode(cleanRole, cleanDept)
                    : selfEntry.DisciplineCode.Trim().ToUpperInvariant();

                var hasExistingAdmin = doc.Members != null && doc.Members.Any(m => m != null && m.IsAdmin);
                var existing = doc.Members.FirstOrDefault(m =>
                    m != null && MatchesWindowsUser(m.WindowsUser, targetWinUser));
                if (existing != null)
                {
                    existing.DisplayName = cleanName;
                    existing.Email = cleanEmail;
                    existing.Role = cleanRole;
                    existing.Department = cleanDept;
                    existing.DisciplineCode = cleanCode;
                    existing.WindowsUser = targetWinUser;
                    existing.RegisteredVia = registeredVia;
                    if (allowBootstrapAdmin && !hasExistingAdmin)
                    {
                        existing.IsAdmin = true;
                    }
                    existing.UpdatedAtUtc = now;
                }
                else
                {
                    doc.Members.Add(new TeamMemberEntry
                    {
                        Id = "u_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                        DisplayName = cleanName,
                        Email = cleanEmail,
                        Role = cleanRole,
                        Department = cleanDept,
                        DisciplineCode = cleanCode,
                        WindowsUser = targetWinUser,
                        RegisteredVia = registeredVia,
                        IsAdmin = allowBootstrapAdmin && !hasExistingAdmin,
                        UpdatedAtUtc = now
                    });
                }

                doc.Revision += 1;
                doc.UpdatedAtUtc = now;
                doc.UpdatedBy = string.IsNullOrWhiteSpace(cleanName) ? targetWinUser : cleanName;

                EnsureNormalizedPresetsAndMembers(doc);
                PersistDocumentToTargets(doc, explicitSyncFolder);

                if (applyToSettings)
                {
                    ApplyMatchedSelfToSettings(doc, targetWinUser);
                }

                return doc;
            }
        }

        public static bool IsCurrentUserAdmin(
            TeamDirectoryDocument document = null,
            string explicitSyncFolder = null,
            string currentWindowsUserOverride = null,
            string displayNameOverride = null,
            string emailOverride = null)
        {
            var doc = document ?? Load(explicitSyncFolder);
            if (IsCloudScope(explicitSyncFolder))
            {
                var binding = FindCloudBinding(explicitSyncFolder);
                return binding != null
                    && DesktopAuthService.TryGetActiveSessionForPortal(binding.ApiBaseUrl, out var session)
                    && (session.EffectiveIsSuperAdmin || doc.Members.Any(m => m.IsAdmin
                        && string.Equals(m.Email, session.Email, StringComparison.OrdinalIgnoreCase)));
            }
            if (doc?.Members == null || doc.Members.Count == 0)
            {
                return true;
            }

            var admins = doc.Members.Where(m => m != null && m.IsAdmin).ToList();
            if (admins.Count == 0)
            {
                return true;
            }

            var winUser = string.IsNullOrWhiteSpace(currentWindowsUserOverride)
                ? GetCurrentWindowsUser()
                : currentWindowsUserOverride.Trim();
            var useSettingsFallback = currentWindowsUserOverride == null
                && displayNameOverride == null
                && emailOverride == null;

            DesktopAuthSession activeCloudSession = null;
            if (useSettingsFallback
                && DesktopAuthService.TryGetActiveSession(out var verifiedSession))
            {
                activeCloudSession = verifiedSession;
                if (activeCloudSession.EffectiveIsSuperAdmin)
                {
                    return true;
                }
            }

            var settings = useSettingsFallback ? Loc.GetCurrentSettings() : null;
            var displayName = (displayNameOverride ?? settings?.UserDisplayName ?? string.Empty).Trim();
            var email = (emailOverride ?? (activeCloudSession?.Email ?? settings?.UserEmail) ?? string.Empty).Trim();
            var legacyUser = useSettingsFallback ? Environment.MachineName + "\\" + Environment.UserName : null;

            foreach (var admin in admins)
            {
                if (activeCloudSession != null
                    && !string.IsNullOrWhiteSpace(activeCloudSession.Email)
                    && !string.IsNullOrWhiteSpace(admin.Email)
                    && string.Equals(admin.Email.Trim(), activeCloudSession.Email.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (!string.IsNullOrWhiteSpace(admin.WindowsUser))
                {
                    if (MatchesWindowsUser(admin.WindowsUser, winUser) || MatchesWindowsUser(admin.WindowsUser, legacyUser))
                    {
                        return true;
                    }

                    continue;
                }

                if (!string.IsNullOrWhiteSpace(email)
                    && !string.IsNullOrWhiteSpace(admin.Email)
                    && string.Equals(admin.Email.Trim(), email, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (!string.IsNullOrWhiteSpace(displayName)
                    && !string.IsNullOrWhiteSpace(admin.DisplayName)
                    && string.Equals(admin.DisplayName.Trim(), displayName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static void EnsureAtLeastOneAdmin(TeamDirectoryDocument doc, string preferredWindowsUser = null)
        {
            if (doc?.Members == null || doc.Members.Count == 0)
            {
                return;
            }

            if (doc.Members.Any(m => m != null && m.IsAdmin))
            {
                return;
            }

            var preferred = !string.IsNullOrWhiteSpace(preferredWindowsUser)
                ? doc.Members.FirstOrDefault(m =>
                    m != null
                    && !string.IsNullOrWhiteSpace(m.WindowsUser)
                    && MatchesWindowsUser(m.WindowsUser, preferredWindowsUser))
                : null;
            var candidate = preferred
                ?? doc.Members.FirstOrDefault(m =>
                    m != null
                    && !string.Equals(m.RegisteredVia, "Revit", StringComparison.OrdinalIgnoreCase)
                    && ((m.Role ?? string.Empty).IndexOf("Manager", StringComparison.OrdinalIgnoreCase) >= 0
                        || (m.Role ?? string.Empty).IndexOf("Coordinator", StringComparison.OrdinalIgnoreCase) >= 0))
                ?? doc.Members.FirstOrDefault(m =>
                    m != null && !string.Equals(m.RegisteredVia, "Revit", StringComparison.OrdinalIgnoreCase))
                ?? doc.Members.FirstOrDefault(m => m != null);

            if (candidate != null)
            {
                candidate.IsAdmin = true;
            }
        }

        public static TeamDirectoryDocument SyncWithChannelFolder(
            string channelFolderPath,
            bool applyMatchedSelfToSettings = true)
        {
            if (string.IsNullOrWhiteSpace(channelFolderPath) || !Directory.Exists(channelFolderPath))
            {
                return Load(channelFolderPath);
            }

            lock (FileGate)
            {
                using var writer = AcquireDirectoryWriter(channelFolderPath);
                var localPath = GetLocalCachePath(channelFolderPath);
                var remotePath = Path.Combine(channelFolderPath.Trim(), DirectoryFileName);

                var hasLocal = TryReadFile(localPath, out var localDoc);
                var hasRemote = TryReadFile(remotePath, out var remoteDoc);

                var candidates = new List<TeamDirectoryDocument>();
                if (hasLocal) candidates.Add(localDoc);
                if (hasRemote) candidates.Add(remoteDoc);

                if (candidates.Count == 0)
                {
                    return Load(channelFolderPath);
                }

                var merged = MergeDocuments(candidates);
                EnsureNormalizedPresetsAndMembers(merged);

                var mergedContent = SerializeJson(merged);
                if (!hasLocal || mergedContent != SerializeJson(localDoc))
                {
                    TryWriteFile(localPath, merged);
                }

                if (!hasRemote || mergedContent != SerializeJson(remoteDoc))
                {
                    TryWriteFile(remotePath, merged);
                }

                if (applyMatchedSelfToSettings)
                {
                    ApplyMatchedSelfToSettings(merged, GetCurrentWindowsUser());
                }

                return merged;
            }
        }

        public static TeamDirectoryDocument TryMergeFromFile(string externalDirectoryFilePath, bool persistLocal = true, string explicitSyncFolder = null)
        {
            if (string.IsNullOrWhiteSpace(externalDirectoryFilePath) || !File.Exists(externalDirectoryFilePath))
            {
                return null;
            }

            lock (FileGate)
            {
                using var writer = AcquireDirectoryWriter(explicitSyncFolder);
                if (!TryReadFile(externalDirectoryFilePath, out var externalDoc) || externalDoc == null)
                {
                    return null;
                }

                var localPath = GetLocalCachePath(explicitSyncFolder);
                var hasLocal = TryReadFile(localPath, out var localDoc);

                var candidates = new List<TeamDirectoryDocument>();
                if (hasLocal) candidates.Add(localDoc);
                candidates.Add(externalDoc);

                var merged = MergeDocuments(candidates);
                EnsureNormalizedPresetsAndMembers(merged);

                if (persistLocal && (!hasLocal || SerializeJson(merged) != SerializeJson(localDoc)))
                {
                    TryWriteFile(localPath, merged);
                }

                return merged;
            }
        }

        public static TeamMemberEntry FindSelfMember(TeamDirectoryDocument document, string windowsUser = null)
        {
            if (document?.Members == null)
            {
                return null;
            }

            var target = string.IsNullOrWhiteSpace(windowsUser)
                ? GetCurrentWindowsUser()
                : windowsUser.Trim();
            var member = document.Members.FirstOrDefault(m => m != null && MatchesWindowsUser(m.WindowsUser, target));
            if (member != null)
                return member;

            if (MatchesWindowsUser(target, GetCurrentWindowsUser()))
            {
                var legacyAccount = Environment.MachineName + "\\" + Environment.UserName;
                member = document.Members.FirstOrDefault(m => m != null && MatchesWindowsUser(m.WindowsUser, legacyAccount));
                if (member != null)
                    return member;

                var settings = Loc.GetCurrentSettings();
                var matches = document.Members.Where(m => m != null && string.IsNullOrWhiteSpace(m.WindowsUser) &&
                    ((!string.IsNullOrWhiteSpace(settings.UserEmail) && string.Equals(m.Email, settings.UserEmail, StringComparison.OrdinalIgnoreCase)) ||
                    (string.IsNullOrWhiteSpace(m.Email) && !string.IsNullOrWhiteSpace(settings.UserDisplayName) &&
                        string.Equals(m.DisplayName, settings.UserDisplayName, StringComparison.OrdinalIgnoreCase)))).Take(2).ToList();
                return matches.Count == 1 ? matches[0] : null;
            }

            return null;
        }

        public static string FormatMemberPickerLabel(TeamMemberEntry member)
        {
            if (member == null)
            {
                return string.Empty;
            }

            var baseName = (member.DisplayName ?? string.Empty).Trim();
            var suffixParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(member.DisciplineCode))
            {
                suffixParts.Add("[" + member.DisciplineCode.Trim() + "]");
            }
            if (!string.IsNullOrWhiteSpace(member.Role))
            {
                suffixParts.Add(member.Role.Trim());
            }
            if (!string.IsNullOrWhiteSpace(member.Email))
            {
                suffixParts.Add(member.Email.Trim());
            }

            return suffixParts.Count == 0
                ? baseName
                : baseName + " — " + string.Join(" · ", suffixParts);
        }

        public static TeamMemberEntry FindMemberByToken(IEnumerable<TeamMemberEntry> members, string rawToken)
        {
            if (members == null || string.IsNullOrWhiteSpace(rawToken))
            {
                return null;
            }

            var token = rawToken.Trim();
            var list = members as IList<TeamMemberEntry> ?? members.ToList();

            var byName = list.FirstOrDefault(m =>
                m != null
                && !string.IsNullOrWhiteSpace(m.DisplayName)
                && string.Equals(m.DisplayName.Trim(), token, StringComparison.OrdinalIgnoreCase));
            if (byName != null)
            {
                return byName;
            }

            var byWin = list.FirstOrDefault(m =>
                m != null
                && !string.IsNullOrWhiteSpace(m.WindowsUser)
                && MatchesWindowsUser(m.WindowsUser, token));
            if (byWin != null)
            {
                return byWin;
            }

            return list.FirstOrDefault(m =>
                m != null
                && !string.IsNullOrWhiteSpace(m.Email)
                && string.Equals(m.Email.Trim(), token, StringComparison.OrdinalIgnoreCase));
        }

        public static string ResolveCanonicalMemberName(
            IEnumerable<TeamMemberEntry> members,
            string rawToken,
            out TeamMemberEntry matchedMember)
        {
            matchedMember = FindMemberByToken(members, rawToken);
            if (matchedMember != null && !string.IsNullOrWhiteSpace(matchedMember.DisplayName))
            {
                return matchedMember.DisplayName.Trim();
            }

            matchedMember = null;
            return (rawToken ?? string.Empty).Trim();
        }

        public static string FormatMemberCompactBadge(TeamMemberEntry member, string fallbackName)
        {
            if (member == null)
            {
                return fallbackName ?? string.Empty;
            }

            var baseName = !string.IsNullOrWhiteSpace(member.DisplayName)
                ? member.DisplayName.Trim()
                : (fallbackName ?? string.Empty);

            if (!string.IsNullOrWhiteSpace(member.DisciplineCode))
            {
                return baseName + " [" + member.DisciplineCode.Trim() + "]";
            }

            if (!string.IsNullOrWhiteSpace(member.Role))
            {
                return baseName + " · " + member.Role.Trim();
            }

            return baseName;
        }

        public static string ResolveSelfDisplayNameOrFallback(TeamDirectoryDocument doc = null)
        {
            var settingsName = (Loc.GetCurrentSettings()?.UserDisplayName ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(settingsName))
            {
                return settingsName;
            }

            var self = FindSelfMember(doc ?? Load());
            if (self != null && !string.IsNullOrWhiteSpace(self.DisplayName))
            {
                return self.DisplayName.Trim();
            }

            return Loc.ResolveActorName();
        }

        public static string ResolveSelfRoleOrFallback(TeamDirectoryDocument doc = null, string defaultRole = "BIM Coordinator")
        {
            var settingsRole = (Loc.GetCurrentSettings()?.UserRole ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(settingsRole))
            {
                return settingsRole;
            }

            var self = FindSelfMember(doc ?? Load());
            if (self != null && !string.IsNullOrWhiteSpace(self.Role))
            {
                return self.Role.Trim();
            }

            return defaultRole ?? string.Empty;
        }

        internal static void ApplyMatchedSelfToSettings(TeamDirectoryDocument document, string windowsUser)
        {
            var self = FindSelfMember(document, windowsUser);
            if (self == null)
            {
                return;
            }

            var current = Loc.GetCurrentSettings();
            var nextName = (self.DisplayName ?? string.Empty).Trim();
            var nextEmail = (self.Email ?? string.Empty).Trim();
            var nextRole = (self.Role ?? string.Empty).Trim();
            var nextDept = (self.Department ?? string.Empty).Trim();
            var nextCode = (self.DisciplineCode ?? string.Empty).Trim();

            var changed = false;
            if (!string.IsNullOrWhiteSpace(nextName) && !string.Equals(current.UserDisplayName, nextName, StringComparison.Ordinal))
            {
                current.UserDisplayName = nextName;
                changed = true;
            }

            if (!string.Equals(current.UserEmail ?? string.Empty, nextEmail, StringComparison.Ordinal))
            {
                current.UserEmail = nextEmail;
                changed = true;
            }

            if (!string.Equals(current.UserRole ?? string.Empty, nextRole, StringComparison.Ordinal))
            {
                current.UserRole = nextRole;
                changed = true;
            }

            if (!string.Equals(current.UserDepartment ?? string.Empty, nextDept, StringComparison.Ordinal))
            {
                current.UserDepartment = nextDept;
                changed = true;
            }

            if (!string.Equals(current.UserDisciplineCode ?? string.Empty, nextCode, StringComparison.Ordinal))
            {
                current.UserDisciplineCode = nextCode;
                changed = true;
            }

            if (changed)
            {
                Loc.ApplySettings(current, persist: true);
            }
        }

        private static TeamDirectoryDocument MergeDocuments(IList<TeamDirectoryDocument> docs)
        {
            if (docs == null || docs.Count == 0)
            {
                return new TeamDirectoryDocument
                {
                    Revision = 0,
                    UpdatedAtUtc = DateTime.UtcNow,
                    RolePresets = MeetingStandardDirectory.CreateDefaultRolesDirectory()
                };
            }

            var ordered = docs
                .Where(d => d != null)
                .OrderByDescending(d => d.Revision)
                .ThenByDescending(d => d.UpdatedAtUtc)
                .ToList();

            var winner = ordered[0].Clone();

            // Preserve any newer self-registration or member update from other replicas occurring after winner's timestamp.
            foreach (var other in ordered.Skip(1))
            {
                if (other.Members == null)
                {
                    continue;
                }

                foreach (var candidate in other.Members)
                {
                    if (candidate == null)
                    {
                        continue;
                    }

                    var existing = FindMatchingMember(winner.Members, candidate);
                    if (existing != null)
                    {
                        if (candidate.UpdatedAtUtc > existing.UpdatedAtUtc)
                        {
                            existing.DisplayName = candidate.DisplayName;
                            existing.Email = candidate.Email;
                            existing.Role = candidate.Role;
                            existing.Department = candidate.Department;
                            existing.DisciplineCode = candidate.DisciplineCode;
                            existing.WindowsUser = candidate.WindowsUser;
                            existing.RegisteredVia = candidate.RegisteredVia;
                            if (!string.Equals(candidate.RegisteredVia, "Revit", StringComparison.OrdinalIgnoreCase))
                            {
                                existing.IsAdmin = candidate.IsAdmin;
                            }
                            existing.UpdatedAtUtc = candidate.UpdatedAtUtc;
                        }
                    }
                    else if (other.Revision == winner.Revision || candidate.UpdatedAtUtc >= winner.UpdatedAtUtc)
                    {
                        var added = candidate.Clone();
                        if (string.Equals(added.RegisteredVia, "Revit", StringComparison.OrdinalIgnoreCase))
                            added.IsAdmin = false;
                        winner.Members.Add(added);
                    }
                }

                if ((winner.AutoAssignRules == null || winner.AutoAssignRules.Count == 0)
                    && other.AutoAssignRules != null
                    && other.AutoAssignRules.Count > 0)
                {
                    winner.AutoAssignRules = other.AutoAssignRules.Select(r => r.Clone()).ToList();
                }
            }

            return winner;
        }

        private static TeamMemberEntry FindMatchingMember(IEnumerable<TeamMemberEntry> members, TeamMemberEntry target)
        {
            if (members == null || target == null)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(target.Id))
            {
                var byId = members.FirstOrDefault(m =>
                    m != null && string.Equals(m.Id, target.Id, StringComparison.OrdinalIgnoreCase));
                if (byId != null)
                {
                    return byId;
                }
            }

            if (!string.IsNullOrWhiteSpace(target.WindowsUser))
            {
                var byWin = members.FirstOrDefault(m =>
                    m != null && MatchesWindowsUser(m.WindowsUser, target.WindowsUser));
                if (byWin != null)
                {
                    return byWin;
                }
            }

            return null;
        }

        private static void EnsureNormalizedPresetsAndMembers(TeamDirectoryDocument doc)
        {
            if (doc.Members == null)
            {
                doc.Members = new List<TeamMemberEntry>();
            }

            doc.Members.RemoveAll(m => m == null
                || (string.IsNullOrWhiteSpace(m.DisplayName)
                    && string.IsNullOrWhiteSpace(m.Email)
                    && string.IsNullOrWhiteSpace(m.WindowsUser)));

            foreach (var m in doc.Members)
            {
                if (string.IsNullOrWhiteSpace(m.Id))
                {
                    m.Id = "u_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                }

                m.DisplayName = (m.DisplayName ?? string.Empty).Trim();
                m.Email = (m.Email ?? string.Empty).Trim();
                m.Role = (m.Role ?? string.Empty).Trim();
                m.Department = (m.Department ?? string.Empty).Trim();
                m.WindowsUser = (m.WindowsUser ?? string.Empty).Trim();
                m.RegisteredVia = string.IsNullOrWhiteSpace(m.RegisteredVia) ? "Navisworks" : m.RegisteredVia.Trim();
                if (string.IsNullOrWhiteSpace(m.DisciplineCode))
                {
                    m.DisciplineCode = MeetingStandardDirectory.InferDisciplineCode(m.Role, m.Department);
                }
                else
                {
                    m.DisciplineCode = m.DisciplineCode.Trim().ToUpperInvariant();
                }

                if (m.UpdatedAtUtc == default)
                {
                    m.UpdatedAtUtc = DateTime.UtcNow;
                }
            }

            if (doc.RolePresets == null)
            {
                doc.RolePresets = new List<RoleDirectoryEntry>();
            }

            doc.RolePresets.RemoveAll(r => r == null || string.IsNullOrWhiteSpace(r.RoleName));
            if (doc.RolePresets.Count == 0 && !doc.HasCustomRolePresets)
            {
                doc.RolePresets = MeetingStandardDirectory.CreateDefaultRolesDirectory();
            }

            foreach (var r in doc.RolePresets)
            {
                r.GroupTitle = string.IsNullOrWhiteSpace(r.GroupTitle)
                    ? MeetingStandardDirectory.CoreGroupTitle
                    : r.GroupTitle.Trim();
                r.RoleName = (r.RoleName ?? string.Empty).Trim();
                r.DepartmentName = (r.DepartmentName ?? string.Empty).Trim();
                r.IsCore = r.GroupTitle.TrimStart().StartsWith("1.", StringComparison.Ordinal) || r.IsCore;
                r.DisciplineCode = string.IsNullOrWhiteSpace(r.DisciplineCode)
                    ? MeetingStandardDirectory.InferDisciplineCode(r.RoleName, r.DepartmentName)
                    : r.DisciplineCode.Trim().ToUpperInvariant();
            }
        }

        private static bool ArePresetsEqualToDefault(IList<RoleDirectoryEntry> presets)
        {
            var defaults = MeetingStandardDirectory.CreateDefaultRolesDirectory();
            if (presets == null || presets.Count != defaults.Count)
            {
                return false;
            }

            for (var i = 0; i < defaults.Count; i++)
            {
                var a = defaults[i];
                var b = presets[i];
                if (b == null
                    || !string.Equals(a.GroupTitle, b.GroupTitle ?? string.Empty, StringComparison.Ordinal)
                    || !string.Equals(a.RoleName, b.RoleName ?? string.Empty, StringComparison.Ordinal)
                    || !string.Equals(a.DepartmentName, b.DepartmentName ?? string.Empty, StringComparison.Ordinal)
                    || !string.Equals(a.DisciplineCode, b.DisciplineCode ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        private static void PersistDocumentToTargets(TeamDirectoryDocument doc, string explicitSyncFolder)
        {
            TryWriteFile(GetLocalCachePath(explicitSyncFolder), doc);
            foreach (var folder in ResolveSyncFolders(explicitSyncFolder))
            {
                if (!Directory.Exists(folder) && string.Equals(folder, explicitSyncFolder, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        Directory.CreateDirectory(folder);
                    }
                    catch
                    {
                        continue;
                    }
                }

                if (Directory.Exists(folder))
                {
                    TryWriteFile(Path.Combine(folder, DirectoryFileName), doc);
                }
            }
        }

        private static bool TryReadFile(string path, out TeamDirectoryDocument doc)
        {
            doc = null;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return false;
            }

            try
            {
                string json;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    json = reader.ReadToEnd();
                }

                doc = DeserializeJson(json);
                return doc != null;
            }
            catch
            {
                return false;
            }
        }

        private static DirectoryWriter AcquireDirectoryWriter(string folder)
        {
            var path = IsCloudScope(folder) ? GetLocalCachePath(folder) :
                string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder)
                ? GetLocalCachePath() : Path.Combine(folder.Trim(), DirectoryFileName);
            return new DirectoryWriter(ContentIdentity.Id("team-directory-writer", Path.GetFullPath(path).ToUpperInvariant()));
        }

        private sealed class DirectoryWriter : IDisposable
        {
            private readonly Mutex _mutex;

            internal DirectoryWriter(Guid id)
            {
                _mutex = new Mutex(false, "Local\\BIMIssueManager.TeamDirectory." + id.ToString("N"));
                try
                {
                    if (!_mutex.WaitOne(TimeSpan.FromSeconds(5)))
                        throw new IOException("Timed out waiting for the team directory writer.");
                }
                catch (AbandonedMutexException) { }
                catch { _mutex.Dispose(); throw; }
            }

            public void Dispose()
            {
                _mutex.ReleaseMutex();
                _mutex.Dispose();
            }
        }

        private static void TryWriteFile(string path, TeamDirectoryDocument doc, bool throwOnFailure = false)
        {
            if (string.IsNullOrWhiteSpace(path) || doc == null)
            {
                return;
            }

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = SerializeJson(doc);
            var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            catch (IOException) when (!throwOnFailure)
            {
            }
            catch (UnauthorizedAccessException) when (!throwOnFailure)
            {
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); }
                    catch { }
                }
            }
        }

        internal static string SerializeJson(TeamDirectoryDocument doc, string projectId = null, bool rulesOnly = false, bool includePresets = true)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            if (projectId != null)
                sb.Append("  \"projectId\": \"").Append(EscapeJson(projectId)).AppendLine("\",");
            sb.Append("  \"schema\": \"team-directory-sync/v2\",").AppendLine();
            sb.Append("  \"revision\": ").Append(doc.Revision.ToString(CultureInfo.InvariantCulture)).AppendLine(",");
            sb.Append("  \"updatedAtUtc\": \"").Append(EscapeJson(doc.UpdatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture))).AppendLine("\",");
            sb.Append("  \"updatedBy\": \"").Append(EscapeJson(doc.UpdatedBy ?? string.Empty)).AppendLine("\",");
            sb.Append("  \"hasCustomRolePresets\": ").Append(doc.HasCustomRolePresets ? "true" : "false").AppendLine(",");
            if (doc.CloudSchemaReady) sb.AppendLine("  \"schemaReady\": true,");

            if (!rulesOnly)
            {
                sb.AppendLine("  \"members\": [");
                var members = doc.Members ?? new List<TeamMemberEntry>();
                for (var i = 0; i < members.Count; i++)
                {
                    var m = members[i];
                    sb.AppendLine("    {");
                    sb.Append("      \"id\": \"").Append(EscapeJson(m.Id ?? string.Empty)).AppendLine("\",");
                    sb.Append("      \"displayName\": \"").Append(EscapeJson(m.DisplayName ?? string.Empty)).AppendLine("\",");
                    sb.Append("      \"email\": \"").Append(EscapeJson(m.Email ?? string.Empty)).AppendLine("\",");
                    sb.Append(projectId == null ? "      \"role\": \"" : "      \"directoryRole\": \"").Append(EscapeJson(m.Role ?? string.Empty)).AppendLine("\",");
                    sb.Append("      \"department\": \"").Append(EscapeJson(m.Department ?? string.Empty)).AppendLine("\",");
                    sb.Append("      \"disciplineCode\": \"").Append(EscapeJson(m.DisciplineCode ?? string.Empty)).AppendLine("\",");
                    if (projectId == null)
                    {
                        sb.Append("      \"winUser\": \"").Append(EscapeJson(m.WindowsUser ?? string.Empty)).AppendLine("\",");
                        sb.Append("      \"registeredVia\": \"").Append(EscapeJson(m.RegisteredVia ?? "Navisworks")).AppendLine("\",");
                    }
                    sb.Append("      \"isAdmin\": ").Append(m.IsAdmin ? "true" : "false").AppendLine(",");
                    sb.Append("      \"updatedAtUtc\": \"").Append(EscapeJson(m.UpdatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture))).AppendLine("\"");
                    sb.Append("    }").AppendLine(i < members.Count - 1 ? "," : string.Empty);
                }
                sb.AppendLine(includePresets || projectId == null ? "  ]," : "  ]");

                if (includePresets)
                {
                    sb.AppendLine("  \"rolePresets\": [");
                    var presets = doc.RolePresets ?? new List<RoleDirectoryEntry>();
                    for (var i = 0; i < presets.Count; i++)
                    {
                        var p = presets[i];
                        sb.AppendLine("    {");
                        sb.Append("      \"group\": \"").Append(EscapeJson(p.GroupTitle ?? string.Empty)).AppendLine("\",");
                        sb.Append("      \"role\": \"").Append(EscapeJson(p.RoleName ?? string.Empty)).AppendLine("\",");
                        sb.Append("      \"department\": \"").Append(EscapeJson(p.DepartmentName ?? string.Empty)).AppendLine("\",");
                        sb.Append("      \"code\": \"").Append(EscapeJson(p.DisciplineCode ?? string.Empty)).AppendLine("\",");
                        sb.Append("      \"isCore\": ").Append(p.IsCore ? "true" : "false").AppendLine();
                        sb.Append("    }").AppendLine(i < presets.Count - 1 ? "," : string.Empty);
                    }
                    sb.AppendLine(projectId == null ? "  ]," : "  ]");
                }
            }

            if (projectId == null || rulesOnly)
            {
                sb.AppendLine("  \"autoAssignRules\": [");
                var rules = doc.AutoAssignRules ?? new List<ClashAutoAssignRule>();
                for (var i = 0; i < rules.Count; i++)
                {
                    var r = rules[i];
                    sb.AppendLine("    {");
                    sb.Append("      \"id\": \"").Append(EscapeJson(r.Id ?? string.Empty)).AppendLine("\",");
                    sb.Append("      \"isActive\": ").Append(r.IsActive ? "true" : "false").AppendLine(",");
                    sb.Append("      \"pattern\": \"").Append(EscapeJson(r.Pattern ?? string.Empty)).AppendLine("\",");
                    sb.Append("      \"assignee\": \"").Append(EscapeJson(r.Assignee ?? string.Empty)).AppendLine("\",");
                    sb.Append("      \"defaultPriority\": \"").Append(EscapeJson(r.DefaultPriority.HasValue ? r.DefaultPriority.Value.ToString() : string.Empty)).AppendLine("\",");
                    sb.Append("      \"updatedAtUtc\": \"").Append(EscapeJson(r.UpdatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture))).AppendLine("\"");
                    sb.Append("    }").AppendLine(i < rules.Count - 1 ? "," : string.Empty);
                }
                sb.AppendLine("  ]");
            }
            sb.AppendLine("}");
            return sb.ToString();
        }

        internal static TeamDirectoryDocument DeserializeJson(string json, bool cloudResponse = false)
        {
            var rootObj = JsonReader.Parse(json) as Dictionary<string, object>;
            if (rootObj == null)
            {
                return null;
            }
            if (cloudResponse && (!ReadBool(rootObj, "ok", false)
                || !TryGetValueIgnoreCase(rootObj, "members", out var roster) || !(roster is List<object>)))
                return null;

            var doc = new TeamDirectoryDocument
            {
                Revision = ReadLong(rootObj, "revision"),
                UpdatedAtUtc = ReadUtcDate(rootObj, "updatedAtUtc"),
                UpdatedBy = ReadString(rootObj, "updatedBy"),
                HasCustomRolePresets = ReadBool(rootObj, "hasCustomRolePresets", false),
                CloudSchemaReady = ReadBool(rootObj, "schemaReady", false)
            };

            if (TryGetValueIgnoreCase(rootObj, "members", out var membersObj) && membersObj is List<object> memberList)
            {
                foreach (var item in memberList)
                {
                    if (!(item is Dictionary<string, object> dict))
                    {
                        continue;
                    }

                    doc.Members.Add(new TeamMemberEntry
                    {
                        Id = ReadString(dict, "id"),
                        DisplayName = ReadString(dict, "displayName"),
                        Email = ReadString(dict, "email"),
                        Role = ReadString(dict, cloudResponse ? "directoryRole" : "role"),
                        Department = ReadString(dict, "department"),
                        DisciplineCode = ReadString(dict, "disciplineCode"),
                        WindowsUser = ReadString(dict, "winUser"),
                        RegisteredVia = ReadString(dict, "registeredVia"),
                        IsAdmin = ReadBool(dict, "isAdmin", false),
                        UpdatedAtUtc = ReadUtcDate(dict, "updatedAtUtc")
                    });
                }
            }

            if (TryGetValueIgnoreCase(rootObj, "rolePresets", out var presetsObj) && presetsObj is List<object> presetList)
            {
                foreach (var item in presetList)
                {
                    if (!(item is Dictionary<string, object> dict))
                    {
                        continue;
                    }

                    var groupTitle = ReadString(dict, "group");
                    var roleName = ReadString(dict, "role");
                    var deptName = ReadString(dict, "department");
                    var code = ReadString(dict, "code");
                    var isCore = ReadBool(dict, "isCore", groupTitle.TrimStart().StartsWith("1.", StringComparison.Ordinal));
                    doc.RolePresets.Add(new RoleDirectoryEntry(groupTitle, roleName, deptName, isCore, code));
                }
            }

            if (TryGetValueIgnoreCase(rootObj, "autoAssignRules", out var rulesObj) && rulesObj is List<object> ruleList)
            {
                foreach (var item in ruleList)
                {
                    if (!(item is Dictionary<string, object> dict))
                    {
                        continue;
                    }

                    var priRaw = ReadString(dict, "defaultPriority");
                    IssuePriority? defaultPri = Enum.TryParse(priRaw, true, out IssuePriority parsedPri)
                        ? parsedPri
                        : (IssuePriority?)null;

                    doc.AutoAssignRules.Add(new ClashAutoAssignRule
                    {
                        Id = ReadString(dict, "id"),
                        IsActive = ReadBool(dict, "isActive", true),
                        Pattern = ReadString(dict, "pattern"),
                        Assignee = ReadString(dict, "assignee"),
                        DefaultPriority = defaultPri,
                        UpdatedAtUtc = ReadUtcDate(dict, "updatedAtUtc")
                    });
                }
            }

            return doc;
        }

        private static bool TryGetValueIgnoreCase(Dictionary<string, object> dict, string key, out object value)
        {
            foreach (var kv in dict)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kv.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }

        private static string ReadString(Dictionary<string, object> dict, string key)
        {
            return TryGetValueIgnoreCase(dict, key, out var val) && val != null
                ? Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty
                : string.Empty;
        }

        private static long ReadLong(Dictionary<string, object> dict, string key)
        {
            if (!TryGetValueIgnoreCase(dict, key, out var val) || val == null)
            {
                return 0;
            }

            return long.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;
        }

        private static bool ReadBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            if (!TryGetValueIgnoreCase(dict, key, out var val) || val == null)
            {
                return fallback;
            }

            if (val is bool b)
            {
                return b;
            }

            return bool.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), out var parsed)
                ? parsed
                : fallback;
        }

        private static DateTime ReadUtcDate(Dictionary<string, object> dict, string key)
        {
            var raw = ReadString(dict, key);
            if (!string.IsNullOrWhiteSpace(raw)
                && DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            {
                return parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
            }

            return DateTime.UtcNow;
        }

        private static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < ' ')
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:X4}", (int)ch);
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }

            return sb.ToString();
        }

        private sealed class JsonReader
        {
            private readonly string _text;
            private int _pos;

            private JsonReader(string text)
            {
                _text = text ?? string.Empty;
            }

            public static object Parse(string json)
            {
                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }

                var reader = new JsonReader(json);
                return reader.ReadValue();
            }

            private object ReadValue()
            {
                SkipWhitespace();
                if (_pos >= _text.Length)
                {
                    return null;
                }

                var ch = _text[_pos];
                switch (ch)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't':
                    case 'f':
                        return ReadBoolean();
                    case 'n':
                        ReadNull();
                        return null;
                    default:
                        if (ch == '-' || char.IsDigit(ch))
                        {
                            return ReadNumberText();
                        }
                        _pos++;
                        return null;
                }
            }

            private Dictionary<string, object> ReadObject()
            {
                var obj = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                _pos++; // '{'
                while (_pos < _text.Length)
                {
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] == '}')
                    {
                        _pos++;
                        break;
                    }

                    if (_text[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }

                    if (_text[_pos] != '"')
                    {
                        _pos++;
                        continue;
                    }

                    var key = ReadString();
                    SkipWhitespace();
                    if (_pos < _text.Length && _text[_pos] == ':')
                    {
                        _pos++;
                    }

                    var val = ReadValue();
                    if (key != null)
                    {
                        obj[key] = val;
                    }
                }

                return obj;
            }

            private List<object> ReadArray()
            {
                var list = new List<object>();
                _pos++; // '['
                while (_pos < _text.Length)
                {
                    SkipWhitespace();
                    if (_pos >= _text.Length || _text[_pos] == ']')
                    {
                        _pos++;
                        break;
                    }

                    if (_text[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }

                    list.Add(ReadValue());
                }

                return list;
            }

            private string ReadString()
            {
                if (_pos >= _text.Length || _text[_pos] != '"')
                {
                    return string.Empty;
                }

                _pos++;
                var sb = new StringBuilder();
                while (_pos < _text.Length)
                {
                    var ch = _text[_pos++];
                    if (ch == '"')
                    {
                        return sb.ToString();
                    }

                    if (ch == '\\' && _pos < _text.Length)
                    {
                        var esc = _text[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_pos + 4 <= _text.Length
                                    && int.TryParse(_text.Substring(_pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                                {
                                    sb.Append((char)code);
                                    _pos += 4;
                                }
                                break;
                            default:
                                sb.Append(esc);
                                break;
                        }
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }

                return sb.ToString();
            }

            private object ReadBoolean()
            {
                if (_pos + 4 <= _text.Length && string.Compare(_text, _pos, "true", 0, 4, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    _pos += 4;
                    return true;
                }

                if (_pos + 5 <= _text.Length && string.Compare(_text, _pos, "false", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    _pos += 5;
                    return false;
                }

                _pos++;
                return false;
            }

            private void ReadNull()
            {
                if (_pos + 4 <= _text.Length && string.Compare(_text, _pos, "null", 0, 4, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    _pos += 4;
                    return;
                }

                _pos++;
            }

            private string ReadNumberText()
            {
                var start = _pos;
                while (_pos < _text.Length && (_text[_pos] == '-' || _text[_pos] == '.' || _text[_pos] == 'e' || _text[_pos] == 'E' || _text[_pos] == '+' || char.IsDigit(_text[_pos])))
                {
                    _pos++;
                }

                return _text.Substring(start, _pos - start);
            }

            private void SkipWhitespace()
            {
                while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
                {
                    _pos++;
                }
            }
        }
    }
}
