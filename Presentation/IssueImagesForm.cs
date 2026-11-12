using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class IssueImagesForm : Form
    {
        private readonly Issue _issue;
        private readonly string _modelKey;
        private readonly IssueImageService _imageService;
        private readonly ListBox _imagesList;
        private readonly PictureBox _preview;
        private readonly Button _removeButton;
        private readonly Label _statusLabel;
        private IList<IssueImage> _images = new List<IssueImage>();

        public IssueImagesForm(
            Issue issue,
            string modelKey,
            IssueImageService imageService)
        {
            _issue = issue ?? throw new ArgumentNullException(nameof(issue));
            _modelKey = modelKey ?? throw new ArgumentNullException(nameof(modelKey));
            _imageService = imageService
                ?? throw new ArgumentNullException(nameof(imageService));

            _imagesList = new ListBox { Dock = DockStyle.Fill };
            _preview = new PictureBox
            {
                BackColor = System.Drawing.Color.DimGray,
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            _removeButton = new Button
            {
                Text = "Remove selected",
                AutoSize = true,
                Enabled = false
            };
            _statusLabel = new Label
            {
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            Text = "Issue Images - " + issue.Title;
            StartPosition = FormStartPosition.CenterParent;
            Width = 900;
            Height = 620;
            MinimumSize = new Size(680, 440);

            BuildLayout();
            _imagesList.SelectedIndexChanged += ImagesList_SelectedIndexChanged;
            _removeButton.Click += RemoveButton_Click;
            FormClosed += (sender, args) => ClearPreview();
            LoadImages();
        }

        private void BuildLayout()
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(8)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            var heading = new Label
            {
                Dock = DockStyle.Fill,
                Text = "Snapshots of the current Navisworks view for this issue",
                TextAlign = ContentAlignment.MiddleLeft
            };

            var splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                Size = new Size(850, 520),
                SplitterDistance = 230,
                Panel1MinSize = 160,
                Panel2MinSize = 280
            };
            splitContainer.Panel1.Controls.Add(_imagesList);
            splitContainer.Panel2.Controls.Add(_preview);

            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            var captureButton = new Button
            {
                Text = "Capture current view",
                AutoSize = true
            };
            var closeButton = new Button
            {
                Text = "Close",
                AutoSize = true
            };
            captureButton.Click += CaptureButton_Click;
            closeButton.Click += (sender, args) => Close();
            actions.Controls.Add(captureButton);
            actions.Controls.Add(_removeButton);
            actions.Controls.Add(closeButton);
            actions.Controls.Add(_statusLabel);

            layout.Controls.Add(heading, 0, 0);
            layout.Controls.Add(splitContainer, 0, 1);
            layout.Controls.Add(actions, 0, 2);
            Controls.Add(layout);
        }

        private void LoadImages()
        {
            _images = _imageService.GetIssueImages(_issue.Id);
            _imagesList.Items.Clear();
            for (var index = 0; index < _images.Count; index++)
            {
                _imagesList.Items.Add(string.Format(
                    "Snapshot {0} - {1}",
                    index + 1,
                    _images[index].CreatedAtUtc.ToLocalTime().ToString("g")));
            }

            if (_images.Count > 0)
            {
                _imagesList.SelectedIndex = 0;
            }
            else
            {
                _removeButton.Enabled = false;
                ClearPreview();
            }
        }

        private void ImagesList_SelectedIndexChanged(object sender, EventArgs e)
        {
            var index = _imagesList.SelectedIndex;
            _removeButton.Enabled = index >= 0 && index < _images.Count;
            ClearPreview();
            if (index < 0 || index >= _images.Count)
            {
                return;
            }

            var path = _imageService.GetImagePath(_images[index]);
            if (!File.Exists(path))
            {
                _statusLabel.Text = "Image file is missing.";
                return;
            }

            try
            {
                using (var image = Image.FromFile(path))
                {
                    _preview.Image = new Bitmap(image);
                }

                _statusLabel.Text = string.Empty;
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                _statusLabel.Text = "Could not load this image.";
                ShowImageError(exception);
            }
        }

        private void CaptureButton_Click(object sender, EventArgs e)
        {
            var document = GetActiveDocumentForModel();
            if (document == null)
            {
                return;
            }

            if (document.ActiveView == null)
            {
                MessageBox.Show(
                    this,
                    "Navisworks does not have an active view.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            try
            {
                using (var snapshot = document.ActiveView.GenerateImage(
                    ImageGenerationStyle.ScenePlusOverlay,
                    1280,
                    720,
                    true))
                {
                    if (snapshot == null)
                    {
                        throw new InvalidOperationException(
                            "Navisworks did not return an image for the current view.");
                    }

                    _imageService.AddSnapshot(_issue.Id, snapshot);
                }

                LoadImages();
                _statusLabel.Text = "Snapshot captured.";
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                ShowImageError(exception);
            }
        }

        private void RemoveButton_Click(object sender, EventArgs e)
        {
            var index = _imagesList.SelectedIndex;
            if (index < 0 || index >= _images.Count)
            {
                return;
            }

            var confirmation = MessageBox.Show(
                this,
                "Remove this snapshot from the issue and delete its managed image file?",
                "Remove issue image",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            try
            {
                _imageService.RemoveImage(_issue.Id, _images[index]);
                LoadImages();
                _statusLabel.Text = "Snapshot removed.";
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                try
                {
                    LoadImages();
                }
                catch (Exception refreshException) when (
                    IsImageOperationError(refreshException))
                {
                    ShowImageError(new AggregateException(exception, refreshException));
                    return;
                }

                ShowImageError(exception);
            }
        }

        private Document GetActiveDocumentForModel()
        {
            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null
                || document.IsClear
                || string.IsNullOrWhiteSpace(document.FileName))
            {
                MessageBox.Show(
                    this,
                    "Please open and save a Navisworks document before capturing a snapshot.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return null;
            }

            if (!string.Equals(
                document.FileName,
                _modelKey,
                StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    this,
                    "The active Navisworks document does not match the model linked to this issue list.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return null;
            }

            return document;
        }

        private void ClearPreview()
        {
            var currentImage = _preview.Image;
            _preview.Image = null;
            if (currentImage != null)
            {
                currentImage.Dispose();
            }
        }

        private void ShowImageError(Exception exception)
        {
            MessageBox.Show(
                this,
                "The issue image operation failed." + Environment.NewLine + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private static bool IsImageOperationError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is FormatException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is InvalidOperationException
                || exception is ArgumentException
                || exception is ExternalException
                || exception is OutOfMemoryException;
        }
    }
}
