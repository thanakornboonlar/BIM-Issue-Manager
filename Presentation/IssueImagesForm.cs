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
using BIMIssueManager.AddIn.Presentation.Localization;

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
        private readonly Label _previewCaption;
        private Button _editImageButton;
        private Button _paintButton;
        private System.Windows.Forms.Timer _paintWatchTimer;
        private string _paintWatchPath;
        private Guid _paintEditId;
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
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                Padding = new Padding(6),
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
                BackColor = System.Drawing.Color.FromArgb(0x0F, 0x17, 0x2A),
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            _removeButton = new Button
            {
                Text = Loc.Text("Remove selected", "ลบรูปที่เลือก"),
                AutoSize = true,
                Enabled = false
            };
            _statusLabel = new Label
            {
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft
            };
            _previewCaption = new Label
            {
                AutoSize = false,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(8, 0, 0, 0),
                Text = Loc.Text("No image selected", "ยังไม่ได้เลือกรูปภาพ"),
                TextAlign = ContentAlignment.MiddleLeft
            };

            Text = Loc.Text(
                _viewOnly ? "View Issue Images - " : "Issue Images - ",
                _viewOnly ? "ดูรูปภาพประเด็น - " : "จัดการรูปภาพประเด็น - ")
                + issue.Title;
            StartPosition = FormStartPosition.CenterParent;
            Width = 980;
            Height = 640;
            MinimumSize = new Size(760, 480);
            UiTheme.ApplyForm(this);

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
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(10, 8, 10, 8)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));

            var heading = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = _viewOnly
                    ? Loc.Text("Select a snapshot to view it.", "เลือกรูปภาพเพื่อดูตัวอย่างขนาดใหญ่")
                    : Loc.Text("Snapshots of the current Navisworks view for this issue", "รูปภาพมุมมอง Navisworks สำหรับประเด็นนี้"),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var splitContainer = new SplitContainer
            {
                BackColor = UiTheme.Line,
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                Size = new Size(850, 520),
                SplitterDistance = 270,
                Panel1MinSize = 200,
                Panel2MinSize = 280
            };
            splitContainer.Panel1.BackColor = UiTheme.Surface;
            splitContainer.Panel2.BackColor = UiTheme.Surface;
            splitContainer.Panel1.Controls.Add(CreateGalleryHost());
            splitContainer.Panel2.Controls.Add(CreatePreviewHost());

            var actions = new FlowLayoutPanel
            {
                AutoScroll = false,
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(0, 2, 0, 0),
                WrapContents = true
            };
            var captureButton = new Button { Text = Loc.Get("Images.CaptureSnapshot") };
            UiTheme.StylePrimaryButton(captureButton);
            _editImageButton = new Button
            {
                Text = Loc.Text("Edit selected image", "แก้ไข/วาดลงรูป"),
                Enabled = false
            };
            UiTheme.StyleActionButton(_editImageButton);
            _paintButton = new Button
            {
                Text = Loc.Text("Edit in Paint", "เปิดแก้ใน Paint"),
                Enabled = false
            };
            UiTheme.StyleActionButton(_paintButton);
            _removeButton.Text = Loc.Get("Editor.RemoveSnapshot");
            UiTheme.StyleDangerButton(_removeButton);
            var closeButton = new Button { Text = Loc.Get("Common.Close") };
            UiTheme.StyleActionButton(closeButton);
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

            _statusLabel.AutoSize = false;
            _statusLabel.Dock = DockStyle.Fill;
            _statusLabel.Font = UiTheme.SmallFont;
            _statusLabel.ForeColor = UiTheme.Ink2;
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;

            var bottom = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bottom.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            bottom.Controls.Add(actions, 0, 0);
            bottom.Controls.Add(_statusLabel, 0, 1);

            layout.Controls.Add(heading, 0, 0);
            layout.Controls.Add(splitContainer, 0, 1);
            layout.Controls.Add(bottom, 0, 2);
            Controls.Add(layout);
        }

        private Control CreateGalleryHost()
        {
            var host = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            host.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            host.Controls.Add(_imagesGallery, 0, 0);
            host.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(8, 4, 8, 0),
                Text = _viewOnly
                    ? "Select a snapshot to preview it."
                    : "Drag cards to reorder. The first image is the primary thumbnail and Excel image.",
                TextAlign = ContentAlignment.TopLeft
            }, 0, 1);
            return host;
        }

        private Control CreatePreviewHost()
        {
            var host = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            host.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _previewCaption.Dock = DockStyle.Fill;
            host.Controls.Add(_previewCaption, 0, 0);
            host.Controls.Add(_preview, 0, 1);
            return host;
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
                    ? Loc.Text("No images are attached to this issue.", "ไม่มีรูปภาพแนบในประเด็นนี้")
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
                _statusLabel.Text = Loc.Text("One or more image thumbnails could not be loaded.", "ไม่สามารถโหลดภาพขนาดย่อบางรูปได้");
            }

            var card = new Panel
            {
                BackColor = UiTheme.Surface,
                BorderStyle = BorderStyle.None,
                Height = 156,
                Margin = new Padding(4),
                Padding = new Padding(1),
                Tag = index
            };
            card.Paint += (sender, args) =>
            {
                var selected = (int)card.Tag == _selectedImageIndex;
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
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Image = thumbnail,
                SizeMode = PictureBoxSizeMode.Zoom,
                Tag = index
            };
            var details = new Label
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = string.Format(
                    Loc.Text("Snapshot {0}{1}\r\n{2}{3}", "ภาพที่ {0}{1}\r\n{2}{3}"),
                    index + 1,
                    index == 0 ? Loc.Text(" · Primary", " · ภาพหลัก") : string.Empty,
                    Loc.FormatLocalDateTime(issueImage.CreatedAtUtc),
                    thumbnail == null ? Loc.Text("\r\nPreview unavailable", "\r\nไม่สามารถแสดงตัวอย่างได้") : string.Empty),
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
                    _statusLabel.Text = Loc.Text("Image order saved.", "บันทึกลำดับรูปภาพแล้ว");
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
            _previewCaption.Text = index >= 0 && index < _images.Count
                ? Loc.TextFormat(
                    "Snapshot {0}{1} — captured {2}",
                    "ภาพที่ {0}{1} — บันทึกเมื่อ {2}",
                    index + 1,
                    index == 0 ? Loc.Text(" (primary)", " (ภาพหลัก)") : string.Empty,
                    Loc.FormatLocalDateTime(_images[index].CreatedAtUtc))
                : Loc.Text("No image selected", "ยังไม่ได้เลือกรูปภาพ");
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
                card.Invalidate();
                if (details != null)
                {
                    details.BackColor = isSelected
                        ? UiTheme.BrandSoft
                        : UiTheme.Surface;
                    details.ForeColor = isSelected
                        ? UiTheme.BrandDark
                        : UiTheme.Ink2;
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
                _statusLabel.Text = Loc.Text("Image file is missing.", "ไม่พบไฟล์รูปภาพ");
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
                _statusLabel.Text = Loc.Text("Could not load this image.", "ไม่สามารถโหลดรูปภาพนี้ได้");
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
                    Loc.Text("Navisworks does not have an active view.", "Navisworks ไม่มีมุมมองที่เปิดใช้งานอยู่"),
                    Loc.Get("Common.AppTitle"),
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
                            Loc.Text("Navisworks did not return an image for the current view.", "Navisworks ไม่ได้ส่งคืนภาพจากมุมมองปัจจุบัน"));
                    }

                    _imageService.AddSnapshot(_issue.Id, snapshot);
                }

                LoadImages();
                _statusLabel.Text = Loc.Text("Snapshot captured.", "จับภาพหน้าจอแล้ว");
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
                _statusLabel.Text = Loc.Text("Image file is missing.", "ไม่พบไฟล์รูปภาพ");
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
                _statusLabel.Text = Loc.Text("Could not load this image.", "ไม่สามารถโหลดรูปภาพนี้ได้");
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
                    _statusLabel.Text = Loc.Text("Image updated.", "อัปเดตรูปภาพแล้ว");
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
                _statusLabel.Text = Loc.Text("Finish the current Paint session before editing another image.", "กรุณาปิดการแก้ไขใน Paint รอบปัจจุบันก่อนแก้ไขรูปอื่น");
                return;
            }

            var image = _images[index];
            var imagePath = _imageService.GetImagePath(image);
            if (!File.Exists(imagePath))
            {
                _statusLabel.Text = Loc.Text("Image file is missing.", "ไม่พบไฟล์รูปภาพ");
                return;
            }

            var editPath = Path.Combine(Path.GetTempPath(), "BIMIssue-edit-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                File.Copy(imagePath, editPath);
                _paintWatchPath = editPath;
                _paintEditId = Guid.NewGuid();
                LaunchPaint(editPath);
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                ShowImageError(exception);
                return;
            }

            var fileInfo = new FileInfo(editPath);
            _paintWatchImage = image;
            _paintWatchTimestampUtc = fileInfo.LastWriteTimeUtc;
            _paintWatchLength = fileInfo.Length;
            _paintWatchTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _paintWatchTimer.Tick += PaintWatchTimer_Tick;
            _paintWatchTimer.Start();
            _statusLabel.Text =
                Loc.Text("Editing in Paint. Save the image in Paint to update this snapshot.", "กำลังแก้ไขใน Paint — กดบันทึก (Save) ใน Paint เพื่ออัปเดตภาพ");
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
            try
            {
                using (var edited = new Bitmap(_paintWatchPath))
                    _imageService.ReplaceImage(_issue.Id, image, edited, _paintEditId);
                StopPaintWatch();
                LoadImages(image.Id);
                _statusLabel.Text = Loc.Text("Image updated in Paint.", "อัปเดตรูปภาพจาก Paint แล้ว");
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
                    using (var edited = new Bitmap(_paintWatchPath))
                        _imageService.ReplaceImage(_issue.Id, _paintWatchImage, edited, _paintEditId);
                }
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                var retained = _paintWatchPath;
                _paintWatchPath = null;
                ShowImageError(new IOException("Edited copy retained at " + retained, exception));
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

            if (_paintWatchPath != null)
            {
                try { File.Delete(_paintWatchPath); }
                catch (IOException) { /* Paint may still have its temporary copy open. */ }
                catch (UnauthorizedAccessException) { }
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

            CompletePaintWatchIfChanged();

            var confirmation = MessageBox.Show(
                this,
                Loc.Text(
                    "Remove this snapshot from the issue and delete its managed image file?",
                    "ต้องการลบรูปภาพนี้ออกจากประเด็นและลบไฟล์รูปภาพหรือไม่?"),
                Loc.Text("Remove issue image", "ลบรูปภาพประเด็น"),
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
                _statusLabel.Text = Loc.Text("Snapshot removed.", "ลบรูปภาพแล้ว");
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
                    Loc.Text(
                        "Please open and save a Navisworks document before capturing a snapshot.",
                        "กรุณาเปิดและบันทึกไฟล์ Navisworks ก่อนจับภาพหน้าจอ"),
                    Loc.Get("Common.AppTitle"),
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
                    Loc.Text(
                        "The active Navisworks document does not match the model linked to this issue list.",
                        "ไฟล์ Navisworks ที่เปิดอยู่ไม่ตรงกับโมเดลที่เชื่อมโยงกับรายการประเด็นนี้"),
                    Loc.Get("Common.AppTitle"),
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
                Loc.Text("The issue image operation failed.", "การทำงานกับรูปภาพประเด็นล้มเหลว") + Environment.NewLine + exception.Message,
                Loc.Get("Common.AppTitle"),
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
