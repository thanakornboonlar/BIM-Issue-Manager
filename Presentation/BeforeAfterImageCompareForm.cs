using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Side-by-side and interactive Wipe Slider comparison dialog for Before (earliest)
    /// and After (verification/latest) issue snapshots. Shared between Navisworks and Revit.
    /// </summary>
    internal sealed class BeforeAfterImageCompareForm : Form
    {
        private readonly Issue _issue;
        private readonly IList<IssueImage> _images;
        private readonly IssueImageService _imageService;
        private readonly bool _canApproveAndClose;

        private Button _sideBySideButton;
        private Button _wipeSliderButton;
        private ComboBox _beforePicker;
        private ComboBox _afterPicker;
        private Label _beforeCaptionLabel;
        private Label _afterCaptionLabel;
        private TableLayoutPanel _sideBySideHost;
        private PictureBox _beforePictureBox;
        private PictureBox _afterPictureBox;
        private TableLayoutPanel _wipeHost;
        private WipeCompareCanvas _wipeCanvas;
        private TrackBar _wipeTrackBar;
        private Label _dragHintLabel;
        private Button _approveCloseButton;
        private Button _closeButton;

        private Bitmap _beforeBitmap;
        private Bitmap _afterBitmap;
        private bool _isWipeMode;
        private bool _updatingPickers;

        public bool ApproveAndCloseRequested { get; private set; }

        internal bool IsWipeModeForTest => _isWipeMode;
        internal Button ApproveButtonForTest => _approveCloseButton;

        internal void ToggleWipeModeForTest(bool wipeMode) => SetCompareMode(wipeMode);

        internal void SetWipePercentForTest(int percent)
        {
            var clamped = Math.Max(5, Math.Min(95, percent));
            if (_wipeTrackBar != null) _wipeTrackBar.Value = clamped;
            if (_wipeCanvas != null) _wipeCanvas.WipePercent = clamped;
        }

        public BeforeAfterImageCompareForm(
            Issue issue,
            IList<IssueImage> images,
            IssueImageService imageService,
            bool canApproveAndClose = false)
        {
            _issue = issue ?? throw new ArgumentNullException(nameof(issue));
            _images = images ?? new List<IssueImage>();
            _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
            _canApproveAndClose = canApproveAndClose && _issue.Status != IssueStatus.Closed;

            Text = Loc.Format(
                "Compare.WindowTitle",
                string.IsNullOrWhiteSpace(_issue.DisplayId) ? _issue.Title : (_issue.DisplayId + " · " + _issue.Title));
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(740, 520);
            ClientSize = new Size(1020, 660);
            UiTheme.ApplyForm(this);

            BuildLayout();
            PopulateImagePickers();
            SetCompareMode(false);
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 4
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

            root.Controls.Add(CreateHeaderBar(), 0, 0);
            root.Controls.Add(CreatePickerStrip(), 0, 1);
            root.Controls.Add(CreateStageArea(), 0, 2);
            root.Controls.Add(CreateFooterBar(), 0, 3);
            Controls.Add(root);
        }

        private Control CreateHeaderBar()
        {
            var header = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 8, 14, 8)
            };
            header.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, header.ClientSize);

            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var leftFlow = new FlowLayoutPanel
            {
                AutoSize = false,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(0, 4, 0, 0),
                WrapContents = false
            };

            var idTitle = new Label
            {
                AutoSize = true,
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Margin = new Padding(0, 2, 10, 0),
                Text = (string.IsNullOrWhiteSpace(_issue.DisplayId) ? string.Empty : _issue.DisplayId + " · ") + _issue.Title,
                UseMnemonic = false
            };
            var statusPill = new PillLabel { Margin = new Padding(0, 3, 6, 0) };
            statusPill.SetPill(
                IssueStatusDisplay.GetDisplayName(_issue.Status),
                UiTheme.GetStatusForeColor(_issue.Status),
                UiTheme.GetStatusBackColor(_issue.Status));
            var priorityPill = new PillLabel { Margin = new Padding(0, 3, 0, 0) };
            priorityPill.SetPill(
                Loc.Priority(_issue.Priority),
                UiTheme.GetPriorityForeColor(_issue.Priority),
                UiTheme.GetPriorityBackColor(_issue.Priority));

            leftFlow.Controls.Add(idTitle);
            leftFlow.Controls.Add(statusPill);
            leftFlow.Controls.Add(priorityPill);

            var modeFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(0, 4, 0, 0),
                WrapContents = false
            };

            _sideBySideButton = new Button
            {
                AutoSize = true,
                Height = 28,
                Margin = new Padding(0, 0, 6, 0),
                Text = "◫ " + Loc.Get("Compare.SideBySide"),
                UseMnemonic = false
            };
            _sideBySideButton.Click += (s, e) => SetCompareMode(false);

            _wipeSliderButton = new Button
            {
                AutoSize = true,
                Height = 28,
                Margin = new Padding(0),
                Text = "◨ " + Loc.Get("Compare.WipeSlider"),
                UseMnemonic = false
            };
            _wipeSliderButton.Click += (s, e) => SetCompareMode(true);

            modeFlow.Controls.Add(_sideBySideButton);
            modeFlow.Controls.Add(_wipeSliderButton);

            layout.Controls.Add(leftFlow, 0, 0);
            layout.Controls.Add(modeFlow, 1, 0);
            header.Controls.Add(layout);
            return header;
        }

        private Control CreatePickerStrip()
        {
            var bar = new Panel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 6, 14, 6)
            };
            bar.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, bar.ClientSize);

            var row = new TableLayoutPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            _beforePicker = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiTheme.BodyFont,
                Width = 240
            };
            UiTheme.StyleInput(_beforePicker);
            _beforePicker.SelectedIndexChanged += (s, e) =>
            {
                if (!_updatingPickers) LoadSelectedPairBitmaps();
            };

            _afterPicker = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiTheme.BodyFont,
                Width = 240
            };
            UiTheme.StyleInput(_afterPicker);
            _afterPicker.SelectedIndexChanged += (s, e) =>
            {
                if (!_updatingPickers) LoadSelectedPairBitmaps();
            };

            row.Controls.Add(BuildPickerGroup(Loc.Get("Compare.BeforeTag"), UiTheme.Danger, UiTheme.DangerSoft, Loc.Get("Compare.BeforePicker"), _beforePicker), 0, 0);
            row.Controls.Add(BuildPickerGroup(Loc.Get("Compare.AfterTag"), UiTheme.Success, UiTheme.SuccessSoft, Loc.Get("Compare.AfterPicker"), _afterPicker), 1, 0);
            bar.Controls.Add(row);
            return bar;
        }

        private static Control BuildPickerGroup(
            string pillText,
            Color pillFore,
            Color pillBack,
            string labelText,
            ComboBox combo)
        {
            var flow = new FlowLayoutPanel
            {
                BackColor = UiTheme.SurfaceAlt,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                Padding = new Padding(0),
                WrapContents = false
            };

            var pill = new PillLabel { Margin = new Padding(0, 4, 8, 0) };
            pill.SetPill(pillText, pillFore, pillBack);

            var lbl = new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(0, 6, 6, 0),
                Text = labelText,
                UseMnemonic = false
            };

            combo.Margin = new Padding(0, 1, 0, 0);
            flow.Controls.Add(pill);
            flow.Controls.Add(lbl);
            flow.Controls.Add(combo);
            return flow;
        }

        private Control CreateStageArea()
        {
            var host = new Panel
            {
                BackColor = UiTheme.Canvas,
                Dock = DockStyle.Fill,
                Padding = new Padding(12)
            };

            // 1. Side-by-side layout
            _sideBySideHost = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            _sideBySideHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _sideBySideHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _sideBySideHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var beforeCard = CreateImageCard(
                Loc.Get("Compare.BeforeTag"),
                UiTheme.Danger,
                UiTheme.DangerSoft,
                new Padding(0, 0, 6, 0),
                out _beforeCaptionLabel,
                out _beforePictureBox);
            var afterCard = CreateImageCard(
                Loc.Get("Compare.AfterTag"),
                UiTheme.Success,
                UiTheme.SuccessSoft,
                new Padding(6, 0, 0, 0),
                out _afterCaptionLabel,
                out _afterPictureBox);

            _sideBySideHost.Controls.Add(beforeCard, 0, 0);
            _sideBySideHost.Controls.Add(afterCard, 1, 0);

            // 2. Wipe slider layout
            _wipeHost = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(10),
                RowCount = 3,
                Visible = false
            };
            _wipeHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            _wipeHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _wipeHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            _dragHintLabel = new Label
            {
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Compare.DragHint"),
                TextAlign = ContentAlignment.MiddleCenter,
                UseMnemonic = false
            };

            _wipeCanvas = new WipeCompareCanvas
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 4)
            };
            _wipeCanvas.WipePercentChanged += (s, pct) =>
            {
                if (_wipeTrackBar != null && _wipeTrackBar.Value != pct)
                {
                    _wipeTrackBar.Value = Math.Max(_wipeTrackBar.Minimum, Math.Min(_wipeTrackBar.Maximum, pct));
                }
            };

            _wipeTrackBar = new TrackBar
            {
                Dock = DockStyle.Fill,
                Maximum = 95,
                Minimum = 5,
                TickFrequency = 10,
                Value = 50
            };
            _wipeTrackBar.ValueChanged += (s, e) =>
            {
                if (_wipeCanvas != null && _wipeCanvas.WipePercent != _wipeTrackBar.Value)
                {
                    _wipeCanvas.WipePercent = _wipeTrackBar.Value;
                }
            };

            _wipeHost.Controls.Add(_dragHintLabel, 0, 0);
            _wipeHost.Controls.Add(_wipeCanvas, 0, 1);
            _wipeHost.Controls.Add(_wipeTrackBar, 0, 2);

            host.Controls.Add(_sideBySideHost);
            host.Controls.Add(_wipeHost);
            return host;
        }

        private static Control CreateImageCard(
            string tagText,
            Color tagFore,
            Color tagBack,
            Padding margin,
            out Label captionLabel,
            out PictureBox pictureBox)
        {
            var card = new DashboardCardPanel
            {
                Dock = DockStyle.Fill,
                Margin = margin,
                Padding = new Padding(10)
            };

            var inner = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                RowCount = 2
            };
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var top = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };

            var pill = new PillLabel { Margin = new Padding(0, 1, 8, 0) };
            pill.SetPill(tagText, tagFore, tagBack);

            captionLabel = new Label
            {
                AutoEllipsis = true,
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Margin = new Padding(0, 3, 0, 0),
                UseMnemonic = false
            };

            top.Controls.Add(pill);
            top.Controls.Add(captionLabel);

            pictureBox = new PictureBox
            {
                BackColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom
            };

            inner.Controls.Add(top, 0, 0);
            inner.Controls.Add(pictureBox, 0, 1);
            card.Controls.Add(inner);
            return card;
        }

        private Control CreateFooterBar()
        {
            var footer = new Panel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 10, 14, 10)
            };
            footer.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footer.ClientSize.Width, 0);
                }
            };

            var rightFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Right,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0),
                WrapContents = false
            };

            _closeButton = new Button
            {
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
                Height = 30,
                MinimumSize = new Size(84, 30),
                Text = Loc.Get("Common.Close"),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_closeButton);

            _approveCloseButton = new Button
            {
                AutoSize = true,
                Enabled = _canApproveAndClose,
                Height = 30,
                Margin = new Padding(0, 0, 8, 0),
                MinimumSize = new Size(165, 30),
                Text = "✓ " + Loc.Get("Compare.ApproveClose"),
                UseMnemonic = false,
                Visible = _canApproveAndClose
            };
            UiTheme.StylePrimaryButton(_approveCloseButton);
            _approveCloseButton.BackColor = UiTheme.Success;
            _approveCloseButton.FlatAppearance.BorderColor = Color.FromArgb(0x16, 0x65, 0x34);
            _approveCloseButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(0x16, 0x65, 0x34);
            _approveCloseButton.Click += (s, e) =>
            {
                ApproveAndCloseRequested = true;
                DialogResult = DialogResult.OK;
                Close();
            };

            rightFlow.Controls.Add(_closeButton);
            rightFlow.Controls.Add(_approveCloseButton);
            footer.Controls.Add(rightFlow);
            CancelButton = _closeButton;
            return footer;
        }

        private void PopulateImagePickers()
        {
            _updatingPickers = true;
            try
            {
                int resolvedBeforeIdx;
                int resolvedAfterIdx;
                IssueImageRoleHelper.ResolveBeforeAfterIndices(_images, out resolvedBeforeIdx, out resolvedAfterIdx);

                _beforePicker.Items.Clear();
                _afterPicker.Items.Clear();
                for (var i = 0; i < _images.Count; i++)
                {
                    var roleSuffix = i == resolvedBeforeIdx
                        ? " [" + Loc.Get("Images.RoleBefore") + "]"
                        : (i == resolvedAfterIdx ? " [" + Loc.Get("Images.RoleAfter") + "]" : string.Empty);
                    var label = $"#{i + 1} · {Loc.FormatLocalDateTime(_images[i].CreatedAtUtc)}{roleSuffix}";
                    _beforePicker.Items.Add(label);
                    _afterPicker.Items.Add(label);
                }

                if (_images.Count > 0)
                {
                    _beforePicker.SelectedIndex = resolvedBeforeIdx >= 0 ? resolvedBeforeIdx : 0;
                    _afterPicker.SelectedIndex = resolvedAfterIdx >= 0 ? resolvedAfterIdx : _images.Count - 1;
                }
            }
            finally
            {
                _updatingPickers = false;
            }

            LoadSelectedPairBitmaps();
        }

        private void LoadSelectedPairBitmaps()
        {
            DisposeLoadedBitmaps();

            var beforeIdx = _beforePicker.SelectedIndex;
            var afterIdx = _afterPicker.SelectedIndex;
            _beforeBitmap = LoadBitmapAtIndex(beforeIdx);
            _afterBitmap = LoadBitmapAtIndex(afterIdx);

            if (beforeIdx >= 0 && beforeIdx < _images.Count)
            {
                _beforeCaptionLabel.Text = $"#{beforeIdx + 1} · {Loc.FormatLocalDateTime(_images[beforeIdx].CreatedAtUtc)}";
            }
            else
            {
                _beforeCaptionLabel.Text = string.Empty;
            }

            if (afterIdx >= 0 && afterIdx < _images.Count)
            {
                _afterCaptionLabel.Text = $"#{afterIdx + 1} · {Loc.FormatLocalDateTime(_images[afterIdx].CreatedAtUtc)}";
            }
            else
            {
                _afterCaptionLabel.Text = string.Empty;
            }

            _beforePictureBox.Image = _beforeBitmap;
            _afterPictureBox.Image = _afterBitmap;
            _wipeCanvas?.SetImages(_beforeBitmap, _afterBitmap);
        }

        private Bitmap LoadBitmapAtIndex(int index)
        {
            if (index < 0 || index >= _images.Count)
            {
                return null;
            }

            try
            {
                var path = _imageService.GetImagePath(_images[index]);
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    return null;
                }

                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var img = Image.FromStream(stream))
                {
                    return new Bitmap(img);
                }
            }
            catch
            {
                return null;
            }
        }

        private void SetCompareMode(bool wipeMode)
        {
            _isWipeMode = wipeMode;
            if (_sideBySideHost != null) _sideBySideHost.Visible = !wipeMode;
            if (_wipeHost != null) _wipeHost.Visible = wipeMode;
            UiTheme.StyleFilterButton(_sideBySideButton, !wipeMode);
            UiTheme.StyleFilterButton(_wipeSliderButton, wipeMode);
        }

        private void DisposeLoadedBitmaps()
        {
            if (_beforePictureBox != null) _beforePictureBox.Image = null;
            if (_afterPictureBox != null) _afterPictureBox.Image = null;
            _wipeCanvas?.SetImages(null, null);
            _beforeBitmap?.Dispose();
            _beforeBitmap = null;
            _afterBitmap?.Dispose();
            _afterBitmap = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeLoadedBitmaps();
            }

            base.Dispose(disposing);
        }

        private sealed class WipeCompareCanvas : Control
        {
            private Image _before;
            private Image _after;
            private int _wipePercent = 50;
            private bool _dragging;

            public event EventHandler<int> WipePercentChanged;

            public int WipePercent
            {
                get => _wipePercent;
                set
                {
                    var clamped = Math.Max(5, Math.Min(95, value));
                    if (_wipePercent != clamped)
                    {
                        _wipePercent = clamped;
                        Invalidate();
                        WipePercentChanged?.Invoke(this, _wipePercent);
                    }
                }
            }

            public WipeCompareCanvas()
            {
                SetStyle(
                    ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.UserPaint
                    | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.ResizeRedraw,
                    true);
                BackColor = Color.FromArgb(0x0F, 0x17, 0x2A);
                Cursor = Cursors.SizeWE;
            }

            public void SetImages(Image before, Image after)
            {
                _before = before;
                _after = after;
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    _dragging = true;
                    UpdateFromMouse(e.X);
                }
                base.OnMouseDown(e);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (_dragging && e.Button == MouseButtons.Left)
                {
                    UpdateFromMouse(e.X);
                }
                base.OnMouseMove(e);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                _dragging = false;
                base.OnMouseUp(e);
            }

            private void UpdateFromMouse(int x)
            {
                if (ClientSize.Width <= 0) return;
                WipePercent = (int)Math.Round((x * 100.0) / ClientSize.Width);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                var rect = ClientRectangle;
                if (rect.Width <= 4 || rect.Height <= 4)
                {
                    return;
                }

                // Draw AFTER across the full viewport
                DrawFittedImage(g, _after, rect);

                var dividerX = Math.Max(1, Math.Min(rect.Width - 1, (rect.Width * _wipePercent) / 100));

                // Clip left slice for BEFORE
                var oldClip = g.Clip;
                try
                {
                    g.SetClip(new Rectangle(0, 0, dividerX, rect.Height));
                    DrawFittedImage(g, _before, rect);
                }
                finally
                {
                    g.Clip = oldClip;
                }

                // Vertical divider line + center circle handle
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var linePen = new Pen(UiTheme.Brand, 2f))
                {
                    g.DrawLine(linePen, dividerX, 0, dividerX, rect.Height);
                }

                var handleRect = new Rectangle(dividerX - 14, (rect.Height / 2) - 14, 28, 28);
                using (var fill = new SolidBrush(UiTheme.Brand))
                using (var border = new Pen(UiTheme.Surface, 2f))
                {
                    g.FillEllipse(fill, handleRect);
                    g.DrawEllipse(border, handleRect);
                }

                TextRenderer.DrawText(
                    g,
                    "↔",
                    UiTheme.SmallBoldFont,
                    handleRect,
                    UiTheme.Surface,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            private static void DrawFittedImage(Graphics g, Image image, Rectangle bounds)
            {
                if (image == null || image.Width <= 0 || image.Height <= 0)
                {
                    return;
                }

                var scale = Math.Min((double)bounds.Width / image.Width, (double)bounds.Height / image.Height);
                var w = Math.Max(1, (int)Math.Round(image.Width * scale));
                var h = Math.Max(1, (int)Math.Round(image.Height * scale));
                var dest = new Rectangle(
                    bounds.X + ((bounds.Width - w) / 2),
                    bounds.Y + ((bounds.Height - h) / 2),
                    w,
                    h);
                g.DrawImage(image, dest);
            }
        }
    }
}
