using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class SyncHubForm : Form
    {
        private readonly IssueDatabase _database;
        private readonly IssueSyncService _syncService;
        private readonly string _modelKey;
        private readonly string _modelDisplayName;
        private readonly IList<Issue> _filteredIssues;

        private readonly RadioButton _deltaRadio;
        private readonly RadioButton _filteredRadio;
        private readonly RadioButton _allRadio;
        private readonly CheckBox _includeImagesCheck;
        private readonly CheckBox _includeAttachmentsCheck;
        private readonly CheckBox _includeTombstonesCheck;
        private readonly TextBox _manifestSummaryBox;
        private readonly ListView _historyListView;
        private readonly RadioButton _localModeRadio;
        private readonly RadioButton _siblingModeRadio;
        private readonly RadioButton _customModeRadio;
        private readonly TextBox _customRootTextBox;
        private readonly Button _browseRootButton;
        private readonly Label _storagePreviewLabel;
        private readonly Panel _storageAlertPanel;
        private readonly Label _storageAlertLabel;
        private readonly Button _tryUnlockButton;
        private readonly Button _forceUnlockButton;
        private readonly Button _applyStorageButton;
        private readonly Button _exportButton;
        private readonly Button _importButton;
        private readonly Button _closeButton;

        private DateTime? _lastExportUtc;

        public bool DatabaseModified { get; private set; }
        public bool StorageConfigChanged { get; private set; }

        public SyncHubForm(
            IssueDatabase database,
            IssueSyncService syncService,
            string modelKey,
            string modelDisplayName,
            IList<Issue> filteredIssues)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
            _modelKey = modelKey ?? string.Empty;
            _modelDisplayName = modelDisplayName ?? string.Empty;
            _filteredIssues = filteredIssues ?? new List<Issue>();
            _lastExportUtc = _database.GetLastSyncWatermarkUtc("Export");

            Text = Loc.Get("Sync.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            MinimumSize = new Size(920, 680);
            ClientSize = new Size(1020, 730);
            Icon = UiTheme.GetAppIcon();

            var publishedAll = _database.GetAll().Count(i => i.IsPublished);
            var publishedFiltered = _filteredIssues.Count(i => i != null && i.IsPublished);

            _deltaRadio = CreateRadio(Loc.Get("Sync.ScopeDelta"), true);
            _filteredRadio = CreateRadio(Loc.Format("Sync.ScopeFiltered", publishedFiltered), false);
            _allRadio = CreateRadio(Loc.Format("Sync.ScopeAll", publishedAll), false);

            _includeImagesCheck = CreateCheck(Loc.Get("Sync.IncludeImages"), true);
            _includeAttachmentsCheck = CreateCheck(Loc.Get("Sync.IncludeAttachments"), true);
            _includeTombstonesCheck = CreateCheck(Loc.Get("Sync.IncludeTombstones"), true);

            _manifestSummaryBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Height = 112,
                Dock = DockStyle.Top,
                BackColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                ForeColor = Color.FromArgb(0xE2, 0xE8, 0xF0),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9F)
            };

            _historyListView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiTheme.SmallFont
            };
            _historyListView.Columns.Add(Loc.Get("Sync.ColWhen"), 102);
            _historyListView.Columns.Add(Loc.Get("Sync.ColDirection"), 56);
            _historyListView.Columns.Add(Loc.Get("Sync.ColPartner"), 128);
            _historyListView.Columns.Add(Loc.Get("Sync.ColSummary"), 142);

            var currentSettings = Loc.GetCurrentSettings();
            _localModeRadio = CreateRadio(Loc.Get("Storage.ModeLocal"), currentSettings.StorageMode == DatabaseStorageMode.LocalAppData);
            _siblingModeRadio = CreateRadio(Loc.Get("Storage.ModeSibling"), currentSettings.StorageMode == DatabaseStorageMode.SharedSiblingFolder);
            _customModeRadio = CreateRadio(Loc.Get("Storage.ModeCustom"), currentSettings.StorageMode == DatabaseStorageMode.CustomSharedFolder);
            _customRootTextBox = new TextBox
            {
                Width = 315,
                Font = UiTheme.SmallFont,
                Text = currentSettings.SharedStorageRootPath ?? string.Empty
            };
            _browseRootButton = new Button
            {
                Text = Loc.Get("Storage.Browse"),
                AutoSize = true,
                Height = 25
            };
            _browseRootButton.Click += BrowseRootButton_Click;

            _storagePreviewLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(445, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(0, 4, 0, 4),
                UseMnemonic = false
            };

            _storageAlertPanel = new Panel
            {
                AutoSize = true,
                MaximumSize = new Size(445, 0),
                BackColor = UiTheme.WarnSoft,
                Padding = new Padding(10, 7, 10, 7),
                Margin = new Padding(0, 2, 0, 6),
                Visible = false
            };
            var alertStack = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false
            };
            _storageAlertLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(420, 0),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                UseMnemonic = false
            };
            _tryUnlockButton = new Button
            {
                Text = Loc.Get("Storage.TryUnlock"),
                AutoSize = true,
                Height = 26,
                Margin = new Padding(0, 6, 6, 0),
                Visible = false
            };
            _tryUnlockButton.Click += (s, e) => TryAcquireLockFromUi(false);
            _forceUnlockButton = new Button
            {
                Text = Loc.Get("Storage.ForceUnlock"),
                AutoSize = true,
                Height = 26,
                Margin = new Padding(0, 6, 0, 0),
                Visible = false
            };
            _forceUnlockButton.Click += (s, e) => TryAcquireLockFromUi(true);
            var alertBtns = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0)
            };
            alertBtns.Controls.Add(_tryUnlockButton);
            alertBtns.Controls.Add(_forceUnlockButton);
            alertStack.Controls.Add(_storageAlertLabel);
            alertStack.Controls.Add(alertBtns);
            _storageAlertPanel.Controls.Add(alertStack);

            _applyStorageButton = new Button
            {
                Text = Loc.Get("Storage.ApplyMode"),
                AutoSize = true,
                Height = 30
            };
            _applyStorageButton.Click += ApplyStorageButton_Click;

            _exportButton = new Button
            {
                Text = Loc.Get("Sync.ExportButton"),
                AutoSize = true,
                MinimumSize = new Size(155, 32),
                Height = 32
            };
            _exportButton.Click += ExportButton_Click;

            _importButton = new Button
            {
                Text = Loc.Get("Sync.ImportButton"),
                AutoSize = true,
                MinimumSize = new Size(175, 32),
                Height = 32
            };
            _importButton.Click += ImportButton_Click;

            _closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.OK,
                AutoSize = true,
                Height = 32
            };

            UiTheme.ApplyForm(this);
            UiTheme.StylePrimaryButton(_exportButton);
            UiTheme.StylePrimaryButton(_importButton);
            UiTheme.StyleActionButton(_applyStorageButton);
            UiTheme.StyleActionButton(_browseRootButton);
            UiTheme.StyleActionButton(_tryUnlockButton);
            UiTheme.StyleActionButton(_forceUnlockButton);
            UiTheme.StyleActionButton(_closeButton);

            BuildLayout();
            WireEvents();
            RefreshManifestPreview();
            RefreshStoragePreview();
            RefreshHistoryList();
            CancelButton = _closeButton;
        }

        private static RadioButton CreateRadio(string text, bool isChecked)
        {
            return new RadioButton
            {
                AutoSize = true,
                Checked = isChecked,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Text = text,
                UseMnemonic = false,
                Margin = new Padding(0, 4, 0, 1)
            };
        }

        private static CheckBox CreateCheck(string text, bool isChecked)
        {
            return new CheckBox
            {
                AutoSize = true,
                Checked = isChecked,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Text = text,
                UseMnemonic = false,
                Margin = new Padding(0, 3, 0, 2)
            };
        }

        private void WireEvents()
        {
            _deltaRadio.CheckedChanged += (s, e) => RefreshManifestPreview();
            _filteredRadio.CheckedChanged += (s, e) => RefreshManifestPreview();
            _allRadio.CheckedChanged += (s, e) => RefreshManifestPreview();
            _includeImagesCheck.CheckedChanged += (s, e) => RefreshManifestPreview();
            _includeAttachmentsCheck.CheckedChanged += (s, e) => RefreshManifestPreview();
            _includeTombstonesCheck.CheckedChanged += (s, e) => RefreshManifestPreview();
            _localModeRadio.CheckedChanged += (s, e) => RefreshStoragePreview();
            _siblingModeRadio.CheckedChanged += (s, e) => RefreshStoragePreview();
            _customModeRadio.CheckedChanged += (s, e) => RefreshStoragePreview();
            _customRootTextBox.TextChanged += (s, e) => RefreshStoragePreview();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiTheme.Canvas
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 12),
                Height = 64
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var heading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Sync.Heading"),
                UseMnemonic = false
            };
            var subheading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Sync.Subheading"),
                Padding = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subheading);
            header.Controls.Add(heading);
            root.Controls.Add(header, 0, 0);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(14)
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // Left Card: Export
            var exportCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(14),
                Margin = new Padding(0, 0, 8, 0)
            };
            var exportLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5
            };
            exportLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            exportLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            exportLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            exportLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            exportLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var expCap = UiTheme.CreateFieldCaption(Loc.Get("Sync.ExportSection"));
            expCap.Height = 22;
            exportLayout.Controls.Add(expCap, 0, 0);

            var scopeFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(0, 0, 0, 6)
            };
            var deltaDesc = _lastExportUtc.HasValue
                ? Loc.Format("Sync.ScopeDeltaDesc", Loc.FormatLocalDateTime(_lastExportUtc.Value))
                : Loc.Get("Sync.ScopeDeltaFirst");
            scopeFlow.Controls.Add(_deltaRadio);
            scopeFlow.Controls.Add(CreateHint(deltaDesc));
            scopeFlow.Controls.Add(_filteredRadio);
            scopeFlow.Controls.Add(CreateHint(Loc.Get("Sync.ScopeFilteredDesc")));
            scopeFlow.Controls.Add(_allRadio);
            scopeFlow.Controls.Add(CreateHint(Loc.Get("Sync.ScopeAllDesc")));
            exportLayout.Controls.Add(scopeFlow, 0, 1);

            var chkFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(0, 4, 0, 8)
            };
            chkFlow.Controls.Add(_includeImagesCheck);
            chkFlow.Controls.Add(_includeAttachmentsCheck);
            chkFlow.Controls.Add(_includeTombstonesCheck);
            exportLayout.Controls.Add(chkFlow, 0, 2);

            _manifestSummaryBox.Dock = DockStyle.Fill;
            exportLayout.Controls.Add(_manifestSummaryBox, 0, 3);

            var expBtnRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 10, 0, 0)
            };
            expBtnRow.Controls.Add(_exportButton);
            exportLayout.Controls.Add(expBtnRow, 0, 4);

            exportCard.Controls.Add(exportLayout);
            body.Controls.Add(exportCard, 0, 0);

            // Right Pane: Storage guidance + Import + History
            var rightPane = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(8, 0, 0, 0)
            };
            rightPane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rightPane.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var storageCard = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(14),
                Margin = new Padding(0, 0, 0, 10)
            };
            var storeStack = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false
            };
            var storeCap = UiTheme.CreateFieldCaption(Loc.Get("Storage.SectionTitle"));
            storeCap.AutoSize = true;

            var customRow = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(18, 2, 0, 4)
            };
            customRow.Controls.Add(_customRootTextBox);
            customRow.Controls.Add(_browseRootButton);

            var actionRow = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0, 6, 0, 0)
            };
            _applyStorageButton.Margin = new Padding(0, 0, 8, 0);
            actionRow.Controls.Add(_applyStorageButton);
            actionRow.Controls.Add(_importButton);
            var clone = new Button { Text = "Clone for another model…", AutoSize = true, Enabled = !_database.IsReadOnly };
            clone.Click += (sender, args) =>
            {
                using var picker = new OpenFileDialog { Filter = "Navisworks model|*.nwf;*.nwd", Title = "Select the model that will own the cloned database" };
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var location = DatabaseStorageResolver.Resolve(picker.FileName, GetSelectedStorageMode(), _customRootTextBox.Text.Trim());
                    if (location.IsFallbackToLocal) throw new IOException("Selected storage is unavailable.");
                    _database.CloneForModel(location.DatabasePath, picker.FileName);
                    MessageBox.Show(this, "Clone created at " + location.DatabasePath, Text);
                }
                catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            actionRow.Controls.Add(clone);
            var rebind = new Button { Text = "Move to renamed model…", AutoSize = true, Enabled = !_database.IsReadOnly };
            rebind.Click += (sender, args) =>
            {
                using var picker = new OpenFileDialog { Filter = "Navisworks model|*.nwf;*.nwd", Title = "Select the same model at its new location" };
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var location = DatabaseStorageResolver.Resolve(picker.FileName, GetSelectedStorageMode(), _customRootTextBox.Text.Trim());
                    if (location.IsFallbackToLocal) throw new IOException("Selected storage is unavailable.");
                    if (MessageBox.Show(this, "Transfer this issue database to " + picker.FileName + "? Future writes use the destination.",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    _database.RebindForModel(location.DatabasePath, picker.FileName);
                    MessageBox.Show(this, "Open the renamed model using the destination storage.", Text);
                    Close();
                }
                catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            actionRow.Controls.Add(rebind);
            var recoverMove = new Button { Text = Loc.Text("Reconnect a moved model…", "เชื่อมฐานจากตำแหน่งโมเดลเดิม…"), AutoSize = true, Enabled = !_database.IsReadOnly };
            recoverMove.Click += ReconnectMovedModel;
            actionRow.Controls.Add(recoverMove);

            storeStack.Controls.Add(storeCap);
            storeStack.Controls.Add(_localModeRadio);
            storeStack.Controls.Add(_siblingModeRadio);
            storeStack.Controls.Add(_customModeRadio);
            storeStack.Controls.Add(customRow);
            storeStack.Controls.Add(_storagePreviewLabel);
            storeStack.Controls.Add(_storageAlertPanel);
            storeStack.Controls.Add(actionRow);
            storageCard.Controls.Add(storeStack);
            rightPane.Controls.Add(storageCard, 0, 0);

            var historyCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(14)
            };
            var histLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            histLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            histLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            var histCap = UiTheme.CreateFieldCaption(Loc.Get("Sync.HistorySection"));
            histCap.AutoSize = true;
            histCap.Padding = new Padding(0, 0, 0, 4);
            histLayout.Controls.Add(histCap, 0, 0);
            histLayout.Controls.Add(_historyListView, 0, 1);
            historyCard.Controls.Add(histLayout);
            rightPane.Controls.Add(historyCard, 0, 1);

            body.Controls.Add(rightPane, 1, 0);
            root.Controls.Add(body, 0, 1);

            var footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10),
                Height = 50
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };
            _closeButton.Dock = DockStyle.Right;
            footer.Controls.Add(_closeButton);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
        }

        private static Label CreateHint(string text)
        {
            return new Label
            {
                AutoSize = true,
                MaximumSize = new Size(380, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = text,
                Margin = new Padding(18, 0, 0, 5),
                UseMnemonic = false
            };
        }

        private SyncExportScope GetSelectedScope()
        {
            if (_filteredRadio.Checked) return SyncExportScope.FilteredSubset;
            if (_allRadio.Checked) return SyncExportScope.AllPublished;
            return SyncExportScope.IncrementalDelta;
        }

        private void RefreshManifestPreview()
        {
            var manifest = _syncService.BuildExportManifest(
                GetSelectedScope(),
                _filteredIssues,
                _lastExportUtc,
                _includeImagesCheck.Checked,
                _includeAttachmentsCheck.Checked,
                _includeTombstonesCheck.Checked,
                _modelDisplayName,
                _modelKey);

            var totalImgs = manifest.Issues.Sum(r => r.Images.Count);
            var totalAtts = manifest.Issues.Sum(r => r.Attachments.Count);
            var totalCmts = manifest.Issues.Sum(r => r.Comments.Count);

            var sb = new StringBuilder();
            sb.AppendLine("sync-manifest.xml (ZIP Package Preview)");
            sb.AppendLine("  Scope        : " + GetSelectedScope());
            sb.AppendLine("  Issues       : " + manifest.Issues.Count);
            sb.AppendLine("  Comments     : " + totalCmts);
            sb.AppendLine("  Images (PNG) : " + (_includeImagesCheck.Checked ? totalImgs.ToString(CultureInfo.InvariantCulture) : "Excluded"));
            sb.AppendLine("  Attachments  : " + (_includeAttachmentsCheck.Checked ? totalAtts.ToString(CultureInfo.InvariantCulture) : "Excluded"));
            sb.Append("  Tombstones   : " + (_includeTombstonesCheck.Checked ? manifest.Tombstones.Count.ToString(CultureInfo.InvariantCulture) : "Excluded"));
            _manifestSummaryBox.Text = sb.ToString();
        }

        private void RefreshHistoryList()
        {
            _lastExportUtc = _database.GetLastSyncWatermarkUtc("Export");
            var entries = _database.GetSyncHistoryLog(25);
            _historyListView.BeginUpdate();
            _historyListView.Items.Clear();
            foreach (var entry in entries)
            {
                var item = new ListViewItem(Loc.FormatLocalDateTime(entry.OccurredAtUtc));
                item.SubItems.Add(entry.Direction == "Import" ? Loc.Get("Sync.DirImport") : Loc.Get("Sync.DirExport"));
                item.SubItems.Add(entry.PartnerOrFile);
                item.SubItems.Add(entry.ItemSummary);
                _historyListView.Items.Add(item);
            }
            _historyListView.EndUpdate();
        }

        private void ExportButton_Click(object sender, EventArgs e)
        {
            var safeModel = string.IsNullOrWhiteSpace(_modelDisplayName)
                ? "BIM_Issues"
                : Path.GetFileNameWithoutExtension(_modelDisplayName);
            using (var dialog = new SaveFileDialog
            {
                Filter = "BIM Sync Package (*.bimsync)|*.bimsync",
                FileName = safeModel + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture) + ".bimsync",
                Title = Loc.Get("Sync.ExportButton")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    var manifest = _syncService.ExportPackage(
                        dialog.FileName,
                        GetSelectedScope(),
                        _filteredIssues,
                        _lastExportUtc,
                        _includeImagesCheck.Checked,
                        _includeAttachmentsCheck.Checked,
                        _includeTombstonesCheck.Checked,
                        _modelDisplayName,
                        _modelKey);
                    RefreshHistoryList();
                    RefreshManifestPreview();
                    MessageBox.Show(
                        this,
                        Loc.Format("Sync.ExportedNotice", manifest.Issues.Count, manifest.Tombstones.Count),
                        Text,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ImportButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                Filter = "BIM Sync Package (*.bimsync)|*.bimsync|All Files (*.*)|*.*",
                Title = Loc.Get("Sync.ImportButton")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                SyncPackageAnalysis analysis = null;
                try
                {
                    analysis = _syncService.AnalyzePackage(dialog.FileName, _modelKey, _modelDisplayName);
                    if (!analysis.IsExactModelHashMatch)
                    {
                        var confirm = MessageBox.Show(
                            this,
                            Loc.Format("Merge.ModelMismatchConfirm", analysis.Manifest.SourceModelName, _modelDisplayName),
                            Text,
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning);
                        if (confirm != DialogResult.Yes)
                        {
                            return;
                        }
                        analysis.CrossModelApproved = true;
                    }

                    using (var mergeDialog = new SyncMergePreviewForm(_syncService, analysis, () =>
                        BIMIssueManager.AddIn.Infrastructure.Viewpoints.DocumentRecovery.Key(_database, Autodesk.Navisworks.Api.Application.ActiveDocument)))
                    {
                        if (mergeDialog.ShowDialog(this) == DialogResult.OK && mergeDialog.MergeResult != null)
                        {
                            DatabaseModified = true;
                            RefreshHistoryList();
                            RefreshManifestPreview();
                            MessageBox.Show(
                                this,
                                Loc.Format(
                                    "Merge.CompletedNotice",
                                    mergeDialog.MergeResult.AddedCount,
                                    mergeDialog.MergeResult.UpdatedCount,
                                    mergeDialog.MergeResult.DeletedCount),
                                Text,
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    IssueSyncService.CleanupAnalysis(analysis);
                }
            }
        }

        private void ReconnectMovedModel(object sender, EventArgs args)
        {
            using var picker = new OpenFileDialog { CheckFileExists = false, CheckPathExists = false,
                Filter = "Navisworks model|*.nwf;*.nwd", Title = "Enter the model's former full path" };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var settings = Loc.GetCurrentSettings();
                var former = DatabaseStorageResolver.Resolve(picker.FileName, settings.StorageMode, settings.SharedStorageRootPath);
                if (former.IsFallbackToLocal || !File.Exists(former.DatabasePath))
                    throw new IOException("The former model's database is unavailable in the current storage mode.");
                var mode = GetSelectedStorageMode();
                var target = DatabaseStorageResolver.Resolve(_modelKey, mode, _customRootTextBox.Text.Trim());
                if (target.IsFallbackToLocal || File.Exists(target.DatabasePath))
                    throw new IOException("Select an unused storage location in Sync Hub for the transferred database. Existing databases are preserved.");
                if (MessageBox.Show(this, "Transfer the previous model's database to " + target.DatabasePath +
                    " and switch this model to that storage location?", Text, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) != DialogResult.Yes) return;
                using (var previous = new IssueDatabase(picker.FileName, settings.StorageMode, settings.SharedStorageRootPath, former))
                    previous.RebindForModel(target.DatabasePath, _modelKey);
                settings.StorageMode = mode;
                settings.SharedStorageRootPath = _customRootTextBox.Text.Trim();
                Loc.ApplySettings(settings, true);
                StorageConfigChanged = true;
                Close();
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private DatabaseStorageMode GetSelectedStorageMode()
        {
            if (_siblingModeRadio.Checked) return DatabaseStorageMode.SharedSiblingFolder;
            if (_customModeRadio.Checked) return DatabaseStorageMode.CustomSharedFolder;
            return DatabaseStorageMode.LocalAppData;
        }

        private void RefreshStoragePreview()
        {
            var mode = GetSelectedStorageMode();
            _customRootTextBox.Enabled = mode == DatabaseStorageMode.CustomSharedFolder;
            _browseRootButton.Enabled = mode == DatabaseStorageMode.CustomSharedFolder;

            var locInfo = DatabaseStorageResolver.Resolve(_modelKey, mode, _customRootTextBox.Text);
            var previewText = "DB: " + locInfo.DatabasePath;
            if (locInfo.IsFallbackToLocal)
            {
                previewText += Environment.NewLine + Loc.Get("Storage.FallbackNote");
            }
            _storagePreviewLabel.Text = previewText + Environment.NewLine + "Model " + _database.Owner.ModelId.ToString("N").Substring(0,8)
                + " / Database " + _database.Owner.DatabaseId.ToString("N").Substring(0,8);

            var current = Loc.GetCurrentSettings();
            var modeDirty = mode != current.StorageMode
                || (mode == DatabaseStorageMode.CustomSharedFolder
                    && !string.Equals((_customRootTextBox.Text ?? string.Empty).Trim(), current.SharedStorageRootPath ?? string.Empty, StringComparison.OrdinalIgnoreCase));
            _applyStorageButton.Enabled = modeDirty;

            _importButton.Enabled = !_database.IsReadOnly;
            if (locInfo.IsCloudSyncPath)
            {
                _storageAlertPanel.BackColor = UiTheme.WarnSoft;
                _storageAlertLabel.ForeColor = UiTheme.Warn;
                _storageAlertLabel.Text = Loc.Format("Storage.CloudWarning", locInfo.CloudProviderName);
                _tryUnlockButton.Visible = false;
                _forceUnlockButton.Visible = false;
                _storageAlertPanel.Visible = true;
            }
            else if (_database.IsReadOnly)
            {
                _storageAlertPanel.BackColor = UiTheme.DangerSoft;
                _storageAlertLabel.ForeColor = UiTheme.Danger;
                _storageAlertLabel.Text = Loc.Format("Storage.ReadOnlyBanner", _database.ReadOnlyReason);
                _tryUnlockButton.Visible = true;
                _forceUnlockButton.Visible = !string.IsNullOrWhiteSpace(_database.LockOwnerDisplay);
                _storageAlertPanel.Visible = true;
            }
            else
            {
                _tryUnlockButton.Visible = false;
                _forceUnlockButton.Visible = false;
                _storageAlertPanel.Visible = false;
            }
        }

        private void BrowseRootButton_Click(object sender, EventArgs e)
        {
            using (var folderDialog = new FolderBrowserDialog
            {
                Description = Loc.Get("Storage.BrowseTitle"),
                SelectedPath = Directory.Exists(_customRootTextBox.Text) ? _customRootTextBox.Text : string.Empty
            })
            {
                if (folderDialog.ShowDialog(this) == DialogResult.OK)
                {
                    _customModeRadio.Checked = true;
                    _customRootTextBox.Text = folderDialog.SelectedPath;
                }
            }
        }

        private void TryAcquireLockFromUi(bool forceTakeOver)
        {
            if (forceTakeOver)
            {
                var confirm = MessageBox.Show(
                    this,
                    Loc.Format("Storage.ForceUnlockConfirm", _database.LockOwnerDisplay, _database.ReadOnlyReason),
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes)
                {
                    return;
                }
            }

            if (_database.TryAcquireWriteLock(forceTakeOver))
            {
                DatabaseModified = true;
                RefreshStoragePreview();
                MessageBox.Show(this, Loc.Get("Storage.ForceUnlockSuccess"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                RefreshStoragePreview();
                MessageBox.Show(
                    this,
                    Loc.Format("Storage.ForceUnlockFailed", _database.ReadOnlyReason),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void ApplyStorageButton_Click(object sender, EventArgs e)
        {
            var mode = GetSelectedStorageMode();
            var customRoot = (_customRootTextBox.Text ?? string.Empty).Trim();
            if (mode == DatabaseStorageMode.CustomSharedFolder
                && (string.IsNullOrWhiteSpace(customRoot) || !Path.IsPathRooted(customRoot)))
            {
                MessageBox.Show(this, Loc.Get("Storage.CustomPathRequired"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var target = DatabaseStorageResolver.Resolve(_modelKey, mode, customRoot);
            if (target.IsFallbackToLocal)
            {
                MessageBox.Show(this, "Shared storage is unavailable. Select a reachable folder.", Text);
                return;
            }
            if (target.IsCloudSyncPath)
            {
                var cloudConfirm = MessageBox.Show(
                    this,
                    Loc.Format("Storage.CloudWarning", target.CloudProviderName),
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (cloudConfirm != DialogResult.Yes)
                {
                    return;
                }
            }

            try
            {
                if (!string.Equals(target.DatabasePath, _database.DatabasePath, StringComparison.OrdinalIgnoreCase)
                    && !File.Exists(target.DatabasePath)
                    && _database.GetAll().Count > 0)
                {
                    var migrate = MessageBox.Show(
                        this,
                        Loc.Format("Storage.MigratePrompt", target.DatabasePath),
                        Text,
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);
                    if (migrate == DialogResult.Cancel)
                    {
                        return;
                    }

                    if (migrate == DialogResult.Yes)
                    {
                        _database.CopyDatabaseTo(target.DatabasePath);
                    }
                }

                var updated = Loc.GetCurrentSettings();
                updated.StorageMode = mode;
                updated.SharedStorageRootPath = customRoot;
                Loc.ApplySettings(updated, true);

                StorageConfigChanged = true;
                DatabaseModified = true;
                MessageBox.Show(this, Loc.Get("Storage.ModeApplied"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
