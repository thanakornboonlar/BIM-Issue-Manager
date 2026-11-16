using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class SettingsForm : Form
    {
        private AppLanguage _selectedLanguage;
        private DateCalendarMode _selectedDateMode;
        private bool _updatingLanguageSelection;

        private Panel _englishCard;
        private Panel _thaiCard;
        private RadioButton _englishRadio;
        private RadioButton _thaiRadio;
        private RadioButton _gregorianRadio;
        private RadioButton _thaiBeRadio;
        private Label _headingLabel;
        private Label _subheadingLabel;
        private Label _langSectionLabel;
        private Label _dateSectionLabel;
        private Label _previewSectionLabel;
        private PillLabel _previewStatusPill;
        private PillLabel _previewPriorityPill;
        private Label _previewMetaLabel;
        private Label _noteLabel;
        private Button _saveButton;
        private Button _cancelButton;

        public AppSettings ResultSettings { get; private set; }

        public SettingsForm()
        {
            AppSettings current = Loc.GetCurrentSettings();
            _selectedLanguage = current.Language;
            _selectedDateMode = current.DateCalendarMode;

            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Width = 620;
            Height = 540;
            DoubleBuffered = true;
            UiTheme.ApplyForm(this);

            BuildLayout();
            UpdatePreviewAndLabels();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 14, 16, 14),
                RowCount = 6
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 128f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 92f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 98f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));

            // 0. Header
            var headerPanel = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                RowCount = 2
            };
            headerPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            headerPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _headingLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.HeadingFont,
                ForeColor = UiTheme.Ink,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            _subheadingLabel = new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            headerPanel.Controls.Add(_headingLabel, 0, 0);
            headerPanel.Controls.Add(_subheadingLabel, 0, 1);

            // 1. Language section
            var langCard = CreateSectionCard(out _langSectionLabel, out TableLayoutPanel langContainer);
            var langColumns = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 0),
                RowCount = 1
            };
            langColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            langColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            langColumns.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _englishCard = CreateLanguageOptionCard(
                "English",
                "Standard English interface for BIM coordination.",
                isRight: false,
                onSelect: () => SelectLanguage(AppLanguage.English),
                out _englishRadio);
            _thaiCard = CreateLanguageOptionCard(
                "ภาษาไทย (Thai)",
                "แสดงเมนู หน้าต่าง ตาราง และแดชบอร์ดเป็นภาษาไทย",
                isRight: true,
                onSelect: () => SelectLanguage(AppLanguage.Thai),
                out _thaiRadio);

            _updatingLanguageSelection = true;
            try
            {
                _englishRadio.Checked = _selectedLanguage == AppLanguage.English;
                _thaiRadio.Checked = _selectedLanguage == AppLanguage.Thai;
            }
            finally
            {
                _updatingLanguageSelection = false;
            }

            _englishRadio.CheckedChanged += (sender, args) =>
            {
                if (!_updatingLanguageSelection && _englishRadio.Checked)
                {
                    SelectLanguage(AppLanguage.English);
                }
            };
            _thaiRadio.CheckedChanged += (sender, args) =>
            {
                if (!_updatingLanguageSelection && _thaiRadio.Checked)
                {
                    SelectLanguage(AppLanguage.Thai);
                }
            };

            langColumns.Controls.Add(_englishCard, 0, 0);
            langColumns.Controls.Add(_thaiCard, 1, 0);
            langContainer.Controls.Add(langColumns, 0, 1);

            // 2. Date calendar mode section
            var dateCard = CreateSectionCard(out _dateSectionLabel, out TableLayoutPanel dateContainer);
            var dateStack = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 0),
                RowCount = 2
            };
            dateStack.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            dateStack.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            _gregorianRadio = new RadioButton
            {
                AutoSize = true,
                Checked = _selectedDateMode == DateCalendarMode.GregorianCE,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _thaiBeRadio = new RadioButton
            {
                AutoSize = true,
                Checked = _selectedDateMode == DateCalendarMode.ThaiSystemBE,
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };
            _gregorianRadio.CheckedChanged += (sender, args) =>
            {
                if (_gregorianRadio.Checked)
                {
                    _selectedDateMode = DateCalendarMode.GregorianCE;
                    UpdatePreviewAndLabels();
                }
            };
            _thaiBeRadio.CheckedChanged += (sender, args) =>
            {
                if (_thaiBeRadio.Checked)
                {
                    _selectedDateMode = DateCalendarMode.ThaiSystemBE;
                    UpdatePreviewAndLabels();
                }
            };
            dateStack.Controls.Add(_gregorianRadio, 0, 0);
            dateStack.Controls.Add(_thaiBeRadio, 0, 1);
            dateContainer.Controls.Add(dateStack, 0, 1);

            // 3. Live preview section
            var previewCard = CreateSectionCard(out _previewSectionLabel, out TableLayoutPanel previewContainer);
            var previewFlow = new FlowLayoutPanel
            {
                AutoSize = false,
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 4, 0, 0),
                Padding = new Padding(10, 8, 10, 6),
                WrapContents = true
            };
            _previewStatusPill = new PillLabel { Margin = new Padding(0, 1, 6, 0) };
            _previewPriorityPill = new PillLabel { Margin = new Padding(0, 1, 10, 0) };
            _previewMetaLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 3, 0, 0),
                UseMnemonic = false
            };
            previewFlow.Controls.Add(_previewStatusPill);
            previewFlow.Controls.Add(_previewPriorityPill);
            previewFlow.Controls.Add(_previewMetaLabel);
            previewContainer.Controls.Add(previewFlow, 0, 1);

            // 4. Note
            _noteLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(2, 4, 2, 0),
                TextAlign = ContentAlignment.TopLeft,
                UseMnemonic = false
            };

            // 5. Buttons
            var buttonFlow = new FlowLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                Padding = new Padding(0, 4, 0, 0),
                WrapContents = false
            };
            _saveButton = new Button
            {
                AutoSize = true,
                DialogResult = DialogResult.OK,
                MinimumSize = new Size(92, 28)
            };
            UiTheme.StylePrimaryButton(_saveButton);
            _saveButton.Click += (sender, args) =>
            {
                ResultSettings = new AppSettings
                {
                    Language = _selectedLanguage,
                    DateCalendarMode = _selectedDateMode
                };
                Loc.ApplySettings(ResultSettings, persist: true);
                DialogResult = DialogResult.OK;
                Close();
            };

            _cancelButton = new Button
            {
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
                Margin = new Padding(0, 1, 8, 1),
                MinimumSize = new Size(86, 28)
            };
            UiTheme.StyleActionButton(_cancelButton);

            buttonFlow.Controls.Add(_saveButton);
            buttonFlow.Controls.Add(_cancelButton);

            AcceptButton = _saveButton;
            CancelButton = _cancelButton;

            root.Controls.Add(headerPanel, 0, 0);
            root.Controls.Add(langCard, 0, 1);
            root.Controls.Add(dateCard, 0, 2);
            root.Controls.Add(previewCard, 0, 3);
            root.Controls.Add(_noteLabel, 0, 4);
            root.Controls.Add(buttonFlow, 0, 5);

            Controls.Add(root);
        }

        private static Control CreateSectionCard(
            out Label captionLabel,
            out TableLayoutPanel innerLayout)
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0),
                Padding = new Padding(12, 8, 12, 8)
            };
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 18f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            captionLabel = UiTheme.CreateFieldCaption(string.Empty);
            captionLabel.UseMnemonic = false;
            layout.Controls.Add(captionLabel, 0, 0);
            card.Controls.Add(layout);

            innerLayout = layout;
            return card;
        }

        private static Panel CreateLanguageOptionCard(
            string title,
            string subtitle,
            bool isRight,
            Action onSelect,
            out RadioButton radio)
        {
            var panel = new BufferedPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Cursor = Cursors.Hand,
                Dock = DockStyle.Fill,
                Margin = new Padding(isRight ? 5 : 0, 2, isRight ? 0 : 5, 2),
                Padding = new Padding(10, 8, 10, 8)
            };

            var r = new RadioButton
            {
                AutoSize = true,
                BackColor = Color.Transparent,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                Location = new Point(10, 8),
                Text = title,
                UseMnemonic = false
            };
            var desc = new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                BackColor = Color.Transparent,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Location = new Point(28, 32),
                Size = new Size(195, 36),
                Text = subtitle,
                UseMnemonic = false
            };

            panel.Paint += (sender, args) =>
            {
                var rect = new Rectangle(0, 0, panel.ClientSize.Width - 1, panel.ClientSize.Height - 1);
                if (rect.Width > 4 && rect.Height > 4)
                {
                    using (var path = UiTheme.CreateRoundedRectangle(rect, 6))
                    using (var pen = new Pen(r.Checked ? UiTheme.Brand : UiTheme.Line))
                    {
                        args.Graphics.DrawPath(pen, path);
                    }
                }
            };

            panel.Resize += (sender, args) =>
            {
                desc.Width = Math.Max(80, panel.ClientSize.Width - 36);
            };
            desc.Click += (sender, args) => onSelect?.Invoke();
            panel.Click += (sender, args) => onSelect?.Invoke();

            panel.Controls.Add(r);
            panel.Controls.Add(desc);
            radio = r;
            return panel;
        }

        private void SelectLanguage(AppLanguage language)
        {
            if (_updatingLanguageSelection)
            {
                return;
            }

            _updatingLanguageSelection = true;
            try
            {
                _selectedLanguage = language;
                bool isThai = language == AppLanguage.Thai;
                if (_englishRadio.Checked != !isThai)
                {
                    _englishRadio.Checked = !isThai;
                }

                if (_thaiRadio.Checked != isThai)
                {
                    _thaiRadio.Checked = isThai;
                }

                UpdatePreviewAndLabels();
            }
            finally
            {
                _updatingLanguageSelection = false;
            }
        }

        private void UpdatePreviewAndLabels()
        {
            bool thai = _selectedLanguage == AppLanguage.Thai;
            var dict = thai ? StringsTh.All : StringsEn.All;

            Text = dict["Settings.WindowTitle"];
            _headingLabel.Text = dict["Settings.Heading"];
            _subheadingLabel.Text = dict["Settings.Subheading"];
            _langSectionLabel.Text = dict["Settings.LanguageSection"];
            _dateSectionLabel.Text = dict["Settings.DateSection"];
            _previewSectionLabel.Text = dict["Settings.PreviewSection"];
            _gregorianRadio.Text = dict["Settings.DateGregorian"];
            _thaiBeRadio.Text = dict["Settings.DateThaiBE"];
            _noteLabel.Text = dict["Settings.CompatibilityNote"];
            _saveButton.Text = dict["Common.Save"];
            _cancelButton.Text = dict["Common.Cancel"];

            _englishCard.BackColor = !thai ? UiTheme.BrandSoft : UiTheme.SurfaceAlt;
            _thaiCard.BackColor = thai ? UiTheme.BrandSoft : UiTheme.SurfaceAlt;

            string statusText = dict["Enum.Status.InProgress"];
            string priorityText = dict["Enum.Priority.High"];
            _previewStatusPill.SetPill(
                statusText,
                UiTheme.GetStatusForeColor(IssueStatus.InProgress),
                UiTheme.GetStatusBackColor(IssueStatus.InProgress));
            _previewPriorityPill.SetPill(
                priorityText,
                UiTheme.GetPriorityForeColor(IssuePriority.High),
                UiTheme.GetPriorityBackColor(IssuePriority.High));

            DateTime sampleDate = DateTime.Today;
            int year = _selectedDateMode == DateCalendarMode.ThaiSystemBE
                ? sampleDate.Year + 543
                : sampleDate.Year;
            string dateStr = string.Format(
                CultureInfo.InvariantCulture,
                "{0:D2}/{1:D2}/{2:D4}",
                sampleDate.Day,
                sampleDate.Month,
                year);
            _previewMetaLabel.Text = string.Format(
                CultureInfo.CurrentCulture,
                "ISSUE-001 · {0} · {1}: {2}",
                dict["RootCause.DesignConflict"],
                dict["Detail.DueDate"],
                dateStr);

            Invalidate(true);
        }
    }
}
