using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Interactive 1-Click Action Digest summary dialog for copying open backlog alerts
    /// to LINE / MS Teams and exporting per-assignee or per-discipline Excel workbooks.
    /// </summary>
    internal sealed class ActionDigestForm : Form
    {
        private readonly IList<Issue> _issues;
        private readonly IList<TeamMemberEntry> _teamMembers;
        private readonly string _modelName;
        private readonly IssueImageService _imageService;
        private readonly IList<CustomFieldDefinition> _customFields;
        private readonly IDictionary<Guid, string> _latestCommentsByIssueId;

        private ActionDigestGroupBy _groupBy = ActionDigestGroupBy.Assignee;
        private Button _byAssigneeButton;
        private Button _byDisciplineButton;
        private CheckBox _overdueCheck;
        private CheckBox _dueSoonCheck;
        private CheckBox _inReviewCheck;
        private CheckBox _openCheck;
        private CheckBox _draftsCheck;
        private TextBox _previewBox;
        private Label _statusFeedbackLabel;
        private Button _copyButton;
        private Button _splitExcelButton;
        private Button _closeButton;

        public ActionDigestForm(
            IList<Issue> issues,
            IList<TeamMemberEntry> teamMembers,
            string modelName,
            IssueImageService imageService = null,
            IList<CustomFieldDefinition> customFields = null,
            IDictionary<Guid, string> latestCommentsByIssueId = null)
        {
            _issues = issues ?? Array.Empty<Issue>();
            _teamMembers = teamMembers ?? Array.Empty<TeamMemberEntry>();
            _modelName = modelName ?? string.Empty;
            _imageService = imageService;
            _customFields = customFields;
            _latestCommentsByIssueId = latestCommentsByIssueId;

            Text = Loc.Get("Digest.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(760, 480);
            Size = new Size(920, 560);
            UiTheme.ApplyForm(this);

            BuildLayout();
            RefreshPreview();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = UiTheme.Canvas,
                Padding = new Padding(12)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Left Options Card
            var leftCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(14)
            };

            var leftStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 9,
                BackColor = UiTheme.Surface
            };
            leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (var r = 0; r < 7; r++) leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var optTitle = new Label
            {
                Text = Loc.Get("Digest.OptionsTitle"),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 10),
                UseMnemonic = false
            };

            var groupLbl = UiTheme.CreateFieldCaption(Loc.Get("Digest.GroupBy"));
            groupLbl.Margin = new Padding(0, 0, 0, 4);

            var groupRow = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                Dock = DockStyle.Top,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0, 0, 0, 10)
            };
            groupRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            groupRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            _byAssigneeButton = new Button
            {
                Text = Loc.Get("Digest.GroupAssignee"),
                Dock = DockStyle.Fill,
                Height = 30,
                Margin = new Padding(0, 0, 4, 0),
                UseMnemonic = false
            };
            _byDisciplineButton = new Button
            {
                Text = Loc.Get("Digest.GroupDiscipline"),
                Dock = DockStyle.Fill,
                Height = 30,
                Margin = new Padding(4, 0, 0, 0),
                UseMnemonic = false
            };
            _byAssigneeButton.Click += (s, e) => SetGroupBy(ActionDigestGroupBy.Assignee);
            _byDisciplineButton.Click += (s, e) => SetGroupBy(ActionDigestGroupBy.Discipline);
            groupRow.Controls.Add(_byAssigneeButton, 0, 0);
            groupRow.Controls.Add(_byDisciplineButton, 1, 0);

            _overdueCheck = CreateOptionCheck("Digest.IncludeOverdue", true);
            _dueSoonCheck = CreateOptionCheck("Digest.IncludeDueSoon", true);
            _inReviewCheck = CreateOptionCheck("Digest.IncludeInReview", true);
            _openCheck = CreateOptionCheck("Digest.IncludeOpen", false);
            _draftsCheck = CreateOptionCheck("Digest.IncludeDrafts", false);

            var actionsStack = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 4,
                Dock = DockStyle.Bottom,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Margin = new Padding(0)
            };
            actionsStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            _statusFeedbackLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Success,
                Margin = new Padding(0, 0, 0, 6),
                Text = string.Empty,
                UseMnemonic = false
            };

            _copyButton = new Button
            {
                Text = Loc.Get("Digest.CopyButton"),
                Dock = DockStyle.Top,
                Height = 32,
                Margin = new Padding(0, 0, 0, 6),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_copyButton);
            _copyButton.Click += CopyButton_Click;

            _splitExcelButton = new Button
            {
                Text = Loc.Get("Digest.SplitExcelButton"),
                Dock = DockStyle.Top,
                Height = 30,
                Margin = new Padding(0, 0, 0, 6),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_splitExcelButton);
            _splitExcelButton.Click += SplitExcelButton_Click;

            _closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                Dock = DockStyle.Top,
                Height = 30,
                DialogResult = DialogResult.Cancel,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_closeButton);

            actionsStack.Controls.Add(_statusFeedbackLabel, 0, 0);
            actionsStack.Controls.Add(_copyButton, 0, 1);
            actionsStack.Controls.Add(_splitExcelButton, 0, 2);
            actionsStack.Controls.Add(_closeButton, 0, 3);

            leftStack.Controls.Add(optTitle, 0, 0);
            leftStack.Controls.Add(groupLbl, 0, 1);
            leftStack.Controls.Add(groupRow, 0, 2);
            leftStack.Controls.Add(_overdueCheck, 0, 3);
            leftStack.Controls.Add(_dueSoonCheck, 0, 4);
            leftStack.Controls.Add(_inReviewCheck, 0, 5);
            leftStack.Controls.Add(_openCheck, 0, 6);
            leftStack.Controls.Add(_draftsCheck, 0, 7);
            leftStack.Controls.Add(actionsStack, 0, 8);
            leftCard.Controls.Add(leftStack);

            // Right Live Preview Card
            var rightCard = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(12)
            };

            var rightTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = UiTheme.Surface
            };
            rightTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            rightTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rightTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var previewHeader = new Label
            {
                Text = Loc.Get("Digest.PreviewTitle"),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
                UseMnemonic = false
            };

            _previewBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9.5F, FontStyle.Regular)
            };

            rightTable.Controls.Add(previewHeader, 0, 0);
            rightTable.Controls.Add(_previewBox, 0, 1);
            rightCard.Controls.Add(rightTable);

            root.Controls.Add(leftCard, 0, 0);
            root.Controls.Add(rightCard, 1, 0);
            Controls.Add(root);
            CancelButton = _closeButton;
            UpdateGroupToggleStyles();
        }

        private CheckBox CreateOptionCheck(string locKey, bool initialChecked)
        {
            var chk = new CheckBox
            {
                Text = Loc.Get(locKey),
                Checked = initialChecked,
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 2, 0, 4),
                UseMnemonic = false
            };
            chk.CheckedChanged += (s, e) => RefreshPreview();
            return chk;
        }

        private void SetGroupBy(ActionDigestGroupBy groupBy)
        {
            _groupBy = groupBy;
            UpdateGroupToggleStyles();
            RefreshPreview();
        }

        private void UpdateGroupToggleStyles()
        {
            if (_groupBy == ActionDigestGroupBy.Assignee)
            {
                UiTheme.StylePrimaryButton(_byAssigneeButton);
                UiTheme.StyleActionButton(_byDisciplineButton);
            }
            else
            {
                UiTheme.StyleActionButton(_byAssigneeButton);
                UiTheme.StylePrimaryButton(_byDisciplineButton);
            }
        }

        private void RefreshPreview()
        {
            var opts = new ActionDigestOptions
            {
                GroupBy = _groupBy,
                IncludeOverdue = _overdueCheck.Checked,
                IncludeDueSoon = _dueSoonCheck.Checked,
                IncludeInReview = _inReviewCheck.Checked,
                IncludeOpen = _openCheck.Checked,
                IncludeDrafts = _draftsCheck.Checked,
                ModelName = _modelName
            };
            _previewBox.Text = ActionDigestBuilder.BuildText(_issues, _teamMembers, opts);
        }

        private void CopyButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(_previewBox.Text))
                {
                    Clipboard.SetText(_previewBox.Text);
                }

                _statusFeedbackLabel.Text = Loc.Get("Digest.CopiedToast");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SplitExcelButton_Click(object sender, EventArgs e)
        {
            ExportSplitExcelInteractive(
                this,
                _issues,
                _teamMembers,
                _modelName,
                _groupBy,
                _draftsCheck.Checked,
                _imageService,
                _customFields,
                _latestCommentsByIssueId);
        }

        internal static int ExportSplitExcelToFolder(
            string outputDirectory,
            IList<Issue> issues,
            IList<TeamMemberEntry> teamMembers,
            string modelName,
            ActionDigestGroupBy groupBy,
            bool includeDrafts,
            IssueImageService imageService,
            IList<CustomFieldDefinition> customFields,
            IDictionary<Guid, string> latestCommentsByIssueId)
        {
            if (string.IsNullOrWhiteSpace(outputDirectory))
            {
                throw new ArgumentException("Output folder is required.", nameof(outputDirectory));
            }

            Directory.CreateDirectory(outputDirectory);
            var groups = ActionDigestBuilder.GroupIssuesForSplitExcel(issues, teamMembers, groupBy, includeDrafts);
            if (groups.Count == 0)
            {
                return 0;
            }

            var imagesById = BuildImageLookup(groups.SelectMany(g => g.Value), imageService);
            var excel = new IssueExcelService();
            var modelPrefix = ActionDigestBuilder.SanitizeFileNamePart(
                string.IsNullOrWhiteSpace(modelName) ? "Issues" : Path.GetFileNameWithoutExtension(modelName));
            var dateStamp = DateTime.Now.ToString("yyyyMMdd");

            foreach (var grp in groups)
            {
                var teamPart = ActionDigestBuilder.SanitizeFileNamePart(grp.Key);
                var targetPath = Path.Combine(outputDirectory, $"{modelPrefix}_{teamPart}_{dateStamp}.xlsx");
                var tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    excel.Export(
                        grp.Value,
                        imagesById,
                        tempPath,
                        ExcelImageExportMode.FloatingInCell,
                        customFields,
                        latestCommentsByIssueId: latestCommentsByIssueId);

                    if (File.Exists(targetPath))
                    {
                        File.Replace(tempPath, targetPath, null);
                    }
                    else
                    {
                        File.Move(tempPath, targetPath);
                    }
                }
                finally
                {
                    if (File.Exists(tempPath))
                    {
                        try { File.Delete(tempPath); } catch { }
                    }
                }
            }

            return groups.Count;
        }

        internal static void ExportSplitExcelInteractive(
            IWin32Window owner,
            IList<Issue> issues,
            IList<TeamMemberEntry> teamMembers,
            string modelName,
            ActionDigestGroupBy groupBy,
            bool includeDrafts,
            IssueImageService imageService,
            IList<CustomFieldDefinition> customFields,
            IDictionary<Guid, string> latestCommentsByIssueId)
        {
            using (var folderDialog = new FolderBrowserDialog
            {
                Description = Loc.Get("Digest.SelectFolder"),
                ShowNewFolderButton = true
            })
            {
                if (folderDialog.ShowDialog(owner) != DialogResult.OK || string.IsNullOrWhiteSpace(folderDialog.SelectedPath))
                {
                    return;
                }

                try
                {
                    var count = ExportSplitExcelToFolder(
                        folderDialog.SelectedPath,
                        issues,
                        teamMembers,
                        modelName,
                        groupBy,
                        includeDrafts,
                        imageService,
                        customFields,
                        latestCommentsByIssueId);

                    if (count == 0)
                    {
                        MessageBox.Show(owner, Loc.Get("Digest.Empty"), Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    MessageBox.Show(
                        owner,
                        Loc.Format("Digest.SplitDone", count, folderDialog.SelectedPath),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(owner, ex.Message, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static Dictionary<Guid, byte[]> BuildImageLookup(IEnumerable<Issue> issues, IssueImageService imageService)
        {
            var dict = new Dictionary<Guid, byte[]>();
            if (imageService == null || issues == null)
            {
                return dict;
            }

            foreach (var issue in issues)
            {
                if (issue == null || dict.ContainsKey(issue.Id))
                {
                    continue;
                }

                try
                {
                    var img = imageService.GetIssueImages(issue.Id).FirstOrDefault();
                    if (img != null)
                    {
                        var path = imageService.GetImagePath(img);
                        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                        {
                            dict[issue.Id] = File.ReadAllBytes(path);
                        }
                    }
                }
                catch
                {
                }
            }

            return dict;
        }
    }
}
