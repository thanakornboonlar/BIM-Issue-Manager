using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Presentation
{
    public sealed partial class IssueManagerControl
    {
        private void BuildLayout()
        {
            var header = CreateHeaderBar();
            var toolbar = CreateToolbarBar();
            var filterBar = CreateFilterBar();

            var splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                Size = new Size(1080, 620),
                Panel1MinSize = 140,
                Panel2MinSize = 180,
                SplitterDistance = 340,
                BackColor = UiTheme.Line
            };
            splitContainer.Panel1.BackColor = UiTheme.Surface;
            splitContainer.Panel2.BackColor = UiTheme.Surface;
            splitContainer.Panel1.Controls.Add(_issuesGrid);
            splitContainer.Panel2.Controls.Add(CreateDetailsPanel());

            var statusStrip = new StatusStrip
            {
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink2,
                SizingGrip = false
            };
            statusStrip.Items.Add(_countLabel);
            _statusInfoLabel = new ToolStripStatusLabel
            {
                ForeColor = UiTheme.Ink2,
                Text = "Ready"
            };
            statusStrip.Items.Add(_statusInfoLabel);
            statusStrip.Items.Add(new ToolStripStatusLabel
            {
                Spring = true,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = UiTheme.Ink3,
                Text = "SQLite · local data"
            });

            Controls.Add(splitContainer);
            Controls.Add(filterBar);
            Controls.Add(toolbar);
            Controls.Add(header);
            Controls.Add(statusStrip);

            _issuesGrid.SelectionChanged += (sender, args) => ShowSelectedIssue();
            _bindingSource.CurrentChanged += (sender, args) => ShowSelectedIssue();
        }

        private Control CreateHeaderBar()
        {
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 26,
                BackColor = UiTheme.SurfaceAlt,
                Padding = new Padding(8, 0, 8, 0)
            };
            header.Paint += (sender, args) => DrawBottomBorder(
                args.Graphics,
                header.ClientSize);

            var layout = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 1,
                Dock = DockStyle.Fill,
                BackColor = UiTheme.SurfaceAlt
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _modelLabel = new Label
            {
                AutoSize = true,
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0),
                Text = "📁 " + (_modelDisplayName ?? "No document open")
            };

            var storageBadge = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(0),
                Text = "SQLite · local data"
            };

            layout.Controls.Add(_modelLabel, 0, 0);
            layout.Controls.Add(storageBadge, 1, 0);
            header.Controls.Add(layout);
            return header;
        }

        private Control CreateToolbarBar()
        {
            var bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(6, 4, 6, 4),
                Margin = new Padding(0),
                WrapContents = true
            };
            bar.Paint += (sender, args) => DrawBottomBorder(
                args.Graphics,
                bar.ClientSize);

            bar.Controls.Add(_newButton);
            bar.Controls.Add(_importButton);
            bar.Controls.Add(_exportButton);
            bar.Controls.Add(CreateToolbarSeparator());
            bar.Controls.Add(_dashboardButton);
            bar.Controls.Add(_toolsButton);
            return bar;
        }

        private static Control CreateToolbarSeparator()
        {
            return new Panel
            {
                BackColor = UiTheme.Line,
                Height = 16,
                Margin = new Padding(2, 4, 2, 4),
                Width = 1
            };
        }

        private Control CreateFilterBar()
        {
            var contentTable = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0),
                Padding = new Padding(6, 4, 6, 4)
            };
            contentTable.Paint += (sender, args) => DrawBottomBorder(
                args.Graphics,
                contentTable.ClientSize);
            contentTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            contentTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            contentTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Row 0: Search input (flex full width) + Refresh button (height 26px)
            var searchRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 26,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 4),
                Padding = new Padding(0),
                BackColor = Color.Transparent
            };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28F));
            searchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var searchBox = CreateSearchBox();
            searchBox.Dock = DockStyle.Fill;
            searchBox.Margin = new Padding(0, 0, 4, 0);

            _refreshButton.Dock = DockStyle.Fill;
            _refreshButton.Margin = new Padding(0);

            searchRow.Controls.Add(searchBox, 0, 0);
            searchRow.Controls.Add(_refreshButton, 1, 0);

            // Row 1: Filter pills & View options (FlowLayoutPanel with WrapContents)
            var optionsRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            _statusFilter.Margin = new Padding(0, 1, 3, 1);
            _priorityFilter.Margin = new Padding(0, 1, 3, 1);
            _assigneeFilter.Margin = new Padding(0, 1, 5, 1);
            _viewMenuButton.Margin = new Padding(0, 1, 3, 1);
            _resetFiltersButton.Margin = new Padding(0, 1, 0, 1);

            optionsRow.Controls.Add(_statusFilter);
            optionsRow.Controls.Add(_priorityFilter);
            optionsRow.Controls.Add(_assigneeFilter);
            optionsRow.Controls.Add(_viewMenuButton);
            optionsRow.Controls.Add(_resetFiltersButton);

            contentTable.Controls.Add(searchRow, 0, 0);
            contentTable.Controls.Add(optionsRow, 0, 1);

            _searchTextBox.TextChanged += (sender, args) => ApplyFilters();
            _statusFilter.Click += StatusFilter_Click;
            _priorityFilter.Click += PriorityFilter_Click;
            _assigneeFilter.Click += AssigneeFilter_Click;
            _gridSizeSelector.SelectedIndexChanged += (sender, args) => ApplyGridSize();
            _rowSizeSelector.SelectedIndexChanged += (sender, args) => ApplyRowSize();
            ApplyGridSize();
            ApplyRowSize();
            return contentTable;
        }

        private Control CreateSearchBox()
        {
            var container = new Panel
            {
                BackColor = UiTheme.Surface,
                Height = 26,
                Margin = new Padding(0),
                MinimumSize = new Size(100, 26)
            };
            container.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.LineStrong))
                {
                    args.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        container.ClientSize.Width - 1,
                        container.ClientSize.Height - 1);
                }
            };

            var searchIcon = new Label
            {
                Text = "🔍",
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Location = new Point(4, 5),
                BackColor = Color.Transparent
            };

            _clearSearchLabel = new Label
            {
                Text = "✕",
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink3,
                Cursor = Cursors.Hand,
                Location = new Point(Math.Max(80, container.ClientSize.Width - 18), 5),
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                BackColor = Color.Transparent,
                Visible = false
            };
            _clearSearchLabel.Click += (sender, args) =>
            {
                _searchTextBox.Clear();
                _searchTextBox.Focus();
            };
            _clearSearchLabel.MouseEnter += (sender, args) => _clearSearchLabel.ForeColor = UiTheme.Ink;
            _clearSearchLabel.MouseLeave += (sender, args) => _clearSearchLabel.ForeColor = UiTheme.Ink3;

            _searchTextBox.BorderStyle = BorderStyle.None;
            _searchTextBox.Font = UiTheme.BodyFont;
            _searchTextBox.Location = new Point(22, 5);
            _searchTextBox.Width = Math.Max(50, container.ClientSize.Width - 42);
            _searchTextBox.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;

            _searchTextBox.HandleCreated += (sender, args) =>
                SendMessage(
                    _searchTextBox.Handle,
                    EmSetCueBanner,
                    new IntPtr(1),
                    "Search issues (Title, ID, Assignee)...");

            _searchTextBox.TextChanged += (sender, args) =>
            {
                _clearSearchLabel.Visible = !string.IsNullOrEmpty(_searchTextBox.Text);
            };

            container.Resize += (sender, args) =>
            {
                _searchTextBox.Width = Math.Max(50, container.ClientSize.Width - 42);
                _clearSearchLabel.Location = new Point(Math.Max(70, container.ClientSize.Width - 18), 5);
            };

            container.Controls.Add(searchIcon);
            container.Controls.Add(_clearSearchLabel);
            container.Controls.Add(_searchTextBox);
            return container;
        }

        private const int EmSetCueBanner = 0x1501;

        [System.Runtime.InteropServices.DllImport(
            "user32.dll",
            CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessage(
            IntPtr hWnd,
            int message,
            IntPtr wParam,
            string lParam);

        private static Control CreateLabeledControl(string caption, Control control)
        {
            var field = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.SurfaceAlt,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 0, 8, 0),
                WrapContents = false
            };
            field.Controls.Add(new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 5, 4, 0),
                Text = caption + ":"
            });
            control.Margin = new Padding(0);
            if (control is ComboBox comboBox)
            {
                comboBox.FlatStyle = FlatStyle.Flat;
                comboBox.BackColor = UiTheme.Surface;
                comboBox.ForeColor = UiTheme.Ink;
                comboBox.Font = UiTheme.SmallFont;
                comboBox.Width = 84;
            }

            field.Controls.Add(control);
            return field;
        }

        private Control CreateDetailsPanel()
        {
            var container = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 8, 14, 10)
            };

            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(CreateDetailsHeader(), 0, 0);
            root.Controls.Add(CreateDetailsBody(), 0, 1);
            container.Controls.Add(root);
            return container;
        }

        private Control CreateDetailsHeader()
        {
            var header = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 2, 0, 0),
                RowCount = 2
            };
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));

            _titleValue.AutoEllipsis = true;
            _titleValue.AutoSize = false;
            _titleValue.Dock = DockStyle.Fill;
            _titleValue.Font = UiTheme.TitleFont;
            _titleValue.ForeColor = UiTheme.Ink;
            _titleValue.Margin = new Padding(0, 2, 8, 0);
            _titleValue.TextAlign = ContentAlignment.MiddleLeft;

            var pillsFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 3, 0, 0),
                Padding = new Padding(0),
                WrapContents = false
            };
            _statusPill.Margin = new Padding(0, 0, 6, 0);
            _priorityPill.Margin = new Padding(0, 0, 0, 0);
            pillsFlow.Controls.Add(_statusPill);
            pillsFlow.Controls.Add(_priorityPill);

            var titlePanel = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(0),
                RowCount = 1
            };
            titlePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            titlePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            titlePanel.Controls.Add(_titleValue, 0, 0);
            titlePanel.Controls.Add(pillsFlow, 1, 0);

            var actions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(0, 2, 0, 0),
                WrapContents = false
            };
            UiTheme.StyleDangerButton(_deleteButton);
            foreach (var button in new[]
            {
                _editButton,
                _historyButton,
                _issueImagesButton,
                _saveViewpointButton,
                _goToViewpointButton,
                _deleteButton
            })
            {
                button.Margin = new Padding(0, 3, 6, 3);
            }

            actions.Controls.Add(_editButton);
            actions.Controls.Add(_historyButton);
            actions.Controls.Add(_issueImagesButton);
            actions.Controls.Add(_saveViewpointButton);
            actions.Controls.Add(_goToViewpointButton);
            actions.Controls.Add(_deleteButton);

            var actionsHost = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 1
            };
            actionsHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actionsHost.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actionsHost.Controls.Add(actions, 1, 0);

            header.Controls.Add(titlePanel, 0, 0);
            header.Controls.Add(actionsHost, 0, 1);
            return header;
        }

        private Control CreateDetailsBody()
        {
            var body = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 4,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 6, 0, 0),
                RowCount = 3
            };
            for (var index = 0; index < 4; index++)
            {
                body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            }

            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            body.Controls.Add(CreateDetailField("Level", _levelValue), 0, 0);
            body.Controls.Add(CreateDetailField("Location", _locationValue), 1, 0);
            body.Controls.Add(CreateDetailField("Assignee", _assigneeValue), 2, 0);
            body.Controls.Add(CreateDetailField("Due date", _dueDateValue), 3, 0);
            body.Controls.Add(CreateDetailField("Created", _createdValue), 0, 1);
            body.Controls.Add(CreateDetailField("Updated", _updatedValue), 1, 1);
            var sourceField = CreateDetailField("Source", _sourceValue);
            body.Controls.Add(sourceField, 2, 1);
            body.SetColumnSpan(sourceField, 2);

            var descriptionField = CreateDescriptionField();
            body.Controls.Add(descriptionField, 0, 2);
            body.SetColumnSpan(descriptionField, 4);
            return body;
        }

        private static Control CreateDetailField(string caption, Control value)
        {
            var field = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 6),
                RowCount = 2
            };
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            field.Controls.Add(UiTheme.CreateFieldCaption(caption), 0, 0);
            value.Dock = DockStyle.Fill;
            value.Margin = new Padding(0);
            value.Font = UiTheme.BodyFont;
            value.ForeColor = UiTheme.Ink;
            field.Controls.Add(value, 0, 1);
            return field;
        }

        private Control CreateDescriptionField()
        {
            var field = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                RowCount = 2
            };
            field.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
            field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            field.Controls.Add(UiTheme.CreateFieldCaption("Description"), 0, 0);

            var card = new Panel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 8, 10, 8)
            };
            card.Paint += (sender, args) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    args.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        card.ClientSize.Width - 1,
                        card.ClientSize.Height - 1);
                }
            };

            _descriptionValue.BackColor = UiTheme.SurfaceAlt;
            _descriptionValue.BorderStyle = BorderStyle.None;
            _descriptionValue.Dock = DockStyle.Fill;
            _descriptionValue.Font = UiTheme.BodyFont;
            _descriptionValue.ForeColor = UiTheme.Ink2;
            card.Controls.Add(_descriptionValue);
            field.Controls.Add(card, 0, 1);
            return field;
        }

        private static void DrawBottomBorder(Graphics graphics, Size clientSize)
        {
            UiTheme.DrawBottomBorder(graphics, clientSize);
        }

        private void IssuesGrid_CellPainting(
            object sender,
            DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0)
            {
                return;
            }

            var columnName = _issuesGrid.Columns[e.ColumnIndex].Name;
            var issue = _issuesGrid.Rows[e.RowIndex].DataBoundItem as Issue;
            if (issue == null)
            {
                return;
            }

            if (_issuesGrid.IsCurrentCellInEditMode
                && _issuesGrid.CurrentCellAddress.X == e.ColumnIndex
                && _issuesGrid.CurrentCellAddress.Y == e.RowIndex)
            {
                return;
            }

            switch (columnName)
            {
                case "Status":
                    PaintPillCell(
                        e,
                        IssueStatusDisplay.GetDisplayName(issue.Status),
                        UiTheme.GetStatusForeColor(issue.Status),
                        UiTheme.GetStatusBackColor(issue.Status));
                    break;
                case "Priority":
                    PaintPillCell(
                        e,
                        issue.Priority.ToString(),
                        UiTheme.GetPriorityForeColor(issue.Priority),
                        UiTheme.GetPriorityBackColor(issue.Priority));
                    break;
                case "Assignee":
                    PaintAssigneeCell(e, issue.Assignee);
                    break;
                case "Due date":
                    PaintDueDateCell(e, issue);
                    break;
                case "Thumbnail":
                    PaintEmptyThumbnailCell(e, issue);
                    break;
            }
        }

        private void PaintPillCell(
            DataGridViewCellPaintingEventArgs e,
            string text,
            Color foreColor,
            Color backColor)
        {
            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var font = UiTheme.SmallBoldFont;
            var textWidth = TextRenderer.MeasureText(text, font).Width;
            var width = Math.Max(36, Math.Min(e.CellBounds.Width - 12, textWidth + 22));
            var bounds = new Rectangle(
                e.CellBounds.X + 6,
                e.CellBounds.Y + ((e.CellBounds.Height - 22) / 2),
                width,
                22);
            UiTheme.DrawPill(e.Graphics, bounds, text, foreColor, backColor, font);
            e.Handled = true;
        }

        private void PaintAssigneeCell(
            DataGridViewCellPaintingEventArgs e,
            string assignee)
        {
            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var unassigned = string.IsNullOrWhiteSpace(assignee);
            var avatar = new Rectangle(
                e.CellBounds.X + 6,
                e.CellBounds.Y + ((e.CellBounds.Height - 22) / 2),
                22,
                22);
            using (var brush = new SolidBrush(
                unassigned ? UiTheme.NeutralSoft : Color.FromArgb(0xDC, 0xE7, 0xF5)))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillEllipse(brush, avatar);
            }

            TextRenderer.DrawText(
                e.Graphics,
                UiTheme.GetInitials(assignee),
                UiTheme.MicroBoldFont,
                avatar,
                unassigned ? UiTheme.Ink3 : Color.FromArgb(0x1D, 0x4E, 0xD8),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            var textBounds = new Rectangle(
                avatar.Right + 6,
                e.CellBounds.Y,
                Math.Max(0, e.CellBounds.Right - avatar.Right - 10),
                e.CellBounds.Height);
            TextRenderer.DrawText(
                e.Graphics,
                unassigned ? "Unassigned" : assignee,
                UiTheme.BodyFont,
                textBounds,
                unassigned ? UiTheme.Ink3 : UiTheme.Ink,
                TextFormatFlags.Left
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPrefix);
            e.Handled = true;
        }

        private void PaintDueDateCell(
            DataGridViewCellPaintingEventArgs e,
            Issue issue)
        {
            if (!issue.DueDate.HasValue)
            {
                return;
            }

            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var overdue = IsOverdue(issue);
            TextRenderer.DrawText(
                e.Graphics,
                issue.DueDate.Value.ToString("d", CultureInfo.CurrentCulture),
                overdue ? UiTheme.EmphasizedFont : UiTheme.BodyFont,
                new Rectangle(
                    e.CellBounds.X + 6,
                    e.CellBounds.Y,
                    Math.Max(0, e.CellBounds.Width - 10),
                    e.CellBounds.Height),
                overdue ? UiTheme.Danger : UiTheme.Ink,
                TextFormatFlags.Left
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis);
            e.Handled = true;
        }

        private void PaintEmptyThumbnailCell(
            DataGridViewCellPaintingEventArgs e,
            Issue issue)
        {
            if (_issueThumbnails.ContainsKey(issue.Id))
            {
                return;
            }

            e.Paint(e.ClipBounds, GetBackgroundPaintParts());
            var box = new Rectangle(
                e.CellBounds.X + ((e.CellBounds.Width - 52) / 2),
                e.CellBounds.Y + ((e.CellBounds.Height - 34) / 2),
                52,
                34);
            using (var pen = new Pen(UiTheme.LineStrong) { DashStyle = DashStyle.Dash })
            {
                e.Graphics.DrawRectangle(pen, box);
            }

            TextRenderer.DrawText(
                e.Graphics,
                "No image",
                UiTheme.SmallFont,
                box,
                UiTheme.Ink3,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            e.Handled = true;
        }

        private static DataGridViewPaintParts GetBackgroundPaintParts()
        {
            return DataGridViewPaintParts.Background
                | DataGridViewPaintParts.SelectionBackground
                | DataGridViewPaintParts.Border;
        }

        private static bool IsOverdue(Issue issue)
        {
            return issue.DueDate.HasValue
                && issue.DueDate.Value.Date < DateTime.Today
                && issue.Status != IssueStatus.Resolved
                && issue.Status != IssueStatus.Closed;
        }
    }
}
