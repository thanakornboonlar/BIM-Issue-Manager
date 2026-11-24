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
    /// Shared Team Directory picker buttons, inline wrappers, and dropdown menus for Navisworks WinForms dialogs.
    /// </summary>
    internal static class TeamDirectoryPickerHelper
    {
        private sealed class StayOpenClosingTag
        {
            public bool StayOpen { get; set; }
        }

        public static Button CreatePickButton(string localizationKey = "Editor.WatchersPick", int height = 23)
        {
            var resolvedKey = string.IsNullOrWhiteSpace(localizationKey)
                ? "Editor.WatchersPick"
                : localizationKey;
            var btn = new Button
            {
                Text = Loc.Get(resolvedKey),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(btn);
            btn.UseMnemonic = false;
            btn.AutoSize = true;
            btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btn.Padding = new Padding(8, 0, 8, 0);
            btn.MinimumSize = new Size(48, height);
            btn.MaximumSize = new Size(500, height);
            btn.Height = height;
            return btn;
        }

        public static TableLayoutPanel WrapInputWithPickButton(
            Control input,
            Button pickButton,
            Color backColor)
        {
            if (input == null)
            {
                throw new ArgumentNullException(nameof(input));
            }

            if (pickButton == null)
            {
                throw new ArgumentNullException(nameof(pickButton));
            }

            var preferredH = input is TextBoxBase tb ? tb.PreferredHeight : input.PreferredSize.Height;
            var targetHeight = preferredH > 0 ? preferredH : 23;
            pickButton.MinimumSize = new Size(48, targetHeight);
            pickButton.MaximumSize = new Size(500, targetHeight);
            pickButton.Height = targetHeight;

            input.Dock = DockStyle.None;
            input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            input.Margin = new Padding(0, 0, 6, 0);

            pickButton.Dock = DockStyle.None;
            pickButton.Anchor = AnchorStyles.Left;
            pickButton.Margin = Padding.Empty;

            input.SizeChanged += (s, e) =>
            {
                if (input.Height > 0 && pickButton.Height != input.Height)
                {
                    pickButton.MinimumSize = new Size(48, input.Height);
                    pickButton.MaximumSize = new Size(500, input.Height);
                    pickButton.Height = input.Height;
                }
            };

            var row = new TableLayoutPanel
            {
                BackColor = backColor,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                RowCount = 1
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            row.Controls.Add(input, 0, 0);
            row.Controls.Add(pickButton, 1, 0);
            return row;
        }

        public static ContextMenuStrip PreparePickerMenu(
            ref ContextMenuStrip menu,
            bool stayOpenOnItemClick = false)
        {
            if (menu != null && !menu.IsDisposed)
            {
                if (menu.Visible)
                {
                    menu.Close();
                }

                for (var i = menu.Items.Count - 1; i >= 0; i--)
                {
                    var oldItem = menu.Items[i];
                    menu.Items.RemoveAt(i);
                    oldItem.Dispose();
                }
            }
            else
            {
                menu = new ContextMenuStrip
                {
                    Font = UiTheme.BodyFont,
                    ShowImageMargin = true
                };
                var tag = new StayOpenClosingTag { StayOpen = stayOpenOnItemClick };
                menu.Tag = tag;
                menu.Closing += (s, e) =>
                {
                    if (s is ContextMenuStrip cms
                        && cms.Tag is StayOpenClosingTag cfg
                        && cfg.StayOpen
                        && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
                    {
                        e.Cancel = true;
                    }
                };
            }

            if (menu.Tag is StayOpenClosingTag existingTag)
            {
                existingTag.StayOpen = stayOpenOnItemClick;
            }

            return menu;
        }

        public static void ShowSingleMemberPicker(
            ref ContextMenuStrip menuSlot,
            Control anchorButton,
            string currentValue,
            IEnumerable<string> extraKnownNames,
            Action<TeamMemberEntry, string> onSelected,
            bool includeClearOption = false,
            string clearLabel = null)
        {
            if (anchorButton == null)
            {
                return;
            }

            var members = TeamDirectoryService.Load().Members ?? new List<TeamMemberEntry>();
            var names = Issue.NormalizeWatchers(
                members.Select(m => m?.DisplayName).Concat(extraKnownNames ?? Array.Empty<string>()))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var menu = PreparePickerMenu(ref menuSlot, stayOpenOnItemClick: false);
            var trimmedCurrent = (currentValue ?? string.Empty).Trim();

            if (includeClearOption)
            {
                var clearItem = new ToolStripMenuItem(
                    string.IsNullOrWhiteSpace(clearLabel) ? Loc.Get("Common.Unassigned") : clearLabel)
                {
                    Checked = trimmedCurrent.Length == 0
                };
                clearItem.Click += (s, e) => onSelected?.Invoke(null, string.Empty);
                menu.Items.Add(clearItem);
                if (names.Count > 0)
                {
                    menu.Items.Add(new ToolStripSeparator());
                }
            }

            if (names.Count == 0 && !includeClearOption)
            {
                menu.Items.Add(new ToolStripMenuItem(
                    Loc.Text("No team members yet — type name directly.", "ยังไม่มีรายชื่อในทำเนียบทีม — พิมพ์ชื่อได้โดยตรง"))
                {
                    Enabled = false
                });
            }
            else
            {
                foreach (var candidate in names)
                {
                    var name = candidate;
                    var matchedMember = TeamDirectoryService.FindMemberByToken(members, name);
                    var label = matchedMember != null
                        ? TeamDirectoryService.FormatMemberPickerLabel(matchedMember)
                        : name;

                    var item = new ToolStripMenuItem(label)
                    {
                        Checked = string.Equals(trimmedCurrent, name, StringComparison.OrdinalIgnoreCase)
                    };
                    item.Click += (s, e) => onSelected?.Invoke(matchedMember, name);
                    menu.Items.Add(item);
                }
            }

            menu.Show(anchorButton, new Point(0, anchorButton.Height));
        }

        public static void ShowMultiMemberPicker(
            ref ContextMenuStrip menuSlot,
            Control anchorButton,
            Func<string> getCurrentText,
            Action<string> setUpdatedText,
            IEnumerable<string> extraKnownNames)
        {
            if (anchorButton == null)
            {
                return;
            }

            var members = TeamDirectoryService.Load().Members ?? new List<TeamMemberEntry>();
            var rawCurrent = getCurrentText != null ? getCurrentText() : string.Empty;
            var currentWatchers = new HashSet<string>(
                Issue.ParseWatchersText(rawCurrent),
                StringComparer.OrdinalIgnoreCase);
            var candidates = Issue.NormalizeWatchers(
                members.Select(m => m?.DisplayName)
                    .Concat(extraKnownNames ?? Array.Empty<string>())
                    .Concat(currentWatchers))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var menu = PreparePickerMenu(ref menuSlot, stayOpenOnItemClick: true);
            if (candidates.Count == 0)
            {
                menu.Items.Add(new ToolStripMenuItem(
                    Loc.Text("No team names found yet — type names above.", "ยังไม่มีรายชื่อในโปรเจกต์ — พิมพ์ชื่อในช่องด้านซ้ายได้โดยตรง"))
                {
                    Enabled = false
                });
            }
            else
            {
                foreach (var candidate in candidates)
                {
                    var name = candidate;
                    var matchedMember = TeamDirectoryService.FindMemberByToken(members, name);
                    var label = matchedMember != null
                        ? TeamDirectoryService.FormatMemberPickerLabel(matchedMember)
                        : name;

                    var item = new ToolStripMenuItem(label)
                    {
                        Checked = currentWatchers.Contains(name),
                        CheckOnClick = true
                    };
                    item.CheckedChanged += (s, e) =>
                    {
                        var latestRaw = getCurrentText != null ? getCurrentText() : string.Empty;
                        var updated = new HashSet<string>(
                            Issue.ParseWatchersText(latestRaw),
                            StringComparer.OrdinalIgnoreCase);
                        if (item.Checked)
                        {
                            updated.Add(name);
                        }
                        else
                        {
                            updated.Remove(name);
                        }

                        var ordered = Issue.NormalizeWatchers(
                            Issue.ParseWatchersText(latestRaw)
                                .Where(updated.Contains)
                                .Concat(updated));
                        setUpdatedText?.Invoke(string.Join("; ", ordered));
                    };
                    menu.Items.Add(item);
                }
            }

            menu.Show(anchorButton, new Point(0, anchorButton.Height));
        }
    }
}
