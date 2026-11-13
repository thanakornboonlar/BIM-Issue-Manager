using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Infrastructure.Excel;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class ExcelImageExportOptionsForm : Form
    {
        private readonly RadioButton _placeInCellButton;
        private readonly RadioButton _floatingButton;
        private readonly Panel _placeInCellCard;
        private readonly Panel _floatingCard;
        private readonly int _imageCount;

        public ExcelImageExportMode ImageMode { get; private set; }

        public ExcelImageExportOptionsForm(int imageCount = 0)
        {
            _imageCount = imageCount;
            ImageMode = ExcelImageExportMode.PlaceInCell;
            _placeInCellButton = new RadioButton { AutoSize = true, Checked = true };
            _floatingButton = new RadioButton { AutoSize = true };

            Text = "Excel image options";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(500, 316);
            UiTheme.ApplyForm(this);

            _placeInCellCard = CreateOptionCard(
                _placeInCellButton,
                "Place in cell",
                "RECOMMENDED",
                "The picture is stored inside the cell using rich values. "
                    + "Requires Microsoft 365; older Excel shows #VALUE!.");
            _floatingCard = CreateOptionCard(
                _floatingButton,
                "Floating picture in cell",
                null,
                "Anchors a normal picture to the cell. Works in every Excel version "
                    + "but the picture stays a floating object.");

            BuildLayout();
            _placeInCellButton.CheckedChanged += (sender, args) =>
                HandleModeChecked(_placeInCellButton, _floatingButton);
            _floatingButton.CheckedChanged += (sender, args) =>
                HandleModeChecked(_floatingButton, _placeInCellButton);
            _placeInCellCard.Click += (sender, args) => _placeInCellButton.Checked = true;
            _floatingCard.Click += (sender, args) => _floatingButton.Checked = true;
            UpdateCardStyles();
        }

        private void HandleModeChecked(
            RadioButton selected,
            RadioButton other)
        {
            if (selected.Checked && other.Checked)
            {
                other.Checked = false;
            }

            UpdateCardStyles();
        }

        private void BuildLayout()
        {
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 14, 16, 12),
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            var header = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            header.Controls.Add(new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = "How should issue images be written?",
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, 0);
            header.Controls.Add(new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = "The choice applies to the images included in this export.",
                TextAlign = ContentAlignment.TopLeft
            }, 0, 1);

            var cards = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            cards.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
            cards.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
            _placeInCellCard.Margin = new Padding(0, 0, 0, 8);
            _floatingCard.Margin = new Padding(0);
            cards.Controls.Add(_placeInCellCard, 0, 0);
            cards.Controls.Add(_floatingCard, 0, 1);

            var footer = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 3,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var hint = new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = _imageCount > 0
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        "Applies to {0} issue(s) with an image.",
                        _imageCount)
                    : string.Empty,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var cancelButton = new Button { Text = "Cancel" };
            UiTheme.StyleActionButton(cancelButton);
            cancelButton.DialogResult = DialogResult.Cancel;
            var exportButton = new Button { Text = "Export" };
            UiTheme.StylePrimaryButton(exportButton);
            exportButton.Click += (sender, args) =>
            {
                ImageMode = _placeInCellButton.Checked
                    ? ExcelImageExportMode.PlaceInCell
                    : ExcelImageExportMode.FloatingInCell;
                DialogResult = DialogResult.OK;
            };

            footer.Controls.Add(hint, 0, 0);
            footer.Controls.Add(cancelButton, 1, 0);
            footer.Controls.Add(exportButton, 2, 0);

            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(cards, 0, 1);
            layout.Controls.Add(footer, 0, 2);
            Controls.Add(layout);
            AcceptButton = exportButton;
            CancelButton = cancelButton;
        }

        private static Panel CreateOptionCard(
            RadioButton radioButton,
            string title,
            string badge,
            string description)
        {
            var card = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(12, 10, 12, 10)
            };
            card.Paint += (sender, args) =>
            {
                var selected = radioButton.Checked;
                using (var pen = new Pen(
                    selected ? UiTheme.Brand : UiTheme.Line,
                    selected ? 2f : 1f))
                {
                    args.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        card.ClientSize.Width - 1,
                        card.ClientSize.Height - 1);
                }
            };

            var layout = new TableLayoutPanel
            {
                BackColor = Color.Transparent,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 26));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            radioButton.BackColor = Color.Transparent;
            radioButton.Margin = new Padding(2, 3, 0, 0);
            layout.Controls.Add(radioButton, 0, 0);
            layout.SetRowSpan(radioButton, 2);

            var titleFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                BackColor = Color.Transparent,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };
            var titleLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.EmphasizedFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 2, 0, 0),
                Text = title
            };
            titleFlow.Controls.Add(titleLabel);
            if (!string.IsNullOrEmpty(badge))
            {
                titleFlow.Controls.Add(new Label
                {
                    AutoSize = true,
                    BackColor = UiTheme.BrandSoft,
                    Font = UiTheme.MicroBoldFont,
                    ForeColor = UiTheme.BrandDark,
                    Margin = new Padding(8, 3, 0, 0),
                    Padding = new Padding(5, 2, 5, 2),
                    Text = badge
                });
            }

            var descriptionLabel = new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = description,
                TextAlign = ContentAlignment.TopLeft
            };

            layout.Controls.Add(titleFlow, 1, 0);
            layout.Controls.Add(descriptionLabel, 1, 1);
            card.Controls.Add(layout);

            EventHandler select = (sender, args) => radioButton.Checked = true;
            card.Click += select;
            layout.Click += select;
            titleLabel.Click += select;
            descriptionLabel.Click += select;
            return card;
        }

        private void UpdateCardStyles()
        {
            _placeInCellCard.BackColor = _placeInCellButton.Checked
                ? UiTheme.BrandSoft
                : UiTheme.Surface;
            _floatingCard.BackColor = _floatingButton.Checked
                ? UiTheme.BrandSoft
                : UiTheme.Surface;
            _placeInCellCard.Invalidate();
            _floatingCard.Invalidate();
        }
    }
}
