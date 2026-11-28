using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Revit.Presentation
{
    internal sealed class RevitImageGalleryForm : Form
    {
        private readonly Issue _issue;
        private readonly IssueImageService _imageService;
        private readonly bool _allowAttachPhoto;
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Label _pairStatusLabel;
        private readonly ListBox _thumbsList;
        private readonly PictureBox _previewBox;
        private readonly Label _emptyLabel;
        private readonly Button _attachPhotoButton;
        private readonly Button _capture3dButton;
        private readonly Button _setBeforeButton;
        private readonly Button _setAfterButton;
        private readonly Button _compareButton;
        private readonly Button _openExternalButton;
        private readonly Button _closeButton;
        private IList<IssueImage> _images = new List<IssueImage>();
        private int _resolvedBeforeIndex = -1;
        private int _resolvedAfterIndex = -1;

        public bool ImagesAdded { get; private set; }
        public bool Capture3DRequested { get; private set; }

        public RevitImageGalleryForm(Issue issue, IssueImageService imageService, bool allowCapture3D = false, bool allowAttachPhoto = true)
        {
            _issue = issue ?? throw new ArgumentNullException(nameof(issue));
            _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
            _allowAttachPhoto = allowAttachPhoto;

            Text = Loc.Format("Revit.ImagesDialogTitle", issue.Title);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(760, 480);
            ClientSize = new Size(920, 580);
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_toolTip);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(12),
                BackColor = UiTheme.Canvas
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var headerPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 1,
                RowCount = 3,
                AutoSize = true,
                Padding = new Padding(0, 0, 0, 8)
            };
            headerPanel.Controls.Add(new Label
            {
                Text = Loc.Get("Revit.ImagesHeading"),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                AutoSize = true
            }, 0, 0);
            headerPanel.Controls.Add(new Label
            {
                Text = Loc.Get("Revit.ImagesSub"),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                AutoSize = true
            }, 0, 1);
            _pairStatusLabel = new Label
            {
                Text = Loc.Get("Images.StatusEmpty"),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.BrandDark,
                AutoSize = true,
                Padding = new Padding(0, 3, 0, 0)
            };
            headerPanel.Controls.Add(_pairStatusLabel, 0, 2);

            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                SplitterDistance = 210,
                FixedPanel = FixedPanel.Panel1,
                BackColor = UiTheme.Line
            };

            _thumbsList = new ListBox
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.BodyFont,
                BorderStyle = BorderStyle.FixedSingle,
                IntegralHeight = false,
                BackColor = UiTheme.Surface,
                ForeColor = UiTheme.Ink
            };
            _thumbsList.SelectedIndexChanged += (s, e) => ShowSelectedPreview();
            _thumbsList.DoubleClick += (s, e) => OpenSelectedExternal();

            var previewHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Padding = new Padding(4)
            };
            _previewBox = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.FromArgb(0x0F, 0x17, 0x2A)
            };
            _previewBox.DoubleClick += (s, e) => OpenSelectedExternal();

            _emptyLabel = new Label
            {
                Dock = DockStyle.Fill,
                Text = Loc.Get("Revit.ImagesEmpty"),
                ForeColor = Color.FromArgb(0xCB, 0xD5, 0xE1),
                BackColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Font = UiTheme.BodyFont,
                TextAlign = ContentAlignment.MiddleCenter,
                Visible = false
            };

            previewHost.Controls.Add(_previewBox);
            previewHost.Controls.Add(_emptyLabel);
            split.Panel1.Controls.Add(_thumbsList);
            split.Panel2.Controls.Add(previewHost);

            var footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                WrapContents = false,
                Padding = new Padding(0, 10, 0, 0)
            };

            _closeButton = new Button
            {
                Text = Loc.Get("Common.Close"),
                AutoSize = true,
                DialogResult = DialogResult.OK,
                Padding = new Padding(12, 4, 12, 4)
            };
            UiTheme.StyleActionButton(_closeButton);

            _openExternalButton = new Button
            {
                Text = Loc.Get("Revit.ImagesOpenExternal"),
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 8, 0),
                Enabled = false
            };
            UiTheme.StyleActionButton(_openExternalButton);
            _openExternalButton.Click += (s, e) => OpenSelectedExternal();

            _compareButton = new Button
            {
                Text = "◫ " + Loc.Get("Compare.Button"),
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 8, 0),
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_compareButton);
            _compareButton.Click += (s, e) =>
            {
                if (_images != null && _images.Count >= 2)
                {
                    using (var cmp = new BeforeAfterImageCompareForm(_issue, _images, _imageService, canApproveAndClose: false))
                    {
                        cmp.ShowDialog(this);
                    }
                }
            };

            _attachPhotoButton = new Button
            {
                Text = Loc.Get("Revit.ImagesAttachPhoto"),
                AutoSize = true,
                Padding = new Padding(12, 4, 12, 4),
                Margin = new Padding(0, 0, 8, 0),
                Visible = allowAttachPhoto,
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_attachPhotoButton);
            _attachPhotoButton.Click += AttachPhotoButton_Click;
            _toolTip.SetToolTip(_attachPhotoButton, Loc.Get("Tip.Revit.AttachPhoto"));

            _capture3dButton = new Button
            {
                Text = Loc.Get("Revit.Capture3DButton"),
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 8, 0),
                Visible = allowCapture3D && allowAttachPhoto,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_capture3dButton);
            _capture3dButton.Click += (s, e) =>
            {
                Capture3DRequested = true;
                DialogResult = DialogResult.OK;
                Close();
            };
            _toolTip.SetToolTip(_capture3dButton, Loc.Get("Tip.Revit.Capture3D"));

            _setBeforeButton = new Button
            {
                Text = Loc.Get("Images.SetBefore"),
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 8, 0),
                Visible = allowAttachPhoto,
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StyleFilterButton(_setBeforeButton, false);
            _setBeforeButton.Click += (s, e) => SetSelectedImageRole(IssueImageRole.Before);
            _toolTip.SetToolTip(_setBeforeButton, Loc.Get("Tip.Images.SetBefore"));

            _setAfterButton = new Button
            {
                Text = Loc.Get("Images.SetAfter"),
                AutoSize = true,
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 8, 0),
                Visible = allowAttachPhoto,
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StyleFilterButton(_setAfterButton, false);
            _setAfterButton.Click += (s, e) => SetSelectedImageRole(IssueImageRole.After);
            _toolTip.SetToolTip(_setAfterButton, Loc.Get("Tip.Images.SetAfter"));

            _toolTip.SetToolTip(_compareButton, Loc.Get("Compare.Tip"));

            footer.Controls.Add(_closeButton);
            footer.Controls.Add(_openExternalButton);
            footer.Controls.Add(_compareButton);
            footer.Controls.Add(_setAfterButton);
            footer.Controls.Add(_setBeforeButton);
            footer.Controls.Add(_capture3dButton);
            footer.Controls.Add(_attachPhotoButton);

            root.Controls.Add(headerPanel, 0, 0);
            root.Controls.Add(split, 0, 1);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
            CancelButton = _closeButton;

            ReloadImages();
        }

        public void ReloadImages(Guid? selectImageId = null)
        {
            _images = _imageService.GetIssueImages(_issue.Id) ?? new List<IssueImage>();
            IssueImageRoleHelper.ResolveBeforeAfterIndices(_images, out _resolvedBeforeIndex, out _resolvedAfterIndex);

            _thumbsList.BeginUpdate();
            _thumbsList.Items.Clear();
            var targetIndex = _images.Count > 0 ? 0 : -1;

            for (var i = 0; i < _images.Count; i++)
            {
                var img = _images[i];
                var stamp = Loc.FormatLocalDateTime(img.CreatedAtUtc);
                var roleLabel = i == _resolvedBeforeIndex
                    ? $" [{Loc.Get("Images.RoleBefore")}]"
                    : i == _resolvedAfterIndex
                        ? $" [{Loc.Get("Images.RoleAfter")}]"
                        : string.Empty;
                _thumbsList.Items.Add($"#{i + 1}{roleLabel} · {stamp}");
                if (selectImageId.HasValue && img.Id == selectImageId.Value)
                {
                    targetIndex = i;
                }
            }

            _thumbsList.EndUpdate();
            if (_compareButton != null)
            {
                _compareButton.Enabled = _images.Count >= 2;
            }
            if (_pairStatusLabel != null)
            {
                if (_images.Count == 0)
                {
                    _pairStatusLabel.Text = Loc.Get("Images.StatusEmpty");
                    _pairStatusLabel.ForeColor = UiTheme.Ink3;
                }
                else if (_resolvedAfterIndex >= 0)
                {
                    _pairStatusLabel.Text = Loc.Format("Images.StatusPairReady", _images.Count);
                    _pairStatusLabel.ForeColor = UiTheme.Success;
                }
                else
                {
                    _pairStatusLabel.Text = Loc.Format("Images.StatusBeforeOnly", _images.Count);
                    _pairStatusLabel.ForeColor = UiTheme.Warn;
                }
            }
            if (_attachPhotoButton != null)
            {
                _attachPhotoButton.Text = _images.Count >= 1
                    ? Loc.Get("Revit.ImagesAttachAfterPhoto")
                    : Loc.Get("Revit.ImagesAttachPhoto");
                _toolTip.SetToolTip(_attachPhotoButton, Loc.Get(_images.Count >= 1 ? "Tip.Images.AddFile" : "Tip.Revit.AttachPhoto"));
            }
            if (_capture3dButton != null)
            {
                _capture3dButton.Text = _images.Count >= 1
                    ? Loc.Get("Revit.Capture3DAfterButton")
                    : Loc.Get("Revit.Capture3DButton");
                _toolTip.SetToolTip(_capture3dButton, Loc.Get(_images.Count >= 1 ? "Tip.Images.CaptureAfter" : "Tip.Revit.Capture3D"));
            }

            if (targetIndex >= 0 && targetIndex < _thumbsList.Items.Count)
            {
                _thumbsList.SelectedIndex = targetIndex;
            }
            else
            {
                ShowSelectedPreview();
            }
        }

        private void ShowSelectedPreview()
        {
            var oldImage = _previewBox.Image;
            _previewBox.Image = null;
            oldImage?.Dispose();

            var index = _thumbsList.SelectedIndex;
            var hasSelection = index >= 0 && index < _images.Count;
            if (_setBeforeButton != null)
            {
                _setBeforeButton.Enabled = _allowAttachPhoto && hasSelection;
                UiTheme.StyleFilterButton(_setBeforeButton, hasSelection && index == _resolvedBeforeIndex);
            }
            if (_setAfterButton != null)
            {
                _setAfterButton.Enabled = _allowAttachPhoto && hasSelection;
                UiTheme.StyleFilterButton(_setAfterButton, hasSelection && index == _resolvedAfterIndex);
            }
            if (!hasSelection)
            {
                _emptyLabel.Visible = true;
                _openExternalButton.Enabled = false;
                return;
            }

            var path = _imageService.GetImagePath(_images[index]);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                _emptyLabel.Visible = true;
                _openExternalButton.Enabled = false;
                return;
            }

            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var loaded = Image.FromStream(stream))
                {
                    _previewBox.Image = new Bitmap(loaded);
                }

                _emptyLabel.Visible = false;
                _openExternalButton.Enabled = true;
            }
            catch
            {
                _emptyLabel.Visible = true;
                _openExternalButton.Enabled = false;
            }
        }

        private void AttachPhotoButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = Loc.Get("Revit.ImagesAttachPhoto");
                dialog.Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*";
                dialog.Multiselect = true;
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                Guid? lastAddedId = null;
                foreach (var filePath in dialog.FileNames)
                {
                    try
                    {
                        using (var loaded = Image.FromFile(filePath))
                        using (var bitmap = new Bitmap(loaded))
                        {
                            var added = _imageService.AddSnapshot(_issue.Id, bitmap);
                            lastAddedId = added?.Id;
                            ImagesAdded = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }

                if (lastAddedId.HasValue)
                {
                    ReloadImages(lastAddedId);
                }
            }
        }

        private void OpenSelectedExternal()
        {
            var index = _thumbsList.SelectedIndex;
            if (index < 0 || index >= _images.Count)
            {
                return;
            }

            var path = _imageService.GetImagePath(_images[index]);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return;
            }

            try
            {
                var preview = IssueAttachmentService.CreatePreviewCopy(path, _images[index].Id, Path.GetFileName(path));
                Process.Start(new ProcessStartInfo(preview) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SetSelectedImageRole(IssueImageRole role)
        {
            var index = _thumbsList.SelectedIndex;
            if (!_allowAttachPhoto || index < 0 || index >= _images.Count)
            {
                return;
            }

            try
            {
                var selected = _images[index];
                if (_imageService.SetImageRole(_issue.Id, selected.Id, role))
                {
                    ImagesAdded = true;
                    ReloadImages(selected.Id);
                    if (_pairStatusLabel != null)
                    {
                        _pairStatusLabel.Text = Loc.Get("Images.RoleUpdatedToast");
                        _pairStatusLabel.ForeColor = UiTheme.BrandDark;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip.Dispose();
                _previewBox.Image?.Dispose();
                _previewBox.Image = null;
            }

            base.Dispose(disposing);
        }
    }
}
