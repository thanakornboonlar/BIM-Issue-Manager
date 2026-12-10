using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Presentation
{
    internal static class UiTheme
    {
        internal static readonly Color Canvas = Color.FromArgb(0xEE, 0xF2, 0xF7);
        internal static readonly Color Surface = Color.FromArgb(0xFF, 0xFF, 0xFF);
        internal static readonly Color SurfaceAlt = Color.FromArgb(0xF7, 0xF9, 0xFC);
        internal static readonly Color RowAlternate = Color.FromArgb(0xFB, 0xFC, 0xFE);
        internal static readonly Color Line = Color.FromArgb(0xE2, 0xE8, 0xF0);
        internal static readonly Color LineStrong = Color.FromArgb(0xCB, 0xD5, 0xE1);
        internal static readonly Color Ink = Color.FromArgb(0x0F, 0x17, 0x2A);
        internal static readonly Color Ink2 = Color.FromArgb(0x47, 0x55, 0x69);
        internal static readonly Color Ink3 = Color.FromArgb(0x7B, 0x87, 0x94);
        internal static readonly Color Brand = Color.FromArgb(0x0F, 0x6C, 0xBD);
        internal static readonly Color BrandDark = Color.FromArgb(0x0B, 0x5A, 0xA0);
        internal static readonly Color BrandSoft = Color.FromArgb(0xE8, 0xF1, 0xFB);
        internal static readonly Color Danger = Color.FromArgb(0xB4, 0x23, 0x18);
        internal static readonly Color DangerSoft = Color.FromArgb(0xFD, 0xEC, 0xEA);
        internal static readonly Color Success = Color.FromArgb(0x15, 0x80, 0x3D);
        internal static readonly Color SuccessSoft = Color.FromArgb(0xE7, 0xF6, 0xEC);
        internal static readonly Color Warn = Color.FromArgb(0xB4, 0x53, 0x09);
        internal static readonly Color WarnSoft = Color.FromArgb(0xFD, 0xF3, 0xE3);
        internal static readonly Color Info = Color.FromArgb(0x0E, 0x74, 0x90);
        internal static readonly Color InfoSoft = Color.FromArgb(0xE6, 0xF6, 0xF9);
        internal static readonly Color NeutralSoft = Color.FromArgb(0xEE, 0xF1, 0xF5);

        internal static readonly Font BodyFont = new Font("Segoe UI", 9F, FontStyle.Regular);
        internal static readonly Font EmphasizedFont = new Font("Segoe UI", 9F, FontStyle.Bold);
        internal static readonly Font SmallFont = new Font("Segoe UI", 8.25F, FontStyle.Regular);
        internal static readonly Font SmallBoldFont = new Font("Segoe UI", 8.25F, FontStyle.Bold);
        internal static readonly Font TitleFont = new Font("Segoe UI", 10.5F, FontStyle.Bold);
        internal static readonly Font HeadingFont = new Font("Segoe UI", 14F, FontStyle.Bold);
        internal static readonly Font MetricFont = new Font("Segoe UI", 20F, FontStyle.Regular);
        internal static readonly Font MicroBoldFont = new Font("Segoe UI", 7.5F, FontStyle.Bold);

        internal static void ApplyForm(Form form)
        {
            form.BackColor = Canvas;
            form.Font = BodyFont;
            var icon = GetAppIcon();
            if (icon != null)
            {
                form.Icon = icon;
            }
        }

        internal static void ApplyControl(Control control)
        {
            control.BackColor = Canvas;
            control.Font = BodyFont;
        }

        private static Icon _appIcon;

        internal static Icon GetAppIcon()
        {
            if (_appIcon != null)
            {
                return _appIcon;
            }

            try
            {
                var stream = typeof(UiTheme).Assembly.GetManifestResourceStream(
                    "BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo.ico");
                if (stream != null)
                {
                    using (stream)
                    {
                        _appIcon = new Icon(stream);
                    }
                }
            }
            catch (ArgumentException)
            {
            }
            catch (System.IO.IOException)
            {
            }

            return _appIcon;
        }

        // Keeps every button in one row at the same height and margin pair.
        internal static void AlignButtonRow(params Button[] buttons)
        {
            const int height = 30;
            foreach (var button in buttons)
            {
                if (button == null)
                {
                    continue;
                }

                button.AutoSize = true;
                button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                button.MinimumSize = new Size(0, height);
            }
        }

        internal static readonly Color Gold = Color.FromArgb(0x9A, 0x67, 0x00);
        internal static readonly Color GoldSoft = Color.FromArgb(0xFE, 0xF9, 0xC3);

        internal static Color GetStatusForeColor(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open: return Info;
                case IssueStatus.InProgress: return Warn;
                case IssueStatus.Pending: return Success;
                case IssueStatus.InReview: return Gold;
                default: return Ink2;
            }
        }

        internal static Color GetStatusBackColor(IssueStatus status)
        {
            switch (status)
            {
                case IssueStatus.Open: return InfoSoft;
                case IssueStatus.InProgress: return WarnSoft;
                case IssueStatus.Pending: return SuccessSoft;
                case IssueStatus.InReview: return GoldSoft;
                default: return NeutralSoft;
            }
        }

        internal static Color GetPriorityForeColor(IssuePriority priority)
        {
            switch (priority)
            {
                case IssuePriority.Critical: return Danger;
                case IssuePriority.High: return Warn;
                case IssuePriority.Normal: return Ink2;
                default: return Ink3;
            }
        }

        internal static Color GetPriorityBackColor(IssuePriority priority)
        {
            switch (priority)
            {
                case IssuePriority.Critical: return DangerSoft;
                case IssuePriority.High: return WarnSoft;
                default: return NeutralSoft;
            }
        }

        internal static string GetInitials(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "?";
            }

            var parts = name.Trim().Split(
                new[] { ' ' },
                StringSplitOptions.RemoveEmptyEntries);
            var initials = string.Empty;
            for (var index = 0; index < parts.Length && initials.Length < 2; index++)
            {
                initials += char.ToUpperInvariant(parts[index][0]);
            }

            return initials.Length == 0 ? "?" : initials;
        }

        private static readonly Color[] ActorAvatarPalette =
        {
            Color.FromArgb(0x0F, 0x6C, 0xBD), // Brand Blue
            Color.FromArgb(0x15, 0x80, 0x3D), // Emerald Green
            Color.FromArgb(0x7E, 0x22, 0xCE), // Deep Violet
            Color.FromArgb(0xB4, 0x53, 0x09), // Amber
            Color.FromArgb(0x0E, 0x74, 0x90), // Teal Info
            Color.FromArgb(0xB4, 0x23, 0x18)  // Crimson
        };

        internal static Color GetActorAvatarColor(string actorName)
        {
            if (string.IsNullOrWhiteSpace(actorName))
            {
                return Ink3;
            }

            var normalized = actorName.Trim().ToUpperInvariant();
            unchecked
            {
                uint hash = 2166136261u;
                for (var i = 0; i < normalized.Length; i++)
                {
                    hash ^= normalized[i];
                    hash *= 16777619u;
                }

                return ActorAvatarPalette[hash % (uint)ActorAvatarPalette.Length];
            }
        }

        internal static void DrawActorAvatar(Graphics graphics, Rectangle bounds, string actorName, Font font = null)
        {
            if (graphics == null || bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            var previousMode = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(GetActorAvatarColor(actorName)))
            {
                graphics.FillEllipse(fill, bounds);
            }

            var initials = GetInitials(actorName);
            TextRenderer.DrawText(
                graphics,
                initials,
                font ?? MicroBoldFont,
                bounds,
                Color.White,
                TextFormatFlags.HorizontalCenter
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.NoPadding
                    | TextFormatFlags.NoPrefix);
            graphics.SmoothingMode = previousMode;
        }

        internal static GraphicsPath CreateRoundedRectangle(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            var diameter = Math.Max(1, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
            var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void DrawPill(
            Graphics graphics,
            Rectangle bounds,
            string text,
            Color foreColor,
            Color backColor,
            Font font)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = CreateRoundedRectangle(bounds, bounds.Height / 2))
            using (var brush = new SolidBrush(backColor))
            {
                graphics.FillPath(brush, path);
            }

            var textBounds = bounds.Width > 14
                ? Rectangle.Inflate(bounds, -5, 0)
                : bounds;

            TextRenderer.DrawText(
                graphics,
                text ?? string.Empty,
                font ?? SmallBoldFont,
                textBounds,
                foreColor,
                TextFormatFlags.HorizontalCenter
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPrefix);
        }

        internal static void DrawCheckBox(Graphics graphics, Rectangle bounds, bool isChecked)
        {
            var previousMode = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = CreateRoundedRectangle(bounds, 3))
            {
                using (var fill = new SolidBrush(isChecked ? Brand : Surface))
                {
                    graphics.FillPath(fill, path);
                }

                using (var border = new Pen(isChecked ? BrandDark : LineStrong, 1.2f))
                {
                    graphics.DrawPath(border, path);
                }
            }

            if (isChecked)
            {
                using (var checkPen = new Pen(Color.White, 2f))
                {
                    checkPen.StartCap = LineCap.Round;
                    checkPen.EndCap = LineCap.Round;
                    checkPen.LineJoin = LineJoin.Round;
                    var p1 = new PointF(bounds.X + 3.2f, bounds.Y + (bounds.Height * 0.52f));
                    var p2 = new PointF(bounds.X + (bounds.Width * 0.42f), bounds.Bottom - 3.6f);
                    var p3 = new PointF(bounds.Right - 3.2f, bounds.Y + 3.8f);
                    graphics.DrawLines(checkPen, new[] { p1, p2, p3 });
                }
            }

            graphics.SmoothingMode = previousMode;
        }

        internal static void StylePrimaryButton(Button button)
        {
            StyleButton(button, Brand, Color.White, BrandDark, Brand, 0, EmphasizedFont);
        }

        internal static void StyleActionButton(Button button)
        {
            StyleButton(button, Surface, Ink, SurfaceAlt, Line, 1, BodyFont);
        }

        internal static void StyleDataGridView(DataGridView grid)
        {
            if (grid == null)
            {
                return;
            }

            grid.BackgroundColor = Surface;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Line;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            grid.ColumnHeadersHeight = 32;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.RowTemplate.Height = 28;
            grid.DefaultCellStyle.BackColor = Surface;
            grid.DefaultCellStyle.ForeColor = Ink;
            grid.DefaultCellStyle.Font = SmallFont;
            grid.DefaultCellStyle.SelectionBackColor = BrandSoft;
            grid.DefaultCellStyle.SelectionForeColor = Ink;
            grid.AlternatingRowsDefaultCellStyle.BackColor = RowAlternate;
            grid.ColumnHeadersDefaultCellStyle.BackColor = SurfaceAlt;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Ink2;
            grid.ColumnHeadersDefaultCellStyle.Font = SmallBoldFont;
        }

        internal static void StyleDangerButton(Button button)
        {
            StyleButton(button, Surface, Danger, DangerSoft, Line, 1, BodyFont);
        }

        internal static void StyleFilterButton(Button button, bool active)
        {
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.MinimumSize = new Size(48, 26);
            button.MaximumSize = new Size(500, 26);
            button.Height = 26;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = active ? Brand : LineStrong;
            button.BackColor = active ? BrandSoft : Surface;
            button.ForeColor = active ? BrandDark : Ink2;
            button.Font = active ? SmallBoldFont : SmallFont;
            button.Padding = new Padding(5, 0, 5, 0);
            button.Margin = new Padding(0, 1, 3, 1);
            button.TextAlign = ContentAlignment.MiddleCenter;
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            button.FlatAppearance.MouseOverBackColor = active ? BrandSoft : SurfaceAlt;
        }

        private static void StyleButton(
            Button button,
            Color backColor,
            Color foreColor,
            Color hoverColor,
            Color borderColor,
            int borderSize,
            Font font)
        {
            button.AutoSize = true;
            button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = borderSize;
            button.FlatAppearance.BorderColor = borderColor;
            button.FlatAppearance.MouseOverBackColor = hoverColor;
            button.BackColor = backColor;
            button.ForeColor = foreColor;
            button.Font = font;
            button.Padding = new Padding(5, 2, 5, 2);
            button.Margin = new Padding(0, 1, 2, 1);
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            button.TextAlign = ContentAlignment.MiddleCenter;
        }

        internal static void DrawBottomBorder(Graphics graphics, Size clientSize)
        {
            using (var pen = new Pen(Line))
            {
                graphics.DrawLine(
                    pen,
                    0,
                    clientSize.Height - 1,
                    clientSize.Width,
                    clientSize.Height - 1);
            }
        }

        internal static void StyleInput(Control control)
        {
            if (control == null)
            {
                return;
            }

            control.Font = BodyFont;
            control.BackColor = Surface;
            control.ForeColor = Ink;

            if (control is TextBox textBox)
            {
                textBox.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (control is ListBox listBox)
            {
                listBox.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (control is ComboBox comboBox)
            {
                comboBox.FlatStyle = FlatStyle.Flat;
            }
        }

        internal static Label CreateHintLabel(string text)
        {
            return new Label
            {
                AutoEllipsis = true,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = SmallFont,
                ForeColor = Ink3,
                Text = text,
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        internal static Label CreateFieldCaption(string text)
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = MicroBoldFont,
                ForeColor = Ink3,
                Text = (text ?? string.Empty).ToUpperInvariant(),
                TextAlign = ContentAlignment.BottomLeft,
                UseMnemonic = false
            };
        }

        internal static Label CreateFieldValue()
        {
            return new Label
            {
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Font = BodyFont,
                ForeColor = Ink,
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        internal const int RichToolTipInitialDelayMs = 1200;
        internal const int RichToolTipReshowDelayMs = 360;
        internal const int RichToolTipAutoPopDelayMs = 8000;
        internal const int RichMenuToolTipDelayMs = 450;
        internal const int RichMenuToolTipReshowDelayMs = 160;

        private const int RichToolTipMaxTextWidth = 292;
        private const int RichToolTipAccentWidth = 3;
        private const int RichToolTipPadLeft = 10;
        private const int RichToolTipPadRight = 12;
        private const int RichToolTipPadTop = 8;
        private const int RichToolTipPadBottom = 8;
        private const int RichToolTipTitleGap = 4;
        private const int RichToolTipHintGap = 5;

        private const TextFormatFlags RichToolTipMeasureFlags =
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        internal static void ConfigureRichToolTip(ToolTip toolTip)
        {
            if (toolTip == null)
            {
                return;
            }

            toolTip.OwnerDraw = true;
            toolTip.InitialDelay = RichToolTipInitialDelayMs;
            toolTip.ReshowDelay = RichToolTipReshowDelayMs;
            toolTip.AutoPopDelay = RichToolTipAutoPopDelayMs;
            toolTip.ShowAlways = true;
            toolTip.Popup -= HandleRichToolTipPopup;
            toolTip.Popup += HandleRichToolTipPopup;
            toolTip.Draw -= HandleRichToolTipDraw;
            toolTip.Draw += HandleRichToolTipDraw;
        }

        internal static void ParseRichToolTipText(string rawText, out string title, out string body, out string hint)
        {
            title = string.Empty;
            body = string.Empty;
            hint = string.Empty;

            if (string.IsNullOrWhiteSpace(rawText))
            {
                return;
            }

            var normalized = rawText.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n', ' ', '\t');
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return;
            }

            var lines = normalized.Split('\n');
            if (lines.Length == 1)
            {
                body = lines[0].Trim();
                return;
            }

            title = lines[0].Trim();
            var bodyEndExclusive = lines.Length;
            var lastLine = lines[lines.Length - 1].Trim();
            if (lines.Length >= 3 && lastLine.StartsWith("💡", StringComparison.Ordinal))
            {
                hint = lastLine;
                bodyEndExclusive = lines.Length - 1;
            }

            var bodyCount = bodyEndExclusive - 1;
            if (bodyCount > 0)
            {
                body = string.Join("\n", lines, 1, bodyCount).Trim();
            }
        }

        internal static Size MeasureRichToolTipSize(string rawText)
        {
            ParseRichToolTipText(rawText, out var title, out var body, out var hint);
            var proposed = new Size(RichToolTipMaxTextWidth, int.MaxValue);

            var maxWidth = 0;
            var totalHeight = 0;

            void Accumulate(string text, Font font, int gapBefore)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                if (totalHeight > 0)
                {
                    totalHeight += gapBefore;
                }

                var measured = TextRenderer.MeasureText(text, font, proposed, RichToolTipMeasureFlags);
                var safeW = Math.Min(RichToolTipMaxTextWidth + 4, measured.Width + 4);
                var safeH = measured.Height + 2;
                if (safeW > maxWidth)
                {
                    maxWidth = safeW;
                }

                totalHeight += safeH;
            }

            Accumulate(title, SmallBoldFont, 0);
            Accumulate(body, SmallFont, RichToolTipTitleGap);
            Accumulate(hint, MicroBoldFont, RichToolTipHintGap);

            if (maxWidth <= 0 || totalHeight <= 0)
            {
                return new Size(90, 28);
            }

            var width = Math.Max(90, RichToolTipAccentWidth + RichToolTipPadLeft + maxWidth + RichToolTipPadRight);
            var height = Math.Max(28, RichToolTipPadTop + totalHeight + RichToolTipPadBottom);
            return new Size(width, height);
        }

        private static void HandleRichToolTipPopup(object sender, PopupEventArgs e)
        {
            var toolTip = sender as ToolTip;
            var text = (toolTip != null && e.AssociatedControl != null)
                ? toolTip.GetToolTip(e.AssociatedControl)
                : string.Empty;
            e.ToolTipSize = MeasureRichToolTipSize(text);
        }

        private static void HandleRichToolTipDraw(object sender, DrawToolTipEventArgs e)
        {
            DrawRichToolTipCard(e.Graphics, e.Bounds, e.ToolTipText);
        }

        private static void DrawRichToolTipCard(Graphics g, Rectangle bounds, string rawText)
        {
            if (g == null || bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            using (var bgBrush = new SolidBrush(Surface))
            {
                g.FillRectangle(bgBrush, bounds);
            }

            using (var stripeBrush = new SolidBrush(Brand))
            {
                g.FillRectangle(stripeBrush, new Rectangle(bounds.X, bounds.Y, RichToolTipAccentWidth, bounds.Height));
            }

            using (var borderPen = new Pen(LineStrong))
            {
                g.DrawRectangle(borderPen, new Rectangle(bounds.X, bounds.Y, Math.Max(0, bounds.Width - 1), Math.Max(0, bounds.Height - 1)));
            }

            ParseRichToolTipText(rawText, out var title, out var body, out var hint);
            var x = bounds.X + RichToolTipAccentWidth + RichToolTipPadLeft;
            var y = bounds.Y + RichToolTipPadTop;
            var contentWidth = Math.Max(20, bounds.Right - x - RichToolTipPadRight);
            var proposed = new Size(contentWidth, int.MaxValue);
            var drawFlags = RichToolTipMeasureFlags | TextFormatFlags.Left;

            void DrawSection(string text, Font font, Color color, int gapBefore)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                if (y > bounds.Y + RichToolTipPadTop)
                {
                    y += gapBefore;
                }

                var measured = TextRenderer.MeasureText(text, font, proposed, RichToolTipMeasureFlags);
                var drawHeight = Math.Max(14, measured.Height + 2);
                var rect = new Rectangle(x, y, contentWidth, drawHeight);
                TextRenderer.DrawText(g, text, font, rect, color, drawFlags);
                y += drawHeight;
            }

            DrawSection(title, SmallBoldFont, Ink, 0);
            DrawSection(body, SmallFont, Ink2, RichToolTipTitleGap);
            DrawSection(hint, MicroBoldFont, Brand, RichToolTipHintGap);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ContextMenuStrip, MenuRichToolTipController> MenuRichToolTips =
            new System.Runtime.CompilerServices.ConditionalWeakTable<ContextMenuStrip, MenuRichToolTipController>();

        internal static void AttachMenuRichToolTips(ContextMenuStrip menu, int hoverDelayMs = RichMenuToolTipDelayMs)
        {
            if (menu == null || menu.IsDisposed)
            {
                return;
            }

            menu.ShowItemToolTips = false;
            if (MenuRichToolTips.TryGetValue(menu, out var existing))
            {
                existing.SetDelay(hoverDelayMs);
                return;
            }

            var controller = new MenuRichToolTipController(menu, hoverDelayMs);
            MenuRichToolTips.Add(menu, controller);
        }

        private sealed class RichMenuToolTipPopup : Form
        {
            private const int WsExTransparent = 0x00000020;
            private const int WsExToolWindow = 0x00000080;
            private const int WsExTopMost = 0x00000008;
            private const int WsExNoActivate = 0x08000000;
            private const int WmMouseActivate = 0x0021;
            private const int MaNoActivate = 3;
            private const int WmNcHitTest = 0x0084;
            private const int HtTransparent = -1;
            private static readonly IntPtr HwndTopMost = new IntPtr(-1);
            private const uint SwpNoActivate = 0x0010;
            private const uint SwpShowWindow = 0x0040;
            private const int SwHide = 0;

            private string _rawText = string.Empty;

            public RichMenuToolTipPopup()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                BackColor = Surface;
                SetStyle(
                    ControlStyles.UserPaint
                        | ControlStyles.AllPaintingInWmPaint
                        | ControlStyles.OptimizedDoubleBuffer
                        | ControlStyles.ResizeRedraw,
                    true);
            }

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= WsExToolWindow | WsExTopMost | WsExNoActivate | WsExTransparent;
                    return cp;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmNcHitTest)
                {
                    m.Result = new IntPtr(HtTransparent);
                    return;
                }

                if (m.Msg == WmMouseActivate)
                {
                    m.Result = new IntPtr(MaNoActivate);
                    return;
                }

                base.WndProc(ref m);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                DrawRichToolTipCard(e.Graphics, ClientRectangle, _rawText);
            }

            public void ShowAt(string rawText, Point screenLocation, Size size)
            {
                _rawText = rawText ?? string.Empty;
                if (!IsHandleCreated)
                {
                    CreateHandle();
                }

                SetWindowPos(
                    Handle,
                    HwndTopMost,
                    screenLocation.X,
                    screenLocation.Y,
                    size.Width,
                    size.Height,
                    SwpNoActivate | SwpShowWindow);
                Invalidate();
                Update();
            }

            public void HidePopup()
            {
                if (IsDisposed || !IsHandleCreated)
                {
                    return;
                }

                ShowWindow(Handle, SwHide);
            }

            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool SetWindowPos(
                IntPtr hWnd,
                IntPtr hWndInsertAfter,
                int x,
                int y,
                int cx,
                int cy,
                uint uFlags);

            [DllImport("user32.dll")]
            private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        }

        private sealed class MenuRichToolTipController : IDisposable
        {
            private readonly ContextMenuStrip _menu;
            private readonly Timer _hoverTimer;
            private readonly Timer _autoHideTimer;
            private RichMenuToolTipPopup _popup;
            private ToolStripItem _hoveredItem;
            private int _initialDelayMs;
            private bool _disposed;

            public MenuRichToolTipController(ContextMenuStrip menu, int hoverDelayMs)
            {
                _menu = menu;
                _initialDelayMs = Math.Max(150, hoverDelayMs);
                _hoverTimer = new Timer
                {
                    Interval = _initialDelayMs
                };
                _hoverTimer.Tick += HoverTimer_Tick;

                _autoHideTimer = new Timer
                {
                    Interval = RichToolTipAutoPopDelayMs
                };
                _autoHideTimer.Tick += AutoHideTimer_Tick;

                _menu.MouseMove += Menu_MouseMove;
                _menu.MouseLeave += Menu_HideEvent;
                _menu.Closing += Menu_Closing;
                _menu.Closed += Menu_Closed;
                _menu.VisibleChanged += Menu_VisibleChanged;
                _menu.Disposed += Menu_Disposed;
            }

            public void SetDelay(int hoverDelayMs)
            {
                if (!_disposed)
                {
                    _initialDelayMs = Math.Max(150, hoverDelayMs);
                    _hoverTimer.Interval = _initialDelayMs;
                }
            }

            private void Menu_MouseMove(object sender, MouseEventArgs e)
            {
                if (_disposed || _menu.IsDisposed || !_menu.Visible)
                {
                    return;
                }

                var hovered = _menu.GetItemAt(e.Location);
                if (hovered == null || hovered is ToolStripSeparator || string.IsNullOrWhiteSpace(hovered.ToolTipText))
                {
                    HideToolTip();
                    return;
                }

                if (ReferenceEquals(hovered, _hoveredItem))
                {
                    return;
                }

                var wasPopupVisible = _popup != null && !_popup.IsDisposed && _popup.Visible;
                HideToolTip(keepPopupOpen: false);
                _hoveredItem = hovered;
                _hoverTimer.Interval = wasPopupVisible ? RichMenuToolTipReshowDelayMs : _initialDelayMs;
                _hoverTimer.Start();
            }

            private void HoverTimer_Tick(object sender, EventArgs e)
            {
                _hoverTimer.Stop();
                if (_disposed || _menu.IsDisposed || !_menu.Visible || _hoveredItem == null)
                {
                    return;
                }

                var menuScreen = _menu.RectangleToScreen(_menu.ClientRectangle);
                if (!menuScreen.Contains(Cursor.Position))
                {
                    HideToolTip();
                    return;
                }

                var rawText = _hoveredItem.ToolTipText;
                if (string.IsNullOrWhiteSpace(rawText))
                {
                    return;
                }

                try
                {
                    var tipSize = MeasureRichToolTipSize(rawText);
                    var workingArea = Screen.FromRectangle(menuScreen).WorkingArea;

                    int screenX;
                    if (menuScreen.Right + 6 + tipSize.Width <= workingArea.Right - 4)
                    {
                        screenX = menuScreen.Right + 6;
                    }
                    else if (menuScreen.Left - 6 - tipSize.Width >= workingArea.Left + 4)
                    {
                        screenX = menuScreen.Left - tipSize.Width - 6;
                    }
                    else
                    {
                        screenX = Math.Max(workingArea.Left + 4, workingArea.Right - tipSize.Width - 4);
                    }

                    var desiredScreenY = menuScreen.Top + _hoveredItem.Bounds.Top;
                    var maxScreenY = Math.Max(workingArea.Top + 4, workingArea.Bottom - tipSize.Height - 4);
                    var screenY = Math.Max(workingArea.Top + 4, Math.Min(desiredScreenY, maxScreenY));

                    if (_popup == null || _popup.IsDisposed)
                    {
                        _popup = new RichMenuToolTipPopup();
                    }

                    _popup.ShowAt(rawText, new Point(screenX, screenY), tipSize);
                    _autoHideTimer.Stop();
                    _autoHideTimer.Start();
                }
                catch
                {
                }
            }

            private void AutoHideTimer_Tick(object sender, EventArgs e)
            {
                HideToolTip();
            }

            private void Menu_HideEvent(object sender, EventArgs e) => HideToolTip();

            private void Menu_Closing(object sender, ToolStripDropDownClosingEventArgs e) => HideToolTip();

            private void Menu_Closed(object sender, ToolStripDropDownClosedEventArgs e) => HideToolTip();

            private void Menu_VisibleChanged(object sender, EventArgs e)
            {
                if (_disposed || _menu.IsDisposed || !_menu.Visible)
                {
                    HideToolTip();
                }
            }

            private void Menu_Disposed(object sender, EventArgs e) => Dispose();

            private void HideToolTip(bool keepPopupOpen = false)
            {
                if (_disposed)
                {
                    return;
                }

                _hoverTimer.Stop();
                _autoHideTimer.Stop();
                _hoveredItem = null;
                if (!keepPopupOpen)
                {
                    try
                    {
                        _popup?.HidePopup();
                    }
                    catch
                    {
                    }
                }
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                try { _hoverTimer.Stop(); } catch { }
                try { _hoverTimer.Tick -= HoverTimer_Tick; } catch { }
                try { _hoverTimer.Dispose(); } catch { }
                try { _autoHideTimer.Stop(); } catch { }
                try { _autoHideTimer.Tick -= AutoHideTimer_Tick; } catch { }
                try { _autoHideTimer.Dispose(); } catch { }
                try { _popup?.Dispose(); } catch { }
                _popup = null;
                try
                {
                    _menu.MouseMove -= Menu_MouseMove;
                    _menu.MouseLeave -= Menu_HideEvent;
                    _menu.Closing -= Menu_Closing;
                    _menu.Closed -= Menu_Closed;
                    _menu.VisibleChanged -= Menu_VisibleChanged;
                    _menu.Disposed -= Menu_Disposed;
                }
                catch
                {
                }
            }
        }
    }

    internal sealed class PillLabel : Control
    {
        private Color _pillBackColor = UiTheme.BrandSoft;
        private Color _pillForeColor = UiTheme.BrandDark;

        public int NaturalWidth { get; private set; }

        public PillLabel()
        {
            SetStyle(
                ControlStyles.UserPaint
                    | ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.ResizeRedraw
                    | ControlStyles.SupportsTransparentBackColor,
                true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = UiTheme.SmallBoldFont;
            Height = 22;
            Margin = new Padding(0, 0, 6, 0);
            Visible = false;
        }

        public void SetPill(string text, Color foreColor, Color backColor)
        {
            Text = text ?? string.Empty;
            _pillForeColor = foreColor;
            _pillBackColor = backColor;
            NaturalWidth = string.IsNullOrEmpty(Text)
                ? 0
                : TextRenderer.MeasureText(Text, Font).Width + 22;
            Width = NaturalWidth;
            Visible = !string.IsNullOrEmpty(Text);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiTheme.DrawPill(
                e.Graphics,
                new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)),
                Text,
                _pillForeColor,
                _pillBackColor,
                Font);
        }
    }

    /// <summary>
    /// Compact GDI+ Style-1 Activity notification bell (soft blue circle + vector bell + floating red unread counter).
    /// </summary>
    internal sealed class ActivityBellButton : Control
    {
        private bool _isHovered;
        private bool _isPressed;

        public int UnreadCount { get; private set; }
        public bool IsPopoverOpen { get; private set; }

        public string BadgeText => UnreadCount <= 0
            ? string.Empty
            : (UnreadCount > 99
                ? "99+"
                : UnreadCount.ToString(System.Globalization.CultureInfo.InvariantCulture));

        public ActivityBellButton()
        {
            SetStyle(
                ControlStyles.UserPaint
                    | ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.ResizeRedraw
                    | ControlStyles.SupportsTransparentBackColor
                    | ControlStyles.StandardClick,
                true);
            SetStyle(ControlStyles.StandardDoubleClick, false);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            Size = new Size(30, 30);
        }

        public void SetPopoverOpen(bool isOpen)
        {
            if (IsPopoverOpen == isOpen)
            {
                return;
            }

            IsPopoverOpen = isOpen;
            Invalidate();
        }

        public void SetUnreadCount(int count)
        {
            var clamped = Math.Max(0, count);
            var targetWidth = clamped == 0
                ? 30
                : (clamped < 10 ? 34 : (clamped <= 99 ? 36 : 40));

            UnreadCount = clamped;
            if (Width != targetWidth || Height != 30)
            {
                Size = new Size(targetWidth, 30);
            }

            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            _isPressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _isPressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _isPressed = false;
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var prevSmoothing = g.SmoothingMode;
            var prevOffset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            try
            {
                var hasUnread = UnreadCount > 0;
                var circleRect = new RectangleF(2.5f, 3.0f, 24.5f, 24.5f);

                Color circleBack;
                if (!Enabled)
                {
                    circleBack = UiTheme.NeutralSoft;
                }
                else if (IsPopoverOpen)
                {
                    circleBack = _isPressed ? UiTheme.BrandDark : UiTheme.Brand;
                }
                else if (hasUnread)
                {
                    circleBack = _isPressed
                        ? Color.FromArgb(0xC6, 0xDF, 0xF8)
                        : (_isHovered ? Color.FromArgb(0xD7, 0xE8, 0xFA) : UiTheme.BrandSoft);
                }
                else
                {
                    circleBack = _isPressed
                        ? UiTheme.LineStrong
                        : (_isHovered ? UiTheme.Line : UiTheme.NeutralSoft);
                }

                using (var circleBrush = new SolidBrush(circleBack))
                {
                    g.FillEllipse(circleBrush, circleRect);
                }

                if (IsPopoverOpen && Enabled)
                {
                    using (var borderPen = new Pen(UiTheme.BrandDark, 1.0f))
                    {
                        g.DrawEllipse(borderPen, circleRect);
                    }
                }
                else if (_isHovered && Enabled)
                {
                    var borderCol = hasUnread ? Color.FromArgb(0x93, 0xC5, 0xFD) : UiTheme.LineStrong;
                    using (var borderPen = new Pen(borderCol, 1.0f))
                    {
                        g.DrawEllipse(borderPen, circleRect);
                    }
                }

                var bellColor = !Enabled
                    ? UiTheme.Ink3
                    : (IsPopoverOpen ? Color.White : (hasUnread ? UiTheme.Brand : UiTheme.Ink2));

                var cx = circleRect.X + (circleRect.Width * 0.5f);
                var cy = circleRect.Y + (circleRect.Height * 0.5f) + 0.5f;

                using (var bellBrush = new SolidBrush(bellColor))
                {
                    g.FillEllipse(bellBrush, cx - 1.1f, cy - 6.9f, 2.2f, 2.2f);
                }

                using (var path = new GraphicsPath())
                {
                    path.AddArc(cx - 4.3f, cy - 5.1f, 8.6f, 8.2f, 180f, 180f);
                    path.AddBezier(
                        new PointF(cx + 4.3f, cy - 1.0f),
                        new PointF(cx + 4.3f, cy + 1.4f),
                        new PointF(cx + 5.7f, cy + 2.8f),
                        new PointF(cx + 6.1f, cy + 3.4f));
                    path.AddLine(new PointF(cx + 6.1f, cy + 3.4f), new PointF(cx - 6.1f, cy + 3.4f));
                    path.AddBezier(
                        new PointF(cx - 6.1f, cy + 3.4f),
                        new PointF(cx - 5.7f, cy + 2.8f),
                        new PointF(cx - 4.3f, cy + 1.4f),
                        new PointF(cx - 4.3f, cy - 1.0f));
                    path.CloseFigure();

                    if (hasUnread || IsPopoverOpen)
                    {
                        using (var fill = new SolidBrush(bellColor))
                        using (var pen = new Pen(bellColor, 1.0f) { LineJoin = LineJoin.Round })
                        {
                            g.FillPath(fill, path);
                            g.DrawPath(pen, path);
                        }
                    }
                    else
                    {
                        using (var pen = new Pen(bellColor, 1.45f) { LineJoin = LineJoin.Round })
                        {
                            g.DrawPath(pen, path);
                        }
                    }
                }

                using (var clapperPen = new Pen(bellColor, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawArc(clapperPen, cx - 1.8f, cy + 3.2f, 3.6f, 2.8f, 12f, 156f);
                }

                if (hasUnread)
                {
                    var badgeText = BadgeText;
                    var badgeW = badgeText.Length == 1 ? 15 : (badgeText.Length == 2 ? 20 : 25);
                    const int badgeH = 15;
                    var bx = Math.Max(0, Width - badgeW - 1);
                    const int by = 1;

                    var haloRect = new Rectangle(Math.Max(0, bx - 1), Math.Max(0, by - 1), badgeW + 2, badgeH + 2);
                    using (var haloPath = UiTheme.CreateRoundedRectangle(haloRect, 8))
                    using (var haloBrush = new SolidBrush(Color.White))
                    {
                        g.FillPath(haloBrush, haloPath);
                    }

                    var pillRect = new Rectangle(bx, by, badgeW, badgeH);
                    using (var pillPath = UiTheme.CreateRoundedRectangle(pillRect, 7))
                    using (var pillBrush = new SolidBrush(UiTheme.Danger))
                    {
                        g.FillPath(pillBrush, pillPath);
                    }

                    TextRenderer.DrawText(
                        g,
                        badgeText,
                        UiTheme.MicroBoldFont,
                        pillRect,
                        Color.White,
                        TextFormatFlags.HorizontalCenter
                            | TextFormatFlags.VerticalCenter
                            | TextFormatFlags.NoPadding
                            | TextFormatFlags.NoPrefix);
                }
            }
            finally
            {
                g.SmoothingMode = prevSmoothing;
                g.PixelOffsetMode = prevOffset;
            }
        }
    }

    internal readonly struct HeaderItemBounds
    {
        public int X { get; }
        public int Width { get; }
        public bool Visible { get; }
        public int Right => X + Width;

        public HeaderItemBounds(int x, int width, bool visible)
        {
            X = x;
            Width = width;
            Visible = visible;
        }
    }

    internal readonly struct TopRowHeaderLayout
    {
        public HeaderItemBounds BrandMark { get; }
        public HeaderItemBounds BrandLabel { get; }
        public HeaderItemBounds ActivityBell { get; }
        public HeaderItemBounds AccountButton { get; }
        public HeaderItemBounds LanguageToggle { get; }
        public bool UseCompactAccount { get; }

        public TopRowHeaderLayout(
            HeaderItemBounds brandMark,
            HeaderItemBounds brandLabel,
            HeaderItemBounds activityBell,
            HeaderItemBounds accountButton,
            HeaderItemBounds languageToggle,
            bool useCompactAccount)
        {
            BrandMark = brandMark;
            BrandLabel = brandLabel;
            ActivityBell = activityBell;
            AccountButton = accountButton;
            LanguageToggle = languageToggle;
            UseCompactAccount = useCompactAccount;
        }
    }

    internal readonly struct StatusRowHeaderLayout
    {
        public HeaderItemBounds DocName { get; }
        public HeaderItemBounds CoordBadge { get; }
        public HeaderItemBounds SyncBadge { get; }

        public StatusRowHeaderLayout(
            HeaderItemBounds docName,
            HeaderItemBounds coordBadge,
            HeaderItemBounds syncBadge)
        {
            DocName = docName;
            CoordBadge = coordBadge;
            SyncBadge = syncBadge;
        }
    }

    internal static class DockHeaderLayoutMath
    {
        private static readonly char[] NameSplitSeparators = { ' ', '.', '_', '-' };

        public static string ExtractCompactInitials(string displayName, string email)
        {
            var source = !string.IsNullOrWhiteSpace(displayName)
                ? displayName.Trim()
                : (email ?? string.Empty).Split('@')[0].Trim();

            if (string.IsNullOrWhiteSpace(source))
            {
                return "?";
            }

            var parts = source.Split(NameSplitSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var first = ExtractInitialLetter(parts[0]);
                var last = ExtractInitialLetter(parts[parts.Length - 1]);
                return (first + last).ToUpperInvariant();
            }

            var single = parts.Length == 1 ? parts[0] : source;
            return (single.Length >= 2 ? single.Substring(0, 2) : single).ToUpperInvariant();
        }

        private static string ExtractInitialLetter(string part)
        {
            if (string.IsNullOrEmpty(part))
            {
                return string.Empty;
            }

            // Skip Thai pre-posed vowels (เ แ โ ใ ไ) when followed by a base consonant.
            if (part.Length >= 2 && part[0] >= '\u0E40' && part[0] <= '\u0E44')
            {
                return part.Substring(1, 1);
            }

            return part.Substring(0, 1);
        }

        public static TopRowHeaderLayout ComputeTopRow(
            int width,
            int brandMarkWidth,
            int brandNaturalWidth,
            int bellWidth,
            int accountFullWidth,
            int accountCompactWidth,
            int langWidth)
        {
            const int padLeft = 10;
            const int padRight = 8;
            const int gap = 6;

            var markW = Math.Max(0, brandMarkWidth);
            var brandMark = new HeaderItemBounds(padLeft, markW, markW > 0);
            var brandLeft = padLeft + markW + (markW > 0 ? gap : 0);

            var langW = Math.Max(0, langWidth);
            var langX = Math.Max(padLeft, width - padRight - langW);
            var actualLangW = langW > 0 ? Math.Min(langW, Math.Max(0, width - langX)) : 0;
            var langBounds = new HeaderItemBounds(langX, actualLangW, actualLangW > 0);

            var rightEdge = langBounds.Visible ? langBounds.X - gap : Math.Max(padLeft, width - padRight);
            var bellW = Math.Max(0, bellWidth);
            var fullW = Math.Max(48, Math.Min(150, accountFullWidth));
            var compactW = Math.Max(36, Math.Min(72, accountCompactWidth));

            var bellReservation = bellW > 0 ? bellW + gap : 0;
            var availWithBrand = rightEdge - (brandLeft + brandNaturalWidth + gap) - bellReservation;

            bool useCompact;
            int desiredAccountW;
            if (availWithBrand >= fullW)
            {
                useCompact = false;
                desiredAccountW = fullW;
            }
            else if (availWithBrand >= Math.Min(fullW, 88))
            {
                useCompact = false;
                desiredAccountW = availWithBrand;
            }
            else if (availWithBrand >= compactW)
            {
                useCompact = true;
                desiredAccountW = compactW;
            }
            else
            {
                useCompact = true;
                desiredAccountW = Math.Max(36, Math.Min(compactW, rightEdge - brandLeft - bellReservation));
            }

            var minAccountX = brandLeft + bellReservation;
            var accountX = Math.Max(minAccountX, rightEdge - desiredAccountW);
            var accountW = Math.Max(0, rightEdge - accountX);
            var accountBounds = new HeaderItemBounds(accountX, accountW, accountW > 0);

            var rightBeforeAccount = accountBounds.Visible ? accountBounds.X - gap : rightEdge;
            var bellX = Math.Max(brandLeft, rightBeforeAccount - bellW);
            var actualBellW = bellW > 0 ? Math.Min(bellW, Math.Max(0, rightBeforeAccount - bellX)) : 0;
            var bellBounds = new HeaderItemBounds(bellX, actualBellW, actualBellW > 0);

            var rightBeforeBell = bellBounds.Visible ? bellBounds.X - gap : rightBeforeAccount;
            var brandMaxW = Math.Max(0, rightBeforeBell - brandLeft);
            var brandVisible = brandMaxW >= 24 && brandNaturalWidth > 0;
            var brandW = brandVisible ? Math.Min(brandNaturalWidth, brandMaxW) : 0;
            var brandBounds = new HeaderItemBounds(brandLeft, brandW, brandVisible);

            return new TopRowHeaderLayout(
                brandMark,
                brandBounds,
                bellBounds,
                accountBounds,
                langBounds,
                useCompact);
        }

        public static StatusRowHeaderLayout ComputeStatusRow(
            int width,
            int coordNaturalWidth,
            bool hasCoord,
            int syncNaturalWidth,
            bool hasSync)
        {
            const int padLeft = 10;
            const int padRight = 8;
            const int gap = 6;
            const int minDocWidth = 56;
            const int minSyncWidth = 72;

            var rightEdge = Math.Max(padLeft, width - padRight);
            var coordEligible = hasCoord && coordNaturalWidth > 0;
            var syncEligible = hasSync && syncNaturalWidth > 0;

            bool coordVisible = false;
            int coordW = 0;
            int syncW = 0;

            if (syncEligible)
            {
                var coordNeeded = coordEligible ? coordNaturalWidth + gap : 0;
                var budgetForSyncWithCoord = rightEdge - padLeft - minDocWidth - gap - coordNeeded;

                if (syncNaturalWidth <= budgetForSyncWithCoord)
                {
                    syncW = syncNaturalWidth;
                    coordVisible = coordEligible;
                    coordW = coordVisible ? coordNaturalWidth : 0;
                }
                else if (budgetForSyncWithCoord >= minSyncWidth)
                {
                    syncW = budgetForSyncWithCoord;
                    coordVisible = coordEligible;
                    coordW = coordVisible ? coordNaturalWidth : 0;
                }
                else
                {
                    coordVisible = false;
                    coordW = 0;
                    var budgetForSyncNoCoord = rightEdge - padLeft - minDocWidth - gap;
                    syncW = Math.Min(syncNaturalWidth, Math.Max(minSyncWidth, budgetForSyncNoCoord));
                    syncW = Math.Min(syncW, Math.Max(0, rightEdge - padLeft));
                }
            }
            else if (coordEligible)
            {
                coordW = Math.Min(coordNaturalWidth, Math.Max(0, rightEdge - padLeft));
                coordVisible = coordW > 0;
            }

            HeaderItemBounds syncBounds;
            if (syncEligible && syncW > 0)
            {
                var syncX = Math.Max(padLeft, rightEdge - syncW);
                var clampedSyncW = Math.Max(0, rightEdge - syncX);
                syncBounds = new HeaderItemBounds(syncX, clampedSyncW, clampedSyncW > 0);
                if (syncBounds.Visible)
                {
                    rightEdge = syncBounds.X - gap;
                }
            }
            else
            {
                syncBounds = new HeaderItemBounds(rightEdge, 0, false);
            }

            HeaderItemBounds coordBounds;
            if (coordVisible && coordW > 0)
            {
                var coordX = Math.Max(padLeft, rightEdge - coordW);
                var clampedCoordW = Math.Max(0, rightEdge - coordX);
                coordBounds = new HeaderItemBounds(coordX, clampedCoordW, clampedCoordW > 0);
                if (coordBounds.Visible)
                {
                    rightEdge = coordBounds.X - gap;
                }
            }
            else
            {
                coordBounds = new HeaderItemBounds(rightEdge, 0, false);
            }

            var docW = Math.Max(0, rightEdge - padLeft);
            var docVisible = docW >= 24;
            var docBounds = new HeaderItemBounds(padLeft, docVisible ? docW : 0, docVisible);

            return new StatusRowHeaderLayout(docBounds, coordBounds, syncBounds);
        }
    }
}
