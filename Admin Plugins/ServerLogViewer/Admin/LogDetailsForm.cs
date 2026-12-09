using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace ServerLogViewer.Admin
{
    // Every field of one log entry, including the ones without a grid column.
    internal sealed class LogDetailsForm : Form
    {
        public LogDetailsForm(LogRow row)
        {
            Text = "Log details";
            Size = new Size(720, 520);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;

            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.None,
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Field", Width = 200 });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = "Value",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                DefaultCellStyle = { WrapMode = DataGridViewTriState.True },
            });

            var text = new StringBuilder();
            foreach (var field in LogFields.DetailOrder(row.Fields.Keys))
            {
                var label = LogFields.Label(field);
                var value = row.Display(field);
                grid.Rows.Add(label == field ? field : $"{label} ({field})", value);
                text.Append(label).Append(": ").AppendLine(value);
            }

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Height = 40,
                Padding = new Padding(6),
            };
            var close = new Button { Text = "Close", Width = 90, DialogResult = DialogResult.OK };
            var copy = new Button { Text = "Copy all", Width = 90 };
            copy.Click += (s, e) => { try { Clipboard.SetText(text.ToString()); } catch { } };
            buttons.Controls.Add(close);
            buttons.Controls.Add(copy);

            Controls.Add(grid);
            Controls.Add(buttons);
            AcceptButton = close;
            CancelButton = close;
        }
    }
}
