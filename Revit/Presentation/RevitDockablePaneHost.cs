using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using Autodesk.Revit.UI;

namespace BIMIssueManager.AddIn.Revit.Presentation
{
    /// <summary>
    /// WPF Page wrapper hosting the WinForms RevitIssueManagerControl inside a Revit DockablePane.
    /// </summary>
    internal sealed class RevitDockablePaneHost : Page, IDockablePaneProvider
    {
        private readonly RevitIssueManagerControl _control;
        private readonly WindowsFormsHost _formsHost;

        public RevitDockablePaneHost(RevitIssueManagerControl control)
        {
            _control = control ?? throw new ArgumentNullException(nameof(control));
            _formsHost = new WindowsFormsHost
            {
                Child = _control
            };
            Content = _formsHost;
        }

        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = this;
            data.InitialState = new DockablePaneState
            {
                DockPosition = DockPosition.Right
            };
        }
    }
}
