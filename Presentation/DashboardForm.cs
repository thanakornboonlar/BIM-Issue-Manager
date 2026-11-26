using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class DashboardForm : Form
    {
        private enum DrillFilterKind
        {
            None = 0,
            Status,
            Priority,
            RootCause,
            Assignee,
            Level
        }

        private static readonly Color[] SeriesColors =
        {
            Color.FromArgb(0x0F, 0x6C, 0xBD),
            Color.FromArgb(0x0E, 0x74, 0x90),
            Color.FromArgb(0xB4, 0x53, 0x09),
            Color.FromArgb(0x15, 0x80, 0x3D),
            Color.FromArgb(0x6D, 0x28, 0xD9),
            Color.FromArgb(0x94, 0xA3, 0xB8)
        };

        private readonly IList<Issue> _issues;
        private readonly string _modelDisplayName;
        private readonly IList<TeamMemberEntry> _teamMembers;
        private readonly ToolTip _toolTip = new ToolTip();

        private IssueSourceType? _sourceFilter;
        private DrillFilterKind _drillKind = DrillFilterKind.None;
        private string _drillValue;
        private bool _showLevelHotspots;
        private bool _showKpiTrendTab;
        private int _kpiWeeks = 8;
        private string _kpiDisciplineFilter;

        internal bool IsKpiModeForTest => _showKpiTrendTab;
        internal void SwitchToKpiTabForTest(bool enabled, int weeks = 8, string disciplineFilter = null)
        {
            _showKpiTrendTab = enabled;
            _kpiWeeks = weeks;
            _kpiDisciplineFilter = disciplineFilter;
            RenderDashboard();
        }

        private TableLayoutPanel _rootLayout;
        private Control _headerHost;
        private Control _kpiHost;
        private Control _middleHost;
        private Control _bottomHost;

        public DashboardForm(IList<Issue> issues)
            : this(issues, null)
        {
        }

        public DashboardForm(IList<Issue> issues, string modelDisplayName, string teamSyncFolder = null)
        {
            if (issues == null)
                throw new ArgumentNullException(nameof(issues));
            _issues = issues.Where(issue => issue != null && issue.IsPublished).ToList();
            _modelDisplayName = modelDisplayName;
            _teamMembers = TeamDirectoryService.Load(teamSyncFolder).Members ?? new List<TeamMemberEntry>();

            Text = Loc.Get("Dash.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            Width = 1180;
            Height = 800;
            MinimumSize = new Size(980, 720);
            DoubleBuffered = true;
            UiTheme.ApplyForm(this);

            Loc.LanguageChanged += OnLanguageChanged;
            BuildLayout();
            RenderDashboard();
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke(new Action(() =>
                {
                    if (!IsDisposed)
                    {
                        Text = Loc.Get("Dash.WindowTitle");
                        RenderDashboard();
                    }
                }));
                return;
            }

            Text = Loc.Get("Dash.WindowTitle");
            RenderDashboard();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Loc.LanguageChanged -= OnLanguageChanged;
                _toolTip.Dispose();
            }

            base.Dispose(disposing);
        }

        private void BuildLayout()
        {
            _rootLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 12, 16, 16),
                RowCount = 4
            };
            _rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 104f));
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 54f));
            _rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 46f));

            Controls.Add(_rootLayout);
        }

        private void RenderDashboard()
        {
            _rootLayout.SuspendLayout();
            try
            {
                ReplaceSection(ref _headerHost, CreateHeaderSection(), 0);
                if (_showKpiTrendTab)
                {
                    var report = IssueKpiAnalytics.Compute(GetSourceFilteredIssues(), _teamMembers, _kpiWeeks, _kpiDisciplineFilter);
                    ReplaceSection(ref _kpiHost, CreateKpiTrendCardsSection(report), 1);
                    ReplaceSection(ref _middleHost, CreateKpiTrendChartSection(report), 2);
                    ReplaceSection(ref _bottomHost, CreateKpiTrendDisciplineSection(report), 3);
                }
                else
                {
                    ReplaceSection(ref _kpiHost, CreateKpiSection(), 1);
                    ReplaceSection(ref _middleHost, CreateMiddleAnalyticsSection(), 2);
                    ReplaceSection(ref _bottomHost, CreateBottomInsightsSection(), 3);
                }
            }
            finally
            {
                _rootLayout.ResumeLayout(true);
            }
        }

        private void ReplaceSection(ref Control slot, Control nextControl, int rowIndex)
        {
            if (slot != null)
            {
                _rootLayout.Controls.Remove(slot);
                slot.Dispose();
                slot = null;
            }

            slot = nextControl;
            _rootLayout.Controls.Add(nextControl, 0, rowIndex);
        }

        private IList<Issue> GetSourceFilteredIssues()
        {
            if (!_sourceFilter.HasValue)
            {
                return _issues;
            }

            return _issues
                .Where(issue => issue.SourceType == _sourceFilter.Value)
                .ToList();
        }

        private IList<Issue> GetFilteredIssues(DrillFilterKind excludeDimension = DrillFilterKind.None)
        {
            IEnumerable<Issue> query = GetSourceFilteredIssues();
            if (_drillKind == DrillFilterKind.None || _drillKind == excludeDimension)
            {
                return query as IList<Issue> ?? query.ToList();
            }

            switch (_drillKind)
            {
                case DrillFilterKind.Status:
                    return query
                        .Where(issue => _drillValue == "InProgressGroup" ? IsInProgressGroup(issue) :
                            string.Equals(issue.Status.ToString(), _drillValue, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                case DrillFilterKind.Priority:
                    return query
                        .Where(issue => string.Equals(issue.Priority.ToString(), _drillValue, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                case DrillFilterKind.RootCause:
                    return query
                        .Where(issue => MatchesGroupedKey(issue.RootCause, "Unspecified", _drillValue, excludeDimension, query, i => i.RootCause))
                        .ToList();
                case DrillFilterKind.Assignee:
                    if (string.Equals(_drillValue, "Other", StringComparison.OrdinalIgnoreCase))
                        return RankAssigneeGroups(query).Skip(6).SelectMany(group => group).ToList();
                    return query.Where(issue => string.Equals(ResolveAssigneeGroupKey(issue.Assignee), _drillValue,
                        StringComparison.OrdinalIgnoreCase)).ToList();
                case DrillFilterKind.Level:
                    return query
                        .Where(issue => string.Equals(NormalizeLabel(issue.Level, "Unspecified"), _drillValue, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                default:
                    return query.ToList();
            }
        }

        private static bool MatchesGroupedKey(
            string rawValue,
            string fallbackLabel,
            string selectedKey,
            DrillFilterKind excludeDimension,
            IEnumerable<Issue> scope,
            Func<Issue, string> keySelector)
        {
            string normalized = NormalizeLabel(rawValue, fallbackLabel);
            if (!string.Equals(selectedKey, "Other", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(normalized, selectedKey, StringComparison.OrdinalIgnoreCase);
            }

            // "Other" aggregates anything outside the top 5 groups of the base scope.
            var topFive = new HashSet<string>(
                scope.GroupBy(i => NormalizeLabel(keySelector(i), fallbackLabel), StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g => g.Count())
                    .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .Select(g => g.Key),
                StringComparer.OrdinalIgnoreCase);
            return !topFive.Contains(normalized);
        }

        private static bool IsInProgressGroup(Issue issue) => issue.Status == IssueStatus.InProgress ||
            issue.Status == IssueStatus.Pending || issue.Status == IssueStatus.InReview;

        private IEnumerable<IGrouping<string, Issue>> RankAssigneeGroups(IEnumerable<Issue> issues) => issues
            .GroupBy(issue => ResolveAssigneeGroupKey(issue.Assignee), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count(issue => issue.Status == IssueStatus.Open || IsInProgressGroup(issue)))
            .ThenByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

        private void ToggleDrillFilter(DrillFilterKind kind, string value)
        {
            if (_drillKind == kind && string.Equals(_drillValue, value, StringComparison.OrdinalIgnoreCase))
            {
                _drillKind = DrillFilterKind.None;
                _drillValue = null;
            }
            else
            {
                _drillKind = kind;
                _drillValue = value;
            }

            RenderDashboard();
        }

        private void SetSourceFilter(IssueSourceType? sourceType)
        {
            _sourceFilter = sourceType;
            _drillKind = DrillFilterKind.None;
            _drillValue = null;
            RenderDashboard();
        }

        private Control CreateHeaderSection()
        {
            var header = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10),
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                RowCount = 1
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));

            var leftStack = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };

            var titleFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = true
            };

            titleFlow.Controls.Add(new Label
            {
                AutoSize = true,
                Font = UiTheme.HeadingFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 0, 10, 0),
                Text = Loc.Get("Dash.Heading"),
                UseMnemonic = false
            });

            IList<Issue> activeIssues = GetFilteredIssues();
            var countPill = new PillLabel
            {
                Margin = new Padding(0, 4, 6, 0)
            };
            string countText = activeIssues.Count == _issues.Count
                ? FormatIssueCount(_issues.Count)
                : Loc.Format("Status.FilteredCount", activeIssues.Count, _issues.Count);
            countPill.SetPill(countText, UiTheme.Ink2, UiTheme.Surface);
            titleFlow.Controls.Add(countPill);

            if (!string.IsNullOrWhiteSpace(_modelDisplayName))
            {
                var modelPill = new PillLabel
                {
                    Margin = new Padding(0, 4, 8, 0)
                };
                modelPill.SetPill(_modelDisplayName, UiTheme.BrandDark, UiTheme.BrandSoft);
                titleFlow.Controls.Add(modelPill);
            }

            var tabSwitchHost = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(2, 1, 0, 0),
                Padding = new Padding(3),
                WrapContents = false
            };
            tabSwitchHost.Paint += (s, e) =>
            {
                var rect = new Rectangle(0, 0, tabSwitchHost.Width - 1, tabSwitchHost.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 6))
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        e.Graphics.DrawPath(pen, path);
                    }
                }
            };
            var overviewTabBtn = CreateTogglePillButton(Loc.Get("Kpi.TabOverview"), !_showKpiTrendTab, useSoftActiveStyle: true);
            overviewTabBtn.Margin = new Padding(1);
            overviewTabBtn.Click += (s, e) =>
            {
                if (_showKpiTrendTab)
                {
                    _showKpiTrendTab = false;
                    RenderDashboard();
                }
            };
            var kpiTabBtn = CreateTogglePillButton(Loc.Get("Kpi.TabTrend"), _showKpiTrendTab, useSoftActiveStyle: true);
            kpiTabBtn.Margin = new Padding(1);
            kpiTabBtn.Click += (s, e) =>
            {
                if (!_showKpiTrendTab)
                {
                    _showKpiTrendTab = true;
                    RenderDashboard();
                }
            };
            tabSwitchHost.Controls.Add(overviewTabBtn);
            tabSwitchHost.Controls.Add(kpiTabBtn);
            titleFlow.Controls.Add(tabSwitchHost);

            leftStack.Controls.Add(titleFlow, 0, 0);
            leftStack.Controls.Add(new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(0, 2, 0, 0),
                Text = _sourceFilter == null && _drillKind == DrillFilterKind.None
                    ? Loc.Get("Dash.SubheadingAll")
                    : Loc.Format("Dash.SubheadingFiltered", activeIssues.Count, _issues.Count),
                UseMnemonic = false
            }, 0, 1);

            var rightControls = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0, 4, 0, 0),
                WrapContents = true
            };

            var sourceFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(4, 3, 4, 3),
                WrapContents = false
            };
            sourceFlow.Paint += (sender, args) =>
            {
                var rect = new Rectangle(0, 0, sourceFlow.Width - 1, sourceFlow.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 6))
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        args.Graphics.DrawPath(pen, path);
                    }
                }
            };

            AddSourcePillButton(sourceFlow, Loc.Get("Common.All"), null, _issues.Count);
            AddSourcePillButton(sourceFlow, Loc.Source(IssueSourceType.Clash), IssueSourceType.Clash, _issues.Count(i => i.SourceType == IssueSourceType.Clash));
            AddSourcePillButton(sourceFlow, Loc.Source(IssueSourceType.Viewpoint), IssueSourceType.Viewpoint, _issues.Count(i => i.SourceType == IssueSourceType.Viewpoint));
            AddSourcePillButton(sourceFlow, Loc.Source(IssueSourceType.Manual), IssueSourceType.Manual, _issues.Count(i => i.SourceType == IssueSourceType.Manual));
            AddSourcePillButton(sourceFlow, Loc.Source(IssueSourceType.Bcf), IssueSourceType.Bcf, _issues.Count(i => i.SourceType == IssueSourceType.Bcf));
            rightControls.Controls.Add(sourceFlow);

            if (_showKpiTrendTab)
            {
                var kpiFilterHost = new FlowLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    BackColor = UiTheme.Surface,
                    FlowDirection = FlowDirection.LeftToRight,
                    Margin = new Padding(0, 2, 8, 2),
                    Padding = new Padding(6, 3, 6, 3),
                    WrapContents = false
                };

                var rangeCombo = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    Font = UiTheme.SmallFont,
                    Width = 108,
                    Margin = new Padding(4, 0, 8, 0)
                };
                UiTheme.StyleInput(rangeCombo);
                rangeCombo.Items.Add(Loc.Get("Kpi.Range4W"));
                rangeCombo.Items.Add(Loc.Get("Kpi.Range8W"));
                rangeCombo.SelectedIndex = _kpiWeeks == 4 ? 0 : 1;
                rangeCombo.SelectedIndexChanged += (s, e) =>
                {
                    var nextWeeks = rangeCombo.SelectedIndex == 0 ? 4 : 8;
                    if (_kpiWeeks != nextWeeks)
                    {
                        _kpiWeeks = nextWeeks;
                        RenderDashboard();
                    }
                };

                var discCombo = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    Font = UiTheme.SmallFont,
                    Width = 115,
                    Margin = new Padding(4, 0, 0, 0)
                };
                UiTheme.StyleInput(discCombo);
                var availDiscs = IssueKpiAnalytics.Compute(GetSourceFilteredIssues(), _teamMembers, _kpiWeeks).AvailableDisciplines;
                discCombo.Items.Add(Loc.Get("Kpi.AllDisciplines"));
                foreach (var code in availDiscs)
                {
                    discCombo.Items.Add(code);
                }
                discCombo.SelectedIndex = string.IsNullOrWhiteSpace(_kpiDisciplineFilter)
                    ? 0
                    : Math.Max(0, discCombo.Items.IndexOf(_kpiDisciplineFilter));
                discCombo.SelectedIndexChanged += (s, e) =>
                {
                    var nextFilter = discCombo.SelectedIndex <= 0 ? null : Convert.ToString(discCombo.SelectedItem);
                    if (!string.Equals(_kpiDisciplineFilter, nextFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        _kpiDisciplineFilter = nextFilter;
                        RenderDashboard();
                    }
                };

                kpiFilterHost.Controls.Add(new Label
                {
                    AutoSize = true,
                    Font = UiTheme.SmallBoldFont,
                    ForeColor = UiTheme.Ink2,
                    Margin = new Padding(0, 4, 0, 0),
                    Text = Loc.Get("Kpi.RangeLabel"),
                    UseMnemonic = false
                });
                kpiFilterHost.Controls.Add(rangeCombo);
                kpiFilterHost.Controls.Add(new Label
                {
                    AutoSize = true,
                    Font = UiTheme.SmallBoldFont,
                    ForeColor = UiTheme.Ink2,
                    Margin = new Padding(0, 4, 0, 0),
                    Text = Loc.Get("Kpi.DisciplineLabel"),
                    UseMnemonic = false
                });
                kpiFilterHost.Controls.Add(discCombo);
                rightControls.Controls.Add(kpiFilterHost);
            }
            else if (_drillKind != DrillFilterKind.None)
            {
                var clearBtn = CreateTogglePillButton(
                    string.Format(CultureInfo.CurrentCulture, "{0}: {1}  ✕", GetDrillKindLabel(_drillKind), GetDrillDisplayValue(_drillKind, _drillValue)),
                    active: true,
                    useSoftActiveStyle: true);
                clearBtn.Margin = new Padding(0, 2, 8, 2);
                clearBtn.Click += (sender, args) =>
                {
                    _drillKind = DrillFilterKind.None;
                    _drillValue = null;
                    RenderDashboard();
                };
                rightControls.Controls.Add(clearBtn);
            }

            header.Controls.Add(leftStack, 0, 0);
            header.Controls.Add(rightControls, 1, 0);
            return header;
        }

        private void AddSourcePillButton(
            FlowLayoutPanel host,
            string label,
            IssueSourceType? sourceType,
            int count)
        {
            bool active = _sourceFilter == sourceType;
            var btn = CreateTogglePillButton(
                string.Format(CultureInfo.CurrentCulture, "{0} ({1})", label, count),
                active,
                useSoftActiveStyle: false);
            btn.Margin = new Padding(1);
            btn.Click += (sender, args) => SetSourceFilter(sourceType);
            host.Controls.Add(btn);
        }

        private static Button CreateTogglePillButton(
            string text,
            bool active,
            bool useSoftActiveStyle)
        {
            var btn = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Cursor = Cursors.Hand,
                FlatStyle = FlatStyle.Flat,
                Font = active ? UiTheme.SmallBoldFont : UiTheme.SmallFont,
                MinimumSize = new Size(0, 26),
                Padding = new Padding(8, 2, 8, 2),
                Text = text,
                UseVisualStyleBackColor = false
            };

            if (active && useSoftActiveStyle)
            {
                btn.BackColor = UiTheme.BrandSoft;
                btn.ForeColor = UiTheme.BrandDark;
                btn.FlatAppearance.BorderSize = 1;
                btn.FlatAppearance.BorderColor = UiTheme.Brand;
                btn.FlatAppearance.MouseOverBackColor = UiTheme.BrandSoft;
            }
            else if (active)
            {
                btn.BackColor = UiTheme.Brand;
                btn.ForeColor = Color.White;
                btn.FlatAppearance.BorderSize = 0;
                btn.FlatAppearance.MouseOverBackColor = UiTheme.BrandDark;
            }
            else
            {
                btn.BackColor = UiTheme.Surface;
                btn.ForeColor = UiTheme.Ink2;
                btn.FlatAppearance.BorderSize = 0;
                btn.FlatAppearance.MouseOverBackColor = UiTheme.SurfaceAlt;
            }

            return btn;
        }

        private Control CreateKpiSection()
        {
            var row = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 5,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 0, 0, 10),
                RowCount = 1
            };
            for (int i = 0; i < 5; i++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
            }

            IList<Issue> issues = GetFilteredIssues();
            int total = issues.Count;
            int openCount = issues.Count(i => i.Status == IssueStatus.Open);
            int inProgCount = issues.Count(IsInProgressGroup);
            int closedCount = issues.Count(i => i.Status == IssueStatus.Closed);
            int doneCount = closedCount;
            int resRate = total > 0 ? (int)Math.Round(100.0 * doneCount / total) : 0;
            int overdueCount = issues.Count(IsOverdue);
            int criticalActive = issues.Count(i => i.Priority == IssuePriority.Critical && i.Status != IssueStatus.Closed);
            int unassignedActive = issues.Count(i => string.IsNullOrWhiteSpace(i.Assignee) && i.Status != IssueStatus.Closed);

            int clashCount = issues.Count(i => i.SourceType == IssueSourceType.Clash);
            int vpCount = issues.Count(i => i.SourceType == IssueSourceType.Viewpoint);
            int manualCount = issues.Count(i => i.SourceType == IssueSourceType.Manual);
            int bcfCount = issues.Count(i => i.SourceType == IssueSourceType.Bcf);

            row.Controls.Add(CreateKpiCard(
                Loc.Get("Dash.KpiTotal"),
                total.ToString(CultureInfo.CurrentCulture),
                Loc.Format("Dash.KpiTotalSub", clashCount, vpCount, manualCount, bcfCount),
                UiTheme.Brand,
                isLast: false,
                progressPercent: null,
                onClick: _drillKind == DrillFilterKind.None
                    ? (Action)null
                    : () =>
                    {
                        _drillKind = DrillFilterKind.None;
                        _drillValue = null;
                        RenderDashboard();
                    }), 0, 0);

            row.Controls.Add(CreateKpiCard(
                Loc.Get("Dash.KpiOpen"),
                openCount.ToString(CultureInfo.CurrentCulture),
                Loc.Format("Dash.KpiOpenSub", FormatPercent(openCount, total)),
                UiTheme.Info,
                isLast: false,
                progressPercent: null,
                onClick: () => ToggleDrillFilter(DrillFilterKind.Status, IssueStatus.Open.ToString())), 1, 0);

            row.Controls.Add(CreateKpiCard(
                Loc.Get("Dash.KpiInProgress"),
                inProgCount.ToString(CultureInfo.CurrentCulture),
                Loc.Format("Dash.KpiInProgressSub", FormatPercent(inProgCount, total)),
                UiTheme.Warn,
                isLast: false,
                progressPercent: null,
                onClick: () => ToggleDrillFilter(DrillFilterKind.Status, "InProgressGroup")), 2, 0);

            row.Controls.Add(CreateKpiCard(
                Loc.Get("Dash.KpiResolution"),
                string.Format(CultureInfo.CurrentCulture, "{0}%", resRate),
                Loc.TextFormat("{0} closed / {1} total", "ปิดแล้ว {0} / ทั้งหมด {1}", closedCount, total),
                UiTheme.Success,
                isLast: false,
                progressPercent: resRate,
                onClick: () => ToggleDrillFilter(DrillFilterKind.Status, IssueStatus.Closed.ToString())), 3, 0);

            row.Controls.Add(CreateKpiCard(
                Loc.Get("Dash.KpiOverdueUrgent"),
                overdueCount.ToString(CultureInfo.CurrentCulture),
                Loc.Format("Dash.KpiOverdueUrgentSub", criticalActive, unassignedActive),
                overdueCount > 0 ? UiTheme.Danger : UiTheme.Success,
                isLast: true,
                progressPercent: null,
                onClick: () =>
                {
                    _showLevelHotspots = false;
                    RenderDashboard();
                }), 4, 0);

            return row;
        }

        private static Control CreateKpiCard(
            string caption,
            string valueText,
            string detailText,
            Color accentColor,
            bool isLast,
            int? progressPercent,
            Action onClick)
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, isLast ? 0 : 10, 0),
                Padding = new Padding(14, 10, 12, 8),
                TopAccentColor = accentColor,
                Cursor = onClick != null ? Cursors.Hand : Cursors.Default
            };

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = progressPercent.HasValue ? 4 : 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 16f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
            if (progressPercent.HasValue)
            {
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 10f));
            }

            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label captionLabel = UiTheme.CreateFieldCaption(caption);
            captionLabel.UseMnemonic = false;
            var valueLabel = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.MetricFont,
                ForeColor = accentColor,
                Text = valueText,
                TextAlign = ContentAlignment.MiddleLeft
            };
            var detailLabel = new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = detailText,
                TextAlign = ContentAlignment.MiddleLeft
            };

            layout.Controls.Add(captionLabel, 0, 0);
            layout.Controls.Add(valueLabel, 0, 1);

            if (progressPercent.HasValue)
            {
                var strip = new DashboardProgressStrip
                {
                    Dock = DockStyle.Fill,
                    FillColor = accentColor,
                    Margin = new Padding(0, 2, 0, 0),
                    Percent = progressPercent.Value
                };
                layout.Controls.Add(strip, 0, 2);
                layout.Controls.Add(detailLabel, 0, 3);
            }
            else
            {
                layout.Controls.Add(detailLabel, 0, 2);
            }

            if (onClick != null)
            {
                AttachClickRecursive(layout, onClick);
                card.Click += (sender, args) => onClick();
            }

            card.Controls.Add(layout);
            return card;
        }

        private Control CreateMiddleAnalyticsSection()
        {
            var row = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 3,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 0, 0, 10),
                RowCount = 1
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));

            row.Controls.Add(CreateStatusResolutionCard(), 0, 0);
            row.Controls.Add(CreatePriorityCoverageCard(), 1, 0);
            row.Controls.Add(CreateRootCauseCard(), 2, 0);
            return row;
        }

        private Control CreateStatusResolutionCard()
        {
            IList<Issue> scope = GetFilteredIssues(DrillFilterKind.Status);
            IList<DashboardSlice> slices = BuildStatusSlices(scope);
            int total = scope.Count;
            int done = scope.Count(i => i.Status == IssueStatus.Closed);
            int resRate = FormatPercent(done, total);

            var badge = new PillLabel { Margin = new Padding(0) };
            badge.SetPill(
                Loc.Format("Dash.ResolvedBadge", resRate),
                resRate >= 50 ? UiTheme.Success : UiTheme.Ink2,
                resRate >= 50 ? UiTheme.SuccessSoft : UiTheme.NeutralSoft);

            var cardLayout = CreateAnalyticsCardShell(Loc.Get("Dash.StatusCardTitle"), badge, isLastColumn: false, out Control card);

            var split = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110f));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            string activeStatusKey = _drillKind == DrillFilterKind.Status ? _drillValue : null;
            var donut = new DashboardDonutChart(slices, activeStatusKey);
            donut.SliceClicked += slice => ToggleDrillFilter(DrillFilterKind.Status, slice.Key);
            split.Controls.Add(donut, 0, 0);

            TableLayoutPanel rowsStack = CreateVerticalRowStack();
            int maxStatus = Math.Max(1, slices.Max(s => s.Count));
            foreach (DashboardSlice slice in slices)
            {
                bool selected = _drillKind == DrillFilterKind.Status
                    && string.Equals(_drillValue, slice.Key, StringComparison.OrdinalIgnoreCase);
                var barRow = new DashboardBarRowControl(
                    slice.Label,
                    slice.Count,
                    total,
                    maxStatus,
                    slice.Color,
                    isSelected: selected,
                    showDot: true,
                    dotColor: slice.Color);
                barRow.Margin = new Padding(0, 0, 0, 2);
                barRow.Click += (sender, args) => ToggleDrillFilter(DrillFilterKind.Status, slice.Key);
                AddRowToStack(rowsStack, barRow);
            }

            var scrollWrap = CreateScrollWrap(rowsStack);
            split.Controls.Add(scrollWrap, 1, 0);

            IList<Issue> activeIssues = GetFilteredIssues();
            var footer = new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(0, 4, 0, 0),
                Text = Loc.Format(
                    "Dash.SourceMixFooter",
                    activeIssues.Count(i => i.SourceType == IssueSourceType.Clash),
                    activeIssues.Count(i => i.SourceType == IssueSourceType.Viewpoint),
                    activeIssues.Count(i => i.SourceType == IssueSourceType.Manual),
                    activeIssues.Count(i => i.SourceType == IssueSourceType.Bcf)),
                TextAlign = ContentAlignment.BottomLeft
            };

            cardLayout.RowCount = 3;
            cardLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            cardLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
            cardLayout.Controls.Add(split, 0, 1);
            cardLayout.Controls.Add(footer, 0, 2);

            return card;
        }

        private Control CreatePriorityCoverageCard()
        {
            IList<Issue> scope = GetFilteredIssues(DrillFilterKind.Priority);
            IList<DashboardSlice> slices = BuildPrioritySlices(scope);
            int total = scope.Count;
            int maxPriority = Math.Max(1, slices.Max(s => s.Count));

            var hint = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = Loc.Get("Dash.ClickBarHint"),
                UseMnemonic = false
            };

            var cardLayout = CreateAnalyticsCardShell(Loc.Get("Dash.PriorityCardTitle"), hint, isLastColumn: false, out Control card);

            TableLayoutPanel rowsStack = CreateVerticalRowStack();
            foreach (DashboardSlice slice in slices)
            {
                bool selected = _drillKind == DrillFilterKind.Priority
                    && string.Equals(_drillValue, slice.Key, StringComparison.OrdinalIgnoreCase);
                var barRow = new DashboardBarRowControl(
                    slice.Label,
                    slice.Count,
                    total,
                    maxPriority,
                    slice.Color,
                    isSelected: selected,
                    showDot: true,
                    dotColor: slice.Color);
                barRow.Margin = new Padding(0, 0, 0, 2);
                barRow.Click += (sender, args) => ToggleDrillFilter(DrillFilterKind.Priority, slice.Key);
                AddRowToStack(rowsStack, barRow);
            }

            IList<Issue> activeIssues = GetFilteredIssues();
            int activeTotal = activeIssues.Count;
            int pinCount = activeIssues.Count(i => i.HasPinPosition);
            int vpCount = activeIssues.Count(i => !string.IsNullOrWhiteSpace(i.ViewpointReference));

            var coverageRow = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 3, 0, 0),
                RowCount = 1
            };
            coverageRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            coverageRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            coverageRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            coverageRow.Controls.Add(CreateCoverageTile(
                Loc.Get("Dash.TilePushpins"),
                pinCount,
                activeTotal,
                isRightTile: false), 0, 0);
            coverageRow.Controls.Add(CreateCoverageTile(
                Loc.Get("Dash.TileViewpoints"),
                vpCount,
                activeTotal,
                isRightTile: true), 1, 0);

            cardLayout.RowCount = 3;
            cardLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            cardLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
            cardLayout.Controls.Add(CreateScrollWrap(rowsStack), 0, 1);
            cardLayout.Controls.Add(coverageRow, 0, 2);

            return card;
        }

        private static Control CreateCoverageTile(
            string label,
            int count,
            int total,
            bool isRightTile)
        {
            var tile = new BufferedPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Margin = new Padding(isRightTile ? 4 : 0, 0, isRightTile ? 0 : 4, 0),
                Padding = new Padding(8, 3, 8, 3)
            };
            tile.Paint += (sender, args) =>
            {
                var rect = new Rectangle(0, 0, tile.ClientSize.Width - 1, tile.ClientSize.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 6))
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        args.Graphics.DrawPath(pen, path);
                    }
                }
            };

            var stack = new TableLayoutPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 15f));
            stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            stack.Controls.Add(new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = label
            }, 0, 0);
            stack.Controls.Add(new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                Text = string.Format(
                    CultureInfo.CurrentCulture,
                    "{0}/{1} ({2}%)",
                    count,
                    total,
                    FormatPercent(count, total))
            }, 0, 1);

            tile.Controls.Add(stack);
            return tile;
        }

        private Control CreateRootCauseCard()
        {
            IList<Issue> scope = GetFilteredIssues(DrillFilterKind.RootCause);
            IList<DashboardSlice> slices = BuildGroupedSlices(scope, i => i.RootCause, "Unspecified");
            int total = scope.Count;
            int taggedCount = scope.Count(i => !string.IsNullOrWhiteSpace(i.RootCause));

            var taggedLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = Loc.Format("Dash.TaggedBadge", taggedCount, total)
            };

            var cardLayout = CreateAnalyticsCardShell(Loc.Get("Dash.RootCauseCardTitle"), taggedLabel, isLastColumn: true, out Control card);

            TableLayoutPanel rowsStack = CreateVerticalRowStack();
            if (slices.Count == 0)
            {
                rowsStack.Controls.Add(CreateEmptyHintLabel(Loc.Get("Dash.NoRootCauses")));
            }
            else
            {
                int maxCount = Math.Max(1, slices.Max(s => s.Count));
                foreach (DashboardSlice slice in slices)
                {
                    bool selected = _drillKind == DrillFilterKind.RootCause
                        && string.Equals(_drillValue, slice.Key, StringComparison.OrdinalIgnoreCase);
                    Color barColor = string.Equals(slice.Key, "Unspecified", StringComparison.OrdinalIgnoreCase)
                        ? Color.FromArgb(0x94, 0xA3, 0xB8)
                        : slice.Color;
                    string displayLabel = string.Equals(slice.Key, "Other", StringComparison.OrdinalIgnoreCase)
                        ? Loc.Get("Common.Other")
                        : Loc.RootCausePresetLabel(slice.Label);
                    var barRow = new DashboardBarRowControl(
                        displayLabel,
                        slice.Count,
                        total,
                        maxCount,
                        barColor,
                        isSelected: selected);
                    _toolTip.SetToolTip(
                        barRow,
                        string.Format(
                            CultureInfo.CurrentCulture,
                            "{0}: {1} ({2}%)",
                            displayLabel,
                            FormatIssueCount(slice.Count),
                            FormatPercent(slice.Count, total)));
                    barRow.Click += (sender, args) => ToggleDrillFilter(DrillFilterKind.RootCause, slice.Key);
                    AddRowToStack(rowsStack, barRow);
                }
            }

            cardLayout.RowCount = 2;
            cardLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            cardLayout.Controls.Add(CreateScrollWrap(rowsStack), 0, 1);

            return card;
        }

        private Control CreateBottomInsightsSection()
        {
            var row = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            row.Controls.Add(CreateAssigneeWorkloadCard(), 0, 0);
            row.Controls.Add(CreateActionAndHotspotsCard(), 1, 0);
            return row;
        }

        private string ResolveAssigneeGroupKey(string rawAssignee)
        {
            if (string.IsNullOrWhiteSpace(rawAssignee))
            {
                return "Unassigned";
            }

            var resolved = TeamDirectoryService.ResolveCanonicalMemberName(_teamMembers, rawAssignee, out _);
            return NormalizeLabel(resolved, "Unassigned");
        }

        private string FormatAssigneeDisplayLabel(string rawAssignee)
        {
            var canonical = TeamDirectoryService.ResolveCanonicalMemberName(
                _teamMembers,
                rawAssignee,
                out var member);
            if (string.IsNullOrWhiteSpace(canonical))
            {
                return Loc.Get("Common.Unassigned");
            }

            return TeamDirectoryService.FormatMemberCompactBadge(member, canonical);
        }

        private Control CreateAssigneeWorkloadCard()
        {
            IList<Issue> scope = GetFilteredIssues(DrillFilterKind.Assignee);

            var legendFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };
            AddMiniColorLegend(legendFlow, Loc.Get("Dash.LegendOpen"), UiTheme.Info);
            AddMiniColorLegend(legendFlow, Loc.Get("Dash.LegendInProg"), UiTheme.Warn);
            AddMiniColorLegend(legendFlow, Loc.Get("Dash.LegendDone"), UiTheme.Success);

            var cardLayout = CreateAnalyticsCardShell(Loc.Get("Dash.AssigneeCardTitle"), legendFlow, isLastColumn: false, out Control card);

            var grouped = RankAssigneeGroups(scope)
                .Select(g => new
                {
                    Name = g.Key,
                    Open = g.Count(i => i.Status == IssueStatus.Open),
                    InProgress = g.Count(IsInProgressGroup),
                    Done = g.Count(i => i.Status == IssueStatus.Closed),
                    Total = g.Count()
                })
                .ToList();

            TableLayoutPanel rowsStack = CreateVerticalRowStack();
            if (grouped.Count == 0)
            {
                rowsStack.Controls.Add(CreateEmptyHintLabel(Loc.Get("Dash.NoAssignees")));
            }
            else
            {
                var visible = grouped.Take(6).ToList();
                if (grouped.Count > 6)
                {
                    visible.Add(new
                    {
                        Name = "Other",
                        Open = grouped.Skip(6).Sum(g => g.Open),
                        InProgress = grouped.Skip(6).Sum(g => g.InProgress),
                        Done = grouped.Skip(6).Sum(g => g.Done),
                        Total = grouped.Skip(6).Sum(g => g.Total)
                    });
                }

                int maxTotal = Math.Max(1, visible.Max(g => g.Total));
                foreach (var entry in visible)
                {
                    bool selected = _drillKind == DrillFilterKind.Assignee
                        && string.Equals(_drillValue, entry.Name, StringComparison.OrdinalIgnoreCase);
                    bool needsOwner = string.Equals(entry.Name, "Unassigned", StringComparison.OrdinalIgnoreCase)
                        && (entry.Open + entry.InProgress) > 0;
                    string displayName = string.Equals(entry.Name, "Unassigned", StringComparison.OrdinalIgnoreCase)
                        ? Loc.Get("Common.Unassigned")
                        : (string.Equals(entry.Name, "Other", StringComparison.OrdinalIgnoreCase)
                            ? Loc.Get("Common.Other")
                            : TeamDirectoryService.FormatMemberCompactBadge(
                                TeamDirectoryService.FindMemberByToken(_teamMembers, entry.Name),
                                entry.Name));

                    var segments = new[]
                    {
                        new StackedSegment(Loc.Get("Dash.LegendOpen"), entry.Open, UiTheme.Info),
                        new StackedSegment(Loc.Get("Dash.LegendInProg"), entry.InProgress, UiTheme.Warn),
                        new StackedSegment(Loc.Get("Dash.LegendDone"), entry.Done, UiTheme.Success)
                    };

                    string summary = Loc.Format(
                        "Dash.AssigneeSummary",
                        entry.Total,
                        entry.Open,
                        entry.InProgress,
                        entry.Done);

                    var stackedRow = new DashboardStackedRowControl(
                        displayName,
                        summary,
                        segments,
                        maxTotal,
                        isSelected: selected,
                        badgeText: needsOwner ? Loc.Get("Dash.NeedsOwner") : null);
                    stackedRow.Click += (sender, args) => ToggleDrillFilter(DrillFilterKind.Assignee, entry.Name);
                    AddRowToStack(rowsStack, stackedRow);
                }
            }

            cardLayout.RowCount = 2;
            cardLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            cardLayout.Controls.Add(CreateScrollWrap(rowsStack), 0, 1);

            return card;
        }

        private Control CreateActionAndHotspotsCard()
        {
            var tabFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(4, 3, 4, 3),
                WrapContents = false
            };
            tabFlow.Paint += (sender, args) =>
            {
                var rect = new Rectangle(0, 0, tabFlow.Width - 1, tabFlow.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 6))
                    using (var pen = new Pen(UiTheme.Line))
                    {
                        args.Graphics.DrawPath(pen, path);
                    }
                }
            };

            Button attentionBtn = CreateTogglePillButton(Loc.Get("Dash.TabAttentionQueue"), !_showLevelHotspots, useSoftActiveStyle: false);
            attentionBtn.MinimumSize = new Size(0, 22);
            attentionBtn.Margin = new Padding(1);
            attentionBtn.Padding = new Padding(7, 1, 7, 1);
            attentionBtn.Click += (sender, args) =>
            {
                if (_showLevelHotspots)
                {
                    _showLevelHotspots = false;
                    RenderDashboard();
                }
            };

            Button levelsBtn = CreateTogglePillButton(Loc.Get("Dash.TabLevelHotspots"), _showLevelHotspots, useSoftActiveStyle: false);
            levelsBtn.MinimumSize = new Size(0, 22);
            levelsBtn.Margin = new Padding(1);
            levelsBtn.Padding = new Padding(7, 1, 7, 1);
            levelsBtn.Click += (sender, args) =>
            {
                if (!_showLevelHotspots)
                {
                    _showLevelHotspots = true;
                    RenderDashboard();
                }
            };

            tabFlow.Controls.Add(attentionBtn);
            tabFlow.Controls.Add(levelsBtn);

            var cardLayout = CreateAnalyticsCardShell(
                _showLevelHotspots ? Loc.Get("Dash.TabLevelHotspots") : Loc.Get("Dash.TabAttentionQueue"),
                tabFlow,
                isLastColumn: true,
                out Control card);

            TableLayoutPanel rowsStack = CreateVerticalRowStack();
            if (_showLevelHotspots)
            {
                PopulateLevelHotspotsRows(rowsStack);
            }
            else
            {
                PopulateAttentionQueueRows(rowsStack);
            }

            cardLayout.RowCount = 2;
            cardLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            cardLayout.Controls.Add(CreateScrollWrap(rowsStack), 0, 1);

            return card;
        }

        private void PopulateAttentionQueueRows(TableLayoutPanel rowsStack)
        {
            IList<Issue> activeIssues = GetFilteredIssues();
            List<Issue> urgent = activeIssues
                .Where(i => i.Status != IssueStatus.Closed)
                .OrderByDescending(i => IsOverdue(i))
                .ThenByDescending(i => GetOverdueDays(i))
                .ThenBy(i => GetPriorityRank(i.Priority))
                .ThenBy(i => i.DueDate ?? DateTime.MaxValue)
                .ThenByDescending(i => i.CreatedAtUtc)
                .Take(8)
                .ToList();

            if (urgent.Count == 0)
            {
                rowsStack.Controls.Add(CreateEmptyHintLabel(Loc.Get("Dash.NoUrgentItems")));
                return;
            }

            foreach (Issue issue in urgent)
            {
                int overdueDays = GetOverdueDays(issue);
                string badgeText;
                Color badgeFore;
                Color badgeBack;
                if (overdueDays > 0)
                {
                    badgeText = Loc.Format("Dash.BadgeOverdueDays", overdueDays);
                    badgeFore = UiTheme.Danger;
                    badgeBack = UiTheme.DangerSoft;
                }
                else if (issue.DueDate.HasValue && (issue.DueDate.Value.Date - DateTime.Today).TotalDays <= 3)
                {
                    int daysLeft = Math.Max(0, (int)(issue.DueDate.Value.Date - DateTime.Today).TotalDays);
                    badgeText = daysLeft == 0
                        ? Loc.Get("Dash.BadgeDueToday")
                        : Loc.Format("Dash.BadgeDueSoon", daysLeft);
                    badgeFore = UiTheme.Warn;
                    badgeBack = UiTheme.WarnSoft;
                }
                else
                {
                    badgeText = Loc.Priority(issue.Priority);
                    badgeFore = UiTheme.GetPriorityForeColor(issue.Priority);
                    badgeBack = UiTheme.GetPriorityBackColor(issue.Priority);
                }

                string levelText = string.IsNullOrWhiteSpace(issue.Level) ? Loc.Get("Dash.NoLevelLabel") : issue.Level;
                string locText = string.IsNullOrWhiteSpace(issue.Location) ? string.Empty : " · " + issue.Location;
                string ownerText = FormatAssigneeDisplayLabel(issue.Assignee);
                string subtitle = string.Format(
                    CultureInfo.CurrentCulture,
                    "{0}{1} · {2} · {3}",
                    levelText,
                    locText,
                    ownerText,
                    IssueStatusDisplay.GetDisplayName(issue.Status));

                var qRow = new DashboardQueueRowControl(
                    issue.DisplayId,
                    issue.Title,
                    subtitle,
                    badgeText,
                    badgeFore,
                    badgeBack);
                _toolTip.SetToolTip(qRow, Loc.Text("Click to inspect issue details", "คลิกเพื่อดูรายละเอียดประเด็น"));
                qRow.Click += (sender, args) => ShowIssueDetailsPreview(issue);
                AddRowToStack(rowsStack, qRow);
            }
        }

        private void PopulateLevelHotspotsRows(TableLayoutPanel rowsStack)
        {
            IList<Issue> scope = GetFilteredIssues(DrillFilterKind.Level);
            var levels = scope
                .GroupBy(i => NormalizeLabel(i.Level, "Unspecified"), StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    Name = g.Key,
                    Active = g.Count(i =>
                        i.Status == IssueStatus.Open
                        || i.Status == IssueStatus.InProgress
                        || i.Status == IssueStatus.Pending
                        || i.Status == IssueStatus.InReview),
                    Done = g.Count(i => i.Status == IssueStatus.Closed),
                    Total = g.Count()
                })
                .OrderByDescending(g => g.Active)
                .ThenByDescending(g => g.Total)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToList();

            if (levels.Count == 0)
            {
                rowsStack.Controls.Add(CreateEmptyHintLabel(Loc.Get("Dash.NoLevels")));
                return;
            }

            int maxTotal = Math.Max(1, levels.Max(l => l.Total));
            foreach (var lvl in levels)
            {
                bool selected = _drillKind == DrillFilterKind.Level
                    && string.Equals(_drillValue, lvl.Name, StringComparison.OrdinalIgnoreCase);
                var segments = new[]
                {
                    new StackedSegment("Active", lvl.Active, UiTheme.Warn),
                    new StackedSegment("Done", lvl.Done, UiTheme.Success)
                };
                string displayLevel = string.Equals(lvl.Name, "Unspecified", StringComparison.OrdinalIgnoreCase)
                    ? Loc.Get("Common.Unspecified")
                    : lvl.Name;
                string summary = Loc.Format("Dash.LevelSummary", lvl.Active, lvl.Total);

                var row = new DashboardStackedRowControl(
                    displayLevel,
                    summary,
                    segments,
                    maxTotal,
                    isSelected: selected);
                row.Click += (sender, args) => ToggleDrillFilter(DrillFilterKind.Level, lvl.Name);
                AddRowToStack(rowsStack, row);
            }
        }

        private void ShowIssueDetailsPreview(Issue issue)
        {
            if (issue == null)
            {
                return;
            }

            string dueText = issue.DueDate.HasValue
                ? Loc.FormatShortDate(issue.DueDate.Value)
                : Loc.Get("Common.NotSet");
            string details = string.Format(
                CultureInfo.CurrentCulture,
                "{0} — {1}{2}{2}"
                + "{3}: {4}   |   {5}: {6}{2}"
                + "{7}: {8}   |   {9}: {10}{2}"
                + "{11} / {12}: {13} / {14}{2}"
                + "{15}: {16}{2}"
                + "{17}: {18}{2}"
                + "{19}: {20}   |   {21}: {22}{2}{2}"
                + "{23}:{2}{24}",
                issue.DisplayId,
                issue.Title,
                Environment.NewLine,
                Loc.Get("Detail.Status"),
                IssueStatusDisplay.GetDisplayName(issue.Status),
                Loc.Get("Detail.Priority"),
                Loc.Priority(issue.Priority),
                Loc.Get("Detail.Source"),
                Loc.Source(issue.SourceType),
                Loc.Get("Detail.Assignee"),
                FormatAssigneeDisplayLabel(issue.Assignee),
                Loc.Get("Detail.Level"),
                Loc.Get("Detail.Location"),
                string.IsNullOrWhiteSpace(issue.Level) ? Loc.Get("Common.NotSet") : issue.Level,
                string.IsNullOrWhiteSpace(issue.Location) ? Loc.Get("Common.NotSet") : issue.Location,
                Loc.Get("Detail.RootCause"),
                string.IsNullOrWhiteSpace(issue.RootCause) ? Loc.Get("Common.Unspecified") : Loc.RootCausePresetLabel(issue.RootCause),
                Loc.Get("Detail.DueDate"),
                dueText,
                Loc.Get("Dash.TilePushpins"),
                issue.HasPinPosition ? Loc.Text("Pinned", "ปักหมุดแล้ว") : Loc.Get("Common.None"),
                Loc.Get("Dash.TileViewpoints"),
                string.IsNullOrWhiteSpace(issue.ViewpointReference) ? Loc.Get("Common.None") : Loc.Text("Linked", "เชื่อมโยงแล้ว"),
                Loc.Get("Detail.Description"),
                string.IsNullOrWhiteSpace(issue.Description) ? Loc.Get("Detail.NoDescription") : issue.Description);

            MessageBox.Show(
                this,
                details,
                Loc.TextFormat(
                    "Issue Details - {0}",
                    "รายละเอียดประเด็น - {0}",
                    issue.DisplayId),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private static TableLayoutPanel CreateAnalyticsCardShell(
            string title,
            Control headerRight,
            bool isLastColumn,
            out Control cardControl)
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, isLastColumn ? 0 : 10, 0),
                Padding = new Padding(12, 10, 12, 10)
            };

            var cardLayout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            cardLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            cardLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));

            var headerBar = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 2),
                RowCount = 1
            };
            headerBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            headerBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            headerBar.Controls.Add(new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = title,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            }, 0, 0);

            if (headerRight != null)
            {
                headerRight.Anchor = AnchorStyles.Right;
                headerBar.Controls.Add(headerRight, 1, 0);
            }

            cardLayout.Controls.Add(headerBar, 0, 0);
            card.Controls.Add(cardLayout);
            cardControl = card;
            return cardLayout;
        }

        private static TableLayoutPanel CreateVerticalRowStack()
        {
            var stack = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Top,
                Margin = new Padding(0),
                Padding = new Padding(0),
                RowCount = 0
            };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            return stack;
        }

        private static void AddRowToStack(TableLayoutPanel stack, Control rowControl)
        {
            int index = stack.RowCount;
            stack.RowCount = index + 1;
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, rowControl.Height + rowControl.Margin.Vertical));
            rowControl.Dock = DockStyle.Fill;
            stack.Controls.Add(rowControl, 0, index);
        }

        private static Control CreateScrollWrap(Control stack)
        {
            var panel = new BufferedPanel
            {
                AutoScroll = true,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Margin = new Padding(0)
            };
            panel.Controls.Add(stack);
            return panel;
        }

        private static Control CreateEmptyHintLabel(string text)
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Top,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Height = 48,
                Text = text,
                TextAlign = ContentAlignment.MiddleCenter
            };
        }

        private static void AddMiniColorLegend(FlowLayoutPanel host, string text, Color color)
        {
            var swatch = new Panel
            {
                BackColor = color,
                Height = 9,
                Margin = new Padding(6, 5, 3, 0),
                Width = 9
            };
            var lbl = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 1, 2, 0),
                Text = text
            };
            host.Controls.Add(swatch);
            host.Controls.Add(lbl);
        }

        private static void AttachClickRecursive(Control root, Action onClick)
        {
            foreach (Control child in root.Controls)
            {
                child.Cursor = Cursors.Hand;
                child.Click += (sender, args) => onClick();
                if (child.HasChildren)
                {
                    AttachClickRecursive(child, onClick);
                }
            }
        }

        private static IList<DashboardSlice> BuildStatusSlices(IList<Issue> issues)
        {
            return new List<DashboardSlice>
            {
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.Open),
                    issues.Count(issue => issue.Status == IssueStatus.Open),
                    UiTheme.Info,
                    IssueStatus.Open.ToString()),
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.InProgress),
                    issues.Count(issue => issue.Status == IssueStatus.InProgress),
                    UiTheme.Warn,
                    IssueStatus.InProgress.ToString()),
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.Pending),
                    issues.Count(issue => issue.Status == IssueStatus.Pending),
                    UiTheme.Success,
                    IssueStatus.Pending.ToString()),
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.InReview),
                    issues.Count(issue => issue.Status == IssueStatus.InReview),
                    UiTheme.Gold,
                    IssueStatus.InReview.ToString()),
                new DashboardSlice(
                    IssueStatusDisplay.GetDisplayName(IssueStatus.Closed),
                    issues.Count(issue => issue.Status == IssueStatus.Closed),
                    Color.FromArgb(0x94, 0xA3, 0xB8),
                    IssueStatus.Closed.ToString())
            };
        }

        private static IList<DashboardSlice> BuildPrioritySlices(IList<Issue> issues)
        {
            return new List<DashboardSlice>
            {
                new DashboardSlice(
                    Loc.Priority(IssuePriority.Critical),
                    issues.Count(issue => issue.Priority == IssuePriority.Critical),
                    UiTheme.Danger,
                    IssuePriority.Critical.ToString()),
                new DashboardSlice(
                    Loc.Priority(IssuePriority.High),
                    issues.Count(issue => issue.Priority == IssuePriority.High),
                    UiTheme.Warn,
                    IssuePriority.High.ToString()),
                new DashboardSlice(
                    Loc.Priority(IssuePriority.Normal),
                    issues.Count(issue => issue.Priority == IssuePriority.Normal),
                    UiTheme.Brand,
                    IssuePriority.Normal.ToString()),
                new DashboardSlice(
                    Loc.Priority(IssuePriority.Low),
                    issues.Count(issue => issue.Priority == IssuePriority.Low),
                    Color.FromArgb(0x94, 0xA3, 0xB8),
                    IssuePriority.Low.ToString())
            };
        }

        private IList<DashboardSlice> BuildRootCauseSlices()
        {
            return BuildGroupedSlices(_issues, issue => issue.RootCause, "Unspecified");
        }

        private static IList<DashboardSlice> BuildGroupedSlices(
            IList<Issue> issues,
            Func<Issue, string> keySelector,
            string fallbackLabel)
        {
            var groups = issues
                .GroupBy(
                    issue => NormalizeLabel(keySelector(issue), fallbackLabel),
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Name = group.Key,
                    Count = group.Count()
                })
                .OrderByDescending(group => group.Count)
                .ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var slices = new List<DashboardSlice>();
            for (int index = 0; index < groups.Count && index < 5; index++)
            {
                slices.Add(new DashboardSlice(
                    groups[index].Name,
                    groups[index].Count,
                    SeriesColors[index % SeriesColors.Length]));
            }

            if (groups.Count > 5)
            {
                slices.Add(new DashboardSlice(
                    "Other",
                    groups.Skip(5).Sum(group => group.Count),
                    SeriesColors[SeriesColors.Length - 1]));
            }

            return slices;
        }

        private static string NormalizeLabel(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static string FormatIssueCount(int count)
        {
            return count == 1
                ? Loc.Get("Status.IssueCountOne")
                : Loc.Format("Status.IssueCountMany", count);
        }

        private static string GetDrillKindLabel(DrillFilterKind kind)
        {
            switch (kind)
            {
                case DrillFilterKind.Status:
                    return Loc.Get("Detail.Status");
                case DrillFilterKind.Priority:
                    return Loc.Get("Detail.Priority");
                case DrillFilterKind.RootCause:
                    return Loc.Get("Detail.RootCause");
                case DrillFilterKind.Assignee:
                    return Loc.Get("Detail.Assignee");
                case DrillFilterKind.Level:
                    return Loc.Get("Detail.Level");
                default:
                    return kind.ToString();
            }
        }

        private static string GetDrillDisplayValue(DrillFilterKind kind, string rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return string.Empty;
            }

            if (kind == DrillFilterKind.Status && Enum.TryParse(rawValue, true, out IssueStatus st))
            {
                return IssueStatusDisplay.GetDisplayName(st);
            }

            if (kind == DrillFilterKind.Status && rawValue == "InProgressGroup")
                return Loc.Get("Dash.KpiInProgress");

            if (kind == DrillFilterKind.Priority && Enum.TryParse(rawValue, true, out IssuePriority pr))
            {
                return Loc.Priority(pr);
            }

            if (kind == DrillFilterKind.RootCause)
            {
                return string.Equals(rawValue, "Other", StringComparison.OrdinalIgnoreCase)
                    ? Loc.Get("Common.Other")
                    : Loc.RootCausePresetLabel(rawValue);
            }

            if (kind == DrillFilterKind.Assignee)
            {
                if (string.Equals(rawValue, "Unassigned", StringComparison.OrdinalIgnoreCase))
                {
                    return Loc.Get("Common.Unassigned");
                }

                if (string.Equals(rawValue, "Other", StringComparison.OrdinalIgnoreCase))
                {
                    return Loc.Get("Common.Other");
                }
            }

            if (kind == DrillFilterKind.Level && string.Equals(rawValue, "Unspecified", StringComparison.OrdinalIgnoreCase))
            {
                return Loc.Get("Common.Unspecified");
            }

            return rawValue;
        }

        private static int FormatPercent(int part, int total)
        {
            return total > 0 ? (int)Math.Round(100.0 * part / total) : 0;
        }

        private static bool IsOverdue(Issue issue)
        {
            return issue.DueDate.HasValue
                && issue.DueDate.Value.Date < DateTime.Today
                && issue.Status != IssueStatus.Closed;
        }

        private static int GetOverdueDays(Issue issue)
        {
            if (!IsOverdue(issue))
            {
                return 0;
            }

            return Math.Max(1, (int)(DateTime.Today - issue.DueDate.Value.Date).TotalDays);
        }

        private static int GetPriorityRank(IssuePriority priority)
        {
            switch (priority)
            {
                case IssuePriority.Critical: return 0;
                case IssuePriority.High: return 1;
                case IssuePriority.Normal: return 2;
                default: return 3;
            }
        }

        private Control CreateKpiTrendCardsSection(IssueKpiReport report)
        {
            var row = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 4,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 0, 0, 10),
                RowCount = 1
            };
            for (int i = 0; i < 4; i++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            }

            row.Controls.Add(CreateKpiCard(
                Loc.Format("Kpi.OpenedCard", report.Weeks),
                report.OpenedInPeriod.ToString(CultureInfo.CurrentCulture),
                Loc.Get("Kpi.LegendOpened"),
                UiTheme.Danger,
                isLast: false,
                progressPercent: null,
                onClick: null), 0, 0);

            row.Controls.Add(CreateKpiCard(
                Loc.Format("Kpi.ClosedCard", report.Weeks),
                report.ClosedInPeriod.ToString(CultureInfo.CurrentCulture),
                Loc.Format("Kpi.ClosureBadge", report.ClosureRatePercent),
                UiTheme.Success,
                isLast: false,
                progressPercent: Math.Min(100, report.ClosureRatePercent),
                onClick: null), 1, 0);

            row.Controls.Add(CreateKpiCard(
                Loc.Get("Kpi.AvgTurnaround"),
                report.AverageTurnaroundDays.ToString("0.0", CultureInfo.CurrentCulture) + Loc.Get("Kpi.DaysSuffix"),
                Loc.Get("Kpi.TableSubtitle"),
                UiTheme.Brand,
                isLast: false,
                progressPercent: null,
                onClick: null), 2, 0);

            row.Controls.Add(CreateKpiCard(
                Loc.Get("Kpi.OverdueActive"),
                report.OverdueActiveCount.ToString(CultureInfo.CurrentCulture),
                Loc.Get("Kpi.ColOverdue"),
                report.OverdueActiveCount > 0 ? UiTheme.Warn : UiTheme.Success,
                isLast: true,
                progressPercent: null,
                onClick: null), 3, 0);

            return row;
        }

        private Control CreateKpiTrendChartSection(IssueKpiReport report)
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10),
                Padding = new Padding(14, 12, 14, 12)
            };

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var headerBar = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Top,
                AutoSize = true,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 8)
            };
            headerBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            headerBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var titleStack = new TableLayoutPanel
            {
                AutoSize = true,
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            titleStack.Controls.Add(new Label
            {
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Kpi.ChartTitle"),
                UseMnemonic = false
            }, 0, 0);
            titleStack.Controls.Add(new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = Loc.Get("Kpi.ChartSubtitle"),
                UseMnemonic = false
            }, 0, 1);

            var legendFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 4, 0, 0),
                WrapContents = false
            };
            legendFlow.Controls.Add(CreateLegendTag("■ " + Loc.Get("Kpi.LegendOpened"), UiTheme.Danger));
            legendFlow.Controls.Add(CreateLegendTag("■ " + Loc.Get("Kpi.LegendClosed"), UiTheme.Success));
            legendFlow.Controls.Add(CreateLegendTag("● " + Loc.Get("Kpi.LegendBacklog"), UiTheme.Brand));

            headerBar.Controls.Add(titleStack, 0, 0);
            headerBar.Controls.Add(legendFlow, 1, 0);

            var chart = new WeeklyTrendChartPanel(report.WeeklyBuckets)
            {
                Dock = DockStyle.Fill
            };

            layout.Controls.Add(headerBar, 0, 0);
            layout.Controls.Add(chart, 0, 1);
            card.Controls.Add(layout);
            return card;
        }

        private static Label CreateLegendTag(string text, Color color)
        {
            return new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = color,
                Margin = new Padding(10, 0, 0, 0),
                Text = text,
                UseMnemonic = false
            };
        }

        private Control CreateKpiTrendDisciplineSection(IssueKpiReport report)
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(14, 10, 14, 10)
            };

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var title = new Label
            {
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 0, 0, 6),
                Text = Loc.Get("Kpi.TableTitle"),
                UseMnemonic = false
            };

            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = UiTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = UiTheme.Line,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
                EnableHeadersVisualStyles = false,
                AutoGenerateColumns = false,
                RowTemplate = { Height = 28 }
            };
            grid.ColumnHeadersDefaultCellStyle.BackColor = UiTheme.SurfaceAlt;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.Ink2;
            grid.ColumnHeadersDefaultCellStyle.Font = UiTheme.SmallBoldFont;
            grid.ColumnHeadersHeight = 30;
            grid.DefaultCellStyle.BackColor = UiTheme.Surface;
            grid.DefaultCellStyle.ForeColor = UiTheme.Ink;
            grid.AlternatingRowsDefaultCellStyle.BackColor = UiTheme.RowAlternate;

            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("Kpi.ColDiscipline"),
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("Kpi.ColClosed"),
                Width = 100
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("Kpi.ColAvgDays"),
                Width = 110
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("Kpi.ColOverdue"),
                Width = 110
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("Kpi.ColActive"),
                Width = 110
            });

            foreach (var item in report.DisciplineRows)
            {
                grid.Rows.Add(
                    item.DisplayName,
                    item.ClosedInPeriod,
                    item.AverageTurnaroundDays.ToString("0.0", CultureInfo.CurrentCulture),
                    item.OverdueActiveCount,
                    item.ActiveCount);
            }

            layout.Controls.Add(title, 0, 0);
            layout.Controls.Add(grid, 0, 1);
            card.Controls.Add(layout);
            return card;
        }

        private sealed class WeeklyTrendChartPanel : Panel
        {
            private readonly IList<WeeklyKpiBucket> _buckets;

            public WeeklyTrendChartPanel(IList<WeeklyKpiBucket> buckets)
            {
                _buckets = buckets ?? Array.Empty<WeeklyKpiBucket>();
                BackColor = UiTheme.Surface;
                DoubleBuffered = true;
                ResizeRedraw = true;
                SetStyle(
                    ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.UserPaint,
                    true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                var rect = ClientRectangle;
                if (rect.Width < 120 || rect.Height < 80)
                {
                    return;
                }

                var plot = new Rectangle(rect.Left + 44, rect.Top + 14, rect.Width - 68, rect.Height - 44);
                if (plot.Width <= 40 || plot.Height <= 30 || _buckets.Count == 0)
                {
                    return;
                }

                var maxVal = Math.Max(4, _buckets.Max(b => Math.Max(b.OpenedCount, Math.Max(b.ClosedCount, b.NetBacklog))));

                using (var gridPen = new Pen(UiTheme.Line) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
                using (var axisPen = new Pen(UiTheme.LineStrong))
                {
                    for (var step = 0; step <= 4; step++)
                    {
                        var y = plot.Bottom - (int)Math.Round(plot.Height * (step / 4.0));
                        g.DrawLine(step == 0 ? axisPen : gridPen, plot.Left, y, plot.Right, y);
                        var tickVal = (int)Math.Round((maxVal * step) / 4.0);
                        TextRenderer.DrawText(
                            g,
                            tickVal.ToString(CultureInfo.CurrentCulture),
                            UiTheme.MicroBoldFont,
                            new Rectangle(4, y - 8, 36, 16),
                            UiTheme.Ink3,
                            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                }

                var slotW = plot.Width / (float)_buckets.Count;
                var barW = Math.Max(6f, Math.Min(20f, slotW * 0.28f));
                var linePoints = new List<PointF>(_buckets.Count);

                using (var openBrush = new SolidBrush(UiTheme.Danger))
                using (var closeBrush = new SolidBrush(UiTheme.Success))
                {
                    for (var i = 0; i < _buckets.Count; i++)
                    {
                        var b = _buckets[i];
                        var cx = plot.Left + (i + 0.5f) * slotW;
                        var hOpen = (b.OpenedCount / (float)maxVal) * plot.Height;
                        var hClose = (b.ClosedCount / (float)maxVal) * plot.Height;

                        if (hOpen > 0.5f)
                        {
                            g.FillRectangle(openBrush, cx - barW - 1.5f, plot.Bottom - hOpen, barW, hOpen);
                        }
                        if (hClose > 0.5f)
                        {
                            g.FillRectangle(closeBrush, cx + 1.5f, plot.Bottom - hClose, barW, hClose);
                        }

                        var hBacklog = (b.NetBacklog / (float)maxVal) * plot.Height;
                        linePoints.Add(new PointF(cx, plot.Bottom - hBacklog));

                        TextRenderer.DrawText(
                            g,
                            b.WeekLabel,
                            UiTheme.SmallFont,
                            new Rectangle((int)(cx - 24), plot.Bottom + 4, 48, 20),
                            UiTheme.Ink2,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
                    }
                }

                if (linePoints.Count >= 2)
                {
                    using (var linePen = new Pen(UiTheme.Brand, 2.2f))
                    {
                        g.DrawLines(linePen, linePoints.ToArray());
                    }
                }

                using (var dotBrush = new SolidBrush(UiTheme.Brand))
                using (var haloPen = new Pen(UiTheme.Surface, 1.8f))
                {
                    foreach (var pt in linePoints)
                    {
                        g.FillEllipse(dotBrush, pt.X - 4f, pt.Y - 4f, 8f, 8f);
                        g.DrawEllipse(haloPen, pt.X - 4f, pt.Y - 4f, 8f, 8f);
                    }
                }
            }
        }
    }
}
