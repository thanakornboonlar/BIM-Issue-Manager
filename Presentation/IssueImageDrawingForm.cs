using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class IssueImageDrawingForm : Form
    {
        private readonly DrawingCanvas _canvas;
        private readonly RadioButton _penToolButton;
        private readonly RadioButton _eraserToolButton;
        private readonly Button _colorButton;
        private readonly NumericUpDown _strokeWidth;
        private readonly Button _undoButton;
        private readonly Button _redoButton;
        private readonly List<RadioButton> _toolButtons =
            new List<RadioButton>();
        private Image _colorSwatch;
        private Color _penColor = Color.Red;

        public Bitmap ResultImage { get; private set; }

        public IssueImageDrawingForm(Image backgroundImage, bool isEditing = false)
        {
            if (backgroundImage == null)
            {
                throw new ArgumentNullException(nameof(backgroundImage));
            }

            _canvas = new DrawingCanvas(backgroundImage);
            _penToolButton = CreateToolButton(Loc.Text("Pen", "ปากกา"), DrawingTool.Pen);
            _eraserToolButton = CreateToolButton(Loc.Text("Eraser", "ยางลบ"), DrawingTool.Eraser);
            _colorButton = new Button
            {
                AutoSize = true,
                Text = Loc.Text("Color", "สี")
            };
            _strokeWidth = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 40,
                Value = 6,
                Width = 56
            };
            _undoButton = new Button
            {
                AutoSize = true,
                Enabled = false,
                Text = Loc.Text("Undo", "ย้อนกลับ")
            };
            _redoButton = new Button
            {
                AutoSize = true,
                Enabled = false,
                Text = Loc.Text("Redo", "ทำซ้ำ")
            };

            Text = isEditing
                ? Loc.Text("Edit Issue Image", "แก้ไขรูปภาพปัญหา")
                : Loc.Text("Draw on Issue Image", "วาดคำอธิบายบนรูปภาพปัญหา");
            StartPosition = FormStartPosition.CenterParent;
            Width = 1060;
            Height = 760;
            MinimumSize = new Size(780, 560);
            UiTheme.ApplyForm(this);

            BuildLayout();
            _penToolButton.Checked = true;
            _canvas.ActiveTool = DrawingTool.Pen;
            _colorButton.Click += ColorButton_Click;
            _strokeWidth.ValueChanged += (sender, args) =>
                _canvas.StrokeWidth = (float)_strokeWidth.Value;
            _undoButton.Click += (sender, args) => _canvas.Undo();
            _redoButton.Click += (sender, args) => _canvas.Redo();
            _canvas.HistoryChanged += Canvas_HistoryChanged;
            _canvas.PenColor = _penColor;
            _canvas.StrokeWidth = (float)_strokeWidth.Value;
            UpdateColorSwatch();
            FormClosed += (sender, args) =>
            {
                if (_colorSwatch != null)
                {
                    _colorSwatch.Dispose();
                    _colorSwatch = null;
                }
            };
        }

        private void UpdateColorSwatch()
        {
            var previous = _colorSwatch;
            var swatch = new Bitmap(14, 14);
            using (var graphics = Graphics.FromImage(swatch))
            {
                graphics.Clear(_penColor);
                using (var border = new Pen(Color.FromArgb(70, 0, 0, 0)))
                {
                    graphics.DrawRectangle(border, 0, 0, 13, 13);
                }
            }

            _colorSwatch = swatch;
            _colorButton.Image = swatch;
            _colorButton.Text = Loc.Text("Color", "สี");
            _colorButton.ImageAlign = ContentAlignment.MiddleLeft;
            _colorButton.TextImageRelation = TextImageRelation.ImageBeforeText;
            if (previous != null)
            {
                previous.Dispose();
            }
        }

        private void BuildLayout()
        {
            var layout = new TableLayoutPanel
            {
                BackColor = UiTheme.Canvas,
                ColumnCount = 1,
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 8, 10, 8),
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));

            var tools = new FlowLayoutPanel
            {
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true
            };
            tools.Controls.Add(_penToolButton);
            tools.Controls.Add(CreateToolButton(Loc.Text("Line", "เส้นตรง"), DrawingTool.Line));
            tools.Controls.Add(CreateToolButton(Loc.Text("Arrow", "ลูกศร"), DrawingTool.Arrow));
            tools.Controls.Add(CreateToolButton(Loc.Text("Rectangle", "สี่เหลี่ยม"), DrawingTool.Rectangle));
            tools.Controls.Add(CreateToolButton(Loc.Text("Ellipse", "วงรี"), DrawingTool.Ellipse));
            tools.Controls.Add(CreateToolButton(Loc.Text("Text", "ข้อความ"), DrawingTool.Text));
            tools.Controls.Add(_eraserToolButton);

            var options = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };
            UiTheme.StyleActionButton(_colorButton);
            UiTheme.StyleActionButton(_undoButton);
            UiTheme.StyleActionButton(_redoButton);
            _strokeWidth.BorderStyle = BorderStyle.FixedSingle;
            _strokeWidth.Margin = new Padding(0, 7, 0, 0);
            options.Controls.Add(_colorButton);
            options.Controls.Add(new Label
            {
                AutoSize = true,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Margin = new Padding(8, 12, 5, 0),
                Text = Loc.Text("Size", "ขนาด")
            });
            options.Controls.Add(_strokeWidth);
            options.Controls.Add(_undoButton);
            options.Controls.Add(_redoButton);

            var clearButton = new Button
            {
                Text = Loc.Text("Clear annotations", "ล้างคำอธิบายทั้งหมด")
            };
            UiTheme.StyleActionButton(clearButton);
            var saveButton = new Button
            {
                Text = Loc.Get("Common.Save")
            };
            UiTheme.StylePrimaryButton(saveButton);
            var cancelButton = new Button
            {
                Text = Loc.Get("Common.Cancel")
            };
            UiTheme.StyleActionButton(cancelButton);
            clearButton.Click += ClearButton_Click;
            saveButton.Click += SaveButton_Click;
            cancelButton.Click += (sender, args) =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };
            options.Controls.Add(clearButton);

            var hint = new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                BackColor = UiTheme.Surface,
                Dock = DockStyle.Fill,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Padding = new Padding(12, 0, 8, 0),
                Text = Loc.Text(
                    "Saving overwrites this snapshot. Cancel keeps the original.",
                    "การบันทึกจะเขียนทับภาพเดิม หากยกเลิกจะคงภาพต้นฉบับไว้"),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var commands = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiTheme.Surface,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0),
                WrapContents = false
            };
            commands.Controls.Add(cancelButton);
            commands.Controls.Add(saveButton);

            var footer = new TableLayoutPanel
            {
                BackColor = UiTheme.Surface,
                ColumnCount = 3,
                Dock = DockStyle.Fill,
                RowCount = 1
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(options, 0, 0);
            footer.Controls.Add(hint, 1, 0);
            footer.Controls.Add(commands, 2, 0);

            layout.Controls.Add(tools, 0, 0);
            layout.Controls.Add(_canvas, 0, 1);
            layout.Controls.Add(footer, 0, 2);
            Controls.Add(layout);
        }

        private RadioButton CreateToolButton(string text, DrawingTool tool)
        {
            var button = new RadioButton
            {
                Appearance = Appearance.Button,
                AutoSize = true,
                BackColor = UiTheme.Surface,
                FlatStyle = FlatStyle.Flat,
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink,
                Padding = new Padding(10, 3, 10, 3),
                Text = text,
                TextAlign = ContentAlignment.MiddleCenter,
                Tag = tool
            };
            button.CheckedChanged += ToolButton_CheckedChanged;
            _toolButtons.Add(button);
            return button;
        }

        private void ToolButton_CheckedChanged(object sender, EventArgs e)
        {
            var button = sender as RadioButton;
            if (button == null || !button.Checked || !(button.Tag is DrawingTool))
            {
                return;
            }

            _canvas.ActiveTool = (DrawingTool)button.Tag;
            foreach (var toolButton in _toolButtons)
            {
                toolButton.BackColor = toolButton.Checked
                    ? UiTheme.BrandSoft
                    : UiTheme.Surface;
                toolButton.ForeColor = toolButton.Checked
                    ? UiTheme.BrandDark
                    : UiTheme.Ink;
            }

            _canvas.Focus();
        }

        private void ColorButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new ColorDialog
            {
                AllowFullOpen = true,
                AnyColor = true,
                Color = _penColor,
                FullOpen = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                _penColor = dialog.Color;
                _canvas.PenColor = _penColor;
                UpdateColorSwatch();
            }
        }

        private void ClearButton_Click(object sender, EventArgs e)
        {
            if (!_canvas.HasAnnotations)
            {
                return;
            }

            var confirmation = MessageBox.Show(
                this,
                Loc.Text(
                    "Discard all annotations drawn on this image?",
                    "ต้องการล้างคำอธิบายที่วาดบนรูปภาพนี้ทั้งหมดใช่หรือไม่?"),
                Loc.Text("Clear annotations", "ล้างคำอธิบายทั้งหมด"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            _canvas.ClearAnnotations();
        }

        private void Canvas_HistoryChanged(object sender, EventArgs e)
        {
            _undoButton.Enabled = _canvas.CanUndo;
            _redoButton.Enabled = _canvas.CanRedo;
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            ResultImage = _canvas.CreateImage();
            DialogResult = DialogResult.OK;
            Close();
        }

        private enum DrawingTool
        {
            Pen,
            Line,
            Arrow,
            Rectangle,
            Ellipse,
            Text,
            Eraser
        }

        private sealed class Stroke
        {
            public List<PointF> Points { get; } = new List<PointF>();
            public DrawingTool Tool { get; set; }
            public Color Color { get; set; }
            public float Width { get; set; }
            public string Text { get; set; }
        }

        private sealed class DrawingCanvas : Control
        {
            private readonly Bitmap _background;
            private readonly Bitmap _overlay;
            private readonly List<Stroke> _strokes = new List<Stroke>();
            private readonly Stack<Stroke> _redoStrokes = new Stack<Stroke>();
            private DrawingTool _activeTool = DrawingTool.Pen;
            private Stroke _activeStroke;

            public event EventHandler HistoryChanged;

            public DrawingTool ActiveTool
            {
                get { return _activeTool; }
                set
                {
                    _activeTool = value;
                    Cursor = value == DrawingTool.Text
                        ? Cursors.IBeam
                        : Cursors.Cross;
                }
            }

            public Color PenColor { get; set; }
            public float StrokeWidth { get; set; }

            public bool CanUndo
            {
                get { return _strokes.Count > 0; }
            }

            public bool CanRedo
            {
                get { return _redoStrokes.Count > 0; }
            }

            public bool HasAnnotations
            {
                get { return _strokes.Count > 0 || _activeStroke != null; }
            }

            public DrawingCanvas(Image backgroundImage)
            {
                _background = new Bitmap(backgroundImage);
                _overlay = new Bitmap(
                    _background.Width,
                    _background.Height,
                    PixelFormat.Format32bppArgb);
                SetStyle(
                    ControlStyles.AllPaintingInWmPaint
                        | ControlStyles.OptimizedDoubleBuffer
                        | ControlStyles.ResizeRedraw
                        | ControlStyles.UserPaint,
                    true);
                BackColor = Color.FromArgb(48, 48, 48);
                Cursor = Cursors.Cross;
                Dock = DockStyle.Fill;
                TabStop = true;
            }

            public Bitmap CreateImage()
            {
                var result = new Bitmap(
                    _background.Width,
                    _background.Height,
                    PixelFormat.Format32bppArgb);
                using (var graphics = Graphics.FromImage(result))
                {
                    graphics.DrawImageUnscaled(_background, 0, 0);
                    graphics.DrawImageUnscaled(_overlay, 0, 0);
                }

                return result;
            }

            public void Undo()
            {
                if (_strokes.Count == 0)
                {
                    return;
                }

                _redoStrokes.Push(_strokes[_strokes.Count - 1]);
                _strokes.RemoveAt(_strokes.Count - 1);
                RebuildOverlay();
                RaiseHistoryChanged();
            }

            public void Redo()
            {
                if (_redoStrokes.Count == 0)
                {
                    return;
                }

                _strokes.Add(_redoStrokes.Pop());
                RebuildOverlay();
                RaiseHistoryChanged();
            }

            public void ClearAnnotations()
            {
                if (!HasAnnotations)
                {
                    return;
                }

                _activeStroke = null;
                _redoStrokes.Clear();
                _strokes.Clear();
                RebuildOverlay();
                RaiseHistoryChanged();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var imageBounds = GetImageBounds();
                if (imageBounds.IsEmpty)
                {
                    return;
                }

                e.Graphics.InterpolationMode =
                    InterpolationMode.HighQualityBicubic;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                e.Graphics.DrawImage(_background, imageBounds);
                e.Graphics.DrawImage(_overlay, imageBounds);
                using (var border = new Pen(Color.DimGray))
                {
                    e.Graphics.DrawRectangle(
                        border,
                        imageBounds.X,
                        imageBounds.Y,
                        imageBounds.Width,
                        imageBounds.Height);
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left
                    || !TryMapToImage(e.Location, false, out var point))
                {
                    return;
                }

                Focus();
                if (ActiveTool == DrawingTool.Text)
                {
                    AddTextAnnotation(point);
                    return;
                }

                _activeStroke = new Stroke
                {
                    Color = PenColor,
                    Width = StrokeWidth,
                    Tool = ActiveTool
                };
                _activeStroke.Points.Add(point);
                if (ActiveTool != DrawingTool.Pen && ActiveTool != DrawingTool.Eraser)
                {
                    _activeStroke.Points.Add(point);
                }

                if (ActiveTool == DrawingTool.Pen
                    || ActiveTool == DrawingTool.Eraser)
                {
                    RenderStrokeSegment(_overlay, _activeStroke, point, point);
                    Invalidate();
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (_activeStroke == null
                    || (e.Button & MouseButtons.Left) != MouseButtons.Left
                    || !TryMapToImage(e.Location, true, out var point))
                {
                    return;
                }

                if (_activeStroke.Tool == DrawingTool.Pen
                    || _activeStroke.Tool == DrawingTool.Eraser)
                {
                    var previousPoint =
                        _activeStroke.Points[_activeStroke.Points.Count - 1];
                    if (Math.Abs(previousPoint.X - point.X) < 0.5f
                        && Math.Abs(previousPoint.Y - point.Y) < 0.5f)
                    {
                        return;
                    }

                    _activeStroke.Points.Add(point);
                    RenderStrokeSegment(_overlay, _activeStroke, previousPoint, point);
                    Invalidate();
                    return;
                }

                _activeStroke.Points[1] = point;
                RebuildOverlay();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button != MouseButtons.Left || _activeStroke == null)
                {
                    return;
                }

                var stroke = _activeStroke;
                _activeStroke = null;
                var isFreehand = stroke.Tool == DrawingTool.Pen
                    || stroke.Tool == DrawingTool.Eraser;
                if (!isFreehand
                    && stroke.Points.Count == 2
                    && Math.Abs(stroke.Points[0].X - stroke.Points[1].X) < 2f
                    && Math.Abs(stroke.Points[0].Y - stroke.Points[1].Y) < 2f)
                {
                    RebuildOverlay();
                    return;
                }

                _redoStrokes.Clear();
                _strokes.Add(stroke);
                RebuildOverlay();
                RaiseHistoryChanged();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _background.Dispose();
                    _overlay.Dispose();
                }

                base.Dispose(disposing);
            }

            private void AddTextAnnotation(PointF point)
            {
                var text = PromptForText();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                var stroke = new Stroke
                {
                    Color = PenColor,
                    Width = StrokeWidth,
                    Tool = DrawingTool.Text,
                    Text = text
                };
                stroke.Points.Add(point);
                _redoStrokes.Clear();
                _strokes.Add(stroke);
                RebuildOverlay();
                RaiseHistoryChanged();
            }

            private string PromptForText()
            {
                using (var dialog = new Form
                {
                    AcceptButton = null,
                    CancelButton = null,
                    ClientSize = new Size(380, 118),
                    FormBorderStyle = FormBorderStyle.FixedDialog,
                    MaximizeBox = false,
                    MinimizeBox = false,
                    ShowInTaskbar = false,
                    StartPosition = FormStartPosition.CenterParent,
                    Text = Loc.Text("Annotation text", "ข้อความประกอบ")
                })
                {
                    var textBox = new TextBox
                    {
                        Left = 12,
                        Top = 14,
                        Width = 356
                    };
                    var okButton = new Button
                    {
                        DialogResult = DialogResult.OK,
                        Left = 220,
                        Text = Loc.Get("Common.OK"),
                        Top = 50,
                        Width = 70
                    };
                    var cancelButton = new Button
                    {
                        DialogResult = DialogResult.Cancel,
                        Left = 298,
                        Text = Loc.Get("Common.Cancel"),
                        Top = 50,
                        Width = 70
                    };
                    dialog.Controls.Add(textBox);
                    dialog.Controls.Add(okButton);
                    dialog.Controls.Add(cancelButton);
                    dialog.AcceptButton = okButton;
                    dialog.CancelButton = cancelButton;
                    return dialog.ShowDialog(FindForm()) == DialogResult.OK
                        ? textBox.Text
                        : null;
                }
            }

            private RectangleF GetImageBounds()
            {
                if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
                {
                    return RectangleF.Empty;
                }

                var scale = Math.Min(
                    (float)ClientSize.Width / _background.Width,
                    (float)ClientSize.Height / _background.Height);
                var width = _background.Width * scale;
                var height = _background.Height * scale;
                return new RectangleF(
                    (ClientSize.Width - width) / 2f,
                    (ClientSize.Height - height) / 2f,
                    width,
                    height);
            }

            private bool TryMapToImage(
                Point clientPoint,
                bool clamp,
                out PointF imagePoint)
            {
                var bounds = GetImageBounds();
                if (bounds.IsEmpty || (!clamp && !bounds.Contains(clientPoint)))
                {
                    imagePoint = PointF.Empty;
                    return false;
                }

                var scale = bounds.Width / _background.Width;
                var x = (clientPoint.X - bounds.X) / scale;
                var y = (clientPoint.Y - bounds.Y) / scale;
                imagePoint = new PointF(
                    Math.Max(0, Math.Min(_background.Width - 1, x)),
                    Math.Max(0, Math.Min(_background.Height - 1, y)));
                return true;
            }

            private void RebuildOverlay()
            {
                using (var graphics = Graphics.FromImage(_overlay))
                {
                    graphics.Clear(Color.Transparent);
                }

                foreach (var stroke in _strokes)
                {
                    RenderStroke(_overlay, stroke);
                }

                if (_activeStroke != null
                    && _activeStroke.Tool != DrawingTool.Pen
                    && _activeStroke.Tool != DrawingTool.Eraser)
                {
                    RenderStroke(_overlay, _activeStroke);
                }

                Invalidate();
            }

            private static void RenderStroke(Bitmap target, Stroke stroke)
            {
                using (var graphics = Graphics.FromImage(target))
                using (var pen = CreatePen(stroke))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    if (stroke.Tool == DrawingTool.Eraser)
                    {
                        graphics.CompositingMode = CompositingMode.SourceCopy;
                    }

                    var start = stroke.Points[0];
                    var end = stroke.Points.Count > 1
                        ? stroke.Points[stroke.Points.Count - 1]
                        : start;
                    switch (stroke.Tool)
                    {
                        case DrawingTool.Line:
                            graphics.DrawLine(pen, start, end);
                            break;
                        case DrawingTool.Arrow:
                            DrawArrow(graphics, pen, stroke, start, end);
                            break;
                        case DrawingTool.Rectangle:
                            var rectangleBounds = ToRectangle(start, end);
                            graphics.DrawRectangle(
                                pen,
                                rectangleBounds.X,
                                rectangleBounds.Y,
                                rectangleBounds.Width,
                                rectangleBounds.Height);
                            break;
                        case DrawingTool.Ellipse:
                            var ellipseBounds = ToRectangle(start, end);
                            graphics.DrawEllipse(
                                pen,
                                ellipseBounds.X,
                                ellipseBounds.Y,
                                ellipseBounds.Width,
                                ellipseBounds.Height);
                            break;
                        case DrawingTool.Text:
                            DrawText(graphics, stroke);
                            break;
                        default:
                            RenderFreehand(graphics, stroke, pen);
                            break;
                    }
                }
            }

            private static void RenderFreehand(
                Graphics graphics,
                Stroke stroke,
                Pen pen)
            {
                if (stroke.Points.Count == 1)
                {
                    DrawDot(graphics, pen, stroke.Points[0]);
                    return;
                }

                for (var index = 1; index < stroke.Points.Count; index++)
                {
                    graphics.DrawLine(
                        pen,
                        stroke.Points[index - 1],
                        stroke.Points[index]);
                }
            }

            private static void RenderStrokeSegment(
                Bitmap target,
                Stroke stroke,
                PointF start,
                PointF end)
            {
                using (var graphics = Graphics.FromImage(target))
                using (var pen = CreatePen(stroke))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    if (stroke.Tool == DrawingTool.Eraser)
                    {
                        graphics.CompositingMode = CompositingMode.SourceCopy;
                    }

                    if (start == end)
                    {
                        DrawDot(graphics, pen, start);
                    }
                    else
                    {
                        graphics.DrawLine(pen, start, end);
                    }
                }
            }

            private static void DrawDot(Graphics graphics, Pen pen, PointF point)
            {
                var radius = pen.Width / 2f;
                graphics.DrawEllipse(
                    pen,
                    point.X - radius,
                    point.Y - radius,
                    pen.Width,
                    pen.Width);
            }

            private static void DrawArrow(
                Graphics graphics,
                Pen pen,
                Stroke stroke,
                PointF start,
                PointF end)
            {
                graphics.DrawLine(pen, start, end);
                var angle = Math.Atan2(end.Y - start.Y, end.X - start.X);
                var headLength = Math.Max(10f, stroke.Width * 4f);
                const double spread = Math.PI / 7;
                var left = new PointF(
                    (float)(end.X - headLength * Math.Cos(angle - spread)),
                    (float)(end.Y - headLength * Math.Sin(angle - spread)));
                var right = new PointF(
                    (float)(end.X - headLength * Math.Cos(angle + spread)),
                    (float)(end.Y - headLength * Math.Sin(angle + spread)));
                graphics.DrawLine(pen, end, left);
                graphics.DrawLine(pen, end, right);
            }

            private static void DrawText(Graphics graphics, Stroke stroke)
            {
                var fontSize = Math.Max(10f, stroke.Width * 3f);
                using (var font = new Font(
                    FontFamily.GenericSansSerif,
                    fontSize,
                    FontStyle.Bold))
                using (var brush = new SolidBrush(stroke.Color))
                {
                    graphics.TextRenderingHint =
                        System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    graphics.DrawString(
                        stroke.Text,
                        font,
                        brush,
                        stroke.Points[0]);
                }
            }

            private static RectangleF ToRectangle(PointF start, PointF end)
            {
                return new RectangleF(
                    Math.Min(start.X, end.X),
                    Math.Min(start.Y, end.Y),
                    Math.Abs(start.X - end.X),
                    Math.Abs(start.Y - end.Y));
            }

            private static Pen CreatePen(Stroke stroke)
            {
                var pen = new Pen(
                    stroke.Tool == DrawingTool.Eraser
                        ? Color.Transparent
                        : stroke.Color,
                    stroke.Tool == DrawingTool.Eraser
                        ? stroke.Width * 3f
                        : stroke.Width);
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                return pen;
            }

            private void RaiseHistoryChanged()
            {
                var handler = HistoryChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
        }
    }
}
