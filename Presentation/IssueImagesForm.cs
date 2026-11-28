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
        private bool _viewOnly;
        private readonly bool _canSwitchToManage;
        private readonly FlowLayoutPanel _imagesGallery;
        private readonly PictureBox _preview;
        private readonly Button _removeButton;
        private readonly Label _statusLabel;
        private readonly Label _previewCaption;
        private readonly ToolTip _buttonToolTip = new ToolTip();
        private Label _headingLabel;
        private Label _galleryHintLabel;
        private Panel _leftActionHost;
        private Button _compareButton;
        private Button _manageButton;
        private Button _captureButton;
        private Button _addFileButton;
        private Button _setBeforeButton;
        private Button _setAfterButton;
        private Button _editImageButton;
        private Button _paintButton;
        private Button _moreButton;
        private Button _closeButton;
        private ContextMenuStrip _overflowMenu;
        private ContextMenuStrip _cardRoleMenu;
        private ToolStripMenuItem _cardRoleBeforeItem;
        private ToolStripMenuItem _cardRoleAfterItem;
        private ToolStripMenuItem _cardRoleClearItem;
        private int _contextCardIndex = -1;
        private readonly List<Button> _overflowButtons = new List<Button>();
        private System.Windows.Forms.Timer _paintWatchTimer;
        private string _paintWatchPath;
        private Guid _paintEditId;
        private IssueImage _paintWatchImage;
        private DateTime _paintWatchTimestampUtc;
        private long _paintWatchLength;
        private readonly List<Image> _galleryThumbnails = new List<Image>();
        private IList<IssueImage> _images = new List<IssueImage>();
        private int _resolvedBeforeIndex = -1;
        private int _resolvedAfterIndex = -1;
        private Panel _dragSourceCard;
        private Control _dragStartControl;
        private Point _dragStartLocation;
        private int _selectedImageIndex = -1;

        private readonly bool _canApproveAndClose;

        public bool EnteredManageMode { get; private set; }
        public bool ImagesModified { get; private set; }
        public bool ApproveAndCloseRequested { get; private set; }

        public IssueImagesForm(
            Issue issue,
            string modelKey,
            IssueImageService imageService,
            bool viewOnly = false,
            bool canSwitchToManage = true,
            bool canApproveAndClose = false)
        {
            _issue = issue ?? throw new ArgumentNullException(nameof(issue));
            _modelKey = modelKey ?? throw new ArgumentNullException(nameof(modelKey));
            _imageService = imageService
                ?? throw new ArgumentNullException(nameof(imageService));
            _viewOnly = viewOnly;
            _canSwitchToManage = canSwitchToManage;
            _canApproveAndClose = canApproveAndClose && _issue.Status != IssueStatus.Closed;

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
                Text = Loc.Text("Remove", "ลบ"),
                AutoSize = true,
                Enabled = false
            };
            _statusLabel = new Label
            {
                AutoSize = false,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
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

            UpdateFormTitle();
            StartPosition = FormStartPosition.CenterParent;
            Width = 980;
            Height = 640;
            MinimumSize = new Size(560, 440);
            UiTheme.ApplyForm(this);
            UiTheme.ConfigureRichToolTip(_buttonToolTip);

            BuildLayout();
            _imagesGallery.SizeChanged += ImagesGallery_SizeChanged;
            _removeButton.Click += RemoveButton_Click;
            FormClosed += (sender, args) =>
            {
                CompletePaintWatchIfChanged();
                ClearPreview();
                ClearImageGallery();
                _buttonToolTip.Dispose();
                _overflowMenu?.Dispose();
                _cardRoleMenu?.Dispose();
            };
            LoadImages();
            ApplyModeUi();
        }

        private void BuildLayout()
        {
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(10, 6, 10, 8)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            _headingLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var splitContainer = new SplitContainer
            {
                BackColor = UiTheme.Line,
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical
            };
            splitContainer.Panel1.BackColor = UiTheme.Surface;
            splitContainer.Panel2.BackColor = UiTheme.Surface;
            splitContainer.Panel1.Controls.Add(CreateGalleryHost());
            splitContainer.Panel2.Controls.Add(CreatePreviewHost());
            Shown += (sender, args) =>
            {
                splitContainer.Panel1MinSize = 160;
                splitContainer.Panel2MinSize = 220;
                var maxLeft = Math.Max(160, splitContainer.Width - 220 - splitContainer.SplitterWidth);
                splitContainer.SplitterDistance = Math.Min(245, maxLeft);
                LayoutActionButtons();
            };

            var bottom = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                RowCount = 1,
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Padding = new Padding(0, 6, 0, 0)
            };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            bottom.Paint += (s, args) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    args.Graphics.DrawLine(pen, 0, 0, bottom.ClientSize.Width, 0);
                }
            };

            _leftActionHost = new Panel
            {
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                Height = 34,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            _compareButton = new Button
            {
                Text = "◫ " + Loc.Get("Compare.Button"),
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_compareButton);
            _compareButton.Click += (sender, args) => OpenCompareDialog();
            _buttonToolTip.SetToolTip(_compareButton, Loc.Get("Compare.Tip"));

            _manageButton = new Button
            {
                Text = Loc.Text("Manage Images", "จัดการรูปภาพ"),
                Enabled = _canSwitchToManage
            };
            UiTheme.StyleFilterButton(_manageButton, true);
            _manageButton.Click += (sender, args) => EnterManageMode();
            _buttonToolTip.SetToolTip(
                _manageButton,
                _canSwitchToManage
                    ? Loc.Text("Switch to Manage Images mode (capture, markup, reorder, remove)", "สลับเข้าโหมดจัดการรูปภาพ (จับภาพ วาดแก้ เรียงลำดับ ลบ)")
                    : Loc.Text("Read-only database: image editing is disabled.", "ฐานข้อมูลแบบอ่านอย่างเดียว: ไม่สามารถแก้ไขรูปภาพได้"));

            _captureButton = new Button
            {
                Text = Loc.Text("+ Capture", "+ จับภาพ"),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_captureButton);
            _buttonToolTip.SetToolTip(_captureButton, Loc.Get("Images.CaptureSnapshot"));

            _addFileButton = new Button
            {
                Text = Loc.Get("Images.AddFile"),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_addFileButton);
            _buttonToolTip.SetToolTip(_addFileButton, Loc.Get("Tip.Images.AddFile"));

            _setBeforeButton = new Button
            {
                Text = Loc.Get("Images.SetBefore"),
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StyleFilterButton(_setBeforeButton, false);
            _buttonToolTip.SetToolTip(_setBeforeButton, Loc.Get("Tip.Images.SetBefore"));

            _setAfterButton = new Button
            {
                Text = Loc.Get("Images.SetAfter"),
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StyleFilterButton(_setAfterButton, false);
            _buttonToolTip.SetToolTip(_setAfterButton, Loc.Get("Tip.Images.SetAfter"));

            _editImageButton = new Button
            {
                Text = Loc.Text("Markup", "วาดแก้รูป"),
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_editImageButton);
            _buttonToolTip.SetToolTip(_editImageButton, Loc.Text("Edit selected image", "แก้ไข/วาดลงรูป"));

            _paintButton = new Button
            {
                Text = "Paint",
                Enabled = false,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_paintButton);
            _buttonToolTip.SetToolTip(_paintButton, Loc.Text("Edit in Paint", "เปิดแก้ใน Paint"));

            _removeButton.Text = Loc.Text("Remove", "ลบ");
            _removeButton.UseMnemonic = false;
            UiTheme.StyleDangerButton(_removeButton);
            _buttonToolTip.SetToolTip(_removeButton, Loc.Get("Editor.RemoveSnapshot"));

            _moreButton = new Button
            {
                Text = Loc.Text("More \u25BE", "เพิ่มเติม \u25BE"),
                Visible = false,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_moreButton);
            _moreButton.Click += MoreButton_Click;

            _overflowMenu = new ContextMenuStrip();
            UiTheme.AttachMenuRichToolTips(_overflowMenu);

            _cardRoleMenu = new ContextMenuStrip();
            UiTheme.AttachMenuRichToolTips(_cardRoleMenu);
            _cardRoleBeforeItem = new ToolStripMenuItem(Loc.Get("Images.SetBefore"))
            {
                ToolTipText = Loc.Get("Tip.Images.SetBefore")
            };
            _cardRoleBeforeItem.Click += (s, args) => SetCardIndexRole(_contextCardIndex, IssueImageRole.Before);
            _cardRoleAfterItem = new ToolStripMenuItem(Loc.Get("Images.SetAfter"))
            {
                ToolTipText = Loc.Get("Tip.Images.SetAfter")
            };
            _cardRoleAfterItem.Click += (s, args) => SetCardIndexRole(_contextCardIndex, IssueImageRole.After);
            _cardRoleClearItem = new ToolStripMenuItem(Loc.Get("Images.ClearRole"));
            _cardRoleClearItem.Click += (s, args) => SetCardIndexRole(_contextCardIndex, IssueImageRole.None);
            _cardRoleMenu.Items.AddRange(new ToolStripItem[]
            {
                _cardRoleBeforeItem,
                _cardRoleAfterItem,
                new ToolStripSeparator(),
                _cardRoleClearItem
            });

            _closeButton = new Button { Text = Loc.Get("Common.Close"), UseMnemonic = false };
            UiTheme.StyleActionButton(_closeButton);
            _closeButton.Click += (sender, args) => Close();

            ConfigureCompactButton(_compareButton);
            ConfigureCompactButton(_manageButton);
            ConfigureCompactButton(_captureButton);
            ConfigureCompactButton(_addFileButton);
            ConfigureCompactButton(_setBeforeButton);
            ConfigureCompactButton(_setAfterButton);
            ConfigureCompactButton(_editImageButton);
            ConfigureCompactButton(_paintButton);
            ConfigureCompactButton(_removeButton);
            ConfigureCompactButton(_moreButton);
            ConfigureCompactButton(_closeButton);
            _closeButton.Margin = new Padding(8, 2, 0, 2);

            _captureButton.Click += CaptureButton_Click;
            _addFileButton.Click += AddFileButton_Click;
            _setBeforeButton.Click += (sender, args) => SetSelectedImageRole(IssueImageRole.Before);
            _setAfterButton.Click += (sender, args) => SetSelectedImageRole(IssueImageRole.After);
            _editImageButton.Click += EditImageButton_Click;
            _paintButton.Click += PaintButton_Click;

            _statusLabel.AutoSize = false;
            _statusLabel.AutoEllipsis = true;
            _statusLabel.Height = 28;
            _statusLabel.Font = UiTheme.SmallFont;
            _statusLabel.ForeColor = UiTheme.Ink2;
            _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            _statusLabel.TextChanged += (sender, args) => LayoutActionButtons();

            _leftActionHost.Controls.Add(_compareButton);
            _leftActionHost.Controls.Add(_manageButton);
            _leftActionHost.Controls.Add(_captureButton);
            _leftActionHost.Controls.Add(_addFileButton);
            _leftActionHost.Controls.Add(_setBeforeButton);
            _leftActionHost.Controls.Add(_setAfterButton);
            _leftActionHost.Controls.Add(_editImageButton);
            _leftActionHost.Controls.Add(_paintButton);
            _leftActionHost.Controls.Add(_removeButton);
            _leftActionHost.Controls.Add(_moreButton);
            _leftActionHost.Controls.Add(_statusLabel);
            _leftActionHost.SizeChanged += (sender, args) => LayoutActionButtons();

            bottom.Controls.Add(_leftActionHost, 0, 0);
            bottom.Controls.Add(_closeButton, 1, 0);

            layout.Controls.Add(_headingLabel, 0, 0);
            layout.Controls.Add(splitContainer, 0, 1);
            layout.Controls.Add(bottom, 0, 2);
            Controls.Add(layout);
        }

        private static void ConfigureCompactButton(Button button)
        {
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(0, 28);
            button.MaximumSize = new Size(500, 28);
            button.Height = 28;
            button.Padding = new Padding(8, 0, 8, 0);
            button.Margin = new Padding(0, 2, 0, 2);
        }

        private void UpdateFormTitle()
        {
            Text = Loc.Text(
                _viewOnly ? "View Issue Images - " : "Issue Images - ",
                _viewOnly ? "ดูรูปภาพประเด็น - " : "จัดการรูปภาพประเด็น - ")
                + _issue.Title;
        }

        private void ApplyModeUi()
        {
            UpdateFormTitle();
            if (_headingLabel != null)
            {
                UpdateDynamicRoleAndCaptureUi();
            }
            if (_galleryHintLabel != null)
            {
                _galleryHintLabel.Text = _viewOnly
                    ? Loc.Text("Select a snapshot to preview it.", "เลือกรูปภาพเพื่อดูตัวอย่างขนาดใหญ่")
                    : Loc.Text("Drag cards to reorder. Right-click or use Set Before / Set After.", "ลากการ์ดเพื่อเรียงลำดับ คลิกขวาหรือใช้ปุ่ม Set Before / Set After");
            }
            if (_manageButton != null)
            {
                _manageButton.Enabled = _canSwitchToManage;
                if (_viewOnly && !_canSwitchToManage)
                {
                    _statusLabel.Text = Loc.Text("Read-only database: image editing is disabled.", "ฐานข้อมูลแบบอ่านอย่างเดียว: ไม่สามารถแก้ไขรูปภาพได้");
                }
            }

            LayoutActionButtons();
        }

        internal void EnterManageMode()
        {
            if (!_viewOnly || !_canSwitchToManage)
            {
                return;
            }

            _viewOnly = false;
            EnteredManageMode = true;

            _imagesGallery.AllowDrop = true;
            _imagesGallery.DragEnter -= GalleryItem_DragEnter;
            _imagesGallery.DragOver -= GalleryItem_DragOver;
            _imagesGallery.DragDrop -= GalleryItem_DragDrop;
            _imagesGallery.DragEnter += GalleryItem_DragEnter;
            _imagesGallery.DragOver += GalleryItem_DragOver;
            _imagesGallery.DragDrop += GalleryItem_DragDrop;

            var currentSelectedId = _selectedImageIndex >= 0 && _selectedImageIndex < _images.Count
                ? (Guid?)_images[_selectedImageIndex].Id
                : null;
            LoadImages(currentSelectedId);
            ApplyModeUi();
        }

        private void LayoutActionButtons()
        {
            if (_leftActionHost == null)
            {
                return;
            }

            _overflowButtons.Clear();
            var hostHeight = _leftActionHost.ClientSize.Height > 0 ? _leftActionHost.ClientSize.Height : 34;
            var top = Math.Max(0, Math.Min(8, (hostHeight - 28) / 2));
            const int gap = 6;
            int avail = _leftActionHost.ClientSize.Width;

            if (_viewOnly)
            {
                _captureButton.Visible = false;
                _addFileButton.Visible = false;
                _setBeforeButton.Visible = false;
                _setAfterButton.Visible = false;
                _editImageButton.Visible = false;
                _paintButton.Visible = false;
                _removeButton.Visible = false;
                _moreButton.Visible = false;

                var canCompare = _images != null && _images.Count >= 2;
                _compareButton.Visible = canCompare;
                _compareButton.Enabled = canCompare;
                var xPos = 0;
                if (canCompare)
                {
                    var cmpWidth = _compareButton.GetPreferredSize(new Size(400, 28)).Width;
                    _compareButton.SetBounds(xPos, top, cmpWidth, 28);
                    xPos += cmpWidth + gap;
                }

                _manageButton.Visible = true;
                var manageWidth = _manageButton.GetPreferredSize(new Size(400, 28)).Width;
                _manageButton.SetBounds(xPos, top, manageWidth, 28);

                int statusX = xPos + manageWidth + 10;
                int statusWidth = Math.Max(0, avail - statusX);
                _statusLabel.Visible = statusWidth >= 40 && !string.IsNullOrEmpty(_statusLabel.Text);
                _statusLabel.SetBounds(statusX, top, statusWidth, 28);
                return;
            }

            _manageButton.Visible = false;
            var tools = _images != null && _images.Count >= 2
                ? new[] { _compareButton, _captureButton, _addFileButton, _setBeforeButton, _setAfterButton, _editImageButton, _paintButton, _removeButton }
                : new[] { _captureButton, _addFileButton, _setBeforeButton, _setAfterButton, _editImageButton, _paintButton, _removeButton };
            _compareButton.Visible = _images != null && _images.Count >= 2;
            _compareButton.Enabled = _compareButton.Visible;
            int[] widths = new int[tools.Length];
            int totalAll = 0;
            for (int i = 0; i < tools.Length; i++)
            {
                widths[i] = tools[i].GetPreferredSize(new Size(400, 28)).Width;
                totalAll += widths[i] + (i > 0 ? gap : 0);
            }

            int moreWidth = _moreButton.GetPreferredSize(new Size(200, 28)).Width;
            bool fitsAll = avail <= 0 || totalAll <= avail;
            int limit = fitsAll ? int.MaxValue : Math.Max(0, avail - moreWidth - gap);

            int x = 0;
            bool overflowStarted = false;
            for (int i = 0; i < tools.Length; i++)
            {
                int w = widths[i];
                bool show = !overflowStarted && (fitsAll || i == 0 || (x + w <= limit));
                if (show)
                {
                    tools[i].Visible = true;
                    tools[i].SetBounds(x, top, w, 28);
                    x += w + gap;
                }
                else
                {
                    overflowStarted = true;
                    tools[i].Visible = false;
                    _overflowButtons.Add(tools[i]);
                }
            }

            if (_overflowButtons.Count > 0)
            {
                _moreButton.Visible = true;
                _moreButton.SetBounds(x, top, moreWidth, 28);
                x += moreWidth + gap;
            }
            else
            {
                _moreButton.Visible = false;
            }

            int statusLeft = x + 4;
            int statusAvail = Math.Max(0, avail - statusLeft);
            _statusLabel.Visible = statusAvail >= 60 && !string.IsNullOrEmpty(_statusLabel.Text);
            _statusLabel.SetBounds(statusLeft, top, statusAvail, 28);
        }

        private void MoreButton_Click(object sender, EventArgs e)
        {
            if (_overflowButtons.Count == 0 || _overflowMenu == null)
            {
                return;
            }

            _overflowMenu.Items.Clear();
            foreach (var button in _overflowButtons)
            {
                var captured = button;
                var tip = _buttonToolTip.GetToolTip(captured);
                var label = captured.Text;
                var item = new ToolStripMenuItem(label)
                {
                    Enabled = captured.Enabled,
                    ToolTipText = tip
                };
                if (captured == _removeButton)
                {
                    item.ForeColor = UiTheme.Danger;
                }
                item.Click += (s, args) => captured.PerformClick();
                _overflowMenu.Items.Add(item);
            }

            _overflowMenu.Show(_moreButton, new Point(0, -_overflowMenu.GetPreferredSize(Size.Empty).Height));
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
            host.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            host.Controls.Add(_imagesGallery, 0, 0);
            _galleryHintLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(8, 2, 8, 2),
                Text = _viewOnly
                    ? Loc.Text("Select a snapshot to preview it.", "เลือกรูปภาพเพื่อดูตัวอย่างขนาดใหญ่")
                    : Loc.Text("Drag cards to reorder. First image is primary.", "ลากการ์ดเพื่อเรียงลำดับ รูปแรกเป็นภาพหลัก"),
                TextAlign = ContentAlignment.MiddleLeft
            };
            host.Controls.Add(_galleryHintLabel, 0, 1);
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
            IssueImageRoleHelper.ResolveBeforeAfterIndices(_images, out _resolvedBeforeIndex, out _resolvedAfterIndex);
            for (var index = 0; index < _images.Count; index++)
            {
                AddImageCard(index, _images[index]);
            }

            UpdateDynamicRoleAndCaptureUi();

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
                _setBeforeButton.Enabled = false;
                _setAfterButton.Enabled = false;
                _removeButton.Enabled = false;
                _editImageButton.Enabled = false;
                _paintButton.Enabled = false;
                ClearPreview();
                _statusLabel.Text = _viewOnly
                    ? Loc.Text("No images are attached to this issue.", "ไม่มีรูปภาพแนบในประเด็นนี้")
                    : string.Empty;
            }

            LayoutActionButtons();
        }

        private void UpdateDynamicRoleAndCaptureUi()
        {
            var count = _images != null ? _images.Count : 0;
            if (_headingLabel != null)
            {
                if (count == 0)
                {
                    _headingLabel.Text = Loc.Get("Images.StatusEmpty");
                    _headingLabel.ForeColor = UiTheme.Ink2;
                }
                else if (_resolvedAfterIndex >= 0)
                {
                    _headingLabel.Text = Loc.Format("Images.StatusPairReady", count);
                    _headingLabel.ForeColor = UiTheme.Success;
                }
                else
                {
                    _headingLabel.Text = Loc.Format("Images.StatusBeforeOnly", count);
                    _headingLabel.ForeColor = UiTheme.Warn;
                }
            }

            if (_captureButton != null)
            {
                _captureButton.Text = count >= 1
                    ? Loc.Get("Images.CaptureAfter")
                    : Loc.Text("+ Capture", "+ จับภาพ");
                _buttonToolTip.SetToolTip(
                    _captureButton,
                    Loc.Get(count >= 1 ? "Tip.Images.CaptureAfter" : "Images.CaptureSnapshot"));
            }

            if (_addFileButton != null)
            {
                _addFileButton.Text = count >= 1
                    ? Loc.Get("Images.AddAfterFile")
                    : Loc.Get("Images.AddFile");
                _buttonToolTip.SetToolTip(_addFileButton, Loc.Get("Tip.Images.AddFile"));
            }
        }

        private void OpenCompareDialog()
        {
            if (_images == null || _images.Count < 2)
            {
                MessageBox.Show(
                    this,
                    Loc.Get("Compare.NeedTwoImages"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new BeforeAfterImageCompareForm(_issue, _images, _imageService, _canApproveAndClose))
            {
                dlg.ShowDialog(this);
                if (dlg.ApproveAndCloseRequested)
                {
                    ApproveAndCloseRequested = true;
                    DialogResult = DialogResult.OK;
                    Close();
                }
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
            var isBefore = index == _resolvedBeforeIndex;
            var isAfter = index == _resolvedAfterIndex;
            var roleText = isBefore
                ? Loc.Get("Images.RoleBefore")
                : isAfter
                    ? Loc.Get("Images.RoleAfter")
                    : Loc.Get("Images.RoleRef");
            var roleBadge = new Label
            {
                AutoSize = true,
                Font = UiTheme.MicroBoldFont,
                ForeColor = isBefore ? UiTheme.BrandDark : isAfter ? UiTheme.Success : UiTheme.Ink2,
                BackColor = isBefore ? UiTheme.BrandSoft : isAfter ? UiTheme.SuccessSoft : UiTheme.NeutralSoft,
                Padding = new Padding(5, 1, 5, 1),
                Location = new Point(4, 4),
                Text = roleText,
                Tag = index,
                UseMnemonic = false
            };
            picture.Controls.Add(roleBadge);
            roleBadge.BringToFront();

            var roleTag = isBefore
                ? $" [{Loc.Get("Images.RoleBefore")}]"
                : isAfter
                    ? $" [{Loc.Get("Images.RoleAfter")}]"
                    : string.Empty;
            var details = new Label
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = string.Format(
                    Loc.Text("Snapshot {0}{1}\r\n{2}{3}", "ภาพที่ {0}{1}\r\n{2}{3}"),
                    index + 1,
                    roleTag,
                    Loc.FormatLocalDateTime(issueImage.CreatedAtUtc),
                    thumbnail == null ? Loc.Text("\r\nPreview unavailable", "\r\nไม่สามารถแสดงตัวอย่างได้") : string.Empty),
                TextAlign = ContentAlignment.MiddleCenter,
                Tag = index
            };
            var selectCard = new EventHandler((sender, args) =>
                SelectImageCard(index));
            card.Click += selectCard;
            picture.Click += selectCard;
            roleBadge.Click += selectCard;
            details.Click += selectCard;
            if (!_viewOnly && _cardRoleMenu != null)
            {
                MouseEventHandler rightClickHandler = (s, me) =>
                {
                    if (me.Button != MouseButtons.Right)
                    {
                        return;
                    }
                    _contextCardIndex = index;
                    SelectImageCard(index);
                    _cardRoleMenu.Show((Control)s, me.Location);
                };
                card.MouseUp += rightClickHandler;
                picture.MouseUp += rightClickHandler;
                roleBadge.MouseUp += rightClickHandler;
                details.MouseUp += rightClickHandler;
            }
            content.Controls.Add(picture, 0, 0);
            content.Controls.Add(details, 0, 1);
            card.Controls.Add(content);
            if (!_viewOnly)
            {
                EnableImageCardDragAndDrop(card);
                EnableImageCardDragAndDrop(content);
                EnableImageCardDragAndDrop(picture);
                EnableImageCardDragAndDrop(roleBadge);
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
                    ImagesModified = true;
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
            var hasValidSelection = index >= 0 && index < _images.Count;
            _removeButton.Enabled = !_viewOnly && hasValidSelection;
            _editImageButton.Enabled = _removeButton.Enabled;
            _paintButton.Enabled = _removeButton.Enabled;
            _setBeforeButton.Enabled = _removeButton.Enabled;
            _setAfterButton.Enabled = _removeButton.Enabled;
            UiTheme.StyleFilterButton(_setBeforeButton, hasValidSelection && index == _resolvedBeforeIndex);
            UiTheme.StyleFilterButton(_setAfterButton, hasValidSelection && index == _resolvedAfterIndex);

            if (hasValidSelection)
            {
                var roleSuffix = index == _resolvedBeforeIndex
                    ? $" [{Loc.Get("Images.RoleBefore")}]"
                    : index == _resolvedAfterIndex
                        ? $" [{Loc.Get("Images.RoleAfter")}]"
                        : $" [{Loc.Get("Images.RoleRef")}]";
                _previewCaption.Text = Loc.TextFormat(
                    "Snapshot {0}{1} — captured {2}",
                    "ภาพที่ {0}{1} — บันทึกเมื่อ {2}",
                    index + 1,
                    roleSuffix,
                    Loc.FormatLocalDateTime(_images[index].CreatedAtUtc));
            }
            else
            {
                _previewCaption.Text = Loc.Text("No image selected", "ยังไม่ได้เลือกรูปภาพ");
            }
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

                _statusLabel.Text = _viewOnly && !_canSwitchToManage
                    ? Loc.Text("Read-only database: image editing is disabled.", "ฐานข้อมูลแบบอ่านอย่างเดียว: ไม่สามารถแก้ไขรูปภาพได้")
                    : string.Empty;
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
                var hadImages = _images != null && _images.Count >= 1;
                IssueImage added;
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

                    added = _imageService.AddSnapshot(_issue.Id, snapshot);
                }

                ImagesModified = true;
                LoadImages(added?.Id);
                _statusLabel.Text = Loc.Get(hadImages ? "Images.SavedAfterToast" : "Images.SavedBeforeToast");
            }
            catch (Exception exception) when (IsImageOperationError(exception))
            {
                ShowImageError(exception);
            }
        }

        private void AddFileButton_Click(object sender, EventArgs e)
        {
            if (_viewOnly)
            {
                return;
            }

            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = Loc.Get("Images.AddFile");
                dialog.Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*";
                dialog.Multiselect = true;
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                var hadImages = _images != null && _images.Count >= 1;
                Guid? lastAddedId = null;
                try
                {
                    foreach (var filePath in dialog.FileNames)
                    {
                        using (var loaded = Image.FromFile(filePath))
                        using (var bitmap = new Bitmap(loaded))
                        {
                            var added = _imageService.AddSnapshot(_issue.Id, bitmap);
                            lastAddedId = added?.Id ?? lastAddedId;
                            ImagesModified = true;
                        }
                    }

                    if (lastAddedId.HasValue)
                    {
                        LoadImages(lastAddedId);
                        _statusLabel.Text = Loc.Get(hadImages ? "Images.SavedAfterToast" : "Images.SavedBeforeToast");
                    }
                }
                catch (Exception exception) when (IsImageOperationError(exception))
                {
                    ShowImageError(exception);
                }
            }
        }

        private void SetSelectedImageRole(IssueImageRole role)
        {
            SetCardIndexRole(_selectedImageIndex, role);
        }

        private void SetCardIndexRole(int index, IssueImageRole role)
        {
            if (_viewOnly || _images == null || index < 0 || index >= _images.Count)
            {
                return;
            }

            var target = _images[index];
            try
            {
                if (_imageService.SetImageRole(_issue.Id, target.Id, role))
                {
                    ImagesModified = true;
                    LoadImages(target.Id);
                    _statusLabel.Text = Loc.Get("Images.RoleUpdatedToast");
                }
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
                    Guid updatedId;
                    using (var annotatedImage = drawingForm.ResultImage)
                    {
                        updatedId = _imageService.ReplaceImage(
                            _issue.Id,
                            image,
                            annotatedImage);
                    }

                    ImagesModified = true;
                    LoadImages(updatedId);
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
                Guid updatedId;
                using (var edited = new Bitmap(_paintWatchPath))
                    updatedId = _imageService.ReplaceImage(_issue.Id, image, edited, _paintEditId);
                StopPaintWatch();
                ImagesModified = true;
                LoadImages(updatedId);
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
                    ImagesModified = true;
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
                ImagesModified = true;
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
