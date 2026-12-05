using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class CloudQuarantineNotice : TableLayoutPanel
    {
        private readonly Label _summary;
        private readonly Button _retry;
        private readonly ToolTip _toolTip;

        internal CloudQuarantineNotice(ToolTip toolTip)
        {
            _toolTip = toolTip;
            AutoSize = true;
            Dock = DockStyle.Fill;
            ColumnCount = 2;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            BackColor = UiTheme.WarnSoft;
            Padding = new Padding(8, 4, 8, 4);
            Margin = new Padding(0, 0, 0, 4);
            _summary = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Font = UiTheme.SmallBoldFont,
                ForeColor = UiTheme.Warn,
                UseMnemonic = false
            };
            _retry = new Button { AutoSize = true, Height = 30, UseMnemonic = false, Margin = Padding.Empty };
            UiTheme.StyleActionButton(_retry);
            _retry.Click += (sender, args) => RetryRequested?.Invoke(this, args);
            Controls.Add(_summary, 0, 0);
            Controls.Add(_retry, 1, 0);
            Visible = false;
        }

        internal event EventHandler RetryRequested;

        internal void UpdateNotice(ChannelSyncSnapshot snapshot, bool canRetry)
        {
            Visible = snapshot?.QuarantinedPackageCount > 0;
            if (snapshot == null || snapshot.QuarantinedPackageCount == 0) return;
            var latest = snapshot.QuarantinedPackages.OrderByDescending(item => item.LastFailedAtUtc).First();
            var title = Loc.Format("CloudSync.QuarantinedCount", snapshot.QuarantinedPackageCount);
            _summary.Text = title + " · " + latest.LastError;
            _retry.Text = Loc.Get("CloudSync.RetryQuarantined");
            _retry.Enabled = canRetry;
            _toolTip.SetToolTip(_summary, title + "\n" + latest.LastError + "\n" + Loc.Get("CloudSync.QuarantineHint"));
            _toolTip.SetToolTip(_retry, Loc.Get("Tip.CloudSync.RetryQuarantined"));
        }
    }
}
