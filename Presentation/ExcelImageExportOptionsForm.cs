using System;
using System.Drawing;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Infrastructure.Excel;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class ExcelImageExportOptionsForm : Form
    {
        private readonly RadioButton _placeInCellButton;
        private readonly RadioButton _floatingButton;

        public ExcelImageExportMode ImageMode { get; private set; }

        public ExcelImageExportOptionsForm()
        {
            ImageMode = ExcelImageExportMode.PlaceInCell;
            _placeInCellButton = new RadioButton
            {
                AutoSize = true,
                Checked = true,
                Text = "Place in cell (Microsoft 365)"
            };
            _floatingButton = new RadioButton
            {
                AutoSize = true,
                Text = "Floating picture inside the Image cell (older Excel)"
            };

            Text = "Excel image options";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(440, 190);

            var heading = new Label
            {
                AutoSize = false,
                Left = 14,
                Top = 12,
                Width = 412,
                Height = 34,
                Text = "How should issue images be written to the workbook?"
            };
            _placeInCellButton.Left = 18;
            _placeInCellButton.Top = 52;
            _floatingButton.Left = 18;
            _floatingButton.Top = 104;

            var placeHint = new Label
            {
                AutoSize = false,
                Left = 38,
                Top = 74,
                Width = 388,
                Height = 26,
                ForeColor = SystemColors.GrayText,
                Text = "Uses rich values so the picture is stored inside the cell. "
                    + "Requires Microsoft 365; older Excel shows #VALUE!."
            };
            var floatingHint = new Label
            {
                AutoSize = false,
                Left = 38,
                Top = 126,
                Width = 388,
                Height = 26,
                ForeColor = SystemColors.GrayText,
                Text = "Anchors a normal picture to the cell. Compatible with all "
                    + "Excel versions, but the picture is still a floating object."
            };

            var okButton = new Button
            {
                DialogResult = DialogResult.OK,
                Left = 274,
                Text = "Export",
                Top = 152,
                Width = 74
            };
            var cancelButton = new Button
            {
                DialogResult = DialogResult.Cancel,
                Left = 356,
                Text = "Cancel",
                Top = 152,
                Width = 74
            };
            okButton.Click += (sender, args) =>
            {
                ImageMode = _placeInCellButton.Checked
                    ? ExcelImageExportMode.PlaceInCell
                    : ExcelImageExportMode.FloatingInCell;
            };

            Controls.Add(heading);
            Controls.Add(_placeInCellButton);
            Controls.Add(placeHint);
            Controls.Add(_floatingButton);
            Controls.Add(floatingHint);
            Controls.Add(okButton);
            Controls.Add(cancelButton);
            AcceptButton = okButton;
            CancelButton = cancelButton;
        }
    }
}
