using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Revit.Presentation
{
    internal sealed class RevitOneDriveChannelDialog : Form
    {
        private readonly TextBox _folderTextBox;
        private readonly Button _browseButton;
        private readonly Button _openFolderButton;
        private readonly Label _detectedChannelLabel;
        private readonly ComboBox _coordComboBox;
        private readonly CheckBox _autoSyncCheckBox;
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Button _connectButton;
        private readonly Button _disconnectButton;
        private readonly Button _cancelButton;
        private readonly string _existingFolder;
        private readonly int _existingCoordinateIndex;

        public string ResultFolderPath { get; private set; } = string.Empty;
        public CoordinateSystemMode ResultCoordinateMode { get; private set; } = CoordinateSystemMode.Shared;
        public bool ResultAutoSyncEnabled { get; private set; } = true;
        public bool DisconnectRequested { get; private set; }

        public RevitOneDriveChannelDialog(OneDriveSyncBinding existingBinding)
        {
            _existingFolder = NormalizeFolder(existingBinding?.FolderPath);
            _existingCoordinateIndex = existingBinding?.CoordinateMode == CoordinateSystemMode.ProjectInternal ? 1 : 0;
            Text = Loc.Get("Revit.OneDriveDialogTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(580, 315);
            UiTheme.ApplyForm(this);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(16, 14, 16, 14),
                BackColor = UiTheme.Surface
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var headingLabel = new Label
            {
                Text = Loc.Get("Revit.OneDriveDialogHeading"),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 4)
            };

            var subLabel = new Label
            {
                Text = Loc.Get("Revit.OneDriveDialogSub"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                AutoSize = true,
                MaximumSize = new Size(540, 0),
                Margin = new Padding(0, 0, 0, 10)
            };

            var folderGroup = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 3,
                RowCount = 3,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8)
            };
            folderGroup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            folderGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            folderGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var folderCaption = UiTheme.CreateFieldCaption(Loc.Get("Revit.OneDriveFolderLabel"));
            folderCaption.Height = 16;
            folderGroup.Controls.Add(folderCaption, 0, 0);
            folderGroup.SetColumnSpan(folderCaption, 3);

            _folderTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                Text = existingBinding?.FolderPath ?? string.Empty,
                Margin = new Padding(0, 4, 6, 4)
            };
            _folderTextBox.TextChanged += (s, e) => UpdateDetectedChannelPreview(folderChanged: true);

            _browseButton = new Button
            {
                Text = Loc.Get("Storage.Browse"),
                AutoSize = true,
                Padding = new Padding(8, 3, 8, 3),
                Margin = new Padding(0, 3, 6, 3)
            };
            UiTheme.StyleActionButton(_browseButton);
            _browseButton.Click += BrowseButton_Click;

            _openFolderButton = new Button
            {
                Text = Loc.Get("Revit.OneDriveOpenFolderButton"),
                AutoSize = true,
                Padding = new Padding(8, 3, 8, 3),
                Margin = new Padding(0, 3, 0, 3)
            };
            UiTheme.StyleActionButton(_openFolderButton);
            _openFolderButton.Click += OpenFolderButton_Click;

            folderGroup.Controls.Add(_folderTextBox, 0, 1);
            folderGroup.Controls.Add(_browseButton, 1, 1);
            folderGroup.Controls.Add(_openFolderButton, 2, 1);

            _detectedChannelLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(540, 0),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.BrandDark,
                Margin = new Padding(0, 2, 0, 4)
            };
            folderGroup.Controls.Add(_detectedChannelLabel, 0, 2);
            folderGroup.SetColumnSpan(_detectedChannelLabel, 3);

            var optionsPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 1,
                RowCount = 3,
                AutoSize = true,
                Margin = new Padding(0, 4, 0, 8)
            };

            var coordCaption = UiTheme.CreateFieldCaption(Loc.Get("Revit.OneDriveCoordLabel"));
            coordCaption.Height = 16;
            optionsPanel.Controls.Add(coordCaption, 0, 0);

            _coordComboBox = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiTheme.BodyFont,
                Margin = new Padding(0, 4, 0, 8)
            };
            UiTheme.StyleInput(_coordComboBox);
            _coordComboBox.Items.Add(Loc.Get("Revit.OneDriveCoordShared"));
            _coordComboBox.Items.Add(Loc.Get("Revit.OneDriveCoordInternal"));
            _coordComboBox.SelectedIndex = _existingCoordinateIndex;
            optionsPanel.Controls.Add(_coordComboBox, 0, 1);

            _autoSyncCheckBox = new CheckBox
            {
                Text = Loc.Get("Revit.OneDriveAutoSyncCheck"),
                AutoSize = true,
                Font = UiTheme.BodyFont,
                ForeColor = UiTheme.Ink,
                Checked = existingBinding?.AutoSyncEnabled ?? true
            };
            optionsPanel.Controls.Add(_autoSyncCheckBox, 0, 2);
            // R4: explain that OneDrive and Cloud auto-sync are mutually exclusive.
            UiTheme.ConfigureRichToolTip(_toolTip);
            _toolTip.SetToolTip(_autoSyncCheckBox, Loc.Get("Tip.Channel.AutoSync"));
            Disposed += (sender, args) => _toolTip.Dispose();

            var footerPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0, 8, 0, 0)
            };

            _cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel"),
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
                Padding = new Padding(12, 4, 12, 4)
            };
            UiTheme.StyleActionButton(_cancelButton);

            _connectButton = new Button
            {
                Text = Loc.Get("Revit.OneDriveConnectButton"),
                AutoSize = true,
                Padding = new Padding(14, 4, 14, 4),
                Margin = new Padding(0, 0, 8, 0)
            };
            UiTheme.StylePrimaryButton(_connectButton);
            _connectButton.Click += ConnectButton_Click;

            _disconnectButton = new Button
            {
                Text = Loc.Get("Revit.OneDriveDisconnectButton"),
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 8, 0),
                Visible = existingBinding != null && existingBinding.ChannelId != Guid.Empty
            };
            UiTheme.StyleDangerButton(_disconnectButton);
            _disconnectButton.Click += DisconnectButton_Click;

            footerPanel.Controls.Add(_cancelButton);
            footerPanel.Controls.Add(_connectButton);
            footerPanel.Controls.Add(_disconnectButton);

            root.Controls.Add(headingLabel, 0, 0);
            root.Controls.Add(subLabel, 0, 1);
            root.Controls.Add(folderGroup, 0, 2);
            root.Controls.Add(optionsPanel, 0, 3);
            root.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 4);
            root.Controls.Add(footerPanel, 0, 5);

            Controls.Add(root);
            AcceptButton = _connectButton;
            CancelButton = _cancelButton;

            UpdateDetectedChannelPreview();
        }

        private void BrowseButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = Loc.Get("Revit.OneDriveDialogSub");
                var current = (_folderTextBox.Text ?? string.Empty).Trim();
                if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
                {
                    dialog.SelectedPath = current;
                }

                if (dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
                {
                    _folderTextBox.Text = dialog.SelectedPath;
                }
            }
        }

        private void OpenFolderButton_Click(object sender, EventArgs e)
        {
            var folder = (_folderTextBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                MessageBox.Show(this, Loc.Get("Channel.FolderRequired"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static string NormalizeFolder(string folder)
        {
            var text = (folder ?? string.Empty).Trim().TrimEnd('\\', '/');
            try { return Path.IsPathRooted(text) ? Path.GetFullPath(text) : text; }
            catch (ArgumentException) { return text; }
        }

        private void UpdateDetectedChannelPreview(bool folderChanged = false)
        {
            var folder = (_folderTextBox.Text ?? string.Empty).Trim();
            _openFolderButton.Enabled = !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder);

            if (string.IsNullOrWhiteSpace(folder))
            {
                _detectedChannelLabel.Text = Loc.Get("Channel.NotConnected");
                _detectedChannelLabel.ForeColor = UiTheme.Ink3;
                return;
            }

            if (OneDriveSyncChannelStore.TryReadChannel(folder, out var metadata))
            {
                _detectedChannelLabel.Text = Loc.Format(
                    "Revit.OneDriveDetectedExisting",
                    metadata.ProjectName,
                    metadata.ChannelId.ToString("D").Substring(0, 8),
                    metadata.CoordinateMode);
                _detectedChannelLabel.ForeColor = UiTheme.Success;
                if (folderChanged)
                    _coordComboBox.SelectedIndex = string.Equals(NormalizeFolder(folder), _existingFolder, StringComparison.OrdinalIgnoreCase)
                        ? _existingCoordinateIndex : metadata.CoordinateMode == CoordinateSystemMode.ProjectInternal ? 1 : 0;
            }
            else
            {
                _detectedChannelLabel.Text = Loc.Get("Revit.OneDriveWillCreateNew");
                _detectedChannelLabel.ForeColor = UiTheme.Warn;
            }
        }

        private void ConnectButton_Click(object sender, EventArgs e)
        {
            var folder = (_folderTextBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))
            {
                MessageBox.Show(this, Loc.Get("Channel.FolderRequired"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ResultFolderPath = folder;
            ResultCoordinateMode = _coordComboBox.SelectedIndex == 1
                ? CoordinateSystemMode.ProjectInternal
                : CoordinateSystemMode.Shared;
            ResultAutoSyncEnabled = _autoSyncCheckBox.Checked;
            DisconnectRequested = false;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void DisconnectButton_Click(object sender, EventArgs e)
        {
            DisconnectRequested = true;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
