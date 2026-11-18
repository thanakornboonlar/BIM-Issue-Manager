# BIM Issue Manager regression tests

This is a .NET Framework 4.8 x64 console regression suite. It returns exit code 1
on any failure; run the executable below (it is not a dotnet test project).
It uses the production assembly, real SQLite databases, and installed Navisworks
2027 assemblies. It does not open or modify a live Navisworks document.

From the repository root in PowerShell:

```powershell
dotnet build tests/BIMIssueManager.RegressionTests/BIMIssueManager.RegressionTests.csproj -c Release
$savedPath = $env:PATH
try {
    $env:PATH = 'C:\Program Files\Autodesk\Navisworks Manage 2027;' + $savedPath
    & .\tests\BIMIssueManager.RegressionTests\bin\Release\net48\BIMIssueManager.RegressionTests.exe
    if ($LASTEXITCODE -ne 0) { throw 'Regression tests failed.' }
}
finally {
    $env:PATH = $savedPath
}
```

For an offline build with the packages already cached, append
`-p:NuGetAudit=false --ignore-failed-sources` to the build command.
This skips the online package vulnerability audit, not compilation or regression
tests. Navisworks must be on the process PATH for its native dependencies.

Each scoped integration case creates a unique temporary model/database folder and removes it on
completion. The short folder name avoids Windows legacy path-length limits.
Historical fixture SQL is frozen separately from the production migration runner;
fixture creation never calls the runner being tested. These are synthetic old
databases, not backups collected from customer installations.

Use `--suite pure`, `--suite sqlite`, `--suite files` or `--suite process` to run one level. Omit arguments for the complete suite. See the [current regression matrix and manual checks](../docs/phase-5-regression-safety-net.md).

## Historical phase 1 coverage and recorded result

Verified on 2026-11-18: **35 passed, 0 failed**. Release build: **0 errors,
0 warnings** with the offline build options above.

- Fresh initialization and upgrades from every schema v1 through v17.
- Repeated initialization at v17 is idempotent.
- Restore v8, v10, v16 and v17 through the public backup API.
- Legacy Resolved issues become Closed; issue identity, numbering, history,
  images, and available later-version metadata survive migration.
- Restored databases support Pending/InReview writes immediately using the
  existing database instance; number uniqueness and status constraints remain.
- Restored data can be backed up/restored again; the pre-restore safety backup
  restores the previous issue and attachment tree.
- Failure in v16-to-v17 rolls back all earlier migration steps for v8 and v16.
  Direct runner tests compare the database bytes before and after failure.
- Failed restore migration leaves the live database, attachments, and input
  backup unchanged and cleans staging files.
- Reject mismatched manifest versions, future versions, missing v17 tables and
  missing images.
- Inject post-swap schema/attachment validation failures at the actual replacement
  method; verify that both previous database and attachment tree are restored.
- Test all 25 issue/clash status pairs for equivalence, pull mapping, and push
  decisions with protection enabled and disabled. Test legacy status text parsing.

## Navisworks acceptance checks still required

Use a copy of a model with representative issues and backups:

1. Reload the newly built add-in, restore actual v8/v10/v16/v17 backups, and check
   that the open issue list, thumbnails, comments, attachments, custom fields and
   saved filters refresh correctly. Create Pending/InReview issues, save/reopen
   the model, and verify persistence and unique issue numbering.
2. Context import individual Resolved and Approved clashes with the default Open
   issue status and with other selectable issue statuses. Their Clash Detective
   status must remain unchanged. Repeat for groups and inspect child statuses.
3. Batch import a mixture of New, Active, Reviewed, Resolved and Approved clashes,
   including groups. Completed clashes must remain completed; verify assignee
   changes, duplicate detection, snapshots and viewpoints still work.
4. Check ordinary edit/sync workflows, including explicit unprotected status
   pushes, to confirm their existing behavior is preserved.
5. Try an invalid backup and file-lock/permission failures on the intended storage
   location; verify the error is actionable and previous issues/images remain usable.
   Automated tests cover exceptions and rollback, not process termination or power loss.
6. Check long model/storage paths. The first test run exposed an existing restore
   limitation when expanded attachment paths exceeded roughly 260 characters
   (`DirectoryNotFoundException`). The suite now uses shorter temporary paths;
   production long-path handling was not changed in this phase.
