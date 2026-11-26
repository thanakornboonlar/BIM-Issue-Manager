using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Attaches an @Mention Team Directory autocomplete popup to any WinForms TextBox
    /// (shared across Navisworks comment composer and Revit quick-reply composer).
    /// </summary>
    internal sealed class MentionAutocompleteHelper : IDisposable
    {
        private sealed class MentionSuggestion
        {
            public TeamMemberEntry Member { get; set; }
            public string DisplayLine { get; set; }
            public override string ToString() => DisplayLine;
        }

        private readonly TextBox _textBox;
        private readonly Func<string> _syncFolderProvider;
        private readonly ToolStripDropDown _dropDown;
        private readonly ToolStripControlHost _host;
        private readonly Panel _container;
        private readonly Label _headerLabel;
        private readonly ListBox _listBox;

        private bool _disposed;
        private bool _suppressTextEvents;
        private int _activeAtIndex = -1;
        private int _activeCaretIndex = -1;

        public MentionAutocompleteHelper(TextBox textBox, Func<string> syncFolderProvider = null)
        {
            _textBox = textBox ?? throw new ArgumentNullException(nameof(textBox));
            _syncFolderProvider = syncFolderProvider;

            _listBox = new ListBox
            {
                BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                IntegralHeight = false,
                ItemHeight = 24,
                DrawMode = DrawMode.OwnerDrawFixed
            };
            _listBox.DrawItem += ListBox_DrawItem;
            _listBox.Click += (s, e) => CommitSelectedSuggestion();
            _listBox.DoubleClick += (s, e) => CommitSelectedSuggestion();

            _headerLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                BackColor = UiTheme.SurfaceAlt,
                ForeColor = UiTheme.Ink2,
                Font = UiTheme.MicroBoldFont,
                Padding = new Padding(8, 0, 8, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = Loc.Get("Mention.PopupHeader"),
                UseMnemonic = false
            };

            _container = new Panel
            {
                Size = new Size(300, 168),
                BackColor = UiTheme.Surface,
                Padding = new Padding(1)
            };
            _container.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.LineStrong))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _container.Width - 1, _container.Height - 1);
                }
            };
            _container.Controls.Add(_listBox);
            _container.Controls.Add(_headerLabel);

            _host = new ToolStripControlHost(_container)
            {
                AutoSize = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            _dropDown = new ToolStripDropDown
            {
                AutoClose = true,
                DropShadowEnabled = true,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            _dropDown.Items.Add(_host);

            _textBox.TextChanged += TextBox_TextChanged;
            _textBox.KeyDown += TextBox_KeyDown;
            _textBox.Disposed += (s, e) => Dispose();
        }

        internal bool IsPopupOpen => _dropDown != null && !_dropDown.IsDisposed && _dropDown.Visible;

        private void TextBox_TextChanged(object sender, EventArgs e)
        {
            if (_disposed || _suppressTextEvents)
            {
                return;
            }

            EvaluateTrigger();
        }

        private void TextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (_disposed || !IsPopupOpen || _listBox.Items.Count == 0)
            {
                return;
            }

            if (e.KeyCode == Keys.Down)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                var next = Math.Min(_listBox.Items.Count - 1, _listBox.SelectedIndex + 1);
                _listBox.SelectedIndex = next;
            }
            else if (e.KeyCode == Keys.Up)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                var prev = Math.Max(0, _listBox.SelectedIndex - 1);
                _listBox.SelectedIndex = prev;
            }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Tab)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                CommitSelectedSuggestion();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                HidePopup();
            }
        }

        private void EvaluateTrigger()
        {
            var text = _textBox.Text ?? string.Empty;
            var caret = Math.Max(0, Math.Min(_textBox.SelectionStart, text.Length));
            if (caret == 0 || text.IndexOf('@') < 0)
            {
                HidePopup();
                return;
            }

            var scan = caret - 1;
            var atIndex = -1;
            while (scan >= 0)
            {
                var ch = text[scan];
                if (ch == '@')
                {
                    if (scan == 0 || char.IsWhiteSpace(text[scan - 1]))
                    {
                        atIndex = scan;
                    }
                    break;
                }

                if (ch == '\r' || ch == '\n')
                {
                    break;
                }

                // Allow single space when typing multi-word member names, but stop if more than 30 chars back.
                if (caret - scan > 32)
                {
                    break;
                }

                scan--;
            }

            if (atIndex < 0)
            {
                HidePopup();
                return;
            }

            var query = text.Substring(atIndex + 1, caret - atIndex - 1);
            var folder = _syncFolderProvider != null ? _syncFolderProvider() : null;
            IList<TeamMemberEntry> members;
            try
            {
                members = TeamDirectoryService.Load(folder)?.Members ?? new List<TeamMemberEntry>();
            }
            catch
            {
                members = Array.Empty<TeamMemberEntry>();
            }

            var matches = members
                .Where(m => m != null && !string.IsNullOrWhiteSpace(m.DisplayName))
                .Where(m =>
                    string.IsNullOrEmpty(query)
                    || m.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || (!string.IsNullOrWhiteSpace(m.DisciplineCode) && m.DisciplineCode.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (!string.IsNullOrWhiteSpace(m.Role) && m.Role.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                .Take(8)
                .ToList();

            if (matches.Count == 0)
            {
                HidePopup();
                return;
            }

            _activeAtIndex = atIndex;
            _activeCaretIndex = caret;

            _listBox.BeginUpdate();
            _listBox.Items.Clear();
            foreach (var member in matches)
            {
                var badge = string.IsNullOrWhiteSpace(member.DisciplineCode)
                    ? member.DisplayName
                    : member.DisplayName + "  [" + member.DisciplineCode + "]";
                if (!string.IsNullOrWhiteSpace(member.Role))
                {
                    badge += " · " + member.Role;
                }

                _listBox.Items.Add(new MentionSuggestion
                {
                    Member = member,
                    DisplayLine = "@" + badge
                });
            }
            _listBox.SelectedIndex = 0;
            _listBox.EndUpdate();

            _headerLabel.Text = Loc.Get("Mention.PopupHeader");
            var desiredHeight = Math.Min(216, 26 + (matches.Count * _listBox.ItemHeight) + 4);
            var desiredWidth = Math.Max(260, Math.Min(380, _textBox.Width));
            _container.Size = new Size(desiredWidth, desiredHeight);
            _host.Size = _container.Size;

            if (!IsPopupOpen && _textBox.IsHandleCreated && !_textBox.IsDisposed)
            {
                _dropDown.Show(_textBox, new Point(0, -desiredHeight - 2));
                _textBox.Focus();
            }
        }

        private void CommitSelectedSuggestion()
        {
            if (_disposed || !(_listBox.SelectedItem is MentionSuggestion chosen) || chosen.Member == null)
            {
                HidePopup();
                return;
            }

            var text = _textBox.Text ?? string.Empty;
            var start = Math.Max(0, Math.Min(_activeAtIndex, text.Length));
            var end = Math.Max(start, Math.Min(_activeCaretIndex, text.Length));
            var insertion = "@" + chosen.Member.DisplayName.Trim() + " ";

            _suppressTextEvents = true;
            try
            {
                _textBox.Text = text.Substring(0, start) + insertion + text.Substring(end);
                var nextCaret = start + insertion.Length;
                _textBox.SelectionStart = nextCaret;
                _textBox.SelectionLength = 0;
            }
            finally
            {
                _suppressTextEvents = false;
            }

            HidePopup();
            _textBox.Focus();
        }

        private void HidePopup()
        {
            _activeAtIndex = -1;
            _activeCaretIndex = -1;
            if (IsPopupOpen)
            {
                try { _dropDown.Close(ToolStripDropDownCloseReason.AppFocusChange); } catch { }
            }
        }

        private void ListBox_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _listBox.Items.Count)
            {
                return;
            }

            var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            var bg = selected ? UiTheme.BrandSoft : UiTheme.Surface;
            var fg = selected ? UiTheme.BrandDark : UiTheme.Ink;
            using (var brush = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }

            var itemText = _listBox.Items[e.Index]?.ToString() ?? string.Empty;
            var textRect = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top, Math.Max(10, e.Bounds.Width - 16), e.Bounds.Height);
            TextRenderer.DrawText(
                e.Graphics,
                itemText,
                selected ? UiTheme.SmallBoldFont : UiTheme.SmallFont,
                textRect,
                fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                _textBox.TextChanged -= TextBox_TextChanged;
                _textBox.KeyDown -= TextBox_KeyDown;
            }
            catch
            {
            }

            try { _dropDown?.Dispose(); } catch { }
        }
    }
}
