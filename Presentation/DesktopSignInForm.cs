using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// Shared browser Device-Code Sign-In & Cloud Account dialog for both Navisworks and Revit.
    /// Stores the resulting session encrypted per-Windows-user via Windows DPAPI.
    /// </summary>
    internal sealed class DesktopSignInForm : Form
    {
        private readonly string _hostAppName;
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Timer _pollTimer = new Timer { Interval = 2000 };
        private readonly Font _codeMonoFont = new Font("Consolas", 18F, FontStyle.Bold);
        private readonly Font _accountNameFont = new Font("Segoe UI", 13F, FontStyle.Bold);
        private readonly Font _emailMonoFont = new Font("Consolas", 9.5F, FontStyle.Regular);

        private Panel _headerPanel;
        private Label _titleLabel;
        private Label _subtitleLabel;

        // Signed-out / Device-Code panel
        private Panel _signInCard;
        private Label _portalUrlLabel;
        private TextBox _portalUrlBox;
        private Button _signInBrowserButton;
        private Label _stepsHintLabel;
        private Panel _deviceCodePanel;
        private Label _deviceCodeCaptionLabel;
        private Label _deviceCodeValueLabel;
        private Button _copyCodeButton;
        private Button _openBrowserButton;
        private Label _pollingStatusLabel;

        // Signed-in card
        private Panel _signedInCard;
        private Label _signedInCaptionLabel;
        private Label _accountNameLabel;
        private Label _accountEmailLabel;
        private Label _roleBadgeLabel;
        private Label _providerBadgeLabel;
        private Label _offlineGraceLabel;
        private Button _refreshButton;
        private Button _signOutButton;

        private Label _feedbackLabel;
        private Button _closeButton;

        private string _activeDeviceCode = string.Empty;
        private string _activeUserCode = string.Empty;
        private string _activeVerificationUrl = string.Empty;
        private DateTime _codeExpiresAtUtc = DateTime.MinValue;
        private bool _pollInFlight;
        private bool _isDisposing;

        public bool SessionChangedByDialog { get; private set; }

        public DesktopSignInForm(string hostAppName, string initialPortalUrl = null)
        {
            _hostAppName = string.IsNullOrWhiteSpace(hostAppName) ? "Navisworks" : hostAppName.Trim();
            InitializeUi(initialPortalUrl);
            RefreshUiState();
        }

        private void InitializeUi(string initialPortalUrl)
        {
            Text = Loc.Get("Auth.WindowTitle");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = UiTheme.Canvas;
            Font = UiTheme.BodyFont;
            ClientSize = new Size(520, 410);
            UiTheme.ApplyForm(this);

            UiTheme.ConfigureRichToolTip(_toolTip);

            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 12, 16, 10)
            };
            _headerPanel.Paint += (s, e) => UiTheme.DrawBottomBorder(e.Graphics, _headerPanel.ClientSize);

            var brandMark = new Panel
            {
                Size = new Size(34, 34),
                Location = new Point(16, 16),
                BackColor = UiTheme.Surface
            };
            brandMark.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var path = UiTheme.CreateRoundedRectangle(new Rectangle(0, 0, 33, 33), 8))
                using (var bg = new SolidBrush(UiTheme.Brand))
                {
                    e.Graphics.FillPath(bg, path);
                }
                using (var font = new Font("Segoe UI", 15F, FontStyle.Bold))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    e.Graphics.DrawString("B", font, Brushes.White, new RectangleF(0, 0, 34, 34), sf);
                }
            };

            _titleLabel = new Label
            {
                AutoSize = false,
                Location = new Point(60, 12),
                Size = new Size(440, 22),
                Font = UiTheme.TitleFont,
                ForeColor = UiTheme.Ink,
                Text = Loc.Get("Auth.WindowTitle"),
                UseMnemonic = false
            };

            _subtitleLabel = new Label
            {
                AutoSize = false,
                Location = new Point(60, 34),
                Size = new Size(440, 28),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Auth.HeaderSubtitle"),
                UseMnemonic = false
            };

            _headerPanel.Controls.Add(brandMark);
            _headerPanel.Controls.Add(_titleLabel);
            _headerPanel.Controls.Add(_subtitleLabel);

            var bodyPanel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 14, 16, 12),
                BackColor = UiTheme.Canvas
            };

            // 1. Signed-Out Card
            _signInCard = new Panel
            {
                Location = new Point(16, 14),
                Size = new Size(488, 248),
                BackColor = UiTheme.Surface,
                Padding = new Padding(14)
            };
            _signInCard.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line, 1F))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _signInCard.Width - 1, _signInCard.Height - 1);
                }
            };

            _portalUrlLabel = new Label
            {
                Location = new Point(14, 14),
                Size = new Size(458, 18),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Auth.PortalUrlLabel"),
                UseMnemonic = false
            };

            var defaultUrl = !string.IsNullOrWhiteSpace(initialPortalUrl)
                ? DesktopAuthClient.NormalizePortalBaseUrl(initialPortalUrl)
                : DesktopAuthService.ResolveDefaultPortalUrl();

            _portalUrlBox = new TextBox
            {
                Location = new Point(14, 36),
                Size = new Size(306, 28),
                Text = defaultUrl
            };
            UiTheme.StyleInput(_portalUrlBox);

            _signInBrowserButton = new Button
            {
                Location = new Point(328, 35),
                Size = new Size(146, 30),
                Text = Loc.Get("Auth.SignInBrowserButton"),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_signInBrowserButton);
            _signInBrowserButton.Click += (s, e) => StartBrowserSignIn();

            _stepsHintLabel = new Label
            {
                Location = new Point(14, 72),
                Size = new Size(460, 20),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink3,
                Text = Loc.Get("Auth.StepHint"),
                UseMnemonic = false
            };

            _deviceCodePanel = new Panel
            {
                Location = new Point(14, 100),
                Size = new Size(460, 130),
                BackColor = UiTheme.SurfaceAlt,
                Visible = false
            };
            _deviceCodePanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.LineStrong, 1F))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _deviceCodePanel.Width - 1, _deviceCodePanel.Height - 1);
                }
            };

            _deviceCodeCaptionLabel = new Label
            {
                Location = new Point(12, 10),
                Size = new Size(436, 18),
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Ink2,
                Text = Loc.Get("Auth.CodeLabel"),
                UseMnemonic = false
            };

            _deviceCodeValueLabel = new Label
            {
                Location = new Point(12, 30),
                Size = new Size(215, 40),
                Font = _codeMonoFont,
                ForeColor = UiTheme.BrandDark,
                Text = "BIM-XXXX",
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };

            _copyCodeButton = new Button
            {
                Location = new Point(236, 36),
                Size = new Size(102, 28),
                Text = Loc.Get("Auth.CopyCodeButton"),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_copyCodeButton);
            _copyCodeButton.Click += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(_activeUserCode))
                {
                    try { Clipboard.SetText(_activeUserCode); } catch { }
                    ShowFeedback(Loc.Get("Auth.CopiedToast"), isError: false);
                }
            };

            _openBrowserButton = new Button
            {
                Location = new Point(344, 36),
                Size = new Size(104, 28),
                Text = Loc.Get("Auth.OpenBrowserAgainButton"),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_openBrowserButton);
            _openBrowserButton.Click += (s, e) => OpenVerificationUrlInBrowser();

            _pollingStatusLabel = new Label
            {
                Location = new Point(12, 82),
                Size = new Size(436, 36),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Info,
                Text = string.Empty,
                UseMnemonic = false
            };

            _deviceCodePanel.Controls.Add(_deviceCodeCaptionLabel);
            _deviceCodePanel.Controls.Add(_deviceCodeValueLabel);
            _deviceCodePanel.Controls.Add(_copyCodeButton);
            _deviceCodePanel.Controls.Add(_openBrowserButton);
            _deviceCodePanel.Controls.Add(_pollingStatusLabel);

            _signInCard.Controls.Add(_portalUrlLabel);
            _signInCard.Controls.Add(_portalUrlBox);
            _signInCard.Controls.Add(_signInBrowserButton);
            _signInCard.Controls.Add(_stepsHintLabel);
            _signInCard.Controls.Add(_deviceCodePanel);

            // 2. Signed-In Card
            _signedInCard = new Panel
            {
                Location = new Point(16, 14),
                Size = new Size(488, 248),
                BackColor = UiTheme.Surface,
                Visible = false
            };
            _signedInCard.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line, 1F))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, _signedInCard.Width - 1, _signedInCard.Height - 1);
                }
            };

            _signedInCaptionLabel = new Label
            {
                Location = new Point(16, 14),
                Size = new Size(456, 18),
                Font = UiTheme.MicroBoldFont,
                ForeColor = UiTheme.Ink3,
                Text = Loc.Get("Auth.SignedInHeader").ToUpperInvariant(),
                UseMnemonic = false
            };

            _accountNameLabel = new Label
            {
                Location = new Point(16, 38),
                Size = new Size(456, 26),
                Font = _accountNameFont,
                ForeColor = UiTheme.Ink,
                UseMnemonic = false
            };

            _accountEmailLabel = new Label
            {
                Location = new Point(16, 66),
                Size = new Size(456, 20),
                Font = _emailMonoFont,
                ForeColor = UiTheme.Ink2,
                UseMnemonic = false
            };

            _roleBadgeLabel = new Label
            {
                AutoSize = true,
                Location = new Point(16, 98),
                Padding = new Padding(8, 3, 8, 3),
                Font = UiTheme.SmallBoldFont,
                UseMnemonic = false
            };

            _providerBadgeLabel = new Label
            {
                AutoSize = true,
                Location = new Point(260, 98),
                Padding = new Padding(8, 3, 8, 3),
                Font = UiTheme.SmallBoldFont,
                BackColor = UiTheme.InfoSoft,
                ForeColor = UiTheme.Info,
                UseMnemonic = false
            };

            _offlineGraceLabel = new Label
            {
                Location = new Point(16, 134),
                Size = new Size(456, 36),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                UseMnemonic = false
            };

            _refreshButton = new Button
            {
                Location = new Point(16, 188),
                Size = new Size(156, 32),
                Text = Loc.Get("Auth.RefreshButton"),
                UseMnemonic = false
            };
            UiTheme.StylePrimaryButton(_refreshButton);
            _refreshButton.Click += async (s, e) => await RefreshProfileAsync();

            _signOutButton = new Button
            {
                Location = new Point(184, 188),
                Size = new Size(132, 32),
                Text = Loc.Get("Auth.SignOutButton"),
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_signOutButton);
            _signOutButton.ForeColor = UiTheme.Danger;
            _signOutButton.Click += (s, e) =>
            {
                DesktopAuthService.SignOut();
                SessionChangedByDialog = true;
                RefreshUiState();
            };

            _signedInCard.Controls.Add(_signedInCaptionLabel);
            _signedInCard.Controls.Add(_accountNameLabel);
            _signedInCard.Controls.Add(_accountEmailLabel);
            _signedInCard.Controls.Add(_roleBadgeLabel);
            _signedInCard.Controls.Add(_providerBadgeLabel);
            _signedInCard.Controls.Add(_offlineGraceLabel);
            _signedInCard.Controls.Add(_refreshButton);
            _signedInCard.Controls.Add(_signOutButton);

            _feedbackLabel = new Label
            {
                Location = new Point(16, 272),
                Size = new Size(488, 32),
                Font = UiTheme.SmallFont,
                ForeColor = UiTheme.Ink2,
                UseMnemonic = false
            };

            var footerPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                BackColor = UiTheme.Surface,
                Padding = new Padding(16, 10, 16, 10)
            };
            footerPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.Line))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footerPanel.ClientSize.Width, 0);
                }
            };

            _closeButton = new Button
            {
                Size = new Size(104, 30),
                Location = new Point(400, 11),
                Text = Loc.Get("Common.Close"),
                DialogResult = DialogResult.OK,
                UseMnemonic = false
            };
            UiTheme.StyleActionButton(_closeButton);
            footerPanel.Controls.Add(_closeButton);
            CancelButton = _closeButton;

            bodyPanel.Controls.Add(_signInCard);
            bodyPanel.Controls.Add(_signedInCard);
            bodyPanel.Controls.Add(_feedbackLabel);

            Controls.Add(bodyPanel);
            Controls.Add(footerPanel);
            Controls.Add(_headerPanel);

            ApplyToolTips();
            _pollTimer.Tick += async (s, e) => await PollOnceAsync();
        }

        private void ApplyToolTips()
        {
            _toolTip.SetToolTip(_portalUrlBox, Loc.Get("Tip.Auth.PortalUrl"));
            _toolTip.SetToolTip(_signInBrowserButton, Loc.Get("Tip.Auth.SignInBrowser"));
            _toolTip.SetToolTip(_copyCodeButton, Loc.Get("Tip.Auth.CopyCode"));
            _toolTip.SetToolTip(_openBrowserButton, Loc.Get("Tip.Auth.OpenBrowser"));
            _toolTip.SetToolTip(_refreshButton, Loc.Get("Tip.Auth.Refresh"));
            _toolTip.SetToolTip(_signOutButton, Loc.Get("Tip.Auth.SignOut"));
        }

        private void RefreshUiState()
        {
            if (DesktopAuthService.TryGetActiveSession(out var session))
            {
                _pollTimer.Stop();
                _signInCard.Visible = false;
                _signedInCard.Visible = true;

                _accountNameLabel.Text = string.IsNullOrWhiteSpace(session.DisplayName) ? session.Email : session.DisplayName;
                _accountEmailLabel.Text = session.Email;

                var isSuper = session.EffectiveIsSuperAdmin;
                _roleBadgeLabel.Text = isSuper
                    ? "★ " + Loc.Get("Auth.RoleSuperAdminLocked")
                    : Loc.Get("Auth.RoleCloudAccount");
                _roleBadgeLabel.BackColor = isSuper ? UiTheme.GoldSoft : UiTheme.BrandSoft;
                _roleBadgeLabel.ForeColor = isSuper ? UiTheme.Gold : UiTheme.BrandDark;

                _providerBadgeLabel.Text = string.IsNullOrWhiteSpace(session.ProviderLabel)
                    ? (session.Provider ?? "Email OTP")
                    : session.ProviderLabel;
                _providerBadgeLabel.Left = Math.Max(220, _roleBadgeLabel.Right + 8);

                var offlineLimit = DateTime.UtcNow.AddDays(DesktopAuthSession.OfflineGraceDays);
                if (DateTime.TryParse(
                    session.LastVerifiedAtUtc,
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                    out var lastVerified))
                {
                    offlineLimit = lastVerified.AddDays(DesktopAuthSession.OfflineGraceDays);
                }

                _offlineGraceLabel.Text = Loc.Format("Auth.OfflineGraceFormat", Loc.FormatLocalDateTime(offlineLimit));
            }
            else
            {
                _signedInCard.Visible = false;
                _signInCard.Visible = true;
            }
        }

        private async void StartBrowserSignIn()
        {
            var portalUrl = DesktopAuthClient.NormalizePortalBaseUrl(_portalUrlBox.Text);
            if (!DesktopAuthSession.IsAllowedPortalUrl(portalUrl))
            {
                ShowFeedback(Loc.Get("Auth.UrlRequired"), isError: true);
                return;
            }

            _signInBrowserButton.Enabled = false;
            _pollTimer.Stop();
            ShowFeedback(string.Empty, isError: false);

            try
            {
                var startResp = await Task.Run(() => DesktopAuthClient.StartDeviceLogin(
                    portalUrl,
                    _hostAppName,
                    Environment.MachineName,
                    Environment.UserName));

                if (_isDisposing || IsDisposed)
                {
                    return;
                }

                if (startResp == null || !startResp.Ok || string.IsNullOrWhiteSpace(startResp.DeviceCode))
                {
                    ShowFeedback(Loc.Format("Auth.StartFailed", startResp?.Error ?? "HTTP error"), isError: true);
                    return;
                }

                if (!DesktopAuthSession.TryValidateVerificationUrl(portalUrl, startResp.VerificationUrl, out var safeVerificationUrl))
                {
                    _activeDeviceCode = string.Empty;
                    _activeUserCode = string.Empty;
                    _activeVerificationUrl = string.Empty;
                    ShowFeedback(Loc.Format("Auth.StartFailed", "Untrusted verification URL rejected."), isError: true);
                    return;
                }

                _activeDeviceCode = startResp.DeviceCode;
                _activeUserCode = startResp.UserCode;
                _activeVerificationUrl = safeVerificationUrl;
                _codeExpiresAtUtc = DateTime.TryParse(
                    startResp.ExpiresAtUtc,
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                    out var parsedExp)
                    ? parsedExp
                    : DateTime.UtcNow.AddMinutes(10);

                _deviceCodeValueLabel.Text = _activeUserCode;
                _deviceCodePanel.Visible = true;
                UpdateWaitingLabel();
                OpenVerificationUrlInBrowser();

                _pollTimer.Interval = Math.Max(1500, startResp.PollIntervalSeconds * 1000);
                _pollTimer.Start();
            }
            catch (Exception ex)
            {
                if (!_isDisposing && !IsDisposed)
                {
                    ShowFeedback(Loc.Format("Auth.StartFailed", ex.Message), isError: true);
                }
            }
            finally
            {
                if (!_isDisposing && !IsDisposed)
                {
                    _signInBrowserButton.Enabled = true;
                }
            }
        }

        private void OpenVerificationUrlInBrowser()
        {
            if (string.IsNullOrWhiteSpace(_activeVerificationUrl)
                || !DesktopAuthSession.IsAllowedPortalUrl(_activeVerificationUrl))
            {
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _activeVerificationUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ShowFeedback(ex.Message, isError: true);
            }
        }

        private async Task PollOnceAsync()
        {
            if (_pollInFlight || _isDisposing || IsDisposed || string.IsNullOrWhiteSpace(_activeDeviceCode))
            {
                return;
            }

            _pollInFlight = true;
            try
            {
                var portalUrl = DesktopAuthClient.NormalizePortalBaseUrl(_portalUrlBox.Text);
                var code = _activeDeviceCode;
                var resp = await Task.Run(() => DesktopAuthClient.PollDeviceLogin(portalUrl, code));

                if (_isDisposing || IsDisposed || resp == null)
                {
                    return;
                }

                if (string.Equals(resp.Status, "approved", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(resp.DesktopToken)
                    && resp.User != null)
                {
                    _pollTimer.Stop();
                    _activeDeviceCode = string.Empty;

                    var nowIso = DateTime.UtcNow.ToString("O");
                    var newSession = new DesktopAuthSession
                    {
                        PortalBaseUrl = portalUrl,
                        DesktopToken = resp.DesktopToken,
                        UserId = resp.User.Id ?? string.Empty,
                        Email = resp.User.Email ?? string.Empty,
                        DisplayName = resp.User.DisplayName ?? string.Empty,
                        Provider = resp.User.Provider ?? "email",
                        ProviderLabel = resp.User.ProviderLabel ?? "Email OTP",
                        IsSuperAdmin = resp.User.IsSuperAdmin || resp.User.IsLockedOwner,
                        IsLockedOwner = resp.User.IsLockedOwner || BuiltinSuperAdminRegistry.IsLockedOwnerSuperAdmin(resp.User.Email),
                        ProjectRoles = resp.User.ProjectRoles ?? new List<DesktopProjectRoleEntry>(),
                        SignedInAtUtc = nowIso,
                        LastVerifiedAtUtc = nowIso,
                        ExpiresAtUtc = resp.ExpiresAtUtc ?? string.Empty
                    };

                    DesktopAuthService.SaveSession(newSession);
                    SessionChangedByDialog = true;
                    RefreshUiState();
                    ShowFeedback(Loc.Get("Auth.RefreshedNotice"), isError: false);
                    return;
                }

                if (string.Equals(resp.Status, "denied", StringComparison.OrdinalIgnoreCase))
                {
                    _pollTimer.Stop();
                    _activeDeviceCode = string.Empty;
                    _deviceCodePanel.Visible = false;
                    ShowFeedback(Loc.Get("Auth.DeniedNotice"), isError: true);
                    return;
                }

                if (string.Equals(resp.Status, "expired", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(resp.Status, "consumed", StringComparison.OrdinalIgnoreCase))
                {
                    _pollTimer.Stop();
                    _activeDeviceCode = string.Empty;
                    _deviceCodePanel.Visible = false;
                    ShowFeedback(Loc.Get("Auth.ExpiredNotice"), isError: true);
                    return;
                }

                UpdateWaitingLabel();
            }
            catch
            {
                // Transient network blip during polling -> keep retrying until expiry
            }
            finally
            {
                _pollInFlight = false;
            }
        }

        private void UpdateWaitingLabel()
        {
            var remaining = _codeExpiresAtUtc - DateTime.UtcNow;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            var mmss = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0:D2}:{1:D2}",
                (int)remaining.TotalMinutes,
                remaining.Seconds);
            _pollingStatusLabel.Text = Loc.Format("Auth.WaitingStatus", mmss);
        }

        private async Task RefreshProfileAsync()
        {
            _refreshButton.Enabled = false;
            try
            {
                string errMsg = string.Empty;
                var ok = await Task.Run(() => DesktopAuthService.RefreshCurrentSessionSafe(out errMsg));
                if (_isDisposing || IsDisposed)
                {
                    return;
                }

                RefreshUiState();
                ShowFeedback(
                    ok ? Loc.Get("Auth.RefreshedNotice") : Loc.Format("Auth.RefreshFailedNotice", errMsg),
                    isError: !ok);
                if (ok)
                {
                    SessionChangedByDialog = true;
                }
            }
            finally
            {
                if (!_isDisposing && !IsDisposed)
                {
                    _refreshButton.Enabled = true;
                }
            }
        }

        private void ShowFeedback(string text, bool isError)
        {
            _feedbackLabel.Text = text ?? string.Empty;
            _feedbackLabel.ForeColor = isError ? UiTheme.Danger : UiTheme.Success;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _isDisposing = true;
                try { _pollTimer.Stop(); _pollTimer.Dispose(); } catch { }
                try { _toolTip.Dispose(); } catch { }
                try { _codeMonoFont.Dispose(); } catch { }
                try { _accountNameFont.Dispose(); } catch { }
                try { _emailMonoFont.Dispose(); } catch { }
            }

            base.Dispose(disposing);
        }
    }
}
