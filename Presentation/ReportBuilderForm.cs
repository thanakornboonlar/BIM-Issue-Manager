using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Reporting;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class ReportBuilderForm : Form
    {
        private readonly IssueDatabase _database;
        private readonly IssueImageService _imageService;
        private readonly IssueAttachmentService _attachmentService;
        private readonly IList<CustomFieldDefinition> _activeCustomFields;
        private readonly string _modelDisplayName;
        private readonly IList<Issue> _filteredIssues;
        private readonly IList<Issue> _selectedIssues;
        private readonly IList<Issue> _allIssues;

        private readonly ComboBox _scopeComboBox;
        private readonly RadioButton _tplFullRadio;
        private readonly RadioButton _tplCardsRadio;
        private readonly RadioButton _tplSummaryRadio;
        private readonly TextBox _projectNameTextBox;
        private readonly TextBox _docCodeTextBox;
        private readonly TextBox _preparedByTextBox;
        private readonly Button _pickPreparedByButton;
        private readonly Label _logoStatusLabel;
        private ContextMenuStrip _preparedByPickerMenu;
        private readonly Button _logoChooseButton;
        private readonly Button _logoClearButton;
        private readonly CheckBox _includeImagesCheck;
        private readonly CheckBox _includeBeforeAfterCheck;
        private readonly CheckBox _includeCustomFieldsCheck;
        private readonly CheckBox _includeCommentsCheck;
        private readonly CheckBox _includeAttachmentsCheck;
        private readonly CheckBox _includeDraftsCheck;
        private readonly CheckBox _landscapeCheck;

        private readonly Panel _previewViewport;
        private readonly PictureBox _previewPageBox;
        private readonly Button _prevPageButton;
        private readonly Button _nextPageButton;
        private readonly Label _pageInfoLabel;
        private readonly ComboBox _zoomComboBox;

        private readonly Button _printButton;
        private readonly Button _browserPdfButton;
        private readonly Button _exportHtmlButton;
        private readonly Button _closeButton;

        private string _logoPath = string.Empty;
        private ReportDataSet _cachedDataSet;
        private ReportScope _cachedDataScope;
        private bool _cachedDataDrafts;
        private PreviewPageInfo[] _previewPages = Array.Empty<PreviewPageInfo>();
        private int _currentPageIndex;
        private bool _suppressRefresh;

        public ReportBuilderForm(
            IssueDatabase database,
            IssueImageService imageService,
            IssueAttachmentService attachmentService,
            IList<CustomFieldDefinition> activeCustomFields,
            string modelDisplayName,
            IList<Issue> filteredIssues,
            IList<Issue> selectedIssues,
            IList<Issue> allIssues,
            ReportScope initialScope = ReportScope.Filtered)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
            _imageService = imageService;
            _attachmentService = attachmentService;
            _activeCustomFields = activeCustomFields ?? new List<CustomFieldDefinition>();
            _modelDisplayName = modelDisplayName ?? string.Empty;
            _filteredIssues = filteredIssues ?? new List<Issue>();
            _selectedIssues = selectedIssues ?? new List<Issue>();
            _allIssues = allIssues ?? new List<Issue>();

            var settings = Loc.GetCurrentSettings();

            Text = Loc.Get("Report.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            MinimumSize = new Size(940, 700);
            ClientSize = new Size(1120, 825);
            Icon = UiTheme.GetAppIcon();

            _scopeComboBox = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            var publishedCount = _allIssues.Count(i => i != null && i.IsPublished);
            _scopeComboBox.Items.Add(Loc.Format("Report.Scope.Filtered", _filteredIssues.Count));
            _scopeComboBox.Items.Add(Loc.Format("Report.Scope.Selected", _selectedIssues.Count));
            _scopeComboBox.Items.Add(Loc.Format("Report.Scope.Published", publishedCount));
            _scopeComboBox.SelectedIndex = initialScope == ReportScope.Selected && _selectedIssues.Count > 0
                ? 1
                : (initialScope == ReportScope.AllPublished ? 2 : 0);

            _tplFullRadio = CreateTemplateRadio(Loc.Get("Report.Tpl.Full"), true);
            _tplCardsRadio = CreateTemplateRadio(Loc.Get("Report.Tpl.Cards"), false);
            _tplSummaryRadio = CreateTemplateRadio(Loc.Get("Report.Tpl.Summary"), false);

            _projectNameTextBox = new TextBox
            {
                Dock = DockStyle.Top,
                Text = !string.IsNullOrWhiteSpace(settings.ReportProjectName)
                    ? settings.ReportProjectName
                    : _modelDisplayName
            };
            _docCodeTextBox = new TextBox
            {
                Dock = DockStyle.Top,
                Text = !string.IsNullOrWhiteSpace(settings.ReportDocumentCode)
                    ? settings.ReportDocumentCode
                    : "BIM-RPT-" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            };
            var defaultPreparedBy = settings.ReportPreparedBy;
            if (string.IsNullOrWhiteSpace(defaultPreparedBy))
            {
                var dirDoc = TeamDirectoryService.Load();
                var selfName = TeamDirectoryService.ResolveSelfDisplayNameOrFallback(dirDoc);
                var selfRole = TeamDirectoryService.ResolveSelfRoleOrFallback(dirDoc, string.Empty);
                defaultPreparedBy = !string.IsNullOrWhiteSpace(selfRole)
                    ? selfName + " (" + selfRole + ")"
                    : selfName;
            }

            _preparedByTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Text = defaultPreparedBy
            };
            _pickPreparedByButton = TeamDirectoryPickerHelper.CreatePickButton();
            _pickPreparedByButton.Click += (s, e) =>
            {
                var extraNames = _allIssues
                    .Select(i => i?.Assignee)
                    .Where(a => !string.IsNullOrWhiteSpace(a));
                TeamDirectoryPickerHelper.ShowSingleMemberPicker(
                    ref _preparedByPickerMenu,
                    _pickPreparedByButton,
                    _preparedByTextBox.Text,
                    extraNames,
                    (matched, name) =>
                    {
                        if (matched != null && !string.IsNullOrWhiteSpace(matched.Role))
                        {
                            _preparedByTextBox.Text = matched.DisplayName + " (" + matched.Role + ")";
                        }
                        else
                        {
                            _preparedByTextBox.Text = name;
                        }

                        RebuildPrintPreview();
                    },
                    includeClearOption: false);
            };
            _logoPath = settings.ReportLogoPath ?? string.Empty;

            _logoChooseButton = new Button
            {
                Text = Loc.Get("Report.LogoChoose"),
                AutoSize = true,
                Height = 26
            };
            _logoChooseButton.Click += LogoChooseButton_Click;

            _logoClearButton = new Button
            {
                Text = Loc.Get("Report.LogoClear"),
                AutoSize = true,
                Height = 26,
                Enabled = !string.IsNullOrWhiteSpace(_logoPath)
            };
            _logoClearButton.Click += (s, e) =>
            {
                _logoPath = string.Empty;
                UpdateLogoLabel();
                RebuildPrintPreview();
            };

            _logoStatusLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(4, 5, 0, 0),
                UseMnemonic = false
            };

            _includeImagesCheck = CreateSectionCheck("Report.IncludeImages", true);
            _includeBeforeAfterCheck = CreateSectionCheck("Compare.ReportOption", false);
            _includeBeforeAfterCheck.Margin = new Padding(16, 1, 0, 2);
            _includeCustomFieldsCheck = CreateSectionCheck("Report.IncludeCustomFields", true);
            _includeCommentsCheck = CreateSectionCheck("Report.IncludeComments", true);
            _includeAttachmentsCheck = CreateSectionCheck("Report.IncludeAttachments", true);
            _includeDraftsCheck = CreateSectionCheck("Report.IncludeDrafts", false);
            _landscapeCheck = CreateSectionCheck("Report.Landscape", false);

            _previewViewport = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.FromArgb(0xCB, 0xD5, 0xE1),
                Padding = new Padding(18)
            };
            _previewViewport.Resize += (s, e) => LayoutPreviewPageBox();

            _previewPageBox = new PictureBox
            {
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            _previewViewport.Controls.Add(_previewPageBox);

            _prevPageButton = new Button
            {
                Text = Loc.Get("Report.PrevPage"),
                AutoSize = true,
                Height = 26
            };
            _prevPageButton.Click += (s, e) =>
            {
                if (_currentPageIndex > 0)
                {
                    _currentPageIndex--;
                    ShowCurrentPreviewPage();
                }
            };

            _nextPageButton = new Button
            {
                Text = Loc.Get("Report.NextPage"),
                AutoSize = true,
                Height = 26
            };
            _nextPageButton.Click += (s, e) =>
            {
                if (_currentPageIndex < _previewPages.Length - 1)
                {
                    _currentPageIndex++;
                    ShowCurrentPreviewPage();
                }
            };

            _pageInfoLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Padding = new Padding(6, 5, 6, 0),
                UseMnemonic = false
            };

            _zoomComboBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 96
            };
            _zoomComboBox.Items.AddRange(new object[]
            {
                Loc.Get("Report.ZoomAuto"),
                "50%",
                "75%",
                "100%",
                "125%"
            });
            _zoomComboBox.SelectedIndex = 0;
            _zoomComboBox.SelectedIndexChanged += ZoomComboBox_SelectedIndexChanged;

            _printButton = new Button
            {
                Text = Loc.Get("Report.PrintDirect"),
                AutoSize = true,
                Height = 32
            };
            _printButton.Click += PrintButton_Click;

            _browserPdfButton = new Button
            {
                Text = Loc.Get("Report.OpenInBrowser"),
                AutoSize = true,
                MinimumSize = new Size(218, 32),
                Height = 32
            };
            _browserPdfButton.Click += BrowserPdfButton_Click;

            _exportHtmlButton = new Button
            {
                Text = Loc.Get("Report.ExportHtml"),
                AutoSize = true,
                Height = 32
            };
            _exportHtmlButton.Click += ExportHtmlButton_Click;

            _closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
                Height = 32
            };

            UiTheme.ApplyForm(this);
            UiTheme.StyleInput(_scopeComboBox);
            UiTheme.StyleInput(_projectNameTextBox);
            UiTheme.StyleInput(_docCodeTextBox);
            UiTheme.StyleInput(_preparedByTextBox);
            UiTheme.StyleInput(_zoomComboBox);
            UiTheme.StyleActionButton(_logoChooseButton);
            UiTheme.StyleActionButton(_logoClearButton);
            UiTheme.StyleActionButton(_prevPageButton);
            UiTheme.StyleActionButton(_nextPageButton);
            UiTheme.StyleActionButton(_printButton);
            UiTheme.StylePrimaryButton(_browserPdfButton);
            UiTheme.StyleActionButton(_exportHtmlButton);
            UiTheme.StyleActionButton(_closeButton);

            BuildLayout();
            UpdateLogoLabel();
            WireRefreshEvents();
            CancelButton = _closeButton;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            RebuildPrintPreview();
            _browserPdfButton.Focus();
        }

        private static RadioButton CreateTemplateRadio(string text, bool isChecked)
        {
            return new RadioButton
            {
                AutoSize = true,
                Checked = isChecked,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Text = text,
                UseMnemonic = false,
                Margin = new Padding(0, 2, 0, 0)
            };
        }

        private static CheckBox CreateSectionCheck(string locKey, bool isChecked)
        {
            return new CheckBox
            {
                AutoSize = true,
                Checked = isChecked,
                Text = Loc.Get(locKey),
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false,
                Margin = new Padding(0, 2, 0, 1)
            };
        }

        private void WireRefreshEvents()
        {
            _scopeComboBox.SelectedIndexChanged += (s, e) => RebuildPrintPreview();
            _tplFullRadio.CheckedChanged += (s, e) => { if (_tplFullRadio.Checked) RebuildPrintPreview(); };
            _tplCardsRadio.CheckedChanged += (s, e) => { if (_tplCardsRadio.Checked) RebuildPrintPreview(); };
            _tplSummaryRadio.CheckedChanged += (s, e) => { if (_tplSummaryRadio.Checked) RebuildPrintPreview(); };
            _includeImagesCheck.CheckedChanged += (s, e) =>
            {
                if (_includeBeforeAfterCheck != null)
                {
                    _includeBeforeAfterCheck.Enabled = _includeImagesCheck.Checked;
                }
                RebuildPrintPreview();
            };
            _includeBeforeAfterCheck.CheckedChanged += (s, e) => RebuildPrintPreview();
            _includeCustomFieldsCheck.CheckedChanged += (s, e) => RebuildPrintPreview();
            _includeCommentsCheck.CheckedChanged += (s, e) => RebuildPrintPreview();
            _includeAttachmentsCheck.CheckedChanged += (s, e) => RebuildPrintPreview();
            _includeDraftsCheck.CheckedChanged += (s, e) => RebuildPrintPreview();
            _landscapeCheck.CheckedChanged += (s, e) => RebuildPrintPreview();
            _projectNameTextBox.Leave += (s, e) => RebuildPrintPreview();
            _docCodeTextBox.Leave += (s, e) => RebuildPrintPreview();
            _preparedByTextBox.Leave += (s, e) => RebuildPrintPreview();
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
                Height = 62
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var heading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Report.Heading"),
                UseMnemonic = false
            };
            var subheading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Report.Subheading"),
                Padding = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subheading);
            header.Controls.Add(heading);
            root.Controls.Add(header, 0, 0);

            // Body: Left sidebar + Right preview
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var sidebar = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                AutoScroll = true,
                Padding = new Padding(14, 10, 14, 10)
            };
            sidebar.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, sidebar.ClientSize.Width - 1, 0, sidebar.ClientSize.Width - 1, sidebar.ClientSize.Height);
                }
            };

            var sideStack = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Width = 305
            };

            AddSectionBlock(sideStack, Loc.Get("Report.ScopeCaption"), _scopeComboBox);

            var tplPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Width = 300
            };
            tplPanel.Controls.Add(_tplFullRadio);
            tplPanel.Controls.Add(CreateTemplateHint("Report.Tpl.FullDesc"));
            tplPanel.Controls.Add(_tplCardsRadio);
            tplPanel.Controls.Add(CreateTemplateHint("Report.Tpl.CardsDesc"));
            tplPanel.Controls.Add(_tplSummaryRadio);
            tplPanel.Controls.Add(CreateTemplateHint("Report.Tpl.SummaryDesc"));
            AddSectionBlock(sideStack, Loc.Get("Report.TemplateCaption"), tplPanel);

            var brandPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Width = 300
            };
            AddLabeledInput(brandPanel, Loc.Get("Report.ProjectName"), _projectNameTextBox);
            AddLabeledInput(brandPanel, Loc.Get("Report.DocumentCode"), _docCodeTextBox);
            AddLabeledInputWithPicker(brandPanel, Loc.Get("Report.PreparedBy"), _preparedByTextBox, _pickPreparedByButton);
            var logoRow = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0, 4, 0, 0)
            };
            logoRow.Controls.Add(_logoChooseButton);
            logoRow.Controls.Add(_logoClearButton);
            logoRow.Controls.Add(_logoStatusLabel);
            brandPanel.Controls.Add(logoRow);
            AddSectionBlock(sideStack, Loc.Get("Report.BrandingCaption"), brandPanel);

            var secPanel = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Width = 300
            };
            secPanel.Controls.Add(_includeImagesCheck);
            secPanel.Controls.Add(_includeBeforeAfterCheck);
            secPanel.Controls.Add(_includeCustomFieldsCheck);
            secPanel.Controls.Add(_includeCommentsCheck);
            secPanel.Controls.Add(_includeAttachmentsCheck);
            secPanel.Controls.Add(_includeDraftsCheck);
            secPanel.Controls.Add(_landscapeCheck);
            AddSectionBlock(sideStack, Loc.Get("Report.SectionsCaption"), secPanel);

            sidebar.Controls.Add(sideStack);
            body.Controls.Add(sidebar, 0, 0);

            // Right preview pane
            var previewPane = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            previewPane.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            previewPane.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var previewToolbar = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(12, 6, 12, 6),
                Height = 38
            };
            previewToolbar.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, previewToolbar.ClientSize);

            var prevCaption = UiTheme.CreateFieldCaption(Loc.Get("Report.PreviewCaption"));
            prevCaption.Dock = DockStyle.Left;
            prevCaption.AutoSize = true;
            prevCaption.MinimumSize = new Size(0, 24);
            prevCaption.Padding = new Padding(0, 4, 0, 0);
            prevCaption.TextAlign = ContentAlignment.MiddleLeft;

            var navFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                WrapContents = false
            };
            navFlow.Controls.Add(_zoomComboBox);
            navFlow.Controls.Add(_prevPageButton);
            navFlow.Controls.Add(_pageInfoLabel);
            navFlow.Controls.Add(_nextPageButton);

            previewToolbar.Controls.Add(navFlow);
            previewToolbar.Controls.Add(prevCaption);
            previewPane.Controls.Add(previewToolbar, 0, 0);
            previewPane.Controls.Add(_previewViewport, 0, 1);

            body.Controls.Add(previewPane, 1, 0);
            root.Controls.Add(body, 0, 1);

            // Footer bar
            var footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10),
                Height = 52
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };

            var footerLeft = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                WrapContents = false
            };
            footerLeft.Controls.Add(_printButton);
            footerLeft.Controls.Add(_exportHtmlButton);

            var footerRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            footerRight.Controls.Add(_browserPdfButton);
            footerRight.Controls.Add(_closeButton);

            footer.Controls.Add(footerRight);
            footer.Controls.Add(footerLeft);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
        }

        private static Label CreateTemplateHint(string locKey)
        {
            return new Label
            {
                AutoSize = true,
                MaximumSize = new Size(280, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = Loc.Get(locKey),
                Margin = new Padding(18, 0, 0, 4),
                UseMnemonic = false
            };
        }

        private static void AddSectionBlock(FlowLayoutPanel stack, string title, Control content)
        {
            var cap = UiTheme.CreateFieldCaption(title);
            cap.Height = 24;
            cap.Width = 305;
            cap.Margin = new Padding(0, 2, 0, 3);
            content.Width = 305;
            content.Margin = new Padding(0, 0, 0, 7);
            stack.Controls.Add(cap);
            stack.Controls.Add(content);
        }

        private static void AddLabeledInput(FlowLayoutPanel stack, string labelText, TextBox textBox)
        {
            var lbl = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = labelText,
                Margin = new Padding(0, 3, 0, 2),
                UseMnemonic = false
            };
            textBox.Width = 295;
            textBox.Margin = new Padding(0, 0, 0, 4);
            stack.Controls.Add(lbl);
            stack.Controls.Add(textBox);
        }

        private static void AddLabeledInputWithPicker(
            FlowLayoutPanel stack,
            string labelText,
            TextBox textBox,
            Button pickButton)
        {
            var lbl = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = labelText,
                Margin = new Padding(0, 3, 0, 2),
                UseMnemonic = false
            };
            var row = TeamDirectoryPickerHelper.WrapInputWithPickButton(
                textBox,
                pickButton,
                UiTheme.Surface);
            row.Dock = DockStyle.None;
            row.Size = new Size(295, 28);
            row.Margin = new Padding(0, 0, 0, 4);
            stack.Controls.Add(lbl);
            stack.Controls.Add(row);
        }

        private ReportOptions ReadOptions()
        {
            var scope = _scopeComboBox.SelectedIndex == 1
                ? ReportScope.Selected
                : (_scopeComboBox.SelectedIndex == 2 ? ReportScope.AllPublished : ReportScope.Filtered);
            var template = _tplCardsRadio.Checked
                ? ReportTemplateStyle.MeetingCards
                : (_tplSummaryRadio.Checked ? ReportTemplateStyle.ExecutiveSummary : ReportTemplateStyle.FullPackage);

            return new ReportOptions
            {
                Scope = scope,
                Template = template,
                Landscape = _landscapeCheck.Checked,
                ProjectName = _projectNameTextBox.Text,
                ModelName = _modelDisplayName,
                DocumentCode = _docCodeTextBox.Text,
                PreparedBy = _preparedByTextBox.Text,
                LogoPath = _logoPath,
                IncludeImages = _includeImagesCheck.Checked,
                IncludeBeforeAfterImages = _includeImagesCheck.Checked && _includeBeforeAfterCheck.Checked,
                IncludeCustomFields = _includeCustomFieldsCheck.Checked,
                IncludeComments = _includeCommentsCheck.Checked,
                IncludeAttachments = _includeAttachmentsCheck.Checked,
                IncludeDrafts = _includeDraftsCheck.Checked
            };
        }

        private ReportDataSet EnsureDataSet(ReportOptions options)
        {
            if (_cachedDataSet != null
                && _cachedDataScope == options.Scope
                && _cachedDataDrafts == options.IncludeDrafts)
            {
                return _cachedDataSet;
            }

            IList<Issue> sourceList;
            switch (options.Scope)
            {
                case ReportScope.Selected:
                    sourceList = _selectedIssues;
                    break;
                case ReportScope.AllPublished:
                    sourceList = _allIssues;
                    break;
                default:
                    sourceList = _filteredIssues;
                    break;
            }

            var includeDrafts = options.Scope == ReportScope.AllPublished
                ? false
                : options.IncludeDrafts;

            _cachedDataSet = IssueReportDataBuilder.Build(
                _database,
                _imageService,
                _attachmentService,
                _activeCustomFields,
                sourceList,
                includeDrafts);
            _cachedDataScope = options.Scope;
            _cachedDataDrafts = options.IncludeDrafts;
            return _cachedDataSet;
        }

        internal void RebuildPrintPreview()
        {
            if (_suppressRefresh || IsDisposed)
            {
                return;
            }

            var options = ReadOptions();
            var data = EnsureDataSet(options);

            DisposePreviewPages();
            using (var doc = new IssueReportPrintDocument(options, data))
            {
                var controller = new PreviewPrintController();
                doc.PrintController = controller;
                doc.Print();
                _previewPages = controller.GetPreviewPageInfo() ?? Array.Empty<PreviewPageInfo>();
            }

            _currentPageIndex = 0;
            ShowCurrentPreviewPage();
        }

        private void ShowCurrentPreviewPage()
        {
            if (_previewPages.Length == 0)
            {
                _previewPageBox.Image = null;
                _pageInfoLabel.Text = Loc.Format("Report.PageInfo", "0 / 0");
                _prevPageButton.Enabled = false;
                _nextPageButton.Enabled = false;
                return;
            }

            _currentPageIndex = Math.Max(0, Math.Min(_currentPageIndex, _previewPages.Length - 1));
            _previewPageBox.Image = _previewPages[_currentPageIndex].Image;
            _pageInfoLabel.Text = Loc.Format(
                "Report.PageInfo",
                string.Format(CultureInfo.InvariantCulture, "{0} / {1}", _currentPageIndex + 1, _previewPages.Length));
            _prevPageButton.Enabled = _currentPageIndex > 0;
            _nextPageButton.Enabled = _currentPageIndex < _previewPages.Length - 1;
            LayoutPreviewPageBox();
        }

        private void LayoutPreviewPageBox()
        {
            if (_previewPageBox.Image == null || _previewViewport.ClientSize.Width <= 40)
            {
                return;
            }

            var imgSize = _previewPages[_currentPageIndex].PhysicalSize;
            var ratio = imgSize.Width / (double)Math.Max(1, imgSize.Height);
            var availW = Math.Max(120, _previewViewport.ClientSize.Width - 36);
            var availH = Math.Max(120, _previewViewport.ClientSize.Height - 36);

            int targetW;
            int targetH;
            switch (_zoomComboBox.SelectedIndex)
            {
                case 1: // 50%
                    targetW = (int)Math.Round(imgSize.Width * 0.5);
                    targetH = (int)Math.Round(imgSize.Height * 0.5);
                    break;
                case 2: // 75%
                    targetW = (int)Math.Round(imgSize.Width * 0.75);
                    targetH = (int)Math.Round(imgSize.Height * 0.75);
                    break;
                case 3: // 100%
                    targetW = imgSize.Width;
                    targetH = imgSize.Height;
                    break;
                case 4: // 125%
                    targetW = (int)Math.Round(imgSize.Width * 1.25);
                    targetH = (int)Math.Round(imgSize.Height * 1.25);
                    break;
                default: // Fit Page
                    if (availW / (double)availH > ratio)
                    {
                        targetH = availH;
                        targetW = (int)Math.Round(targetH * ratio);
                    }
                    else
                    {
                        targetW = availW;
                        targetH = (int)Math.Round(targetW / ratio);
                    }
                    break;
            }

            _previewPageBox.Size = new Size(Math.Max(80, targetW), Math.Max(80, targetH));
            var left = Math.Max(18, (_previewViewport.ClientSize.Width - _previewPageBox.Width) / 2);
            var top = Math.Max(18, (_previewViewport.ClientSize.Height - _previewPageBox.Height) / 2);
            _previewPageBox.Location = new Point(left, top);
        }

        private void ZoomComboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            LayoutPreviewPageBox();
        }

        private void DisposePreviewPages()
        {
            if (_previewPageBox != null)
            {
                _previewPageBox.Image = null;
            }

            if (_previewPages != null)
            {
                foreach (var page in _previewPages)
                {
                    page?.Image?.Dispose();
                }

                _previewPages = Array.Empty<PreviewPageInfo>();
            }
        }

        private void LogoChooseButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog
            {
                Filter = "Image Files (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
                Title = Loc.Get("Report.LogoChoose")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                _logoPath = dialog.FileName;
                UpdateLogoLabel();
                RebuildPrintPreview();
            }
        }

        private void UpdateLogoLabel()
        {
            _logoClearButton.Enabled = !string.IsNullOrWhiteSpace(_logoPath);
            _logoStatusLabel.Text = !string.IsNullOrWhiteSpace(_logoPath)
                ? Path.GetFileName(_logoPath)
                : Loc.Get("Common.None");
        }

        private void SaveBrandingSettings(ReportOptions options)
        {
            var settings = Loc.GetCurrentSettings();
            settings.ReportProjectName = options.ProjectName ?? string.Empty;
            settings.ReportDocumentCode = options.DocumentCode ?? string.Empty;
            settings.ReportPreparedBy = options.PreparedBy ?? string.Empty;
            settings.ReportLogoPath = options.LogoPath ?? string.Empty;
            Loc.ApplySettings(settings, persist: true);
        }

        private void PrintButton_Click(object sender, EventArgs e)
        {
            var options = ReadOptions();
            SaveBrandingSettings(options);
            var data = EnsureDataSet(options);
            using (var printDoc = new IssueReportPrintDocument(options, data))
            using (var printDialog = new PrintDialog
            {
                Document = printDoc,
                AllowSomePages = true,
                UseEXDialog = true
            })
            {
                if (printDialog.ShowDialog(this) == DialogResult.OK)
                {
                    printDoc.Print();
                }
            }
        }

        private void BrowserPdfButton_Click(object sender, EventArgs e)
        {
            var options = ReadOptions();
            SaveBrandingSettings(options);
            var data = EnsureDataSet(options);
            var html = IssueReportHtmlBuilder.BuildHtml(options, data);
            try
            {
                IssueReportHtmlBuilder.WriteAndOpenInBrowser(html, options.DocumentCode);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ExportHtmlButton_Click(object sender, EventArgs e)
        {
            var options = ReadOptions();
            SaveBrandingSettings(options);
            var data = EnsureDataSet(options);
            var html = IssueReportHtmlBuilder.BuildHtml(options, data);

            using (var dialog = new SaveFileDialog
            {
                Filter = "HTML Report (*.html)|*.html",
                FileName = (string.IsNullOrWhiteSpace(options.DocumentCode) ? "BIM_Issue_Report" : options.DocumentCode) + ".html",
                Title = Loc.Get("Report.ExportHtml")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                File.WriteAllText(dialog.FileName, html, new UTF8Encoding(false));
                MessageBox.Show(
                    this,
                    Loc.Get("Report.ExportedHtmlNotice"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _suppressRefresh = true;
                DisposePreviewPages();
                _preparedByPickerMenu?.Dispose();
                _preparedByPickerMenu = null;
            }

            base.Dispose(disposing);
        }
    }
}
