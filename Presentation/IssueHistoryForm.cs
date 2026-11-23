using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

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
            _entriesGrid.CellFormatting += FormatEntryCell;
            _changesGrid = CreateChangesGrid();
            _changesGrid.CellFormatting += FormatStatusChangeCell;
            _emptyLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("History.Empty"),
                TextAlign = ContentAlignment.MiddleCenter,
                Visible = history.Count == 0
            };

            Text = Loc.Format("History.WindowTitle", issueTitle);
            StartPosition = FormStartPosition.CenterParent;
            Width = 900;
            Height = 560;
            MinimumSize = new Size(700, 420);
            UiTheme.ApplyForm(this);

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
                HeaderText = Loc.Get("History.ColWhenLocal"),
                DataPropertyName = "OccurredAtUtc",
                Width = 175
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("History.ColActor"),
                DataPropertyName = "Actor",
                Width = 150
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("History.ColAction"),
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
                NullValue = Loc.Get("Common.None")
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("History.ColField"),
                DataPropertyName = "FieldName",
                Width = 170
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("History.ColPrevious"),
                DataPropertyName = "PreviousValue",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                DefaultCellStyle = missingValueStyle
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = Loc.Get("History.ColNew"),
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

        private static void FormatEntryCell(
            object sender,
            DataGridViewCellFormattingEventArgs args)
        {
            if (args.RowIndex < 0)
            {
                return;
            }

            if (args.ColumnIndex == 0 && args.Value is DateTime occurredUtc)
            {
                args.Value = Loc.FormatLocalDateTime(occurredUtc);
                args.FormattingApplied = true;
                return;
            }

            if (args.ColumnIndex == 2 && args.Value is string action)
            {
                args.Value = Loc.HistoryAction(action);
                args.FormattingApplied = true;
            }
        }

        private static void FormatStatusChangeCell(
            object sender,
            DataGridViewCellFormattingEventArgs args)
        {
            if (args.RowIndex < 0)
            {
                return;
            }

            var grid = (DataGridView)sender;
            if (args.ColumnIndex == 0 && args.Value is string rawField)
            {
                args.Value = Loc.HistoryField(rawField);
                args.FormattingApplied = true;
                return;
            }

            if (args.ColumnIndex != 1 && args.ColumnIndex != 2)
            {
                return;
            }

            var entry = grid.Rows[args.RowIndex].DataBoundItem as IssueHistoryChange;
            var fieldName = entry?.FieldName;
            var val = args.Value as string;
            if (string.IsNullOrEmpty(val))
            {
                return;
            }

            if (string.Equals(fieldName, "Status", StringComparison.Ordinal)
                && Enum.TryParse(val, true, out IssueStatus statusVal))
            {
                args.Value = IssueStatusDisplay.GetDisplayName(statusVal);
                args.FormattingApplied = true;
            }
            else if (string.Equals(fieldName, "Priority", StringComparison.Ordinal)
                && Enum.TryParse(val, true, out IssuePriority priorityVal))
            {
                args.Value = Loc.Priority(priorityVal);
                args.FormattingApplied = true;
            }
            else if (string.Equals(fieldName, "RootCause", StringComparison.Ordinal))
            {
                args.Value = Loc.RootCausePresetLabel(val);
                args.FormattingApplied = true;
            }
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
