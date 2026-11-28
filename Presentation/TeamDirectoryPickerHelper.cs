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
            string clearLabel = null,
            string syncFolder = null)
        {
            if (anchorButton == null)
            {
                return;
            }

            var members = TeamDirectoryService.Load(syncFolder).Members ?? new List<TeamMemberEntry>();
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
            IEnumerable<string> extraKnownNames,
            string syncFolder = null)
        {
            if (anchorButton == null)
            {
                return;
            }

            var dirDoc = TeamDirectoryService.Load(syncFolder);
            var members = dirDoc?.Members ?? new List<TeamMemberEntry>();
            WatcherDisciplineResolver.GetDisciplineOptions(dirDoc, out var populatedDisciplines, out var emptyDisciplines);
            var quickGroups = WatcherDisciplineResolver.GetQuickGroupOptions(members);

            var rawCurrent = getCurrentText != null ? getCurrentText() : string.Empty;
            var currentTokens = WatcherDisciplineResolver.NormalizeWatchersWithGroups(
                Issue.ParseWatchersText(rawCurrent));

            var candidateNames = Issue.NormalizeWatchers(
                    members.Select(m => m?.DisplayName)
                        .Concat(extraKnownNames ?? Array.Empty<string>())
                        .Concat(currentTokens.Where(t => !WatcherDisciplineResolver.TryParseGroupToken(t, out _))))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var menu = PreparePickerMenu(ref menuSlot, stayOpenOnItemClick: true);
            var suppressSync = false;
            var groupEntries = new List<(ToolStripMenuItem Item, DisciplineWatcherOption Option)>();
            var memberEntries = new List<(ToolStripMenuItem Item, string Name, string BaseLabel, TeamMemberEntry Member)>();
            ToolStripMenuItem expandAllItem = null;

            string FindCoveringGroupTag(TeamMemberEntry member, HashSet<string> activeGroupCodes)
            {
                if (member == null || activeGroupCodes == null || activeGroupCodes.Count == 0)
                {
                    return null;
                }

                var disc = WatcherDisciplineResolver.ResolveMemberDisciplineCode(member);
                if (!string.IsNullOrWhiteSpace(disc) && activeGroupCodes.Contains(disc))
                {
                    return WatcherDisciplineResolver.FormatTag(disc);
                }

                if (activeGroupCodes.Contains(WatcherDisciplineResolver.AllMepGroupCode)
                    && WatcherDisciplineResolver.AllMepDisciplineCodes.Contains(disc))
                {
                    return WatcherDisciplineResolver.FormatTag(WatcherDisciplineResolver.AllMepGroupCode);
                }

                if (activeGroupCodes.Contains(WatcherDisciplineResolver.AdminsGroupCode) && member.IsAdmin)
                {
                    return WatcherDisciplineResolver.FormatTag(WatcherDisciplineResolver.AdminsGroupCode);
                }

                return null;
            }

            void RefreshAllStates()
            {
                if (suppressSync)
                {
                    return;
                }

                suppressSync = true;
                try
                {
                    var latestRaw = getCurrentText != null ? getCurrentText() : string.Empty;
                    var latestTokens = WatcherDisciplineResolver.NormalizeWatchersWithGroups(
                        Issue.ParseWatchersText(latestRaw));
                    var activeGroupCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var explicitMembers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var tok in latestTokens)
                    {
                        if (WatcherDisciplineResolver.TryParseGroupToken(tok, out var code))
                        {
                            activeGroupCodes.Add(code);
                        }
                        else
                        {
                            explicitMembers.Add(tok);
                        }
                    }

                    foreach (var entry in groupEntries)
                    {
                        entry.Item.Checked = activeGroupCodes.Contains(entry.Option.Code);
                    }

                    foreach (var entry in memberEntries)
                    {
                        entry.Item.Checked = explicitMembers.Contains(entry.Name);
                        var coveringTag = FindCoveringGroupTag(entry.Member, activeGroupCodes);
                        entry.Item.Text = coveringTag != null
                            ? entry.BaseLabel + "  (" + Loc.Format("WatcherPicker.CoveredViaFormat", coveringTag) + ")"
                            : entry.BaseLabel;
                    }

                    if (expandAllItem != null)
                    {
                        expandAllItem.Enabled = activeGroupCodes.Any(code =>
                            WatcherDisciplineResolver.ResolveMembersForGroup(code, members).Count > 0);
                    }
                }
                finally
                {
                    suppressSync = false;
                }
            }

            void ToggleGroupTag(string groupCode, bool isChecked)
            {
                var latestRaw = getCurrentText != null ? getCurrentText() : string.Empty;
                var latestTokens = WatcherDisciplineResolver.NormalizeWatchersWithGroups(
                    Issue.ParseWatchersText(latestRaw));
                var updated = new List<string>();
                foreach (var tok in latestTokens)
                {
                    if (WatcherDisciplineResolver.TryParseGroupToken(tok, out var parsed)
                        && string.Equals(parsed, groupCode, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    updated.Add(tok);
                }

                if (isChecked)
                {
                    updated.Add(WatcherDisciplineResolver.FormatTag(groupCode));
                }

                var normalized = WatcherDisciplineResolver.NormalizeWatchersWithGroups(updated);
                setUpdatedText?.Invoke(string.Join("; ", normalized));
                RefreshAllStates();
            }

            void ToggleIndividualMember(string memberName, bool isChecked)
            {
                var latestRaw = getCurrentText != null ? getCurrentText() : string.Empty;
                var latestTokens = WatcherDisciplineResolver.NormalizeWatchersWithGroups(
                    Issue.ParseWatchersText(latestRaw));
                var updated = new List<string>();
                foreach (var tok in latestTokens)
                {
                    if (!WatcherDisciplineResolver.TryParseGroupToken(tok, out _)
                        && string.Equals(tok, memberName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    updated.Add(tok);
                }

                if (isChecked)
                {
                    updated.Add(memberName);
                }

                var normalized = WatcherDisciplineResolver.NormalizeWatchersWithGroups(updated);
                setUpdatedText?.Invoke(string.Join("; ", normalized));
                RefreshAllStates();
            }

            ToolStripMenuItem BuildGroupCheckItem(DisciplineWatcherOption opt)
            {
                var tag = WatcherDisciplineResolver.FormatTag(opt.Code);
                var label = string.IsNullOrWhiteSpace(opt.Title)
                    ? $"{tag} ({opt.MemberCount})"
                    : $"{tag} — {opt.Title} ({opt.MemberCount})";
                var item = new ToolStripMenuItem(label)
                {
                    CheckOnClick = true,
                    ToolTipText = opt.MemberCount > 0
                        ? string.Join(", ", opt.Members.Select(m => m.DisplayName.Trim()))
                        : Loc.Get("WatcherPicker.WaitingForMembers")
                };
                item.CheckedChanged += (s, e) =>
                {
                    if (suppressSync)
                    {
                        return;
                    }

                    ToggleGroupTag(opt.Code, item.Checked);
                };
                groupEntries.Add((item, opt));
                return item;
            }

            var populatedQuickGroups = quickGroups.Where(g => g.MemberCount > 0).ToList();
            var emptyQuickGroups = quickGroups.Where(g => g.MemberCount == 0).ToList();
            var hasTopGroups = populatedDisciplines.Count > 0 || populatedQuickGroups.Count > 0;

            // 1. Populated Disciplines (Dynamic [CODE] tags) — placed first without a disabled row at index 0
            foreach (var opt in populatedDisciplines)
            {
                menu.Items.Add(BuildGroupCheckItem(opt));
            }

            // 2. Populated Quick Groups ([ALL-MEP], [ADMINS])
            if (populatedQuickGroups.Count > 0)
            {
                if (populatedDisciplines.Count > 0)
                {
                    menu.Items.Add(new ToolStripSeparator());
                }

                foreach (var qg in populatedQuickGroups)
                {
                    menu.Items.Add(BuildGroupCheckItem(qg));
                }
            }

            // 3. Individual Members (placed right at index 0 when no populated groups exist yet)
            if (hasTopGroups)
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripMenuItem(Loc.Get("WatcherPicker.SectionMembers"))
                {
                    Enabled = false,
                    Font = UiTheme.MicroBoldFont
                });
            }

            if (candidateNames.Count == 0 && !hasTopGroups)
            {
                menu.Items.Add(new ToolStripMenuItem(
                    Loc.Text("No team names found yet — type names above.", "ยังไม่มีรายชื่อในโปรเจกต์ — พิมพ์ชื่อในช่องด้านซ้ายได้โดยตรง"))
                {
                    Enabled = false
                });
            }
            else
            {
                foreach (var candidate in candidateNames)
                {
                    var name = candidate;
                    var matchedMember = TeamDirectoryService.FindMemberByToken(members, name);
                    var baseLabel = matchedMember != null
                        ? TeamDirectoryService.FormatMemberPickerLabel(matchedMember)
                        : name;

                    var item = new ToolStripMenuItem(baseLabel)
                    {
                        CheckOnClick = true
                    };
                    item.CheckedChanged += (s, e) =>
                    {
                        if (suppressSync)
                        {
                            return;
                        }

                        ToggleIndividualMember(name, item.Checked);
                    };
                    memberEntries.Add((item, name, baseLabel, matchedMember));
                    menu.Items.Add(item);
                }
            }

            // 4. Hybrid Expand Submenu & Additional (0-member) Disciplines / Quick Groups
            var expandableGroups = populatedDisciplines
                .Concat(populatedQuickGroups)
                .ToList();
            if (expandableGroups.Count > 0 || emptyDisciplines.Count > 0 || emptyQuickGroups.Count > 0)
            {
                menu.Items.Add(new ToolStripSeparator());
            }

            if (expandableGroups.Count > 0)
            {
                var expandSubmenu = new ToolStripMenuItem(Loc.Get("WatcherPicker.ExpandSubmenu"));
                expandAllItem = new ToolStripMenuItem(Loc.Get("WatcherPicker.ExpandAllSelected"));
                expandAllItem.Click += (s, e) =>
                {
                    var latestRaw = getCurrentText != null ? getCurrentText() : string.Empty;
                    var expanded = WatcherDisciplineResolver.ExpandGroupTokensToMembers(
                        Issue.ParseWatchersText(latestRaw),
                        null,
                        members);
                    setUpdatedText?.Invoke(string.Join("; ", expanded));
                    RefreshAllStates();
                };
                expandSubmenu.DropDownItems.Add(expandAllItem);
                expandSubmenu.DropDownItems.Add(new ToolStripSeparator());

                foreach (var opt in expandableGroups)
                {
                    var capturedCode = opt.Code;
                    var tag = WatcherDisciplineResolver.FormatTag(capturedCode);
                    var expandItem = new ToolStripMenuItem(
                        Loc.Format("WatcherPicker.ExpandSingleFormat", tag, opt.MemberCount))
                    {
                        ToolTipText = string.Join(", ", opt.Members.Select(m => m.DisplayName.Trim()))
                    };
                    expandItem.Click += (s, e) =>
                    {
                        var latestRaw = getCurrentText != null ? getCurrentText() : string.Empty;
                        var expanded = WatcherDisciplineResolver.ExpandGroupTokensToMembers(
                            Issue.ParseWatchersText(latestRaw),
                            capturedCode,
                            members);
                        setUpdatedText?.Invoke(string.Join("; ", expanded));
                        RefreshAllStates();
                    };
                    expandSubmenu.DropDownItems.Add(expandItem);
                }

                menu.Items.Add(expandSubmenu);
            }

            if (emptyDisciplines.Count > 0 || emptyQuickGroups.Count > 0)
            {
                var moreEmptyItem = new ToolStripMenuItem(Loc.Get("WatcherPicker.MoreEmptyDisciplines"));
                moreEmptyItem.DropDown.Closing += (s, e) =>
                {
                    if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
                    {
                        e.Cancel = true;
                    }
                };
                foreach (var opt in emptyQuickGroups.Concat(emptyDisciplines))
                {
                    moreEmptyItem.DropDownItems.Add(BuildGroupCheckItem(opt));
                }

                menu.Items.Add(moreEmptyItem);
            }

            // 5. Clear All Watchers
            menu.Items.Add(new ToolStripSeparator());
            var clearItem = new ToolStripMenuItem(Loc.Get("WatcherPicker.ClearAll"));
            clearItem.Click += (s, e) =>
            {
                setUpdatedText?.Invoke(string.Empty);
                RefreshAllStates();
            };
            menu.Items.Add(clearItem);

            RefreshAllStates();
            menu.Show(anchorButton, new Point(0, anchorButton.Height));
        }
    }
}
