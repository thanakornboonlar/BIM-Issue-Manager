using System;
using System.Drawing;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class ClashLinkForm : Form
    {
        private readonly TreeView _tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
        internal string Target => _tree.SelectedNode?.Tag as string;

        internal ClashLinkForm(Document document, Issue issue)
        {
            UiTheme.ApplyForm(this);
            Text = Loc.Text("Change linked clash", "เปลี่ยน Clash ที่ผูก") + " — " + issue.DisplayId;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(520, 460);
            MinimumSize = new Size(360, 280);
            Padding = new Padding(10);
            var save = new Button { Text = Loc.Text("Link selected clash", "ผูกกับ Clash ที่เลือก"),
                AutoSize = true, DialogResult = DialogResult.OK, Enabled = false };
            var cancel = new Button { Text = Loc.Text("Cancel", "ยกเลิก"), AutoSize = true, DialogResult = DialogResult.Cancel };
            UiTheme.StylePrimaryButton(save);
            UiTheme.StyleActionButton(cancel);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            actions.Controls.Add(cancel);
            actions.Controls.Add(save);
            Controls.Add(_tree);
            Controls.Add(actions);
            AcceptButton = save;
            CancelButton = cancel;
            _tree.AfterSelect += (sender, args) => save.Enabled = Target != null && Target != issue.SourceReference;

            TreeNode current = null;
            foreach (var test in ClashIntegrationService.GetClashTests(document))
            {
                if (test.Guid == Guid.Empty) continue;
                var node = new TreeNode(test.DisplayName);
                AddChildren(test, test, node, issue.SourceReference, ref current);
                if (node.Nodes.Count > 0) _tree.Nodes.Add(node);
            }
            if (current != null)
            {
                _tree.SelectedNode = current;
                current.EnsureVisible();
            }
            else if (_tree.Nodes.Count == 0)
                _tree.Nodes.Add(Loc.Text("No clash results in this document.", "เอกสารนี้ไม่มีผล Clash ให้เลือก"));
            else
                _tree.Nodes[0].Expand();
        }

        private static void AddChildren(ClashTest test, GroupItem parent, TreeNode node,
            string currentReference, ref TreeNode current)
        {
            foreach (SavedItem item in parent.Children)
            {
                var group = item as ClashResultGroup;
                if (!(item is IClashResult)) continue;
                var child = new TreeNode(group == null ? item.DisplayName :
                    Loc.Text("Group", "กลุ่ม") + " · " + item.DisplayName);
                if (item.Guid != Guid.Empty)
                {
                    var reference = ClashIntegrationService.BuildSourceReference(test, item);
                    child.Tag = reference;
                    if (reference == currentReference || (group != null &&
                        ClashIntegrationService.BuildLegacyClashReference(test, item) == currentReference))
                        current = child;
                }
                if (group != null) AddChildren(test, group, child, currentReference, ref current);
                if (child.Tag != null || child.Nodes.Count != 0) node.Nodes.Add(child);
            }
        }
    }
}
