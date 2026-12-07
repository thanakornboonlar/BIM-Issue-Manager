using System;
using System.Data.SQLite;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunIdentityTests()
        {
            RunSqlite("Relink result to group and back preserves issue data and records each change once", scope =>
            {
                var db = scope.Database;
                var test = Guid.NewGuid();
                var result = Guid.NewGuid();
                var group = Guid.NewGuid();
                var oldRef = SourceIdentity.Clash(test, result, false);
                var groupRef = SourceIdentity.Clash(test, group, true);
                var issue = new Issue("Beam", status: IssueStatus.Closed, assignee: "QA",
                    sourceType: IssueSourceType.Clash, sourceReference: oldRef, viewpointReference: "old view");
                db.AddFromSource(issue);
                db.AddComment(issue.Id, "Keep me");
                var historyCount = db.GetHistory(issue.Id).Count;
                db.RelinkClash(issue, test, group, true);
                var updated = db.GetAll().Single();
                Equal(issue.Id, updated.Id);
                Equal(issue.DisplayId, updated.DisplayId);
                Equal(issue.Status, updated.Status);
                Equal(issue.Assignee, updated.Assignee);
                Equal(issue.ViewpointReference, updated.ViewpointReference);
                Equal("Keep me", db.GetComments(issue.Id).Single().Body);
                Equal(groupRef, updated.SourceReference);
                db.RelinkClash(updated, test, group, true);
                Equal(historyCount + 1, db.GetHistory(issue.Id).Count);
                var delta = db.GetHistory(issue.Id).SelectMany(h => h.Changes)
                    .Single(c => c.FieldName == "SourceReference" && c.PreviousValue == oldRef);
                Equal(groupRef, delta.NewValue);
                Throws<InvalidOperationException>(() => db.RelinkClash(issue, test, Guid.NewGuid(), false));
                db.RelinkClash(updated, test, result, false);
                Equal(oldRef, db.GetAll().Single().SourceReference);
            });
            RunSqlite("Relink checks live and legacy group owners and confirmed deleted targets", scope =>
            {
                var db = scope.Database;
                var test = Guid.NewGuid();
                var group = Guid.NewGuid();
                var owner = new Issue("Legacy group", sourceType: IssueSourceType.Clash,
                    sourceReference: SourceIdentity.Clash(test, group, false));
                var issue = new Issue("Result", sourceType: IssueSourceType.Clash,
                    sourceReference: SourceIdentity.Clash(test, Guid.NewGuid(), false));
                db.AddFromSource(owner);
                db.AddFromSource(issue);
                Throws<InvalidOperationException>(() => db.RelinkClash(issue, test, group, true),
                    ex => ex.Message.Contains(owner.DisplayId));
                db.DeleteIssue(owner.Id);
                Throws<InvalidOperationException>(() => db.RelinkClash(issue, test, group, true));
                Equal(issue.SourceReference, db.GetAll().Single().SourceReference);
                db.RelinkClash(issue, test, group, true, owner.Id);
                Equal(SourceIdentity.Clash(test, group, true), db.GetAll().Single().SourceReference);
                Equal(owner.Id, db.GetDeletedIssueTombstones().Single().IssueId);
            });
            RunSqlite("Pending clash import and read-only sessions cannot relink an issue", scope =>
            {
                var db = scope.Database;
                var test = Guid.NewGuid();
                var issue = new Issue("Pending", sourceType: IssueSourceType.Clash,
                    sourceReference: SourceIdentity.Clash(test, Guid.NewGuid(), false));
                db.AddFromSource(issue, new[] { new IssueHistoryChange("Clash import", "", "Pending push") });
                Throws<InvalidOperationException>(() => db.RelinkClash(issue, test, Guid.NewGuid(), false),
                    ex => ex.Message.Contains("pending clash import"));
                using var reader = scope.OpenDatabase();
                True(reader.IsReadOnly, "reader");
                Throws<InvalidOperationException>(() => reader.RelinkClash(issue, test, Guid.NewGuid(), true));
                Equal(issue.SourceReference, db.GetAll().Single().SourceReference);
                Equal(1, db.GetHistory(issue.Id).Count);
            });
            RunSqlite("Legacy group tombstone stops re-import under its newer typed key", scope =>
            {
                var test = Guid.NewGuid();
                var result = Guid.NewGuid();
                var old = new Issue("Original",sourceType:IssueSourceType.Clash,sourceReference:SourceIdentity.Clash(test,result,false));
                scope.Database.AddFromSource(old);
                scope.Database.DeleteIssue(old.Id);
                Throws<SQLiteException>(() => scope.Database.AddFromSource(new Issue("Retry",sourceType:IssueSourceType.Clash,
                    sourceReference:SourceIdentity.Clash(test,result,true))));
                Equal(0,scope.Database.GetAll().Count);
            });
            RunFiles("NWF and NWD with identical base names can hold separate databases", scope =>
            {
                var nwd = Path.ChangeExtension(scope.ModelKey,".nwd");
                using var copy = new IssueDatabase(nwd,DatabaseStorageMode.SharedSiblingFolder);
                True(copy.DatabasePath != scope.Database.DatabasePath,"distinct files");
                True(copy.Owner.ModelId != scope.Database.Owner.ModelId,"distinct model IDs");
            });
            RunPure("Mapped drive canonicalization matches UNC without accessing a share", () =>
            {
                var mapped = DatabaseStorageResolver.CanonicalPath(@"Z:\models\a.nwf", d => d == "Z:" ? @"\\host\share" : null);
                Equal(@"\\host\share\models\a.nwf", mapped);
                Equal(IssueDatabase.GetModelKeyHash(mapped), IssueDatabase.GetModelKeyHash(@"\\HOST\SHARE\models\a.nwf"));
            });
            RunSqlite("Document boundary rejects Save As before resolving any viewpoint GUID", scope =>
            {
                Equal(scope.Database.ModelKeyHash, BIMIssueManager.AddIn.Infrastructure.Viewpoints.DocumentRecovery.ValidateDocumentKey(scope.Database, scope.ModelKey));
                Throws<InvalidOperationException>(() => BIMIssueManager.AddIn.Infrastructure.Viewpoints.DocumentRecovery.ValidateDocumentKey(scope.Database,Path.Combine(scope.Root,"save-as.nwf")));
                Throws<InvalidOperationException>(() => BIMIssueManager.AddIn.Infrastructure.Viewpoints.DocumentRecovery.ValidateDocumentKey(scope.Database,""));
            });
            RunSqlite("Reader cannot clone or rebind storage", scope =>
            {
                using var reader = scope.OpenDatabase();
                var key = Path.Combine(scope.Root,"other.nwf");
                var target = DatabaseStorageResolver.TryResolveSiblingPath(key);
                True(reader.IsReadOnly,"second session is reader");
                Throws<InvalidOperationException>(() => reader.CloneForModel(target,key));
                Throws<InvalidOperationException>(() => reader.RebindForModel(target,key));
                True(!File.Exists(target),"reader did not publish files");
            });
            RunFiles("Foreign media recovery preserves evidence across repeated startup", scope =>
            {
                var id = Guid.NewGuid();
                var file = Path.Combine(Path.GetDirectoryName(scope.Database.DatabasePath),".bim-recovery", id.ToString("N")+".xml");
                var journal = MediaRecord(scope.Database.Owner, id, "add", IssueDatabase.GetRelativeImagePath(id, id));
                journal.SetAttributeValue("database", Guid.NewGuid());
                var record = journal.ToString();
                WriteFile(file,record);
                scope.Database.Dispose();
                for (int i = 0; i < 2; i++)
                {
                    Throws<InvalidDataException>(() => scope.OpenDatabase());
                    Equal(record,File.ReadAllText(file));
                }
            });
            RunSqlite("Clash source canonicalization preserves legacy case aliases and group scope", scope =>
            {
                var test = Guid.NewGuid();
                var result = Guid.NewGuid();
                var key = SourceIdentity.Clash(test,result,false);
                var group = SourceIdentity.Clash(test,result,true);
                var fixture = CreateFixture(scope,17);
                Execute(fixture,"UPDATE Issues SET SourceReference='"+key.ToUpperInvariant()+"'");
                scope.Database.Dispose();
                File.Copy(fixture,scope.Database.DatabasePath,true);
                using var migrated = scope.OpenDatabase();
                Equal(key,migrated.GetAll().Single().SourceReference);
                True(migrated.ContainsSourceReference(IssueSourceType.Clash,key.ToUpperInvariant()),"legacy lookup");
                True(migrated.ContainsSourceReference(IssueSourceType.Clash,group),"legacy result key is also recognized as a group alias");
                Throws<InvalidDataException>(() => SourceIdentity.Clash(Guid.Empty,result,false));
            });
            RunFiles("Scoped workbook preserves local GUIDs and isolates foreign clash references", scope =>
            {
                var excel = new IssueExcelService();
                var path = Path.Combine(scope.Root,"scoped.xlsx");
                var db = scope.Database;
                var issue = new Issue("Clash",sourceType:IssueSourceType.Clash,sourceReference:"test:item");
                excel.Export(new[] {issue}, new System.Collections.Generic.Dictionary<Guid,byte[]>(),path,
                    ExcelImageExportMode.FloatingInCell,null,db.Owner.ModelId,db.Owner.DatabaseId);
                var same = excel.ReadImportPreview(path,Array.Empty<Issue>(),null,null,db.Owner.ModelId,db.Owner.DatabaseId).Single().Issue;
                Equal(issue.Id,same.Id);
                Equal(IssueSourceType.Clash,same.SourceType);
                var foreign = excel.ReadImportPreview(path,Array.Empty<Issue>(),null,null,Guid.NewGuid(),Guid.NewGuid()).Single().Issue;
                Equal(IssueSourceType.Manual,foreign.SourceType);
                Equal("",foreign.SourceReference);
            });
            RunFiles("Foreign tombstone cannot delete a local issue with the same GUID", scope =>
            {
                var remote = scope.Database;
                var issue = new Issue("Original");
                remote.Add(issue);
                remote.DeleteIssue(issue.Id);
                var path = Path.Combine(scope.Root,"deleted.bimsync");
                Sync(remote).ExportPackage(path,SyncExportScope.AllPublished,null,null,false,false,true,"test",scope.ModelKey);
                var key = Path.Combine(scope.Root,"copy.nwf");
                using var local = new IssueDatabase(key,DatabaseStorageMode.SharedSiblingFolder);
                local.Add(new Issue(issue.Id,"Local","",IssueStatus.Open,IssuePriority.Normal,"",DateTime.UtcNow,DateTime.UtcNow));
                var service = Sync(local);
                var preview = service.AnalyzePackage(path,key,"copy");
                try
                {
                    preview.CrossModelApproved = true;
                    var entry = preview.Items.Single();
                    entry.Included = true;
                    entry.Decision = SyncResolutionDecision.DeleteLocal;
                    Throws<InvalidDataException>(() => service.ApplyMerge(preview));
                    Equal("Local",local.GetAll().Single().Title);
                }
                finally {IssueSyncService.CleanupAnalysis(preview);}
            });
            RunSqlite("Local-mode binding and shared reader respect the same owner metadata", scope =>
            {
                var location = new DatabaseLocationInfo { DatabasePath = Path.Combine(scope.Root,"local-test","issues.db"),
                    RequestedMode = DatabaseStorageMode.LocalAppData, EffectiveMode = DatabaseStorageMode.LocalAppData };
                using var db = new IssueDatabase(scope.ModelKey,DatabaseStorageMode.LocalAppData,null,location);
                db.Add(new Issue("local"));
                using var reopened = new IssueDatabase(scope.ModelKey,DatabaseStorageMode.LocalAppData,null,location);
                Equal(db.Owner.DatabaseId,reopened.Owner.DatabaseId);
                Equal("local",reopened.GetAll().Single().Title);
            });
            RunFiles("Same issue GUID with different sync payload requires review", scope =>
            {
                var db = scope.Database;
                var issue = new Issue("Before");
                db.Add(issue);
                var path = Path.Combine(scope.Root,"candidate.bimsync");
                Sync(db).ExportPackage(path,SyncExportScope.AllPublished,null,null,false,false,false,"test",scope.ModelKey);
                Execute(db.DatabasePath,"UPDATE Issues SET Title='Edited'");
                var analysis = Sync(db).AnalyzePackage(path,scope.ModelKey,"test");
                try
                {
                    Equal(SyncItemActionKind.Conflict,analysis.Items.Single().Kind);
                    True(!analysis.Items.Single().Included,"review required");
                    Equal(0,Sync(db).ApplyMerge(analysis).UpdatedCount);
                    Equal("Edited",db.GetAll().Single().Title);
                }
                finally {IssueSyncService.CleanupAnalysis(analysis);}
            });
            RunSqlite("Path canonicalization includes location and normalizes Windows spelling", scope =>
            {
                var hash = IssueDatabase.GetModelKeyHash(scope.ModelKey);
                Equal(hash, IssueDatabase.GetModelKeyHash(scope.ModelKey.ToUpperInvariant().Replace('\\','/') + "/"));
                Equal(hash, IssueDatabase.GetModelKeyHash(Path.Combine(scope.Root, "unused", "..", "test-model.nwf")));
                Equal(IssueDatabase.GetModelKeyHash(Path.GetFullPath("model.nwf")), IssueDatabase.GetModelKeyHash("model.nwf"));
                True(hash != IssueDatabase.GetModelKeyHash(Path.Combine(scope.Root, "copy", "test-model.nwf")), "distinct folders");
                Equal(IssueDatabase.GetModelKeyHash(@"\\SERVER\share\A.nwf"), IssueDatabase.GetModelKeyHash(@"\\server\SHARE\a.nwf"));
                foreach (var key in new[] { "Untitled", @"C:relative.nwf", @"\current-drive.nwf" })
                    Throws<IOException>(() => DatabaseStorageResolver.Resolve(key, DatabaseStorageMode.SharedSiblingFolder, null));
            });
            RunPure("Content IDs have a frozen vector across cultures and canonical Unicode", () =>
            {
                var prior = CultureInfo.CurrentCulture;
                try
                {
                    CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
                    var expected = Guid.Parse("2b61d441-fffd-fe40-85fb-2f4a63b51511");
                    Equal(expected, ContentIdentity.Id("vector", "e\u0301", "a\r\nb"));
                    True(expected != ContentIdentity.Id("vector", "É", "a\nb"), "case is significant");
                    True(ContentIdentity.Id("x", "ab","c") != ContentIdentity.Id("x","a","bc"), "field boundaries");
                    Throws<InvalidDataException>(() => ContentIdentity.Id("x", new string[] { null }));
                    Throws<ArgumentException>(() => ImportIdentity.For("a\0b", "c"));
                }
                finally { CultureInfo.CurrentCulture = prior; }
            });
            RunFiles("Wrong model and copied database cannot acquire data ownership", scope =>
            {
                var source = scope.Database;
                var target = Path.Combine(scope.Root,"other.nwf");
                var otherPath = DatabaseStorageResolver.TryResolveSiblingPath(target);
                Directory.CreateDirectory(Path.GetDirectoryName(otherPath));
                File.Copy(source.DatabasePath, otherPath);
                Throws<InvalidDataException>(() => new IssueDatabase(target, DatabaseStorageMode.SharedSiblingFolder));
                Equal(source.Owner.ModelId.ToString("D"), Scalar(otherPath,"SELECT ModelId FROM DatabaseOwner"));
                Execute(source.DatabasePath, "UPDATE DatabaseOwner SET DatabaseId='" + Guid.NewGuid() + "'");
                Throws<InvalidDataException>(() => source.Add(new Issue("Blocked")));
                Equal(0L, Scalar(source.DatabasePath,"SELECT COUNT(*) FROM Issues"));
            });
            RunSqlite("Legacy ownership migration rolls back when writer fence fails", scope =>
            {
                var path = CreateFixture(scope,17);
                using var c = Open(path);
                Throws<IOException>(() => IssueDatabaseMigrator.Migrate(c, scope.Database.Owner, () => {throw new IOException("Lost lease");}));
                Equal(17L, Scalar(path,"SELECT Version FROM SchemaInfo"));
                Equal(0L, Scalar(path,"SELECT COUNT(*) FROM sqlite_master WHERE name='DatabaseOwner'"));
            });
            RunFiles("Legacy adoption preserves unscoped recovery evidence", scope =>
            {
                var db = scope.Database.DatabasePath;
                scope.Database.Dispose();
                File.Copy(CreateFixture(scope,17), db, true);
                var pending = Path.Combine(Path.GetDirectoryName(db),".bim-document","pending.xml");
                WriteFile(pending,"legacy");
                Throws<InvalidDataException>(() => scope.OpenDatabase());
                Equal("legacy",File.ReadAllText(pending));
                Equal(17L,Scalar(db,"SELECT Version FROM SchemaInfo"));
            });
            RunFiles("Explicit clone isolates model links and audits lineage", scope =>
            {
                var db = scope.Database;
                var issue = new Issue("Original",sourceType: IssueSourceType.Clash, sourceReference:"Clash/test/result");
                db.AddFromSource(issue);
                var target = Path.Combine(scope.Root,"copy.nwf");
                db.CloneForModel(DatabaseStorageResolver.TryResolveSiblingPath(target), target);
                var destination = DatabaseStorageResolver.TryResolveSiblingPath(target);
                var published = Scalar(destination,"SELECT DatabaseId FROM DatabaseOwner");
                db.CloneForModel(destination,target);
                Equal(published,Scalar(destination,"SELECT DatabaseId FROM DatabaseOwner"));
                using var cloned = new IssueDatabase(target, DatabaseStorageMode.SharedSiblingFolder);
                True(cloned.Owner.ModelId != db.Owner.ModelId && cloned.Owner.DatabaseId != db.Owner.DatabaseId,"independent IDs");
                Equal(issue.Id,cloned.GetAll().Single().Id);
                Equal(IssueSourceType.Manual,cloned.GetAll().Single().SourceType);
                Equal(db.Owner.DatabaseId.ToString("D"),Scalar(cloned.DatabasePath,"SELECT PreviousDatabaseId FROM IdentityHistory WHERE Kind='Clone'"));
                Equal(IssueSourceType.Clash,db.GetAll().Single().SourceType);
            });
            RunFiles("Storage move preserves identity and retires the source", scope =>
            {
                var db = scope.Database;
                var target = Path.Combine(scope.Root,"new","issues.db");
                Throws<IOException>(() => db.CopyDatabaseTo(Path.Combine(Path.GetDirectoryName(db.DatabasePath),"child","issues.db")));
                Throws<IOException>(() => db.CopyDatabaseTo(Path.Combine(scope.Root,"issues.db")));
                db.CopyDatabaseTo(target);
                Equal(db.Owner.DatabaseId.ToString("D"), Scalar(target,"SELECT DatabaseId FROM DatabaseOwner"));
                Throws<InvalidOperationException>(() => db.Add(new Issue("Stale writer")));
                Equal(0L,Scalar(db.DatabasePath,"SELECT COUNT(*) FROM Issues"));
            });
            RunFiles("Rename rebind preserves owner and rejects stale source", scope =>
            {
                var target = Path.Combine(scope.Root,"renamed.nwf");
                scope.Database.RebindForModel(DatabaseStorageResolver.TryResolveSiblingPath(target), target);
                using var rebound = new IssueDatabase(target, DatabaseStorageMode.SharedSiblingFolder);
                Equal(scope.Database.Owner.ModelId,rebound.Owner.ModelId);
                Equal(scope.Database.Owner.DatabaseId,rebound.Owner.DatabaseId);
                Equal("Rebind",Scalar(rebound.DatabasePath,"SELECT Kind FROM IdentityHistory"));
                Throws<InvalidOperationException>(() => scope.Database.Add(new Issue("Old model")));
            });
            RunFiles("Current backup rejects another model and altered media", scope =>
            {
                var path = Path.Combine(scope.Root,"test.bimbackup");
                SeedLive(scope);
                scope.Backups.CreateBackup(path);
                var other = Path.Combine(scope.Root,"other.nwf");
                using var db = new IssueDatabase(other, DatabaseStorageMode.SharedSiblingFolder);
                Throws<InvalidDataException>(() => new IssueBackupService(db,other).RestoreBackup(path));
                Equal(0,db.GetAll().Count);
                using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    archive.GetEntry("attachments/live.txt").Delete();
                    AddText(archive,"attachments/live.txt","changed");
                }
                Throws<InvalidDataException>(() => scope.Backups.RestoreBackup(path), e => e.Message.Contains("checksum"));
                Equal("live bytes",File.ReadAllText(Path.Combine(scope.Database.ImageStorageDirectory,"live.txt")));
            });
            RunSqlite("Tombstone preserves source and prevents GUID or source reuse", scope =>
            {
                var db = scope.Database;
                var issue = new Issue("Original",sourceType: IssueSourceType.Clash,sourceReference:"same");
                db.AddFromSource(issue);
                db.AddFromSource(new Issue("Separate",sourceType: IssueSourceType.Viewpoint,sourceReference:"same"));
                db.DeleteIssue(issue.Id);
                var retry = new Issue(issue.Id, "Retry", "", IssueStatus.Open, IssuePriority.Normal, "", DateTime.UtcNow, DateTime.UtcNow);
                Throws<SQLiteException>(() => db.Add(retry));
                Throws<SQLiteException>(() => db.AddFromSource(new Issue("Retry",sourceType:IssueSourceType.Clash,sourceReference:"same")));
                Equal(db.Owner.DatabaseId.ToString("D"),db.GetDeletedIssueTombstones().Single().OriginDatabase);
                Equal("Separate",db.GetAll().Single().Title);
            });
            RunSqlite("Explicit clash source reuse clears source lock while keeping deleted GUID tombstone", scope =>
            {
                var db = scope.Database;
                var testGuid = Guid.NewGuid();
                var groupGuid = Guid.NewGuid();
                var legacyRef = "Clash/" + testGuid.ToString("D") + "/" + groupGuid.ToString("D");
                var groupRef = "ClashGroup/" + testGuid.ToString("D") + "/" + groupGuid.ToString("D");
                var original = new Issue("Deleted group", sourceType: IssueSourceType.Clash, sourceReference: legacyRef);
                db.AddFromSource(original);
                db.DeleteIssue(original.Id);

                var tombstone = db.FindDeletedSourceTombstone(IssueSourceType.Clash, groupRef);
                True(tombstone != null && tombstone.IssueId == original.Id, "finds deleted tombstone including legacy clash prefix");

                var recreated = new Issue("Recreated group", sourceType: IssueSourceType.Clash, sourceReference: groupRef);
                True(db.AddFromSource(recreated, null, allowDeletedSourceReuse: true), "allows explicit recreated issue");
                Equal(null, db.FindDeletedSourceTombstone(IssueSourceType.Clash, groupRef));
                Equal(1, db.GetDeletedIssueTombstones().Count);
                Equal(original.Id, db.GetDeletedIssueTombstones().Single().IssueId);
                Throws<SQLiteException>(() => db.Add(new Issue(original.Id, "Old GUID", "", IssueStatus.Open, IssuePriority.Normal, "", DateTime.UtcNow, DateTime.UtcNow)));
            });
            RunFiles("Excel reorders and resaves preserve item IDs", scope =>
            {
                var excel = new IssueExcelService();
                var first = Path.Combine(scope.Root,"one.xlsx");
                var second = Path.Combine(scope.Root,"two.xlsx");
                var issues = new[] {new Issue("Alpha"),new Issue("Beta")};
                excel.Export(issues,first);
                excel.Export(issues.Reverse(),second);
                var original = excel.ReadImportPreview(first,Array.Empty<Issue>()).Select(r => r.Issue).ToList();
                var reordered = excel.ReadImportPreview(second,Array.Empty<Issue>()).Select(r => r.Issue).ToList();
                True(original.Select(i => i.Id).OrderBy(x => x).SequenceEqual(reordered.Select(i => i.Id).OrderBy(x => x)), "stable row IDs");
                Equal(2,scope.Database.AddImportedIssues(original,out _));
                Equal(0,scope.Database.AddImportedIssues(reordered,out var skipped));
                Equal(2,skipped);
                Execute(scope.Database.DatabasePath,"UPDATE Issues SET Title='Edited'");
                Throws<InvalidDataException>(() => scope.Database.AddImportedIssues(reordered,out _));
            });
            RunFiles("Duplicate BCF topic IDs and changed BCF content are conflicts", scope =>
            {
                var path = Path.Combine(scope.Root,"test.bcfzip");
                var topic = Guid.NewGuid();
                using (var archive = ZipFile.Open(path,ZipArchiveMode.Create))
                {
                    AddText(archive,"bcf.version","<Version VersionId='2.1'/>");
                    foreach (var folder in new[] {"one","two"})
                        AddText(archive,folder+"/markup.bcf","<Markup><Topic Guid='"+topic+"'><Title>"+folder+"</Title></Topic></Markup>");
                }
                Throws<InvalidDataException>(() => new BcfService().ReadImportPreview(path,Array.Empty<Issue>()));
                scope.Database.VerifyBcfTopic(topic,"first",true);
                Throws<InvalidDataException>(() => scope.Database.VerifyBcfTopic(topic,"second",true));
            });
            RunFiles("Media retry verifies both owner and content", scope =>
            {
                var first = new Issue("A");
                var next = new Issue("B");
                scope.Database.Add(first);
                scope.Database.Add(next);
                var images = new IssueImageService(scope.Database);
                using var bitmap = new Bitmap(2,2);
                var id = Guid.NewGuid();
                images.AddSnapshot(first.Id,bitmap,id);
                Throws<InvalidDataException>(() => images.AddSnapshot(next.Id,bitmap,id));
                bitmap.SetPixel(0,0,Color.Red);
                Throws<InvalidDataException>(() => images.AddSnapshot(first.Id,bitmap,id));
                Equal(1,scope.Database.GetIssueImages(first.Id).Count);
            });
            RunFiles("Same-name foreign package requires approval and content receipts survive retry", scope =>
            {
                var path = Path.Combine(scope.Root,"test.bimsync");
                var remote = scope.Database;
                remote.Add(new Issue("Remote"));
                Sync(remote).ExportPackage(path,SyncExportScope.AllPublished,null,null,false,false,true,"test-model",scope.ModelKey);
                var folder = Directory.CreateDirectory(Path.Combine(scope.Root,"other"));
                var key = Path.Combine(folder.FullName,"test-model.nwf");
                using var local = new IssueDatabase(key,DatabaseStorageMode.SharedSiblingFolder);
                var service = Sync(local);
                var analysis = service.AnalyzePackage(path,key,"test-model");
                try
                {
                    True(analysis.IsFileNameMatch && !analysis.IsExactModelHashMatch,"foreign namesake");
                    Throws<Exception>(() => service.ApplyMerge(analysis));
                    Equal(0,local.GetAll().Count);
                    analysis.CrossModelApproved = true;
                    service.ApplyMerge(analysis);
                    Equal(1,local.GetAll().Count);
                }
                finally {IssueSyncService.CleanupAnalysis(analysis);}
                using (var archive = ZipFile.Open(path,ZipArchiveMode.Update)) AddText(archive,"additional.txt","changed");
                Throws<InvalidDataException>(() => service.AnalyzePackage(path,key,"test-model"));
            });
            RunPure("BuiltinSuperAdminRegistry validates locked owner emails case-insensitively", () =>
            {
                True(BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin("thanakorn.boonlar@gmail.com"), "gmail owner");
                True(BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin("  BOL1.2@HOTMAIL.COM "), "hotmail owner");
                True(BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin("Thanakbo@CN-Thai.co.th"), "corporate owner");
                True(!BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin("someone@cn-thai.co.th"), "non-owner");
            });
            RunFiles("DesktopAuthStore DPAPI encrypts round-trip and fails closed on corrupt bytes", scope =>
            {
                var authPath = Path.Combine(scope.Root, "auth-session.dat");
                var nowUtc = DateTime.UtcNow;
                var session = new DesktopAuthSession
                {
                    PortalBaseUrl = "https://bim.example.com",
                    DesktopToken = "bim_desk_testtoken123456",
                    UserId = "uid-1",
                    Email = "thanakorn.boonlar@gmail.com",
                    DisplayName = "Thanakorn Boonlar",
                    Provider = "email",
                    ProviderLabel = "Email OTP",
                    IsSuperAdmin = true,
                    IsLockedOwner = true,
                    SignedInAtUtc = nowUtc.ToString("O"),
                    LastVerifiedAtUtc = nowUtc.ToString("O"),
                    ExpiresAtUtc = nowUtc.AddDays(30).ToString("O")
                };

                DesktopAuthStore.Save(session, authPath);
                True(File.Exists(authPath), "dpapi file written");

                var rawText = File.ReadAllText(authPath);
                True(!rawText.Contains("bim_desk_testtoken123456"), "token must be DPAPI encrypted, not plaintext");

                var loaded = DesktopAuthStore.Load(authPath);
                True(loaded != null, "loaded dpapi session");
                Equal("thanakorn.boonlar@gmail.com", loaded.Email);
                Equal("bim_desk_testtoken123456", loaded.DesktopToken);
                True(loaded.EffectiveIsSuperAdmin, "effective super admin");

                File.WriteAllBytes(authPath, new byte[] { 1, 2, 3, 4, 5, 6 });
                True(DesktopAuthStore.Load(authPath) == null, "corrupt file fails closed");

                DesktopAuthStore.Delete(authPath);
                True(!File.Exists(authPath), "dpapi file deleted");
            });
            RunPure("TeamDirectoryService grants Super Admin ONLY from valid verified DesktopAuthSession", () =>
            {
                var doc = new TeamDirectoryDocument
                {
                    Members =
                    {
                        new TeamMemberEntry
                        {
                            Id = "u_other",
                            DisplayName = "Other Coordinator",
                            Email = "other-coord@example.com",
                            WindowsUser = @"OTHERPC\SomeoneElse",
                            IsAdmin = true
                        }
                    }
                };

                var prevSettings = Loc.GetCurrentSettings().Clone();
                try
                {
                    // 1. Typing owner email in AppSettings WITHOUT verified session must NOT grant admin
                    DesktopAuthService.SetSessionOverrideForTest(null, enableOverride: true);
                    var spoofedSettings = prevSettings.Clone();
                    spoofedSettings.UserEmail = "thanakorn.boonlar@gmail.com";
                    Loc.ApplySettings(spoofedSettings, persist: false);
                    True(!TeamDirectoryService.IsCurrentUserAdmin(doc),
                        "unverified AppSettings.UserEmail must never elevate admin");

                    // 2. Verified active DesktopAuthSession for owner email grants admin
                    var nowUtc = DateTime.UtcNow;
                    DesktopAuthService.SetSessionOverrideForTest(new DesktopAuthSession
                    {
                        PortalBaseUrl = "https://bim.example.com",
                        DesktopToken = "bim_desk_valid",
                        Email = "bol1.2@hotmail.com",
                        DisplayName = "Thanakorn Boonlar",
                        IsSuperAdmin = true,
                        IsLockedOwner = true,
                        SignedInAtUtc = nowUtc.ToString("O"),
                        LastVerifiedAtUtc = nowUtc.ToString("O"),
                        ExpiresAtUtc = nowUtc.AddDays(30).ToString("O")
                    }, enableOverride: true);
                    True(TeamDirectoryService.IsCurrentUserAdmin(doc),
                        "verified DesktopAuthSession owner grants admin");

                    // 3. Offline grace >14 days or expired token does NOT grant admin
                    DesktopAuthService.SetSessionOverrideForTest(new DesktopAuthSession
                    {
                        PortalBaseUrl = "https://bim.example.com",
                        DesktopToken = "bim_desk_stale",
                        Email = "thanakbo@cn-thai.co.th",
                        DisplayName = "Thanakorn Boonlar",
                        IsSuperAdmin = true,
                        IsLockedOwner = true,
                        SignedInAtUtc = nowUtc.AddDays(-20).ToString("O"),
                        LastVerifiedAtUtc = nowUtc.AddDays(-15).ToString("O"),
                        ExpiresAtUtc = nowUtc.AddDays(10).ToString("O")
                    }, enableOverride: true);
                    True(!TeamDirectoryService.IsCurrentUserAdmin(doc),
                        "session past 14-day offline grace must not grant admin");
                }
                finally
                {
                    DesktopAuthService.SetSessionOverrideForTest(null, enableOverride: false);
                    Loc.ApplySettings(prevSettings, persist: false);
                }
            });
            RunPure("DesktopAuthSession origin matching and CloudSyncClient.ApplyAuth portal-origin binding", () =>
            {
                // 1. IsSamePortalOrigin normalizes case and default port, rejects scheme/host/port mismatch
                True(DesktopAuthSession.IsSamePortalOrigin("https://bim.example.com", "HTTPS://BIM.EXAMPLE.COM:443/api/cloud-sync/push"),
                    "same https origin with explicit :443 should match");
                True(DesktopAuthSession.IsSamePortalOrigin("http://localhost:3000", "http://localhost:3000/api/cloud-sync/pull"),
                    "same localhost:3000 origin should match");
                True(!DesktopAuthSession.IsSamePortalOrigin("https://bim.example.com", "http://bim.example.com/api/cloud-sync/push"),
                    "scheme mismatch must be rejected");
                True(!DesktopAuthSession.IsSamePortalOrigin("https://bim.example.com", "https://evil.example.com/api/cloud-sync/push"),
                    "host mismatch must be rejected");
                True(!DesktopAuthSession.IsSamePortalOrigin("http://localhost:3000", "http://localhost:3001/api/cloud-sync/push"),
                    "port mismatch must be rejected");

                // 2. CloudSyncClient.ApplyAuth attaches X-BIM-Desktop-Token ONLY to matching PortalBaseUrl origin
                var nowUtc = DateTime.UtcNow;
                DesktopAuthService.SetSessionOverrideForTest(new DesktopAuthSession
                {
                    PortalBaseUrl = "https://bim.example.com",
                    DesktopToken = "bim_desk_secret_123",
                    Email = "thanakorn.boonlar@gmail.com",
                    DisplayName = "Thanakorn Boonlar",
                    IsSuperAdmin = true,
                    IsLockedOwner = true,
                    SignedInAtUtc = nowUtc.ToString("O"),
                    LastVerifiedAtUtc = nowUtc.ToString("O"),
                    ExpiresAtUtc = nowUtc.AddDays(30).ToString("O")
                }, enableOverride: true);

                try
                {
                    using (var sameReq = new HttpRequestMessage(HttpMethod.Post, "https://bim.example.com/api/cloud-sync/push"))
                    {
                        CloudSyncClient.ApplyAuth(sameReq, "pair-tok-1");
                        True(sameReq.Headers.Contains("Authorization"),
                            "pairing Authorization header should be attached");
                        True(sameReq.Headers.TryGetValues("X-BIM-Desktop-Token", out var vals)
                            && string.Equals(vals.FirstOrDefault(), "bim_desk_secret_123", StringComparison.Ordinal),
                            "matching portal origin should receive X-BIM-Desktop-Token");
                    }

                    using (var otherReq = new HttpRequestMessage(HttpMethod.Post, "https://evil.example.com/api/cloud-sync/push"))
                    {
                        CloudSyncClient.ApplyAuth(otherReq, "pair-tok-2");
                        True(otherReq.Headers.Contains("Authorization"),
                            "pairing Authorization header should still be attached");
                        True(!otherReq.Headers.Contains("X-BIM-Desktop-Token"),
                            "different portal origin must NOT receive X-BIM-Desktop-Token");
                    }
                }
                finally
                {
                    DesktopAuthService.SetSessionOverrideForTest(null, enableOverride: false);
                }
            });
            RunPure("DesktopAuthSession rejects untrusted verificationUrl schemes, UNC paths, remote HTTP, and cross-origin redirects", () =>
            {
                True(DesktopAuthSession.IsAllowedPortalUrl("https://portal.example.com"), "HTTPS portal allowed");
                True(DesktopAuthSession.IsAllowedPortalUrl("http://localhost:3000"), "Loopback HTTP allowed");
                True(DesktopAuthSession.IsAllowedPortalUrl("http://127.0.0.1:3000"), "IPv4 loopback HTTP allowed");
                True(!DesktopAuthSession.IsAllowedPortalUrl("http://portal.example.com"), "Remote HTTP must be rejected");
                True(!DesktopAuthSession.IsAllowedPortalUrl("https://user:pass@portal.example.com"), "UserInfo must be rejected");
                True(!DesktopAuthSession.IsAllowedPortalUrl(@"\\attacker\share\payload.exe"), "UNC path must be rejected");
                True(!DesktopAuthSession.IsAllowedPortalUrl("file:///C:/Windows/System32/cmd.exe"), "file scheme must be rejected");

                True(
                    DesktopAuthSession.TryValidateVerificationUrl(
                        "https://portal.example.com",
                        "https://portal.example.com/auth/desktop?code=ABCD",
                        out var safeUrl)
                    && safeUrl.StartsWith("https://portal.example.com/auth/desktop", StringComparison.Ordinal),
                    "Same-origin HTTPS verification URL allowed");

                True(!DesktopAuthSession.TryValidateVerificationUrl(
                        "https://portal.example.com",
                        "https://evil.example.com/auth/desktop?code=ABCD",
                        out _),
                    "Cross-origin verification URL rejected");

                True(!DesktopAuthSession.TryValidateVerificationUrl(
                        "https://portal.example.com",
                        @"\\attacker\share\evil.exe",
                        out _),
                    "UNC payload rejected as verification URL");

                True(!DesktopAuthSession.TryValidateVerificationUrl(
                        "https://portal.example.com",
                        "ms-msdt:/id PCWDiagnostic",
                        out _),
                    "Custom URI handler rejected as verification URL");
            });
            RunPure("CloudSyncClient and DesktopAuthClient reject remote HTTP endpoints before attaching tokens", () =>
            {
                using (var httpReq = new HttpRequestMessage(HttpMethod.Post, "http://remote.example.com/api/cloud-sync/push"))
                {
                    var rejected = false;
                    try
                    {
                        CloudSyncClient.ApplyAuth(httpReq, "bimsync_live_secret");
                    }
                    catch (InvalidOperationException)
                    {
                        rejected = true;
                    }
                    True(rejected, "CloudSyncClient.ApplyAuth must reject non-loopback HTTP before setting Authorization");
                    True(!httpReq.Headers.Contains("Authorization"), "Authorization header must not be attached on rejected HTTP");
                }

                var authRejected = false;
                try
                {
                    DesktopAuthClient.EnsureSecurePortalUrl("http://remote.example.com");
                }
                catch (InvalidOperationException)
                {
                    authRejected = true;
                }
                True(authRejected, "DesktopAuthClient must reject non-loopback HTTP portal URLs");

                // Loopback HTTP and remote HTTPS succeed
                DesktopAuthClient.EnsureSecurePortalUrl("http://localhost:3000");
                DesktopAuthClient.EnsureSecurePortalUrl("https://portal.example.com");
            });
        }
    }
}
