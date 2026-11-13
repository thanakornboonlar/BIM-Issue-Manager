using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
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
        private readonly bool _viewOnly;
        private readonly FlowLayoutPanel _imagesGallery;
        private readonly PictureBox _preview;
        private readonly Button _removeButton;
        private readonly Label _statusLabel;
        private Button _editImageButton;
        private Button _paintButton;
        private System.Windows.Forms.Timer _paintWatchTimer;
        private string _paintWatchPath;
        private IssueImage _paintWatchImage;
        private DateTime _paintWatchTimestampUtc;
        private long _paintWatchLength;
        private readonly List<Image> _galleryThumbnails = new List<Image>();
        private IList<IssueImage> _images = new List<IssueImage>();
        private Panel _dragSourceCard;
        private Control _dragStartControl;
        private Point _dragStartLocation;
        private int _selectedImageIndex = -1;

        public IssueImagesForm(
            Issue issue,
            string modelKey,
            IssueImageService imageService,
            bool viewOnly = false)
        {
            _issue = issue ?? throw new ArgumentNullException(nameof(issue));
            _modelKey = modelKey ?? throw new ArgumentNullException(nameof(modelKey));
            _imageService = imageService
                ?? throw new ArgumentNullException(nameof(imageService));
            _viewOnly = viewOnly;

            _imagesGallery = new FlowLayoutPanel
            {
                AutoScroll = true,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                Padding = new Padding(4),
                WrapContents = false
            };
            if (!_viewOnly)
            {
                _imagesGallery.AllowDrop = true;
                _imagesGallery.DragEnter += GalleryItem_DragEnter;
                _imagesGallery.DragOver += GalleryItem_DragOver;
                _imagesGallery.DragDrop += GalleryItem_DragDrop;
            }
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

            Text = (_viewOnly ? "View Issue Images - " : "Issue Images - ")
                + issue.Title;
            StartPosition = FormStartPosition.CenterParent;
            Width = 900;
            Height = 620;
            MinimumSize = new Size(680, 440);

            BuildLayout();
            _imagesGallery.SizeChanged += ImagesGallery_SizeChanged;
            _removeButton.Click += RemoveButton_Click;
            FormClosed += (sender, args) =>
            {
                CompletePaintWatchIfChanged();
                ClearPreview();
                ClearImageGallery();
            };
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
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));

            var heading = new Label
            {
                Dock = DockStyle.Fill,
                Text = _viewOnly
                    ? "Select a snapshot to view it."
                    : "Snapshots of the current Navisworks view for this issue",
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
            splitContainer.Panel1.Controls.Add(_imagesGallery);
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
            _editImageButton = new Button
            {
                Text = "Edit selected image",
                AutoSize = true,
                Enabled = false
            };
            _paintButton = new Button
            {
                Text = "Edit in Paint",
                AutoSize = true,
                Enabled = false
            };
            var closeButton = new Button
            {
                Text = "Close",
                AutoSize = true
            };
            _editImageButton.Visible = !_viewOnly;
            _paintButton.Visible = !_viewOnly;
            captureButton.Visible = !_viewOnly;
            _removeButton.Visible = !_viewOnly;
            captureButton.Click += CaptureButton_Click;
            _editImageButton.Click += EditImageButton_Click;
            _paintButton.Click += PaintButton_Click;
            closeButton.Click += (sender, args) => Close();
            actions.Controls.Add(captureButton);
            actions.Controls.Add(_editImageButton);
            actions.Controls.Add(_paintButton);
            actions.Controls.Add(_removeButton);
            actions.Controls.Add(closeButton);
            actions.Controls.Add(_statusLabel);

            layout.Controls.Add(heading, 0, 0);
            layout.Controls.Add(splitContainer, 0, 1);
            layout.Controls.Add(actions, 0, 2);
            Controls.Add(layout);
        }

        private void LoadImages(Guid? selectedImageId = null)
        {
            ClearImageGallery();
            _images = _imageService.GetIssueImages(_issue.Id);
            for (var index = 0; index < _images.Count; index++)
            {
                AddImageCard(index, _images[index]);
            }

            if (_images.Count > 0)
            {
                var selectedIndex = selectedImageId.HasValue
                    ? IndexOfImage(selectedImageId.Value)
                    : 0;
                SelectImageCard(selectedIndex >= 0 ? selectedIndex : 0);
            }
            else
            {
                _selectedImageIndex = -1;
                _removeButton.Enabled = false;
                _editImageButton.Enabled = false;
                _paintButton.Enabled = false;
                ClearPreview();
                _statusLabel.Text = _viewOnly
                    ? "No images are attached to this issue."
                    : string.Empty;
            }
        }

        private void AddImageCard(int index, IssueImage issueImage)
        {
            Image thumbnail = null;
            var imagePath = _imageService.GetImagePath(issueImage);
            try
            {
                if (File.Exists(imagePath))
                {
                    using (var source = Image.FromFile(imagePath))
                    {
                        thumbnail = CreateGalleryThumbnail(source);
                    }
                }
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                _statusLabel.Text = "One or more image thumbnails could not be loaded.";
            }

            var card = new Panel
            {
                BackColor = SystemColors.ControlLightLight,
                BorderStyle = BorderStyle.FixedSingle,
                Height = 156,
                Margin = new Padding(4),
                Tag = index
            };
            var content = new TableLayoutPanel
            {
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(4),
                RowCount = 2
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 72));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
            var picture = new PictureBox
            {
                BackColor = System.Drawing.Color.Gainsboro,
                Dock = DockStyle.Fill,
                Image = thumbnail,
                SizeMode = PictureBoxSizeMode.Zoom,
                Tag = index
            };
            var details = new Label
            {
                BackColor = SystemColors.ControlLightLight,
                Dock = DockStyle.Fill,
                Text = string.Format(
                    "Snapshot {0}\r\n{1}{2}",
                    index + 1,
                    issueImage.CreatedAtUtc.ToLocalTime().ToString("g"),
                    thumbnail == null ? "\r\nPreview unavailable" : string.Empty),
                TextAlign = ContentAlignment.MiddleCenter,
                Tag = index
            };
            var selectCard = new EventHandler((sender, args) =>
                SelectImageCard(index));
            card.Click += selectCard;
            picture.Click += selectCard;
            details.Click += selectCard;
            content.Controls.Add(picture, 0, 0);
            content.Controls.Add(details, 0, 1);
            card.Controls.Add(content);
            if (!_viewOnly)
            {
                EnableImageCardDragAndDrop(card);
                EnableImageCardDragAndDrop(content);
                EnableImageCardDragAndDrop(picture);
                EnableImageCardDragAndDrop(details);
            }
            _imagesGallery.Controls.Add(card);
            ResizeImageCard(card);
            if (thumbnail != null)
            {
                _galleryThumbnails.Add(thumbnail);
            }
        }

        private void EnableImageCardDragAndDrop(Control control)
        {
            control.AllowDrop = true;
            control.Cursor = Cursors.SizeAll;
            control.MouseDown += GalleryItem_MouseDown;
            control.MouseMove += GalleryItem_MouseMove;
            control.MouseUp += GalleryItem_MouseUp;
            control.DragEnter += GalleryItem_DragEnter;
            control.DragOver += GalleryItem_DragOver;
            control.DragDrop += GalleryItem_DragDrop;
        }

        private void GalleryItem_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            var control = sender as Control;
            _dragSourceCard = FindImageCard(control);
            _dragStartControl = _dragSourceCard == null ? null : control;
            _dragStartLocation = e.Location;
        }

        private void GalleryItem_MouseMove(object sender, MouseEventArgs e)
        {
            if (_dragSourceCard == null
                || _dragStartControl != sender
                || e.Button != MouseButtons.Left)
            {
                return;
            }

            var dragSize = SystemInformation.DragSize;
            if (Math.Abs(e.X - _dragStartLocation.X) < dragSize.Width / 2
                && Math.Abs(e.Y - _dragStartLocation.Y) < dragSize.Height / 2)
            {
                return;
            }

            var sourceCard = _dragSourceCard;
            DoDragDrop(sourceCard, DragDropEffects.Move);
            _dragSourceCard = null;
            _dragStartControl = null;
        }

        private void GalleryItem_MouseUp(object sender, MouseEventArgs e)
        {
            _dragSourceCard = null;
            _dragStartControl = null;
        }

        private static Panel FindImageCard(Control control)
        {
            while (control != null && control.Parent != null)
            {
                if (control.Parent is FlowLayoutPanel)
                {
                    return control as Panel;
                }

                control = control.Parent;
            }

            return null;
        }

        private static void GalleryItem_DragEnter(object sender, DragEventArgs e)
        {
            e.Effect = e.Data.GetDataPresent(typeof(Panel))
                ? DragDropEffects.Move
                : DragDropEffects.None;
        }

        private static void GalleryItem_DragOver(object sender, DragEventArgs e)
        {
            GalleryItem_DragEnter(sender, e);
        }

        private void GalleryItem_DragDrop(object sender, DragEventArgs e)
        {
            var sourceCard = e.Data.GetData(typeof(Panel)) as Panel;
            if (sourceCard == null || !_imagesGallery.Controls.Contains(sourceCard))
            {
                return;
            }

            var sourceIndex = (int)sourceCard.Tag;
            var dropLocation = _imagesGallery.PointToClient(
                new Point(e.X, e.Y));
            var targetCard = FindDropTargetCard(dropLocation);
            if (targetCard == null)
            {
                return;
            }

            var targetIndex = (int)targetCard.Tag;
            var insertIndex = targetIndex
                + (dropLocation.Y > targetCard.Top + targetCard.Height / 2 ? 1 : 0);
            if (sourceIndex < insertIndex)
            {
                insertIndex--;
            }

            insertIndex = Math.Max(0, Math.Min(_images.Count - 1, insertIndex));
            if (insertIndex == sourceIndex)
            {
                return;
            }

            var selectedImageId = _selectedImageIndex >= 0
                && _selectedImageIndex < _images.Count
                ? (Guid?)_images[_selectedImageIndex].Id
                : null;
            var reorderedImages = _images.ToList();
            var movedImage = reorderedImages[sourceIndex];
            reorderedImages.RemoveAt(sourceIndex);
            reorderedImages.Insert(insertIndex, movedImage);

            try
            {
                if (_imageService.ReorderImages(
                    _issue.Id,
                    reorderedImages.Select(image => image.Id).ToList()))
                {
                    LoadImages(selectedImageId);
                    _statusLabel.Text = "Image order saved.";
                }
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                try
                {
                    LoadImages(selectedImageId);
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

        private Panel FindDropTargetCard(Point location)
        {
            Panel lastCard = null;
            foreach (Control control in _imagesGallery.Controls)
            {
                var card = control as Panel;
                if (card == null)
                {
                    continue;
                }

                lastCard = card;
                if (location.Y < card.Bottom)
                {
                    return card;
                }
            }

            return lastCard;
        }

        private int IndexOfImage(Guid imageId)
        {
            for (var index = 0; index < _images.Count; index++)
            {
                if (_images[index].Id == imageId)
                {
                    return index;
                }
            }

            return -1;
        }

        private static Image CreateGalleryThumbnail(Image source)
        {
            const int width = 168;
            const int height = 100;
            var thumbnail = new Bitmap(width, height);
            var completed = false;
            try
            {
                using (var graphics = System.Drawing.Graphics.FromImage(thumbnail))
                {
                    graphics.Clear(System.Drawing.Color.Gainsboro);
                    graphics.InterpolationMode =
                        System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    var scale = Math.Min(
                        (double)width / source.Width,
                        (double)height / source.Height);
                    var drawWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
                    var drawHeight = Math.Max(1, (int)Math.Round(source.Height * scale));
                    graphics.DrawImage(
                        source,
                        new Rectangle(
                            (width - drawWidth) / 2,
                            (height - drawHeight) / 2,
                            drawWidth,
                            drawHeight));
                }

                completed = true;
                return thumbnail;
            }
            finally
            {
                if (!completed)
                {
                    thumbnail.Dispose();
                }
            }
        }

        private void SelectImageCard(int index)
        {
            _selectedImageIndex = index;
            _removeButton.Enabled = !_viewOnly && index >= 0 && index < _images.Count;
            _editImageButton.Enabled = _removeButton.Enabled;
            _paintButton.Enabled = _removeButton.Enabled;
            foreach (Control control in _imagesGallery.Controls)
            {
                var card = control as Panel;
                if (card == null)
                {
                    continue;
                }

                var content = card.Controls.Count > 0
                    ? card.Controls[0] as TableLayoutPanel
                    : null;
                var details = content == null
                    ? null
                    : content.GetControlFromPosition(0, 1) as Label;
                var isSelected = (int)card.Tag == index;
                if (details != null)
                {
                    details.BackColor = isSelected
                        ? SystemColors.Highlight
                        : SystemColors.ControlLightLight;
                    details.ForeColor = isSelected
                        ? SystemColors.HighlightText
                        : SystemColors.ControlText;
                }
            }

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

        private void ImagesGallery_SizeChanged(object sender, EventArgs e)
        {
            foreach (Control control in _imagesGallery.Controls)
            {
                var card = control as Panel;
                if (card != null)
                {
                    ResizeImageCard(card);
                }
            }
        }

        private void ResizeImageCard(Panel card)
        {
            card.Width = Math.Max(
                120,
                _imagesGallery.ClientSize.Width
                    - _imagesGallery.Padding.Horizontal
                    - SystemInformation.VerticalScrollBarWidth
                    - card.Margin.Horizontal);
        }

        private void ClearImageGallery()
        {
            var cards = new List<Control>();
            foreach (Control control in _imagesGallery.Controls)
            {
                cards.Add(control);
            }

            foreach (var control in cards)
            {
                var card = control as Panel;
                if (card != null && card.Controls.Count > 0)
                {
                    var content = card.Controls[0] as TableLayoutPanel;
                    var picture = content == null
                        ? null
                        : content.GetControlFromPosition(0, 0) as PictureBox;
                    if (picture != null)
                    {
                        picture.Image = null;
                    }
                }

                control.Dispose();
            }

            _imagesGallery.Controls.Clear();
            foreach (var thumbnail in _galleryThumbnails)
            {
                thumbnail.Dispose();
            }

            _galleryThumbnails.Clear();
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

        private void EditImageButton_Click(object sender, EventArgs e)
        {
            var index = _selectedImageIndex;
            if (index < 0 || index >= _images.Count)
            {
                return;
            }

            var image = _images[index];
            var imagePath = _imageService.GetImagePath(image);
            if (!File.Exists(imagePath))
            {
                _statusLabel.Text = "Image file is missing.";
                return;
            }

            Bitmap source;
            try
            {
                using (var loaded = Image.FromFile(imagePath))
                {
                    source = new Bitmap(loaded);
                }
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                _statusLabel.Text = "Could not load this image.";
                ShowImageError(exception);
                return;
            }

            using (source)
            using (var drawingForm = new IssueImageDrawingForm(source, true))
            {
                if (drawingForm.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    using (var annotatedImage = drawingForm.ResultImage)
                    {
                        _imageService.ReplaceImage(
                            _issue.Id,
                            image,
                            annotatedImage);
                    }

                    LoadImages(image.Id);
                    _statusLabel.Text = "Image updated.";
                }
                catch (Exception exception) when (IsImageOperationError(exception))
                {
                    try
                    {
                        LoadImages(image.Id);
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
        }

        private void PaintButton_Click(object sender, EventArgs e)
        {
            var index = _selectedImageIndex;
            if (index < 0 || index >= _images.Count)
            {
                return;
            }

            if (_paintWatchTimer != null)
            {
                _statusLabel.Text = "Finish the current Paint session before editing another image.";
                return;
            }

            var image = _images[index];
            var imagePath = _imageService.GetImagePath(image);
            if (!File.Exists(imagePath))
            {
                _statusLabel.Text = "Image file is missing.";
                return;
            }

            try
            {
                LaunchPaint(imagePath);
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                ShowImageError(exception);
                return;
            }

            var fileInfo = new FileInfo(imagePath);
            _paintWatchPath = imagePath;
            _paintWatchImage = image;
            _paintWatchTimestampUtc = fileInfo.LastWriteTimeUtc;
            _paintWatchLength = fileInfo.Length;
            _paintWatchTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _paintWatchTimer.Tick += PaintWatchTimer_Tick;
            _paintWatchTimer.Start();
            _statusLabel.Text =
                "Editing in Paint. Save the image in Paint to update this snapshot.";
        }

        private static void LaunchPaint(string imagePath)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "mspaint.exe",
                    Arguments = "\"" + imagePath + "\"",
                    UseShellExecute = true
                });
            }
            catch (Win32Exception)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = imagePath,
                    UseShellExecute = true
                });
            }
        }

        private void PaintWatchTimer_Tick(object sender, EventArgs e)
        {
            if (_paintWatchTimer == null || string.IsNullOrEmpty(_paintWatchPath))
            {
                return;
            }

            FileInfo fileInfo;
            try
            {
                fileInfo = new FileInfo(_paintWatchPath);
                if (!fileInfo.Exists
                    || (fileInfo.LastWriteTimeUtc == _paintWatchTimestampUtc
                        && fileInfo.Length == _paintWatchLength))
                {
                    return;
                }
            }
            catch (Exception exception) when (
                exception is IOException
                || exception is UnauthorizedAccessException)
            {
                return;
            }

            var image = _paintWatchImage;
            StopPaintWatch();
            try
            {
                _imageService.RegisterImageEdit(_issue.Id, image);
                LoadImages(image.Id);
                _statusLabel.Text = "Image updated in Paint.";
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                try
                {
                    LoadImages(image.Id);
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

        private void CompletePaintWatchIfChanged()
        {
            if (_paintWatchTimer == null || string.IsNullOrEmpty(_paintWatchPath))
            {
                StopPaintWatch();
                return;
            }

            try
            {
                var fileInfo = new FileInfo(_paintWatchPath);
                if (fileInfo.Exists
                    && (fileInfo.LastWriteTimeUtc != _paintWatchTimestampUtc
                        || fileInfo.Length != _paintWatchLength))
                {
                    _imageService.RegisterImageEdit(_issue.Id, _paintWatchImage);
                }
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                // The dialog is closing; keep the saved file and let the caller refresh.
            }
            finally
            {
                StopPaintWatch();
            }
        }

        private void StopPaintWatch()
        {
            if (_paintWatchTimer != null)
            {
                _paintWatchTimer.Stop();
                _paintWatchTimer.Tick -= PaintWatchTimer_Tick;
                _paintWatchTimer.Dispose();
                _paintWatchTimer = null;
            }

            _paintWatchPath = null;
            _paintWatchImage = null;
        }

        private void RemoveButton_Click(object sender, EventArgs e)
        {
            var index = _selectedImageIndex;
            if (index < 0 || index >= _images.Count)
            {
                return;
            }

            StopPaintWatch();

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
