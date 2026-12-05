using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class CloudClientUpdateNotice : TableLayoutPanel
    {
        private readonly Label _summary;
        private readonly Button _download;
        private ToolTip _toolTip;
        private CloudPingResponseDto _ping;

        internal CloudClientUpdateNotice()
        {
            Dock = DockStyle.Top;
            AutoSize = true;
            ColumnCount = 2;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Padding = new Padding(8, 4, 8, 4);
            Margin = new Padding(0, 0, 0, 6);
            _summary = new Label
            {
                AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = UiTheme.SmallBoldFont, UseMnemonic = false
            };
            _download = new Button { AutoSize = true, Height = 30, UseMnemonic = false, Margin = Padding.Empty };
            UiTheme.StyleActionButton(_download);
            _download.Click += Download_Click;
            Controls.Add(_summary, 0, 0);
            Controls.Add(_download, 1, 0);
            SizeChanged += (sender, args) =>
                _summary.MaximumSize = new Size(Math.Max(110, ClientSize.Width - Padding.Horizontal - (_download.Visible ? _download.Width : 0)), 0);
            Visible = false;
        }

        internal void ApplyPing(CloudPingResponseDto ping)
        {
            _ping = ping;
            ApplyLocalizedTexts();
        }

        internal void ApplyToolTips(ToolTip toolTip)
        {
            _toolTip = toolTip;
            ApplyLocalizedTexts();
        }

        internal void ApplyLocalizedTexts()
        {
            var installed = CloudClientVersionHandshake.ClientVersion;
            var schema = CloudClientVersionHandshake.SchemaVersion;
            var status = CloudClientVersionHandshake.Evaluate(installed, schema, _ping);
            Visible = status != CloudClientUpdateStatus.UpToDate;
            if (status == CloudClientUpdateStatus.UpToDate) return;

            var required = status == CloudClientUpdateStatus.UpdateRequired;
            var title = Loc.Get(required ? "CloudSync.ClientUpdateRequired" : "CloudSync.ClientUpdateRecommended");
            var version = required ? _ping.MinSupportedClientVersion : _ping.LatestClientVersion;
            var schemaTarget = required ? _ping.MinSupportedSchemaVersion : _ping.LatestSchemaVersion;
            var detail = Loc.Format("CloudSync.ClientUpdateInstalled", installed, schema);
            if (!string.IsNullOrWhiteSpace(version) && version != "0.0.0.0")
                detail += " · " + Loc.Format("CloudSync.ClientUpdateDownloadVersion", version);
            if (schemaTarget > 0)
                detail += " · " + Loc.Format("CloudSync.ClientUpdateSchema", schemaTarget);
            BackColor = required ? UiTheme.DangerSoft : UiTheme.WarnSoft;
            _summary.ForeColor = required ? UiTheme.Danger : UiTheme.Warn;
            _summary.Text = title + Environment.NewLine + detail;
            _download.Text = Loc.Get("CloudSync.ClientUpdateDownload");
            _download.Visible = TryGetDownloadUri(out _);
            _toolTip?.SetToolTip(_summary, Loc.Get("Tip.CloudSync.ClientUpdateNotice") + "\n" + detail);
            _toolTip?.SetToolTip(_download, Loc.Get("Tip.CloudSync.ClientUpdateDownload"));
        }

        private bool TryGetDownloadUri(out Uri uri) =>
            Uri.TryCreate(_ping?.ClientDownloadUrl, UriKind.Absolute, out uri) &&
            uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo);

        private void Download_Click(object sender, EventArgs e)
        {
            if (!TryGetDownloadUri(out var uri)) return;
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Win32Exception)
            {
                MessageBox.Show(this, Loc.Get("CloudSync.ClientUpdateOpenFailed"), Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
