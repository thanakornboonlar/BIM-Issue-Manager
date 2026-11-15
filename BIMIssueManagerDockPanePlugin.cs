using System;
using System.Drawing;
using System.Windows.Forms;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Presentation;

namespace BIMIssueManager.AddIn
{
    [Plugin(
        "BIMIssueManagerDockPane",
        "BIMI",
        DisplayName = "BIM Issue Manager",
        ToolTip = "BIM Issue Manager Dock Pane"
    )]
    [DockPanePlugin(
        1080,
        680,
        AutoScroll = false,
        FixedSize = false,
        MinimumWidth = 320,
        MinimumHeight = 280
    )]
    public class BIMIssueManagerDockPanePlugin : DockPanePlugin
    {
        public static BIMIssueManagerDockPanePlugin Instance { get; private set; }
        private IssueManagerControl _control;

        public IssueManagerControl Control => _control;

        public override Control CreateControlPane()
        {
            Instance = this;

            try
            {
                BIMIssueManagerPlugin.EnsureSqliteReady();

                _control = new IssueManagerControl
                {
                    Dock = DockStyle.Fill
                };
                _control.CreateControl();
                return _control;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "BIM Issue Manager could not initialize dock pane:\n" + ex,
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);

                var errorPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
                errorPanel.Controls.Add(new Label
                {
                    Text = "Could not initialize BIM Issue Manager:\n" + ex.Message,
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleCenter
                });
                return errorPanel;
            }
        }

        public override void DestroyControlPane(Control pane)
        {
            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
            }

            if (_control != null)
            {
                _control.Dispose();
                _control = null;
            }
            else if (pane != null)
            {
                pane.Dispose();
            }
        }

        public static void RefreshActivePane()
        {
            try
            {
                if (Instance?._control != null && !Instance._control.IsDisposed)
                {
                    Instance._control.AttachToActiveDocument();
                    Instance._control.ReloadIssues();
                }
            }
            catch { }
        }

        public static void SelectIssueFromPin(Guid issueId)
        {
            try
            {
                if (Instance == null || issueId == Guid.Empty)
                {
                    return;
                }

                try
                {
                    Instance.Visible = true;
                }
                catch { }

                IssueManagerControl control = Instance._control;
                if (control != null && !control.IsDisposed)
                {
                    if (control.InvokeRequired)
                    {
                        control.BeginInvoke(new Action(() => control.SelectIssueFromPin(issueId)));
                    }
                    else
                    {
                        control.SelectIssueFromPin(issueId);
                    }
                }
            }
            catch { }
        }
    }
}

