using System;
using System.Drawing;
using System.Windows.Forms;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Infrastructure.Pushpins;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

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
                Loc.EnsureInitialized();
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
                Loc.EnsureInitialized();
                MessageBox.Show(
                    Loc.Text(
                        "BIM Issue Manager could not initialize dock pane:\n",
                        "BIM Issue Manager ไม่สามารถเริ่มต้นหน้าต่าง Dock Pane ได้:\n") + ex,
                    Loc.Get("Common.AppTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);

                var errorPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
                errorPanel.Controls.Add(new Label
                {
                    Text = Loc.Text(
                        "Could not initialize BIM Issue Manager:\n",
                        "ไม่สามารถเริ่มต้น BIM Issue Manager ได้:\n") + ex.Message,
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

            var ctrl = _control;
            _control = null;

            try
            {
                if (ctrl != null && !ctrl.IsDisposed)
                {
                    ctrl.Dispose();
                }
                else if (pane != null && !pane.IsDisposed)
                {
                    pane.Dispose();
                }
            }
            catch
            {
            }
        }

        internal static Infrastructure.SQLite.IssueDatabase ActiveDatabase =>
            Instance?._control != null && !Instance._control.IsDisposed ? Instance._control.ActiveDatabase : null;

        internal static Infrastructure.SQLite.IssueDatabase DatabaseFor(string key) =>
            Instance?._control?.DatabaseFor(key);

        public static void RefreshActivePane(Guid? selectIssueId = null)
        {
            try
            {
                if (Instance?._control != null && !Instance._control.IsDisposed)
                {
                    Instance._control.AttachToActiveDocument(selectIssueId);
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

        internal static void CompletePinPlacement(PinPlacementResult result)
        {
            if (result == null)
            {
                return;
            }

            DispatchToControl(control => control.CompletePinPlacement(result), ensureVisible: true);
        }

        internal static void NotifyPinPlacementCancelled()
        {
            DispatchToControl(control => control.NotifyPinPlacementCancelled(), ensureVisible: false);
        }

        internal static void NotifyPinPlacementMissed()
        {
            DispatchToControl(control => control.NotifyPinPlacementMissed(), ensureVisible: false);
        }

        private static void DispatchToControl(Action<IssueManagerControl> action, bool ensureVisible)
        {
            try
            {
                if (Instance == null || action == null)
                {
                    return;
                }

                if (ensureVisible)
                {
                    try
                    {
                        Instance.Visible = true;
                    }
                    catch { }
                }

                IssueManagerControl control = Instance._control;
                if (control != null && !control.IsDisposed)
                {
                    if (control.InvokeRequired || control.IsHandleCreated)
                    {
                        control.BeginInvoke(new Action(() =>
                        {
                            if (!control.IsDisposed)
                            {
                                action(control);
                            }
                        }));
                    }
                    else
                    {
                        action(control);
                    }
                }
            }
            catch { }
        }
    }
}

