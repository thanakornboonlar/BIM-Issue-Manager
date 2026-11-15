using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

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
        private readonly ToolTip _toolTip = new ToolTip();

        private IssueSourceType? _sourceFilter;
        private DrillFilterKind _drillKind = DrillFilterKind.None;
        private string _drillValue;
        private bool _showLevelHotspots;

        private TableLayoutPanel _rootLayout;
        private Control _headerHost;
        private Control _kpiHost;
        private Control _middleHost;
        private Control _bottomHost;

        public DashboardForm(IList<Issue> issues)
            : this(issues, null)
        {
        }

        public DashboardForm(IList<Issue> issues, string modelDisplayName)
        {
            _issues = issues ?? throw new ArgumentNullException(nameof(issues));
            _modelDisplayName = modelDisplayName;

            Text = "BIM Issue Manager - Dashboard";
            StartPosition = FormStartPosition.CenterParent;
            Width = 1180;
            Height = 800;
            MinimumSize = new Size(980, 720);
            DoubleBuffered = true;
            UiTheme.ApplyForm(this);

            BuildLayout();
            RenderDashboard();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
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
                ReplaceSection(ref _kpiHost, CreateKpiSection(), 1);
                ReplaceSection(ref _middleHost, CreateMiddleAnalyticsSection(), 2);
                ReplaceSection(ref _bottomHost, CreateBottomInsightsSection(), 3);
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
                        .Where(issue => string.Equals(issue.Status.ToString(), _drillValue, StringComparison.OrdinalIgnoreCase))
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
                    return query
                        .Where(issue => MatchesGroupedKey(issue.Assignee, "Unassigned", _drillValue, excludeDimension, query, i => i.Assignee))
                        .ToList();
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
                Text = "Coordination Dashboard"
            });

            IList<Issue> activeIssues = GetFilteredIssues();
            var countPill = new PillLabel
            {
                Margin = new Padding(0, 4, 6, 0)
            };
            string countText = activeIssues.Count == _issues.Count
                ? FormatIssueCount(_issues.Count)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    "{0} of {1}",
                    activeIssues.Count,
                    FormatIssueCount(_issues.Count));
            countPill.SetPill(countText, UiTheme.Ink2, UiTheme.Surface);
            titleFlow.Controls.Add(countPill);

            if (!string.IsNullOrWhiteSpace(_modelDisplayName))
            {
                var modelPill = new PillLabel
                {
                    Margin = new Padding(0, 4, 6, 0)
                };
                modelPill.SetPill(_modelDisplayName, UiTheme.BrandDark, UiTheme.BrandSoft);
                titleFlow.Controls.Add(modelPill);
            }

            leftStack.Controls.Add(titleFlow, 0, 0);
            leftStack.Controls.Add(new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(0, 2, 0, 0),
                Text = "All saved issues · click any source pill or chart bar to cross-filter"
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

            AddSourcePillButton(sourceFlow, "All", null, _issues.Count);
            AddSourcePillButton(sourceFlow, "Clash", IssueSourceType.Clash, _issues.Count(i => i.SourceType == IssueSourceType.Clash));
            AddSourcePillButton(sourceFlow, "Viewpoint", IssueSourceType.Viewpoint, _issues.Count(i => i.SourceType == IssueSourceType.Viewpoint));
            AddSourcePillButton(sourceFlow, "Manual", IssueSourceType.Manual, _issues.Count(i => i.SourceType == IssueSourceType.Manual));
            rightControls.Controls.Add(sourceFlow);

            if (_drillKind != DrillFilterKind.None)
            {
                var clearBtn = CreateTogglePillButton(
                    string.Format(CultureInfo.CurrentCulture, "{0}: {1}  ✕", _drillKind, _drillValue),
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
            int inProgCount = issues.Count(i => i.Status == IssueStatus.InProgress);
            int resolvedCount = issues.Count(i => i.Status == IssueStatus.Resolved);
            int closedCount = issues.Count(i => i.Status == IssueStatus.Closed);
            int doneCount = resolvedCount + closedCount;
            int resRate = total > 0 ? (int)Math.Round(100.0 * doneCount / total) : 0;
            int overdueCount = issues.Count(IsOverdue);
            int criticalActive = issues.Count(i => i.Priority == IssuePriority.Critical && i.Status != IssueStatus.Closed);
            int unassignedActive = issues.Count(i => string.IsNullOrWhiteSpace(i.Assignee) && i.Status != IssueStatus.Closed);

            int clashCount = issues.Count(i => i.SourceType == IssueSourceType.Clash);
            int vpCount = issues.Count(i => i.SourceType == IssueSourceType.Viewpoint);
            int manualCount = issues.Count(i => i.SourceType == IssueSourceType.Manual);

            row.Controls.Add(CreateKpiCard(
                "TOTAL ISSUES",
                total.ToString(CultureInfo.CurrentCulture),
                string.Format(CultureInfo.CurrentCulture, "{0} Clash · {1} View · {2} Manual", clashCount, vpCount, manualCount),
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
                "OPEN",
                openCount.ToString(CultureInfo.CurrentCulture),
                string.Format(CultureInfo.CurrentCulture, "{0}% waiting to start", FormatPercent(openCount, total)),
                UiTheme.Info,
                isLast: false,
                progressPercent: null,
                onClick: () => ToggleDrillFilter(DrillFilterKind.Status, IssueStatus.Open.ToString())), 1, 0);

            row.Controls.Add(CreateKpiCard(
                "IN PROGRESS",
                inProgCount.ToString(CultureInfo.CurrentCulture),
                string.Format(CultureInfo.CurrentCulture, "{0}% active coordination", FormatPercent(inProgCount, total)),
                UiTheme.Warn,
                isLast: false,
                progressPercent: null,
                onClick: () => ToggleDrillFilter(DrillFilterKind.Status, IssueStatus.InProgress.ToString())), 2, 0);

            row.Controls.Add(CreateKpiCard(
                "RESOLUTION RATE",
                string.Format(CultureInfo.CurrentCulture, "{0}%", resRate),
                string.Format(CultureInfo.CurrentCulture, "{0} Resolved · {1} Closed", resolvedCount, closedCount),
                UiTheme.Success,
                isLast: false,
                progressPercent: resRate,
                onClick: () => ToggleDrillFilter(DrillFilterKind.Status, IssueStatus.Resolved.ToString())), 3, 0);

            row.Controls.Add(CreateKpiCard(
                "OVERDUE & URGENT",
                overdueCount.ToString(CultureInfo.CurrentCulture),
                string.Format(CultureInfo.CurrentCulture, "{0} Critical · {1} Unassigned", criticalActive, unassignedActive),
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
            int done = scope.Count(i => i.Status == IssueStatus.Resolved || i.Status == IssueStatus.Closed);
            int resRate = FormatPercent(done, total);

            var badge = new PillLabel { Margin = new Padding(0) };
            badge.SetPill(
                string.Format(CultureInfo.CurrentCulture, "{0}% resolved", resRate),
                resRate >= 50 ? UiTheme.Success : UiTheme.Ink2,
                resRate >= 50 ? UiTheme.SuccessSoft : UiTheme.NeutralSoft);

            var cardLayout = CreateAnalyticsCardShell("Status & Resolution", badge, isLastColumn: false, out Control card);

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
                Text = string.Format(
                    CultureInfo.CurrentCulture,
                    "Source mix: Clash {0} · Viewpoint {1} · Manual {2}",
                    activeIssues.Count(i => i.SourceType == IssueSourceType.Clash),
                    activeIssues.Count(i => i.SourceType == IssueSourceType.Viewpoint),
                    activeIssues.Count(i => i.SourceType == IssueSourceType.Manual)),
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
                Text = "click bar to filter"
            };

            var cardLayout = CreateAnalyticsCardShell("Priority & Model Coverage", hint, isLastColumn: false, out Control card);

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
                "3D Pushpins",
                pinCount,
                activeTotal,
                isRightTile: false), 0, 0);
            coverageRow.Controls.Add(CreateCoverageTile(
                "Viewpoints",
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
                Text = string.Format(CultureInfo.CurrentCulture, "{0}/{1} tagged", taggedCount, total)
            };

            var cardLayout = CreateAnalyticsCardShell("Top Root Causes", taggedLabel, isLastColumn: true, out Control card);

            TableLayoutPanel rowsStack = CreateVerticalRowStack();
            if (slices.Count == 0)
            {
                rowsStack.Controls.Add(CreateEmptyHintLabel("No root cause data in this view"));
            }
            else
            {
                int maxCount = Math.Max(1, slices.Max(s => s.Count));
                foreach (DashboardSlice slice in slices)
                {
                    bool selected = _drillKind == DrillFilterKind.RootCause
                        && string.Equals(_drillValue, slice.Key, StringComparison.OrdinalIgnoreCase);
                    Color barColor = string.Equals(slice.Label, "Unspecified", StringComparison.OrdinalIgnoreCase)
                        ? Color.FromArgb(0x94, 0xA3, 0xB8)
                        : slice.Color;
                    var barRow = new DashboardBarRowControl(
                        slice.Label,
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
                            slice.Label,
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
            AddMiniColorLegend(legendFlow, "Open", UiTheme.Info);
            AddMiniColorLegend(legendFlow, "In Prog", UiTheme.Warn);
            AddMiniColorLegend(legendFlow, "Done", UiTheme.Success);

            var cardLayout = CreateAnalyticsCardShell("Assignee Workload", legendFlow, isLastColumn: false, out Control card);

            var grouped = scope
                .GroupBy(i => NormalizeLabel(i.Assignee, "Unassigned"), StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    Name = g.Key,
                    Open = g.Count(i => i.Status == IssueStatus.Open),
                    InProgress = g.Count(i => i.Status == IssueStatus.InProgress),
                    Done = g.Count(i => i.Status == IssueStatus.Resolved || i.Status == IssueStatus.Closed),
                    Total = g.Count()
                })
                .OrderByDescending(g => g.Open + g.InProgress)
                .ThenByDescending(g => g.Total)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            TableLayoutPanel rowsStack = CreateVerticalRowStack();
            if (grouped.Count == 0)
            {
                rowsStack.Controls.Add(CreateEmptyHintLabel("No assignee records in this view"));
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

                    var segments = new[]
                    {
                        new StackedSegment("Open", entry.Open, UiTheme.Info),
                        new StackedSegment("In Progress", entry.InProgress, UiTheme.Warn),
                        new StackedSegment("Done", entry.Done, UiTheme.Success)
                    };

                    string summary = string.Format(
                        CultureInfo.CurrentCulture,
                        "{0} · {1} Open · {2} Prog · {3} Done",
                        entry.Total,
                        entry.Open,
                        entry.InProgress,
                        entry.Done);

                    var stackedRow = new DashboardStackedRowControl(
                        entry.Name,
                        summary,
                        segments,
                        maxTotal,
                        isSelected: selected,
                        badgeText: needsOwner ? "Needs owner" : null);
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

            Button attentionBtn = CreateTogglePillButton("Attention Queue", !_showLevelHotspots, useSoftActiveStyle: false);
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

            Button levelsBtn = CreateTogglePillButton("Level Hotspots", _showLevelHotspots, useSoftActiveStyle: false);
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
                _showLevelHotspots ? "Level Hotspots" : "Attention Queue",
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
                .Where(i => i.Status != IssueStatus.Closed && i.Status != IssueStatus.Resolved)
                .OrderByDescending(i => IsOverdue(i))
                .ThenByDescending(i => GetOverdueDays(i))
                .ThenBy(i => GetPriorityRank(i.Priority))
                .ThenBy(i => i.DueDate ?? DateTime.MaxValue)
                .ThenByDescending(i => i.CreatedAtUtc)
                .Take(8)
                .ToList();

            if (urgent.Count == 0)
            {
                rowsStack.Controls.Add(CreateEmptyHintLabel("No open or overdue issues in the current view."));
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
                    badgeText = string.Format(CultureInfo.CurrentCulture, "Overdue {0}d", overdueDays);
                    badgeFore = UiTheme.Danger;
                    badgeBack = UiTheme.DangerSoft;
                }
                else if (issue.DueDate.HasValue && (issue.DueDate.Value.Date - DateTime.Today).TotalDays <= 3)
                {
                    badgeText = "Due soon";
                    badgeFore = UiTheme.Warn;
                    badgeBack = UiTheme.WarnSoft;
                }
                else
                {
                    badgeText = issue.Priority.ToString();
                    badgeFore = UiTheme.GetPriorityForeColor(issue.Priority);
                    badgeBack = UiTheme.GetPriorityBackColor(issue.Priority);
                }

                string levelText = string.IsNullOrWhiteSpace(issue.Level) ? "No level" : issue.Level;
                string locText = string.IsNullOrWhiteSpace(issue.Location) ? string.Empty : " · " + issue.Location;
                string ownerText = string.IsNullOrWhiteSpace(issue.Assignee) ? "Unassigned" : issue.Assignee;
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
                _toolTip.SetToolTip(qRow, "Click to inspect issue details");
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
                    Active = g.Count(i => i.Status == IssueStatus.Open || i.Status == IssueStatus.InProgress),
                    Done = g.Count(i => i.Status == IssueStatus.Resolved || i.Status == IssueStatus.Closed),
                    Total = g.Count()
                })
                .OrderByDescending(g => g.Active)
                .ThenByDescending(g => g.Total)
                .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Take(8)
                .ToList();

            if (levels.Count == 0)
            {
                rowsStack.Controls.Add(CreateEmptyHintLabel("No level records in this view."));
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
                    new StackedSegment("Resolved/Closed", lvl.Done, UiTheme.Success)
                };
                string summary = string.Format(
                    CultureInfo.CurrentCulture,
                    "{0} active / {1} total",
                    lvl.Active,
                    lvl.Total);

                var row = new DashboardStackedRowControl(
                    lvl.Name,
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
                ? issue.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : "Not set";
            string details = string.Format(
                CultureInfo.CurrentCulture,
                "{0} — {1}{2}{2}"
                + "Status: {3}   |   Priority: {4}{2}"
                + "Source: {5}   |   Assignee: {6}{2}"
                + "Level / Location: {7} / {8}{2}"
                + "Root Cause: {9}{2}"
                + "Due Date: {10}{2}"
                + "3D Pin: {11}   |   Viewpoint: {12}{2}{2}"
                + "Description:{2}{13}",
                issue.DisplayId,
                issue.Title,
                Environment.NewLine,
                IssueStatusDisplay.GetDisplayName(issue.Status),
                issue.Priority,
                issue.SourceType,
                string.IsNullOrWhiteSpace(issue.Assignee) ? "Unassigned" : issue.Assignee,
                string.IsNullOrWhiteSpace(issue.Level) ? "Not set" : issue.Level,
                string.IsNullOrWhiteSpace(issue.Location) ? "Not set" : issue.Location,
                string.IsNullOrWhiteSpace(issue.RootCause) ? "Unspecified" : issue.RootCause,
                dueText,
                issue.HasPinPosition ? "Pinned" : "None",
                string.IsNullOrWhiteSpace(issue.ViewpointReference) ? "None" : "Linked",
                string.IsNullOrWhiteSpace(issue.Description) ? "(No description)" : issue.Description);

            MessageBox.Show(
                this,
                details,
                string.Format(CultureInfo.CurrentCulture, "Issue Details - {0}", issue.DisplayId),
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
                    IssueStatusDisplay.GetDisplayName(IssueStatus.Resolved),
                    issues.Count(issue => issue.Status == IssueStatus.Resolved),
                    UiTheme.Success,
                    IssueStatus.Resolved.ToString()),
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
                    IssuePriority.Critical.ToString(),
                    issues.Count(issue => issue.Priority == IssuePriority.Critical),
                    UiTheme.Danger),
                new DashboardSlice(
                    IssuePriority.High.ToString(),
                    issues.Count(issue => issue.Priority == IssuePriority.High),
                    UiTheme.Warn),
                new DashboardSlice(
                    IssuePriority.Normal.ToString(),
                    issues.Count(issue => issue.Priority == IssuePriority.Normal),
                    UiTheme.Brand),
                new DashboardSlice(
                    IssuePriority.Low.ToString(),
                    issues.Count(issue => issue.Priority == IssuePriority.Low),
                    Color.FromArgb(0x94, 0xA3, 0xB8))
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
                ? "1 issue"
                : string.Format(CultureInfo.CurrentCulture, "{0} issues", count);
        }

        private static int FormatPercent(int part, int total)
        {
            return total > 0 ? (int)Math.Round(100.0 * part / total) : 0;
        }

        private static bool IsOverdue(Issue issue)
        {
            return issue.DueDate.HasValue
                && issue.DueDate.Value.Date < DateTime.Today
                && issue.Status != IssueStatus.Resolved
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
    }
}
