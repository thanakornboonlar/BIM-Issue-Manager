using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class IssueHistoryForm : Form
    {
        private readonly IList<IssueHistoryEntry> _history;
        private readonly DataGridView _entriesGrid;
        private readonly DataGridView _changesGrid;
        private readonly Label _emptyLabel;

        public IssueHistoryForm(
            string issueTitle,
            IList<IssueHistoryEntry> history)
        {
            if (history == null)
            {
                throw new ArgumentNullException(nameof(history));
            }

            _history = history;
            _entriesGrid = CreateEntriesGrid();
            _changesGrid = CreateChangesGrid();
            _changesGrid.CellFormatting += FormatStatusChangeCell;
            _emptyLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = "No history has been recorded for this issue yet.",
                TextAlign = ContentAlignment.MiddleCenter,
                Visible = history.Count == 0
            };

            Text = "Issue History - " + issueTitle;
            StartPosition = FormStartPosition.CenterParent;
            Width = 900;
            Height = 560;
            MinimumSize = new Size(700, 420);

            BuildLayout();
            _entriesGrid.DataSource = _history.ToList();
            _entriesGrid.SelectionChanged += (sender, args) => ShowSelectedEntry();
            ShowSelectedEntry();
        }

        private void BuildLayout()
        {
            var splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 250,
                Panel1MinSize = 120,
                Panel2MinSize = 120
            };
            splitContainer.Panel1.Controls.Add(_entriesGrid);
            splitContainer.Panel2.Controls.Add(_changesGrid);

            Controls.Add(splitContainer);
            Controls.Add(_emptyLabel);
        }

        private static DataGridView CreateEntriesGrid()
        {
            var grid = CreateReadOnlyGrid();
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "When (UTC)",
                DataPropertyName = "OccurredAtUtc",
                Width = 190,
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    Format = "yyyy-MM-dd HH:mm:ss 'UTC'"
                }
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Actor",
                DataPropertyName = "Actor",
                Width = 140
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Action",
                DataPropertyName = "Action",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
            });
            return grid;
        }

        private static DataGridView CreateChangesGrid()
        {
            var grid = CreateReadOnlyGrid();
            var missingValueStyle = new DataGridViewCellStyle
            {
                NullValue = "(not set)"
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Field",
                DataPropertyName = "FieldName",
                Width = 170
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Previous value",
                DataPropertyName = "PreviousValue",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                DefaultCellStyle = missingValueStyle
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "New value",
                DataPropertyName = "NewValue",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                DefaultCellStyle = missingValueStyle
            });
            return grid;
        }

        private static DataGridView CreateReadOnlyGrid()
        {
            return new DataGridView
            {
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                Dock = DockStyle.Fill,
                MultiSelect = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
        }

        private static void FormatStatusChangeCell(
            object sender,
            DataGridViewCellFormattingEventArgs args)
        {
            if (args.RowIndex < 0
                || (args.ColumnIndex != 1 && args.ColumnIndex != 2))
            {
                return;
            }

            var grid = (DataGridView)sender;
            var fieldName = grid.Rows[args.RowIndex].Cells[0].Value as string;
            if (!string.Equals(fieldName, "Status", StringComparison.Ordinal)
                || !string.Equals(
                    args.Value as string,
                    IssueStatus.InProgress.ToString(),
                    StringComparison.Ordinal))
            {
                return;
            }

            args.Value = IssueStatusDisplay.GetDisplayName(IssueStatus.InProgress);
            args.FormattingApplied = true;
        }

        private void ShowSelectedEntry()
        {
            var entry = _entriesGrid.CurrentRow == null
                ? null
                : _entriesGrid.CurrentRow.DataBoundItem as IssueHistoryEntry;
            _changesGrid.DataSource = entry == null
                ? null
                : entry.Changes.ToList();
        }
    }
}
