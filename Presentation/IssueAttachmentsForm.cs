using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class IssueAttachmentsForm : Form
    {
        private readonly Issue _issue;
        private readonly IssueAttachmentService _attachmentService;
        private readonly bool _viewOnly;

        private readonly ListView _attachmentsListView;
        private readonly Button _addButton;
        private readonly Button _openButton;
        private readonly Button _saveAsButton;
        private readonly Button _removeButton;
        private readonly Button _closeButton;
        private readonly Label _emptyLabel;
        private readonly Label _countLabel;

        private IList<IssueAttachment> _attachments = new List<IssueAttachment>();

        public int AttachmentCount => _attachments.Count;

        internal bool AttachmentsChanged { get; private set; }

        public IssueAttachmentsForm(
            Issue issue,
            IssueAttachmentService attachmentService,
            bool viewOnly = false)
        {
            _issue = issue ?? throw new ArgumentNullException(nameof(issue));
            _attachmentService = attachmentService ?? throw new ArgumentNullException(nameof(attachmentService));
            _viewOnly = viewOnly;

            Text = Loc.Format("Attachments.WindowTitle", _issue.Title);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            MinimumSize = new Size(640, 440);
            ClientSize = new Size(720, 480);
            Icon = UiTheme.GetAppIcon();

            _attachmentsListView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false,
                HideSelection = false,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiTheme.BodyFont
            };
            _attachmentsListView.Columns.Add(Loc.Text("File Name", "ชื่อไฟล์"), 320);
            _attachmentsListView.Columns.Add(Loc.Text("Type", "ชนิด"), 85);
            _attachmentsListView.Columns.Add(Loc.Text("Size", "ขนาด"), 95, HorizontalAlignment.Right);
            _attachmentsListView.Columns.Add(Loc.Text("Added", "วันที่แนบ"), 145);
            _attachmentsListView.SelectedIndexChanged += (s, e) => UpdateButtonsState();
            _attachmentsListView.DoubleClick += (s, e) => OpenSelectedAttachment();

            if (!_viewOnly)
            {
                _attachmentsListView.AllowDrop = true;
                _attachmentsListView.DragEnter += AttachmentsListView_DragEnter;
                _attachmentsListView.DragDrop += AttachmentsListView_DragDrop;
            }

            _emptyLabel = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = UiTheme.Ink3,
                BackColor = UiTheme.Surface,
                Font = UiTheme.BodyFont,
                Text = Loc.Get("Attachments.Empty"),
                UseMnemonic = false
            };

            _addButton = new Button
            {
                Text = Loc.Get("Attachments.AddFile"),
                AutoSize = true,
                Height = 30,
                Enabled = !_viewOnly
            };
            _addButton.Click += AddButton_Click;

            _openButton = new Button
            {
                Text = Loc.Get("Attachments.OpenFile"),
                AutoSize = true,
                Height = 30,
                Enabled = false
            };
            _openButton.Click += (s, e) => OpenSelectedAttachment();

            _saveAsButton = new Button
            {
                Text = Loc.Get("Attachments.SaveAs"),
                AutoSize = true,
                Height = 30,
                Enabled = false
            };
            _saveAsButton.Click += SaveAsButton_Click;

            _removeButton = new Button
            {
                Text = Loc.Get("Attachments.RemoveFile"),
                AutoSize = true,
                Height = 30,
                Enabled = false
            };
            _removeButton.Click += RemoveButton_Click;

            _closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.OK,
                AutoSize = true,
                Height = 30
            };

            _countLabel = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(0, 6, 0, 0),
                UseMnemonic = false
            };

            UiTheme.ApplyForm(this);
            UiTheme.StylePrimaryButton(_addButton);
            _addButton.MinimumSize = new Size(110, 30);
            UiTheme.StyleActionButton(_openButton);
            UiTheme.StyleActionButton(_saveAsButton);
            UiTheme.StyleDangerButton(_removeButton);
            UiTheme.StyleActionButton(_closeButton);

            BuildLayout();
            AcceptButton = _closeButton;
            CancelButton = _closeButton;

            ReloadAttachments();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiTheme.Canvas
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 12),
                Height = 62
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var heading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Attachments.Heading"),
                UseMnemonic = false
            };
            var subheading = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Attachments.Subheading"),
                Padding = new Padding(0, 2, 0, 0),
                UseMnemonic = false
            };
            header.Controls.Add(subheading);
            header.Controls.Add(heading);
            root.Controls.Add(header, 0, 0);

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                Padding = new Padding(14, 10, 14, 6)
            };
            toolbar.Controls.Add(_addButton);
            toolbar.Controls.Add(_openButton);
            toolbar.Controls.Add(_saveAsButton);
            toolbar.Controls.Add(_removeButton);
            root.Controls.Add(toolbar, 0, 1);

            var listHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 4, 14, 10)
            };
            listHost.Controls.Add(_attachmentsListView);
            listHost.Controls.Add(_emptyLabel);
            root.Controls.Add(listHost, 0, 2);

            var footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.Surface,
                Padding = new Padding(14, 10, 14, 10),
                Height = 50
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };
            _countLabel.Dock = DockStyle.Left;
            _closeButton.Dock = DockStyle.Right;
            footer.Controls.Add(_countLabel);
            footer.Controls.Add(_closeButton);
            root.Controls.Add(footer, 0, 3);

            Controls.Add(root);
        }

        private IssueAttachment SelectedAttachment
        {
            get
            {
                if (_attachmentsListView.SelectedIndices.Count == 0)
                {
                    return null;
                }

                var index = _attachmentsListView.SelectedIndices[0];
                return index >= 0 && index < _attachments.Count ? _attachments[index] : null;
            }
        }

        private void ReloadAttachments()
        {
            _attachments = _attachmentService.GetAttachments(_issue.Id);
            _attachmentsListView.BeginUpdate();
            _attachmentsListView.Items.Clear();
            foreach (var attachment in _attachments)
            {
                var item = new ListViewItem(attachment.OriginalFileName)
                {
                    Tag = attachment
                };
                var ext = string.IsNullOrEmpty(attachment.FileExtension)
                    ? Loc.Text("FILE", "ไฟล์")
                    : attachment.FileExtension.TrimStart('.').ToUpperInvariant();
                item.SubItems.Add(ext);
                item.SubItems.Add(attachment.FormattedSize);
                item.SubItems.Add(Loc.FormatLocalDateTime(attachment.CreatedAtUtc));
                _attachmentsListView.Items.Add(item);
            }
            _attachmentsListView.EndUpdate();

            var hasItems = _attachments.Count > 0;
            _attachmentsListView.Visible = hasItems;
            _emptyLabel.Visible = !hasItems;
            _countLabel.Text = Loc.Format("Attachments.CountLabel", _attachments.Count);
            UpdateButtonsState();
        }

        private void UpdateButtonsState()
        {
            var hasSelection = SelectedAttachment != null;
            _openButton.Enabled = hasSelection;
            _saveAsButton.Enabled = hasSelection;
            _removeButton.Enabled = !_viewOnly && hasSelection;
            _addButton.Enabled = !_viewOnly;
        }

        private void AddButton_Click(object sender, EventArgs e)
        {
            if (_viewOnly)
            {
                return;
            }

            using (var dialog = new OpenFileDialog
            {
                Multiselect = true,
                Title = Loc.Get("Attachments.AddFile"),
                Filter = "Supported Documents (*.pdf;*.dwg;*.dxf;*.xlsx;*.xls;*.csv;*.docx;*.doc;*.txt;*.png;*.jpg)|*.pdf;*.dwg;*.dxf;*.xlsx;*.xls;*.csv;*.docx;*.doc;*.txt;*.png;*.jpg|All Files (*.*)|*.*"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                AddFiles(dialog.FileNames);
            }
        }

        private void AddFiles(IEnumerable<string> filePaths)
        {
            if (filePaths == null)
            {
                return;
            }

            var errors = new List<string>();
            foreach (var path in filePaths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                try
                {
                    _attachmentService.AddAttachment(_issue.Id, path);
                    AttachmentsChanged = true;
                }
                catch (Exception ex)
                {
                    errors.Add(Path.GetFileName(path) + ": " + ex.Message);
                }
            }

            ReloadAttachments();
            if (errors.Count > 0)
            {
                MessageBox.Show(
                    this,
                    string.Join(Environment.NewLine, errors),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void OpenSelectedAttachment()
        {
            var attachment = SelectedAttachment;
            if (attachment == null)
            {
                return;
            }

            try
            {
                _attachmentService.OpenAttachment(attachment);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SaveAsButton_Click(object sender, EventArgs e)
        {
            var attachment = SelectedAttachment;
            if (attachment == null)
            {
                return;
            }

            using (var dialog = new SaveFileDialog
            {
                FileName = attachment.OriginalFileName,
                Filter = "All Files (*.*)|*.*",
                Title = Loc.Get("Attachments.SaveAs")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    _attachmentService.ExportAttachmentAs(attachment, dialog.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void RemoveButton_Click(object sender, EventArgs e)
        {
            if (_viewOnly)
            {
                return;
            }

            var attachment = SelectedAttachment;
            if (attachment == null)
            {
                return;
            }

            var confirm = MessageBox.Show(
                this,
                Loc.TextFormat(
                    "Remove attachment '{0}'?",
                    "ลบไฟล์แนบ '{0}' ออกจากประเด็นนี้หรือไม่?",
                    attachment.OriginalFileName),
                Text,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes)
            {
                return;
            }

            try
            {
                _attachmentService.RemoveAttachment(_issue.Id, attachment);
                AttachmentsChanged = true;
                ReloadAttachments();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void AttachmentsListView_DragEnter(object sender, DragEventArgs e)
        {
            if (!_viewOnly && e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
            }
        }

        private void AttachmentsListView_DragDrop(object sender, DragEventArgs e)
        {
            if (_viewOnly || e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }

            var dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
            AddFiles(dropped);
        }
    }
}
