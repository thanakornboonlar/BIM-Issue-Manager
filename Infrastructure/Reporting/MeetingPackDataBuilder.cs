using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Settings;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Infrastructure.Reporting
{
    internal sealed class MeetingBuildingDataset
    {
        public MeetingBuildingSource Source { get; set; }
        public string BuildingCode { get; set; } = string.Empty;
        public string AttachmentRootDirectory { get; set; } = string.Empty;
        public IList<Issue> Issues { get; set; } = new List<Issue>();
        public IDictionary<Guid, string> LatestCommentsByIssueId { get; set; } = new Dictionary<Guid, string>();
        public IDictionary<Guid, string> PrimaryImageRelativePaths { get; set; } = new Dictionary<Guid, string>();
        public IDictionary<Guid, string> AfterImageRelativePaths { get; set; } = new Dictionary<Guid, string>();
        public IList<ClashTestSnapshot> ClashTests { get; set; } = new List<ClashTestSnapshot>();
        public string ClashDataOrigin { get; set; } = string.Empty;
        public string DatabaseWarning { get; set; } = string.Empty;

        public int ClashTotal => ClashTests.Sum(c => c.TotalClashes);
        public int ClashNew => ClashTests.Sum(c => c.NewCount);
        public int ClashActive => ClashTests.Sum(c => c.ActiveCount);
        public int ClashReviewed => ClashTests.Sum(c => c.ReviewedCount);
        public int ClashApproved => ClashTests.Sum(c => c.ApprovedCount);
        public int ClashResolved => ClashTests.Sum(c => c.ResolvedCount);
        public int ClashRemaining => ClashNew + ClashActive + ClashReviewed + ClashApproved;
    }

    internal sealed class MeetingPackDataset
    {
        public MeetingPackProfile Profile { get; set; }
        public IList<MeetingBuildingDataset> Buildings { get; set; } = new List<MeetingBuildingDataset>();
        public MeetingPackDelta Delta { get; set; } = new MeetingPackDelta();

        public int TotalIssues => Buildings.Sum(b => b.Issues.Count);
        public int OpenCount => CountByStatus(IssueStatus.Open);
        public int InProgressCount => CountByStatus(IssueStatus.InProgress);
        public int PendingCount => CountByStatus(IssueStatus.Pending);
        public int InReviewCount => CountByStatus(IssueStatus.InReview);
        public int ClosedCount => CountByStatus(IssueStatus.Closed);
        public int UnclosedCount => TotalIssues - ClosedCount;

        public int UnassignedUnclosedCount => Buildings
            .SelectMany(b => b.Issues)
            .Count(i => i.Status != IssueStatus.Closed && string.IsNullOrWhiteSpace(i.Assignee));

        public int MissingDueDateUnclosedCount => Buildings
            .SelectMany(b => b.Issues)
            .Count(i => i.Status != IssueStatus.Closed && !i.DueDate.HasValue);

        public int OverdueUnclosedCount
        {
            get
            {
                var today = DateTime.Today;
                return Buildings
                    .SelectMany(b => b.Issues)
                    .Count(i => i.Status != IssueStatus.Closed && i.DueDate.HasValue && i.DueDate.Value.Date < today);
            }
        }

        public int TotalClashes => Buildings.Sum(b => b.ClashTotal);
        public int TotalClashNew => Buildings.Sum(b => b.ClashNew);
        public int TotalClashActive => Buildings.Sum(b => b.ClashActive);
        public int TotalClashReviewed => Buildings.Sum(b => b.ClashReviewed);
        public int TotalClashApproved => Buildings.Sum(b => b.ClashApproved);
        public int TotalClashResolved => Buildings.Sum(b => b.ClashResolved);
        public int TotalClashRemaining => TotalClashes - TotalClashResolved;

        public int CountByStatus(IssueStatus status)
        {
            return Buildings.Sum(b => b.Issues.Count(i => i.Status == status));
        }
    }

    internal static class MeetingPackDataBuilder
    {
        private static readonly Regex BuildingCodeRegex = new Regex(
            @"(?:^|[_\-\s])(T\d+[A-Z0-9]*|BLDG[_\-]?\d+|B\d+[A-Z]?|ZONE[_\-]?\d+|TOWER[_\-]?\d+)(?:$|[_\-\s])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static string GuessBuildingCode(string filePathOrDisplayName)
        {
            if (string.IsNullOrWhiteSpace(filePathOrDisplayName))
            {
                return "BLDG-1";
            }

            var name = Path.GetFileNameWithoutExtension(filePathOrDisplayName.Trim());
            if (string.IsNullOrWhiteSpace(name))
            {
                name = filePathOrDisplayName.Trim();
            }

            var match = BuildingCodeRegex.Match(name);
            if (match.Success)
            {
                return match.Groups[1].Value.ToUpperInvariant();
            }

            return name.Length > 18 ? name.Substring(0, 18) : name;
        }

        internal static string ResolveDatabasePathForModel(string modelOrDbPath)
        {
            if (string.IsNullOrWhiteSpace(modelOrDbPath))
            {
                return string.Empty;
            }

            var trimmed = modelOrDbPath.Trim();
            if (File.Exists(trimmed)
                && string.Equals(Path.GetExtension(trimmed), ".db", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            if (Directory.Exists(trimmed))
            {
                var direct = Path.Combine(trimmed, "issues.db");
                if (File.Exists(direct))
                {
                    return direct;
                }
            }

            // 1. Check Shared Sibling (<model>.bimissues\issues.db)
            var dir = Path.GetDirectoryName(trimmed);
            var fileNoExt = Path.GetFileNameWithoutExtension(trimmed);
            if (!string.IsNullOrWhiteSpace(dir) && !string.IsNullOrWhiteSpace(fileNoExt))
            {
                var siblingDb = Path.Combine(dir, fileNoExt + ".bimissues", "issues.db");
                if (File.Exists(siblingDb))
                {
                    return siblingDb;
                }
            }

            // 2. Check configured shared root in settings, then LocalAppData
            var settings = AppSettingsService.Load();
            try
            {
                var resolved = DatabaseStorageResolver.Resolve(
                    trimmed,
                    settings.StorageMode,
                    settings.SharedStorageRootPath);
                if (!string.IsNullOrWhiteSpace(resolved.DatabasePath) && File.Exists(resolved.DatabasePath))
                {
                    return resolved.DatabasePath;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }

            try
            {
                var localDb = DatabaseStorageResolver.GetLocalAppDataDatabasePath(trimmed);
                if (File.Exists(localDb))
                {
                    return localDb;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }

            return string.Empty;
        }

        internal static MeetingBuildingDataset LoadBuildingDataset(
            MeetingBuildingSource source,
            IssueDatabase activeDatabase,
            Document activeDocument,
            bool includeDrafts = false,
            MeetingPackIssueScope issueScope = MeetingPackIssueScope.AllPublished,
            ISet<Guid> activeGridFilteredIssueIds = null,
            DateTime? referenceUtc = null)
        {
            var ds = new MeetingBuildingDataset
            {
                Source = source,
                BuildingCode = string.IsNullOrWhiteSpace(source?.BuildingCode)
                    ? GuessBuildingCode(source?.ModelFilePath ?? source?.DatabasePath)
                    : source.BuildingCode.Trim()
            };

            if (source == null)
            {
                return ds;
            }

            var dbPath = source.IsActiveDocument && activeDatabase != null
                ? activeDatabase.DatabasePath
                : (!string.IsNullOrWhiteSpace(source.DatabasePath) && File.Exists(source.DatabasePath)
                    ? source.DatabasePath
                    : ResolveDatabasePathForModel(source.ModelFilePath));

            // 1. Issues + Latest Comments + Before/After Thumbnails
            if (source.IsActiveDocument && activeDatabase != null)
            {
                ds.Issues = activeDatabase.GetAll().OrderBy(i => i.IssueNumber).ToList();
                ds.AttachmentRootDirectory = activeDatabase.ImageStorageDirectory;
                foreach (var issue in ds.Issues)
                {
                    var comments = activeDatabase.GetComments(issue.Id);
                    if (comments != null && comments.Count > 0)
                    {
                        ds.LatestCommentsByIssueId[issue.Id] = comments[comments.Count - 1].Body;
                    }

                    var images = activeDatabase.GetIssueImages(issue.Id);
                    if (images != null && images.Count > 0)
                    {
                        IssueImage beforeImg;
                        IssueImage afterImg;
                        IssueImageRoleHelper.ResolveBeforeAfter(images, out beforeImg, out afterImg);
                        if (beforeImg != null && !string.IsNullOrWhiteSpace(beforeImg.RelativePath))
                        {
                            ds.PrimaryImageRelativePaths[issue.Id] = beforeImg.RelativePath;
                        }

                        if (afterImg != null
                            && !string.IsNullOrWhiteSpace(afterImg.RelativePath)
                            && !string.Equals(afterImg.RelativePath, ds.PrimaryImageRelativePaths.ContainsKey(issue.Id) ? ds.PrimaryImageRelativePaths[issue.Id] : null, StringComparison.OrdinalIgnoreCase))
                        {
                            ds.AfterImageRelativePaths[issue.Id] = afterImg.RelativePath;
                        }
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(dbPath) && File.Exists(dbPath))
            {
                try
                {
                    string attDir;
                    IDictionary<Guid, string> latestComments;
                    IDictionary<Guid, string> imageRelPaths;
                    IDictionary<Guid, string> afterRelPaths;
                    ds.Issues = IssueDatabase.ReadIssuesFromFileReadOnly(
                        dbPath,
                        out attDir,
                        out latestComments,
                        out imageRelPaths,
                        out afterRelPaths);
                    ds.AttachmentRootDirectory = attDir;
                    ds.LatestCommentsByIssueId = latestComments;
                    ds.PrimaryImageRelativePaths = imageRelPaths;
                    ds.AfterImageRelativePaths = afterRelPaths;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    ds.DatabaseWarning = ex.Message;
                }
            }
            else if (string.IsNullOrWhiteSpace(source.ClashXmlPath))
            {
                ds.DatabaseWarning = "No SQLite database found for this model.";
            }

            if (ds.Issues != null)
            {
                IEnumerable<Issue> filtered = ds.Issues.Where(i => i != null);
                if (!includeDrafts)
                {
                    filtered = filtered.Where(i => i.IsPublished);
                }

                var nowUtc = referenceUtc ?? DateTime.UtcNow;
                switch (issueScope)
                {
                    case MeetingPackIssueScope.ActiveOnly:
                        filtered = filtered.Where(i => i.Status != IssueStatus.Closed);
                        break;
                    case MeetingPackIssueScope.UpdatedLast7Days:
                        var cutoffUtc = nowUtc.AddDays(-7);
                        filtered = filtered.Where(i => i.UpdatedAtUtc >= cutoffUtc || i.CreatedAtUtc >= cutoffUtc);
                        break;
                    case MeetingPackIssueScope.CurrentGridFilter:
                        if (source.IsActiveDocument && activeGridFilteredIssueIds != null)
                        {
                            filtered = filtered.Where(i => activeGridFilteredIssueIds.Contains(i.Id));
                        }
                        break;
                }

                ds.Issues = filtered.ToList();
            }

            // 2. Clash Tests: XML override -> Live ActiveDocument -> Cached ClashTestSnapshots in DB
            if (!string.IsNullOrWhiteSpace(source.ClashXmlPath) && File.Exists(source.ClashXmlPath))
            {
                try
                {
                    ds.ClashTests = NavisworksClashXmlReader.ParseFile(source.ClashXmlPath);
                    ds.ClashDataOrigin = "Clash XML: " + Path.GetFileName(source.ClashXmlPath);
                    return ds;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException)
                {
                    ds.DatabaseWarning = string.IsNullOrWhiteSpace(ds.DatabaseWarning)
                        ? ex.Message
                        : ds.DatabaseWarning + " | " + ex.Message;
                }
            }

            if (source.IsActiveDocument && activeDocument != null && !activeDocument.IsClear)
            {
                var live = ClashIntegrationService.CaptureLiveClashSnapshots(activeDocument);
                ds.ClashTests = live;
                ds.ClashDataOrigin = "Live Clash Detective";
                if (activeDatabase != null && !activeDatabase.IsReadOnly)
                {
                    try { activeDatabase.SaveClashTestSnapshots(live); }
                    catch { }
                }
                return ds;
            }

            if (source.IsActiveDocument && activeDatabase != null)
            {
                var cached = activeDatabase.GetClashTestSnapshots();
                if (cached.Count > 0)
                {
                    ds.ClashTests = cached;
                    ds.ClashDataOrigin = "Cached Snapshot";
                    return ds;
                }
            }

            if (!string.IsNullOrWhiteSpace(dbPath) && File.Exists(dbPath))
            {
                try
                {
                    var cached = IssueDatabase.ReadClashSnapshotsFromFileReadOnly(dbPath);
                    if (cached.Count > 0)
                    {
                        ds.ClashTests = cached;
                        ds.ClashDataOrigin = "Auto-Snapshot (issues.db)";
                        return ds;
                    }
                }
                catch { }
            }

            ds.ClashDataOrigin = "None (0 tests)";
            return ds;
        }

        internal static MeetingPackDataset BuildDataset(
            MeetingPackProfile profile,
            IssueDatabase activeDatabase,
            Document activeDocument,
            ISet<Guid> activeGridFilteredIssueIds = null,
            DateTime? referenceUtc = null)
        {
            var dataset = new MeetingPackDataset { Profile = profile };
            if (profile == null || profile.Buildings == null)
            {
                return dataset;
            }

            foreach (var src in profile.Buildings.Where(b => b != null && b.Included))
            {
                dataset.Buildings.Add(LoadBuildingDataset(
                    src,
                    activeDatabase,
                    activeDocument,
                    profile.IncludeDrafts,
                    profile.IssueScope,
                    activeGridFilteredIssueIds,
                    referenceUtc));
            }

            dataset.Delta = ComputeDelta(dataset, profile);
            return dataset;
        }

        internal static MeetingPackDelta ComputeDelta(MeetingPackDataset dataset, MeetingPackProfile profile)
        {
            if (dataset == null)
            {
                return new MeetingPackDelta { HasBaseline = false };
            }

            if (profile?.PreviousMeetingSnapshot != null)
            {
                var prev = profile.PreviousMeetingSnapshot;
                var label = !string.IsNullOrWhiteSpace(prev.MeetingNumber)
                    ? prev.MeetingNumber
                    : (!string.IsNullOrWhiteSpace(prev.MeetingDate) ? prev.MeetingDate : Loc.Text("Previous Meeting", "ครั้งก่อน"));

                return new MeetingPackDelta
                {
                    HasBaseline = true,
                    BaselineLabel = label,
                    ClosedDelta = dataset.ClosedCount - prev.ClosedIssues,
                    UnclosedDelta = dataset.UnclosedCount - prev.UnclosedIssues,
                    OverdueDelta = dataset.OverdueUnclosedCount - prev.OverdueIssues,
                    RemainingClashDelta = dataset.TotalClashRemaining - prev.RemainingClashes
                };
            }

            var allIssues = (dataset.Buildings ?? new List<MeetingBuildingDataset>())
                .SelectMany(b => b?.Issues ?? Enumerable.Empty<Issue>())
                .ToList();
            if (allIssues.Count > 0)
            {
                var members = TeamDirectoryService.Load()?.Members;
                var report = IssueKpiAnalytics.Compute(allIssues, members, weeks: 2);
                if (report?.WeeklyBuckets != null && report.WeeklyBuckets.Count >= 2)
                {
                    var prevWeek = report.WeeklyBuckets[0];
                    var currWeek = report.WeeklyBuckets[1];
                    if (prevWeek.OpenedCount + prevWeek.ClosedCount + currWeek.OpenedCount + currWeek.ClosedCount > 0)
                    {
                        return new MeetingPackDelta
                        {
                            HasBaseline = true,
                            BaselineLabel = prevWeek.WeekLabel + " → " + currWeek.WeekLabel,
                            ClosedDelta = currWeek.ClosedCount - prevWeek.ClosedCount,
                            UnclosedDelta = currWeek.NetBacklog - prevWeek.NetBacklog,
                            OverdueDelta = 0,
                            RemainingClashDelta = 0
                        };
                    }
                }
            }

            return new MeetingPackDelta { HasBaseline = false };
        }

        internal static MeetingPackSnapshot CaptureSnapshot(MeetingPackDataset dataset, MeetingPackProfile profile)
        {
            if (dataset == null)
            {
                return null;
            }

            return new MeetingPackSnapshot
            {
                MeetingNumber = (profile?.MeetingNumber ?? string.Empty).Trim(),
                MeetingDate = (profile?.MeetingDate ?? string.Empty).Trim(),
                TotalIssues = dataset.TotalIssues,
                ClosedIssues = dataset.ClosedCount,
                UnclosedIssues = dataset.UnclosedCount,
                OverdueIssues = dataset.OverdueUnclosedCount,
                TotalClashes = dataset.TotalClashes,
                RemainingClashes = dataset.TotalClashRemaining,
                CapturedAtUtc = DateTime.UtcNow
            };
        }

        internal static string FormatSignedDelta(int delta)
        {
            return delta > 0
                ? "+" + delta.ToString(CultureInfo.InvariantCulture)
                : delta.ToString(CultureInfo.InvariantCulture);
        }

        internal static string BuildActionDigestText(
            MeetingPackDataset dataset,
            IList<TeamMemberEntry> teamMembers,
            DateTime? referenceLocalDate = null)
        {
            if (dataset == null)
            {
                return string.Empty;
            }

            var p = dataset.Profile ?? new MeetingPackProfile();
            var allIssues = dataset.Buildings.SelectMany(b => b.Issues ?? Enumerable.Empty<Issue>()).ToList();
            var buildingCodes = dataset.Buildings.Select(b => b.BuildingCode).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
            var delta = dataset.Delta;
            return ActionDigestBuilder.BuildMeetingPackDigest(
                p.ProjectName,
                p.MeetingNumber,
                p.MeetingDate,
                p.NextMeetingDate,
                p.NextMeetingTime,
                buildingCodes,
                allIssues,
                teamMembers,
                dataset.TotalClashRemaining,
                dataset.ClosedCount,
                dataset.UnclosedCount,
                dataset.OverdueUnclosedCount,
                delta != null && delta.HasBaseline,
                delta?.BaselineLabel,
                delta?.ClosedDelta ?? 0,
                delta?.OverdueDelta ?? 0,
                delta?.RemainingClashDelta ?? 0,
                referenceLocalDate);
        }

        internal static string GenerateExecutiveOverview(MeetingPackDataset dataset)
        {
            if (dataset == null)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            var buildingBreakdown = dataset.Buildings.Count > 0
                ? string.Join(", ", dataset.Buildings.Select(b => Loc.TextFormat(
                    "Bldg {0} ({1:N0})",
                    "อาคาร {0} {1:N0} จุด",
                    b.BuildingCode,
                    b.ClashTotal)))
                : Loc.Text("no building data", "ไม่มีข้อมูลอาคาร");
            var resolvedPct = dataset.TotalClashes > 0
                ? (100.0 * dataset.TotalClashResolved / dataset.TotalClashes)
                : 0.0;

            sb.Append(Loc.TextFormat(
                "Federated model clash summary: {0:N0} total clash(es) ({1}), {2:N0} resolved ({3:0.0}%), {4:N0} remaining (New {5:N0}, Active {6:N0}, Reviewed {7:N0}, Approved {8:N0}).",
                "จากการรวบรวมข้อมูลโมเดล (Federated Model) ครั้งล่าสุด พบจุดขัดแย้งทั้งหมด {0:N0} จุด ({1}) แก้ไขเสร็จสิ้น (Resolved) {2:N0} จุด หรือ {3:0.0}% ยังเหลือ {4:N0} จุด (New {5:N0}, Active {6:N0}, Reviewed {7:N0}, Approved {8:N0})",
                dataset.TotalClashes,
                buildingBreakdown,
                dataset.TotalClashResolved,
                resolvedPct,
                dataset.TotalClashRemaining,
                dataset.TotalClashNew,
                dataset.TotalClashActive,
                dataset.TotalClashReviewed,
                dataset.TotalClashApproved));
            sb.AppendLine();

            var topTypes = dataset.Buildings
                .SelectMany(b => b.Issues)
                .Where(i => !string.IsNullOrWhiteSpace(i.IssueType))
                .GroupBy(i => i.IssueType.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .Take(5)
                .Select(g => Loc.TextFormat("{0} ({1})", "{0} {1} รายการ", Loc.IssueTypeLabel(g.Key), g.Count()))
                .ToList();
            if (topTypes.Count > 0)
            {
                sb.Append(Loc.TextFormat(
                    "Top issue categories across {0} tracked issue(s): {1}.",
                    "ประเด็นหลักที่พบจาก Issue ทั้งหมด {0} รายการ: {1}",
                    dataset.TotalIssues,
                    string.Join(", ", topTypes)));
                sb.AppendLine();
            }

            sb.Append(Loc.TextFormat(
                "Issue status breakdown across {0} item(s): Open {1}, In Progress {2}, Pending {3}, In Review {4}, Closed {5} ahead of construction Shop Drawing approval.",
                "ในการประชุมครั้งนี้ได้ติดตามประเด็นหลักทั้งหมด {0} รายการ (Open {1}, In Progress {2}, Pending {3}, In Review {4}, Closed {5}) เพื่อเร่งปรับแก้ก่อนการอนุมัติแบบเพื่อก่อสร้าง (Shop Drawing Approval)",
                dataset.TotalIssues,
                dataset.OpenCount,
                dataset.InProgressCount,
                dataset.PendingCount,
                dataset.InReviewCount,
                dataset.ClosedCount));
            sb.AppendLine();

            sb.Append(Loc.TextFormat(
                "Risk: {0} unclosed issue(s), including {1} unassigned, {2} without due date, and {3} overdue item(s) requiring immediate action.",
                "ความเสี่ยง: Issue ที่ยังไม่ปิด {0} รายการ โดยยังไม่มีผู้รับผิดชอบ {1} รายการ และยังไม่กำหนดวันเสร็จ {2} รายการ มีรายการเกินกำหนด {3} รายการ ต้องมอบหมายผู้รับผิดชอบและกำหนดวันส่งแบบแก้ไข มิฉะนั้นอาจกระทบกำหนดการอนุมัติ Shop Drawing",
                dataset.UnclosedCount,
                dataset.UnassignedUnclosedCount,
                dataset.MissingDueDateUnclosedCount,
                dataset.OverdueUnclosedCount));

            if (dataset.Profile?.IncludeWowDelta != false && dataset.Delta != null && dataset.Delta.HasBaseline)
            {
                sb.AppendLine();
                sb.Append(Loc.TextFormat(
                    "Week-over-Week Delta (vs {0}): Closed {1}, Unclosed {2}, Overdue {3}, Remaining Clashes {4}.",
                    "เทียบกับรอบก่อน ({0}): ปิดประเด็น {1} | ประเด็นค้าง {2} | เกินกำหนด {3} | Clash คงค้าง {4} จุด",
                    dataset.Delta.BaselineLabel,
                    FormatSignedDelta(dataset.Delta.ClosedDelta),
                    FormatSignedDelta(dataset.Delta.UnclosedDelta),
                    FormatSignedDelta(dataset.Delta.OverdueDelta),
                    FormatSignedDelta(dataset.Delta.RemainingClashDelta)));
            }

            return sb.ToString();
        }

        internal static string GetProfileStoragePath(string modelKey)
        {
            var customBase = !string.IsNullOrWhiteSpace(AppSettingsService.CustomSettingsFilePath)
                ? Path.GetDirectoryName(AppSettingsService.CustomSettingsFilePath)
                : null;
            var root = !string.IsNullOrWhiteSpace(customBase)
                ? customBase
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIMIssueManager");
            var folder = Path.Combine(root, "MeetingProfiles");
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                folder = Path.Combine(Path.GetTempPath(), "BIMIssueManager", "MeetingProfiles");
                Directory.CreateDirectory(folder);
            }

            var key = string.IsNullOrWhiteSpace(modelKey)
                ? "default"
                : DatabaseStorageResolver.GetModelKeyHash(modelKey).Substring(0, 16);
            return Path.Combine(folder, "meeting_" + key + ".xml");
        }

        internal static MeetingPackProfile LoadOrCreateProfile(
            string modelKey,
            string modelDisplayName,
            string activeDbPath)
        {
            var path = GetProfileStoragePath(modelKey);
            MeetingPackProfile profile = null;
            if (File.Exists(path))
            {
                try
                {
                    var serializer = new XmlSerializer(typeof(MeetingPackProfile));
                    using (var stream = File.OpenRead(path))
                    {
                        profile = serializer.Deserialize(stream) as MeetingPackProfile;
                    }
                }
                catch { }
            }

            var dirDoc = TeamDirectoryService.Load();
            var resolvedRecorderName = TeamDirectoryService.ResolveSelfDisplayNameOrFallback(dirDoc);
            var resolvedRecorderRole = TeamDirectoryService.ResolveSelfRoleOrFallback(dirDoc, "BIM Coordinator");

            if (profile == null)
            {
                profile = new MeetingPackProfile
                {
                    ProjectName = Path.GetFileNameWithoutExtension(modelDisplayName ?? "BIM Project"),
                    RecorderName = resolvedRecorderName,
                    RecorderRole = resolvedRecorderRole,
                    AgendaItems = MeetingStandardDirectory.CreateDefaultAgendaItems()
                };
            }
            else
            {
                var rawEnv = Environment.UserName ?? string.Empty;
                if (string.IsNullOrWhiteSpace(profile.RecorderName)
                    || (!string.IsNullOrWhiteSpace(resolvedRecorderName)
                        && !string.Equals(resolvedRecorderName, rawEnv, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(profile.RecorderName.Trim(), rawEnv, StringComparison.OrdinalIgnoreCase)))
                {
                    profile.RecorderName = resolvedRecorderName;
                }

                if (string.IsNullOrWhiteSpace(profile.RecorderRole)
                    || (!string.IsNullOrWhiteSpace(resolvedRecorderRole)
                        && !string.Equals(resolvedRecorderRole, "BIM Coordinator", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(profile.RecorderRole.Trim(), "BIM Coordinator", StringComparison.OrdinalIgnoreCase)))
                {
                    profile.RecorderRole = resolvedRecorderRole;
                }
            }

            if (profile.AgendaItems == null || profile.AgendaItems.Count == 0)
            {
                profile.AgendaItems = MeetingStandardDirectory.CreateDefaultAgendaItems();
            }

            if (profile.Buildings == null)
            {
                profile.Buildings = new List<MeetingBuildingSource>();
            }

            if (profile.Attendees == null)
            {
                profile.Attendees = new List<MeetingAttendee>();
            }

            // Ensure active model is present and marked as active.
            var activeModel = profile.Buildings.FirstOrDefault(b =>
                b.IsActiveDocument
                || (!string.IsNullOrWhiteSpace(modelKey) && string.Equals(b.ModelFilePath, modelKey, StringComparison.OrdinalIgnoreCase)));
            if (activeModel == null)
            {
                profile.Buildings.Insert(0, new MeetingBuildingSource
                {
                    Included = true,
                    IsActiveDocument = true,
                    BuildingCode = GuessBuildingCode(modelDisplayName ?? modelKey),
                    ModelFilePath = string.IsNullOrWhiteSpace(modelKey) ? (modelDisplayName ?? string.Empty) : modelKey,
                    DatabasePath = activeDbPath ?? string.Empty
                });
            }
            else
            {
                foreach (var b in profile.Buildings)
                {
                    b.IsActiveDocument = object.ReferenceEquals(b, activeModel);
                }

                if (!string.IsNullOrWhiteSpace(activeDbPath))
                {
                    activeModel.DatabasePath = activeDbPath;
                }
            }

            return profile;
        }

        internal static void SaveProfile(string modelKey, MeetingPackProfile profile)
        {
            if (profile == null)
            {
                return;
            }

            try
            {
                var path = GetProfileStoragePath(modelKey);
                var serializer = new XmlSerializer(typeof(MeetingPackProfile));
                using (var stream = File.Create(path))
                {
                    serializer.Serialize(stream, profile);
                }
            }
            catch { }
        }
    }
}
