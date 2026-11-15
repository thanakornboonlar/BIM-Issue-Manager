using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    internal sealed class DataGridViewDateTimePickerColumn : DataGridViewColumn
    {
        public DataGridViewDateTimePickerColumn()
            : base(new DataGridViewDateTimePickerCell())
        {
        }

        public override DataGridViewCell CellTemplate
        {
            get { return base.CellTemplate; }
            set
            {
                if (value != null && !(value is DataGridViewDateTimePickerCell))
                {
                    throw new InvalidCastException(
                        "The cell template must be a DataGridViewDateTimePickerCell.");
                }

                base.CellTemplate = value;
            }
        }
    }

    internal sealed class DataGridViewDateTimePickerCell : DataGridViewTextBoxCell
    {
        public override Type EditType
        {
            get { return typeof(DataGridViewDateTimePickerEditingControl); }
        }

        public override Type ValueType
        {
            get { return typeof(DateTime); }
            set { base.ValueType = value; }
        }

        public override Type FormattedValueType
        {
            get { return typeof(string); }
        }

        public override object DefaultNewRowValue
        {
            get { return null; }
        }

        public override void InitializeEditingControl(
            int rowIndex,
            object initialFormattedValue,
            DataGridViewCellStyle dataGridViewCellStyle)
        {
            base.InitializeEditingControl(
                rowIndex,
                initialFormattedValue,
                dataGridViewCellStyle);

            var editingControl =
                DataGridView.EditingControl as DataGridViewDateTimePickerEditingControl;
            if (editingControl == null)
            {
                return;
            }

            editingControl.SetValue(Value is DateTime
                ? (DateTime?)((DateTime)Value).Date
                : null);
        }

        public override object ParseFormattedValue(
            object formattedValue,
            DataGridViewCellStyle cellStyle,
            TypeConverter formattedValueTypeConverter,
            TypeConverter valueTypeConverter)
        {
            if (formattedValue == null || formattedValue == DBNull.Value)
            {
                return null;
            }

            if (formattedValue is DateTime)
            {
                return ((DateTime)formattedValue).Date;
            }

            var formattedDate = formattedValue as string;
            if (formattedDate != null)
            {
                if (string.IsNullOrWhiteSpace(formattedDate))
                {
                    return null;
                }

                DateTime parsedDate;
                if (DateTime.TryParse(
                    formattedDate,
                    CultureInfo.CurrentCulture,
                    DateTimeStyles.None,
                    out parsedDate))
                {
                    return parsedDate.Date;
                }

                throw new FormatException(Loc.Text("Enter a valid due date.", "กรุณาระบุวันครบกำหนดที่ถูกต้อง"));
            }

            return base.ParseFormattedValue(
                formattedValue,
                cellStyle,
                formattedValueTypeConverter,
                valueTypeConverter);
        }
    }

    internal sealed class DataGridViewDateTimePickerEditingControl
        : DateTimePicker, IDataGridViewEditingControl
    {
        private DataGridView _dataGridView;
        private bool _initializingValue;
        private bool _valueChanged;
        private int _rowIndex;

        public DataGridViewDateTimePickerEditingControl()
        {
            Format = DateTimePickerFormat.Short;
            ShowCheckBox = true;
            ValueChanged += EditingControl_Changed;
            MouseUp += EditingControl_Changed;
            KeyUp += EditingControl_Changed;
        }

        public object EditingControlFormattedValue
        {
            get
            {
                return GetEditingControlFormattedValue(
                    DataGridViewDataErrorContexts.Formatting);
            }
            set
            {
                if (value == null || value == DBNull.Value)
                {
                    SetValue(null);
                }
                else if (value is DateTime)
                {
                    SetValue(((DateTime)value).Date);
                }
                else
                {
                    var formattedDate = Convert.ToString(
                        value,
                        CultureInfo.CurrentCulture);
                    if (string.IsNullOrWhiteSpace(formattedDate))
                    {
                        SetValue(null);
                        return;
                    }

                    DateTime parsedDate;
                    if (DateTime.TryParse(
                        formattedDate,
                        CultureInfo.CurrentCulture,
                        DateTimeStyles.None,
                        out parsedDate))
                    {
                        SetValue(parsedDate.Date);
                        return;
                    }

                    throw new FormatException(Loc.Text("Enter a valid due date.", "กรุณาระบุวันครบกำหนดที่ถูกต้อง"));
                }
            }
        }

        public int EditingControlRowIndex
        {
            get { return _rowIndex; }
            set { _rowIndex = value; }
        }

        public bool EditingControlValueChanged
        {
            get { return _valueChanged; }
            set { _valueChanged = value; }
        }

        public bool RepositionEditingControlOnValueChange
        {
            get { return false; }
        }

        public DataGridView EditingControlDataGridView
        {
            get { return _dataGridView; }
            set { _dataGridView = value; }
        }

        public Cursor EditingPanelCursor
        {
            get { return Cursors.Default; }
        }

        public object GetEditingControlFormattedValue(
            DataGridViewDataErrorContexts context)
        {
            return Checked
                ? (object)Value.ToString("d", CultureInfo.CurrentCulture)
                : string.Empty;
        }

        public void ApplyCellStyleToEditingControl(DataGridViewCellStyle dataGridViewCellStyle)
        {
            Font = dataGridViewCellStyle.Font;
            CalendarForeColor = dataGridViewCellStyle.ForeColor;
            CalendarMonthBackground = dataGridViewCellStyle.BackColor;
            CalendarTitleBackColor = dataGridViewCellStyle.BackColor;
            CalendarTitleForeColor = dataGridViewCellStyle.ForeColor;
            CalendarTrailingForeColor = dataGridViewCellStyle.ForeColor;
        }

        public bool EditingControlWantsInputKey(
            Keys keyData,
            bool dataGridViewWantsInputKey)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                case Keys.Home:
                case Keys.End:
                case Keys.PageUp:
                case Keys.PageDown:
                    return true;
                default:
                    return !dataGridViewWantsInputKey;
            }
        }

        public void PrepareEditingControlForEdit(bool selectAll)
        {
        }

        public void SetValue(DateTime? date)
        {
            _initializingValue = true;
            try
            {
                Value = date.HasValue ? date.Value.Date : DateTime.Today;
                Checked = date.HasValue;
            }
            finally
            {
                _initializingValue = false;
                _valueChanged = false;
            }
        }

        private void EditingControl_Changed(object sender, EventArgs e)
        {
            if (_initializingValue)
            {
                return;
            }

            _valueChanged = true;
            if (_dataGridView != null)
            {
                _dataGridView.NotifyCurrentCellDirty(true);
            }
        }
    }
}
