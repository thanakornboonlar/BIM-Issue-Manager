using System;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Autodesk.Navisworks.Api;
using Autodesk.Navisworks.Api.Clash;
using Autodesk.Navisworks.Api.Plugins;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation;

namespace BIMIssueManager.AddIn
{
    [Plugin(
        "BIMIssueManagerCreateIssueFromClash",
        "BIMI",
        DisplayName = "Create BIM Issue"
    )]
    public sealed class BIMIssueManagerClashActionPlugin : ClashResultActionPlugin
    {
        public override bool CanExecute(SavedItem item)
        {
            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            var result = item as ClashResult;

            return result != null
                && document != null
                && !string.IsNullOrWhiteSpace(document.FileName)
                && FindContainingTest(result) != null;
        }

        public override void BeginExecute()
        {
        }

        public override bool ExecuteAction(SavedItem item)
        {
            var result = item as ClashResult;
            if (result == null)
            {
                throw new ArgumentException(
                    "A clash result must be selected.",
                    nameof(item));
            }

            var document = Autodesk.Navisworks.Api.Application.ActiveDocument;
            if (document == null || string.IsNullOrWhiteSpace(document.FileName))
            {
                MessageBox.Show(
                    "Save the Navisworks document before creating an issue from a clash.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return false;
            }

            var test = FindContainingTest(result);
            if (test == null)
            {
                MessageBox.Show(
                    "The source clash test could not be identified.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            if (test.Guid == Guid.Empty || result.Guid == Guid.Empty)
            {
                MessageBox.Show(
                    "Navisworks did not provide a stable identifier for this clash result.",
                    "BIM Issue Manager",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            var sourceReference = string.Format(
                CultureInfo.InvariantCulture,
                "Clash/{0:D}/{1:D}",
                test.Guid,
                result.Guid);

            try
            {
                var database = BIMIssueManagerPlugin.CreateIssueDatabase(document.FileName);
                if (database.ContainsSourceReference(
                    IssueSourceType.Clash,
                    sourceReference))
                {
                    ShowDuplicateMessage();
                    return false;
                }

                var title = string.IsNullOrWhiteSpace(result.DisplayName)
                    ? "Clash issue"
                    : result.DisplayName;
                var draft = new Issue(
                    title,
                    result.Description,
                    IssueStatus.Open,
                    IssuePriority.Normal,
                    sourceType: IssueSourceType.Clash,
                    sourceReference: sourceReference);

                using (var dialog = new IssueEditorForm(draft, true))
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return false;
                    }

                    if (!database.AddFromSource(dialog.ResultIssue))
                    {
                        ShowDuplicateMessage();
                        return false;
                    }
                }
            }
            catch (DbException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (UnauthorizedAccessException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (BadImageFormatException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (FileLoadException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (InvalidDataException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (IOException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }
            catch (InvalidOperationException exception)
            {
                ShowDatabaseError(exception);
                return false;
            }

            BIMIssueManagerPlugin.OpenIssueManager();
            return true;
        }

        public override void EndExecute()
        {
        }

        public override bool SupportsMultipleItems()
        {
            return false;
        }

        private static ClashTest FindContainingTest(ClashResult result)
        {
            var parent = result.Parent;
            while (parent != null)
            {
                var test = parent as ClashTest;
                if (test != null)
                {
                    return test;
                }

                parent = parent.Parent;
            }

            return null;
        }

        private static void ShowDuplicateMessage()
        {
            MessageBox.Show(
                "This clash result has already been added as an issue.",
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private static void ShowDatabaseError(Exception exception)
        {
            MessageBox.Show(
                "The clash issue could not be saved to the issue database."
                    + Environment.NewLine
                    + exception.Message,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
