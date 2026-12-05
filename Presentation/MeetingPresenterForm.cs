using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Spatial;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Compact modeless floating slide-deck presenter bar for coordination meetings.
    /// Steps through the filtered issues, jumps/isolates in Navisworks, updates status,
    /// and posts quick meeting minutes directly to the active issue thread.
    /// </summary>
    internal sealed class MeetingPresenterForm : Form
    {
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Func<IList<Issue>> _getIssues;
        private readonly Action<Issue, bool> _navigateAndIsolate;
        private readonly Action<Issue> _isolateOnlyAction;
        private readonly Func<Issue, bool> _canChangeStatus;
        private readonly Func<Issue, IssueStatus, bool> _tryUpdateStatus;
        private readonly Func<Issue, string, bool> _tryPostComment;
        private readonly Func<Issue, int> _getImageCount;
        private readonly Action<Issue> _openImagesOrCompare;
        private readonly Func<bool> _isReadOnly;

        private PillLabel _presenterPill;
        private Button _prevButton;
        private Label _counterBadge;
        private Button _nextButton;
        private CheckBox _autoIsolateCheckBox;
        private CheckBox _skipClosedCheckBox;
        private Label _statusCaptionLabel;
        private ComboBox _statusComboBox;

        private PillLabel _priorityPill;
        private Label _metaLabel;
        private Label _titleLabel;
        private Label _descriptionLabel;
        private Label _elementsLabel;
        private Button _jumpViewButton;
        private Button _isolateButton;
        private Button _compareButton;

        private Label _minuteCaption;
        private TextBox _minuteTextBox;
        private Button _postMinuteButton;
        private Label _feedbackLabel;

        private List<Issue> _slides = new List<Issue>();
        private int _currentIndex = -1;
        private bool _suppressStatusEvents;

        internal Issue CurrentIssueForTest =>
            _currentIndex >= 0 && _currentIndex < _slides.Count ? _slides[_currentIndex] : null;
        internal CheckBox AutoIsolateCheckBoxForTest => _autoIsolateCheckBox;
        internal CheckBox SkipClosedCheckBoxForTest => _skipClosedCheckBox;
        internal ComboBox StatusComboBoxForTest => _statusComboBox;
        internal void NextForTest() => MoveRelative(+1, triggerNavigate: false);
        internal void PrevForTest() => MoveRelative(-1, triggerNavigate: false);
        internal bool PostMinuteForTest(string note) => SubmitMinuteText(note);

        public MeetingPresenterForm(
            Func<IList<Issue>> getIssues,
            Action<Issue, bool> navigateAndIsolate,
            Action<Issue> isolateOnlyAction,
            Func<Issue, bool> canChangeStatus,
            Func<Issue, IssueStatus, bool> tryUpdateStatus,
            Func<Issue, string, bool> tryPostComment,
            Func<Issue, int> getImageCount,
            Action<Issue> openImagesOrCompare,
            Func<bool> isReadOnly,
            Guid? startIssueId = null)
        {
            _getIssues = getIssues ?? throw new ArgumentNullException(nameof(getIssues));
            _navigateAndIsolate = navigateAndIsolate ?? throw new ArgumentNullException(nameof(navigateAndIsolate));
            _isolateOnlyAction = isolateOnlyAction;
            _canChangeStatus = canChangeStatus ?? (_ => false);
            _tryUpdateStatus = tryUpdateStatus ?? ((_, __) => false);
            _tryPostComment = tryPostComment ?? ((_, __) => false);
            _getImageCount = getImageCount ?? (_ => 0);
            _openImagesOrCompare = openImagesOrCompare;
            _isReadOnly = isReadOnly ?? (() => false);

            Text = Loc.Get("Presenter.WindowTitle");
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            TopMost = true;
            ShowInTaskbar = false;
            MinimumSize = new Size(580, 270);
            ClientSize = new Size(720, 290);
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_toolTip);

            BuildLayout();
            ApplyLocalization();
            RefreshCurrentList(startIssueId, triggerNavigate: false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip.Dispose();
            }

            base.Dispose(disposing);
        }

        public void PositionNearControl(Control owner)
        {
            if (owner == null || owner.IsDisposed)
            {
                CenterToScreen();
                return;
            }

            try
            {
                var screen = Screen.FromControl(owner).WorkingArea;
                var x = Math.Max(screen.Left + 12, Math.Min(screen.Right - Width - 12, screen.Left + ((screen.Width - Width) / 2)));
                var y = Math.Max(screen.Top + 12, screen.Top + 48);
                Location = new Point(x, y);
            }
            catch
            {
                CenterToScreen();
            }
        }

        public void RefreshCurrentList(Guid? preferredIssueId = null, bool triggerNavigate = false)
        {
            var currentId = preferredIssueId ?? CurrentIssueForTest?.Id;
            var raw = _getIssues() ?? Array.Empty<Issue>();
            var skipClosed = _skipClosedCheckBox != null && _skipClosedCheckBox.Checked;

            _slides = raw
                .Select((issue, index) => new { Issue = issue, Index = index })
                .Where(x => x.Issue != null && (!skipClosed || x.Issue.Status != IssueStatus.Closed))
                .OrderBy(x => x.Issue.IssueNumber > 0 ? 0 : 1)
                .ThenBy(x => x.Issue.IssueNumber)
                .ThenBy(x => x.Index)
                .Select(x => x.Issue)
                .ToList();

            if (_slides.Count == 0)
            {
                _currentIndex = -1;
                RenderCurrentSlide();
                return;
            }

            if (currentId.HasValue)
            {
                var idx = _slides.FindIndex(i => i.Id == currentId.Value);
                _currentIndex = idx >= 0 ? idx : 0;
            }
            else if (_currentIndex < 0 || _currentIndex >= _slides.Count)
            {
                _currentIndex = 0;
            }

            RenderCurrentSlide();
            if (triggerNavigate && CurrentIssueForTest != null)
            {
                _navigateAndIsolate(CurrentIssueForTest, _autoIsolateCheckBox.Checked);
            }
        }

        public void JumpToIssue(Guid issueId, bool triggerNavigate = true)
        {
            RefreshCurrentList(issueId, triggerNavigate);
        }

        public void ApplyLocalization()
        {
            Text = Loc.Get("Presenter.WindowTitle");
            if (_prevButton != null) _prevButton.Text = "◀ " + Loc.Get("Presenter.Prev");
            if (_nextButton != null) _nextButton.Text = Loc.Get("Presenter.Next") + " ▶";
            if (_autoIsolateCheckBox != null) _autoIsolateCheckBox.Text = Loc.Get("Presenter.AutoIsolate");
            if (_skipClosedCheckBox != null) _skipClosedCheckBox.Text = Loc.Get("Presenter.SkipClosed");
            if (_statusCaptionLabel != null) _statusCaptionLabel.Text = Loc.Get("Presenter.StatusLabel");
            if (_jumpViewButton != null)
            {
                _jumpViewButton.Text = Loc.Get("Presenter.JumpView");
                _toolTip.SetToolTip(_jumpViewButton, Loc.Get("Tip.GoToViewpoint"));
            }
            if (_isolateButton != null) _isolateButton.Text = Loc.Get("Presenter.IsolateNow");
            if (_compareButton != null) _compareButton.Text = "◫ " + Loc.Get("Presenter.CompareImages");
            if (_postMinuteButton != null) _postMinuteButton.Text = Loc.Get("Presenter.PostMinute");
            RenderCurrentSlide();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 3
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            // Row 0: Navigation + Live Status Header + Options Row
            var topBar = new Panel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 6, 10, 6)
            };
            topBar.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, topBar.ClientSize);

            var topGrid = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            topGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

            var navFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };

            _presenterPill = new PillLabel { Margin = new Padding(0, 5, 8, 0) };
            _presenterPill.SetPill("PRESENTER", Color.White, UiTheme.Brand);

            _prevButton = new Button { AutoSize = true, Height = 26, Margin = new Padding(0, 1, 4, 0), UseMnemonic = false };
            UiTheme.StyleActionButton(_prevButton);
            _prevButton.Click += (s, e) => MoveRelative(-1, triggerNavigate: true);

            _counterBadge = new Label
            {
                AutoSize = true,
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 2, 4, 0),
                MinimumSize = new Size(92, 24),
                Padding = new Padding(8, 3, 8, 3),
                TextAlign = ContentAlignment.MiddleCenter,
                UseMnemonic = false
            };

            _nextButton = new Button { AutoSize = true, Height = 26, Margin = new Padding(0, 1, 10, 0), UseMnemonic = false };
            UiTheme.StylePrimaryButton(_nextButton);
            _nextButton.Click += (s, e) => MoveRelative(+1, triggerNavigate: true);

            navFlow.Controls.Add(_presenterPill);
            navFlow.Controls.Add(_prevButton);
            navFlow.Controls.Add(_counterBadge);
            navFlow.Controls.Add(_nextButton);

            var optionsFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(2, 2, 0, 0),
                WrapContents = false
            };

            _autoIsolateCheckBox = new CheckBox
            {
                AutoSize = true,
                Checked = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 2, 16, 0),
                UseMnemonic = false
            };

            _skipClosedCheckBox = new CheckBox
            {
                AutoSize = true,
                Checked = false,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            _skipClosedCheckBox.CheckedChanged += (s, e) => RefreshCurrentList(triggerNavigate: true);

            optionsFlow.Controls.Add(_autoIsolateCheckBox);
            optionsFlow.Controls.Add(_skipClosedCheckBox);

            var statusFlow = new FlowLayoutPanel
            {
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                AutoSize = true,
                BackColor = UiTheme.SurfaceAlt,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };

            _statusCaptionLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(4, 6, 6, 0),
                UseMnemonic = false
            };
            _statusComboBox = new ComboBox
            {
                DataSource = Enum.GetValues(typeof(IssueStatus)),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiTheme.BodyFont,
                FormattingEnabled = true,
                Margin = new Padding(0, 2, 0, 0),
                Width = 120
            };
            UiTheme.StyleInput(_statusComboBox);
            _statusComboBox.Format += (s, e) =>
            {
                if (e.ListItem is IssueStatus st)
                {
                    e.Value = IssueStatusDisplay.GetDisplayName(st);
                }
            };
            _statusComboBox.SelectedIndexChanged += (s, e) =>
            {
                if (_suppressStatusEvents || !(_statusComboBox.SelectedItem is IssueStatus nextStatus))
                {
                    return;
                }

                var issue = CurrentIssueForTest;
                if (issue == null || issue.Status == nextStatus)
                {
                    return;
                }

                if (_tryUpdateStatus(issue, nextStatus))
                {
                    ShowFeedback(IssueStatusDisplay.GetDisplayName(nextStatus), UiTheme.Success);
                    RefreshCurrentList(issue.Id, triggerNavigate: false);
                }
                else
                {
                    RenderCurrentSlide();
                }
            };

            statusFlow.Controls.Add(_statusCaptionLabel);
            statusFlow.Controls.Add(_statusComboBox);

            topGrid.Controls.Add(navFlow, 0, 0);
            topGrid.Controls.Add(statusFlow, 1, 0);
            topGrid.Controls.Add(optionsFlow, 0, 1);
            topGrid.SetColumnSpan(optionsFlow, 2);
            topBar.Controls.Add(topGrid);

            // Row 1: Center Issue Details Card
            var cardHost = new Panel
            {
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 8, 10, 8)
            };

            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 8, 12, 8)
            };

            var cardTable = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 3
            };
            cardTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            cardTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            cardTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            cardTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            cardTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var metaFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };
            _priorityPill = new PillLabel { Margin = new Padding(0, 2, 8, 0) };
            _metaLabel = new Label
            {
                AutoEllipsis = true,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 4, 0, 0),
                UseMnemonic = false
            };
            metaFlow.Controls.Add(_priorityPill);
            metaFlow.Controls.Add(_metaLabel);

            var quickActions = new FlowLayoutPanel
            {
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                WrapContents = false
            };

            _compareButton = new Button { AutoSize = true, Height = 23, Margin = new Padding(0), UseMnemonic = false };
            UiTheme.StyleActionButton(_compareButton);
            _compareButton.Font = UiTheme.SmallBoldFont;
            _compareButton.Click += (s, e) =>
            {
                var issue = CurrentIssueForTest;
                if (issue != null) _openImagesOrCompare?.Invoke(issue);
            };

            _isolateButton = new Button { AutoSize = true, Height = 23, Margin = new Padding(0, 0, 4, 0), UseMnemonic = false };
            UiTheme.StyleActionButton(_isolateButton);
            _isolateButton.Font = UiTheme.SmallBoldFont;
            _isolateButton.Click += (s, e) =>
            {
                var issue = CurrentIssueForTest;
                if (issue != null) _isolateOnlyAction?.Invoke(issue);
            };

            _jumpViewButton = new Button { AutoSize = true, Height = 23, Margin = new Padding(0, 0, 4, 0), UseMnemonic = false };
            UiTheme.StyleActionButton(_jumpViewButton);
            _jumpViewButton.Font = UiTheme.SmallBoldFont;
            _jumpViewButton.Click += (s, e) =>
            {
                var issue = CurrentIssueForTest;
                if (issue != null) _navigateAndIsolate(issue, false);
            };

            quickActions.Controls.Add(_compareButton);
            quickActions.Controls.Add(_isolateButton);
            quickActions.Controls.Add(_jumpViewButton);

            _titleLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            var descStack = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 2
            };
            descStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            descStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));

            _descriptionLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.TopLeft,
                UseMnemonic = false
            };
            _elementsLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Info,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            descStack.Controls.Add(_descriptionLabel, 0, 0);
            descStack.Controls.Add(_elementsLabel, 0, 1);

            cardTable.SetColumnSpan(_titleLabel, 2);
            cardTable.SetColumnSpan(descStack, 2);
            cardTable.Controls.Add(metaFlow, 0, 0);
            cardTable.Controls.Add(quickActions, 1, 0);
            cardTable.Controls.Add(_titleLabel, 0, 1);
            cardTable.Controls.Add(descStack, 0, 2);
            card.Controls.Add(cardTable);
            cardHost.Controls.Add(card);

            // Row 2: Quick Meeting Minute / Decision Post Bar
            var bottomBar = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 7, 10, 7)
            };
            bottomBar.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, bottomBar.ClientSize.Width, 0);
                }
            };

            var bottomGrid = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 4,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            bottomGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottomGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            bottomGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottomGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _minuteCaption = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 6, 8, 0),
                Text = "📝",
                UseMnemonic = false
            };
            _minuteTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 2, 8, 2)
            };
            UiTheme.StyleInput(_minuteTextBox);
            _minuteTextBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SubmitMinuteText(_minuteTextBox.Text);
                }
            };

            _postMinuteButton = new Button
            {
                AutoSize = true,
                Height = 28,
                Margin = new Padding(0, 1, 0, 1),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_postMinuteButton);
            _postMinuteButton.Click += (s, e) => SubmitMinuteText(_minuteTextBox.Text);

            _feedbackLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Success,
                Margin = new Padding(8, 6, 0, 0),
                UseMnemonic = false
            };

            bottomGrid.Controls.Add(_minuteCaption, 0, 0);
            bottomGrid.Controls.Add(_minuteTextBox, 1, 0);
            bottomGrid.Controls.Add(_postMinuteButton, 2, 0);
            bottomGrid.Controls.Add(_feedbackLabel, 3, 0);
            bottomBar.Controls.Add(bottomGrid);

            root.Controls.Add(topBar, 0, 0);
            root.Controls.Add(cardHost, 0, 1);
            root.Controls.Add(bottomBar, 0, 2);
            Controls.Add(root);
        }

        private void MoveRelative(int delta, bool triggerNavigate)
        {
            if (_slides.Count == 0)
            {
                return;
            }

            _currentIndex = (_currentIndex + delta + _slides.Count) % _slides.Count;
            RenderCurrentSlide();
            if (triggerNavigate && CurrentIssueForTest != null)
            {
                _navigateAndIsolate(CurrentIssueForTest, _autoIsolateCheckBox.Checked);
            }
        }

        private bool SubmitMinuteText(string rawText)
        {
            var issue = CurrentIssueForTest;
            var trimmed = (rawText ?? string.Empty).Trim();
            if (issue == null || string.IsNullOrEmpty(trimmed) || _isReadOnly())
            {
                return false;
            }

            if (_tryPostComment(issue, trimmed))
            {
                if (_minuteTextBox != null) _minuteTextBox.Clear();
                ShowFeedback("✓", UiTheme.Success);
                return true;
            }

            return false;
        }

        private void RenderCurrentSlide()
        {
            var issue = CurrentIssueForTest;
            var hasIssue = issue != null;
            var readOnly = _isReadOnly();

            if (_prevButton != null) _prevButton.Enabled = _slides.Count > 1;
            if (_nextButton != null) _nextButton.Enabled = _slides.Count > 1;
            if (_jumpViewButton != null) _jumpViewButton.Enabled = hasIssue && IssueViewpointNavigation.CanNavigateToIssueViewpoint(issue);
            if (_isolateButton != null) _isolateButton.Enabled = hasIssue;
            if (_postMinuteButton != null) _postMinuteButton.Enabled = hasIssue && !readOnly;
            if (_minuteTextBox != null) _minuteTextBox.Enabled = hasIssue && !readOnly;

            if (!hasIssue)
            {
                if (_counterBadge != null) _counterBadge.Text = "0 / 0";
                if (_priorityPill != null) _priorityPill.Visible = false;
                if (_metaLabel != null) _metaLabel.Text = string.Empty;
                if (_titleLabel != null) _titleLabel.Text = Loc.Get("Presenter.EmptyList");
                if (_descriptionLabel != null) _descriptionLabel.Text = string.Empty;
                if (_elementsLabel != null) _elementsLabel.Text = string.Empty;
                if (_statusComboBox != null) _statusComboBox.Enabled = false;
                if (_compareButton != null) _compareButton.Enabled = false;
                return;
            }

            if (_counterBadge != null)
            {
                var idPart = string.IsNullOrWhiteSpace(issue.DisplayId) ? Loc.Get("Card.New") : issue.DisplayId;
                _counterBadge.Text = $"{_currentIndex + 1} / {_slides.Count} · {idPart}";
            }

            if (_priorityPill != null)
            {
                _priorityPill.Visible = true;
                _priorityPill.SetPill(
                    Loc.Priority(issue.Priority),
                    UiTheme.GetPriorityForeColor(issue.Priority),
                    UiTheme.GetPriorityBackColor(issue.Priority));
            }

            if (_metaLabel != null)
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(issue.Level)) parts.Add(issue.Level);
                if (!string.IsNullOrWhiteSpace(issue.Location)) parts.Add(issue.Location);
                parts.Add(string.IsNullOrWhiteSpace(issue.Assignee) ? Loc.Get("Common.Unassigned") : issue.Assignee);
                if (issue.DueDate.HasValue) parts.Add(Loc.FormatShortDate(issue.DueDate.Value));
                _metaLabel.Text = string.Join(" · ", parts);
                var overdue = issue.DueDate.HasValue && issue.DueDate.Value.Date < DateTime.Today && issue.Status != IssueStatus.Closed;
                _metaLabel.ForeColor = overdue ? UiTheme.Danger : UiTheme.Ink2;
            }

            if (_titleLabel != null) _titleLabel.Text = issue.Title ?? string.Empty;
            if (_descriptionLabel != null) _descriptionLabel.Text = issue.Description ?? string.Empty;
            if (_elementsLabel != null)
            {
                var elemText = SpatialMetadataSerializer.FormatCopyableElementIds(issue.ElementRefs);
                _elementsLabel.Text = string.IsNullOrWhiteSpace(elemText)
                    ? string.Empty
                    : (Loc.Get("Detail.RevitElements") + ": " + elemText);
            }

            if (_compareButton != null)
            {
                var imgCount = _getImageCount(issue);
                _compareButton.Enabled = imgCount >= 2;
            }

            if (_statusComboBox != null)
            {
                _suppressStatusEvents = true;
                try
                {
                    _statusComboBox.SelectedItem = issue.Status;
                    _statusComboBox.Enabled = !readOnly && _canChangeStatus(issue);
                }
                finally
                {
                    _suppressStatusEvents = false;
                }
            }
        }

        private void ShowFeedback(string text, Color color)
        {
            if (_feedbackLabel == null) return;
            _feedbackLabel.ForeColor = color;
            _feedbackLabel.Text = text ?? string.Empty;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_minuteTextBox == null || !_minuteTextBox.Focused)
            {
                if (keyData == Keys.Left || keyData == Keys.PageUp)
                {
                    MoveRelative(-1, triggerNavigate: true);
                    return true;
                }
                if (keyData == Keys.Right || keyData == Keys.PageDown)
                {
                    MoveRelative(+1, triggerNavigate: true);
                    return true;
                }
            }

            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
