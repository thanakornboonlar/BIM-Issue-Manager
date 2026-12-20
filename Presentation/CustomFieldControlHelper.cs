using System;
using System.Globalization;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Presentation
{
    internal static class CustomFieldControlHelper
    {
        internal static string ReadValue(CustomFieldType fieldType, Control control)
        {
            if (control == null)
            {
                return string.Empty;
            }

            switch (fieldType)
            {
                case CustomFieldType.Dropdown:
                    if (control is ComboBox combo)
                    {
                        return (combo.SelectedItem != null ? combo.SelectedItem.ToString() : combo.Text ?? string.Empty).Trim();
                    }
                    return string.Empty;

                case CustomFieldType.Date:
                    return control is DateTimePicker picker && picker.Checked
                        ? picker.Value.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : string.Empty;

                case CustomFieldType.Checkbox:
                    return control is CheckBox check && check.Checked ? "true" : string.Empty;

                default:
                    return (control.Text ?? string.Empty).Trim();
            }
        }

        internal static bool TryNormalizeNumber(string rawValue, out string normalized)
        {
            normalized = rawValue ?? string.Empty;
            if (string.IsNullOrEmpty(normalized))
            {
                return true;
            }

            if (!double.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var num)
                && !double.TryParse(normalized, NumberStyles.Any, CultureInfo.CurrentCulture, out num))
            {
                return false;
            }

            normalized = num.ToString("G", CultureInfo.InvariantCulture);
            return true;
        }
    }
}
