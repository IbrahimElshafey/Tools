using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace JsonXmlDiff
{
    public sealed class MainForm : Form
    {
        const string LeftName = "Production", RightName = "Dev";

        static readonly Color GapBg = Color.FromArgb(235, 235, 235);

        static readonly Dictionary<DiffKind, (string Marker, Color Tint)> Style =
            new Dictionary<DiffKind, (string, Color)>
            {
                [DiffKind.Same] = ("  ", Color.Empty),
                [DiffKind.Added] = ("+ ", Color.FromArgb(214, 245, 214)),
                [DiffKind.Removed] = ("- ", Color.FromArgb(255, 215, 215)),
                [DiffKind.Changed] = ("~ ", Color.FromArgb(255, 241, 190)),
            };

        readonly DiffBox _left = new DiffBox(), _right = new DiffBox();
        readonly Button _compare = new Button { Text = "Compare", AutoSize = true };
        readonly Button _edit = new Button { Text = "Edit inputs", AutoSize = true, Enabled = false };
        readonly CheckBox _onlyDiffs = new CheckBox { Text = "Only differences", AutoSize = true, Margin = new Padding(14, 6, 3, 3) };
        readonly CheckBox _keysOnly = new CheckBox { Text = "Keys/tags only (ignore values)", AutoSize = true, Margin = new Padding(14, 6, 3, 3) };
        readonly Label _summary = new Label { Dock = DockStyle.Bottom, Height = 46, Font = new Font("Consolas", 10), Padding = new Padding(6, 4, 0, 0) };

        string _leftSrc, _rightSrc;   // inputs captured when entering diff mode
        bool _diffMode;

        public MainForm()
        {
            Text = "JSON / XML Diff  (drop one file per side, or two files at once)";
            Size = new Size(1300, 800);
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            _left.Peer = _right;
            _right.Peer = _left;

            BuildLayout();

            _compare.Click += (s, e) => Compare();
            _edit.Click += (s, e) => Edit();
            EventHandler recompare = (s, e) => { if (_diffMode) Compare(); };
            _onlyDiffs.CheckedChanged += recompare;
            _keysOnly.CheckedChanged += recompare;

            DragEnter += (s, e) =>
                e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (s, e) => OnFileDrop(e);
        }

        void BuildLayout()
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            grid.Controls.Add(Title(LeftName), 0, 0);
            grid.Controls.Add(Title(RightName), 1, 0);
            grid.Controls.Add(_left, 0, 1);
            grid.Controls.Add(_right, 1, 1);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6), WrapContents = false };
            bar.Controls.AddRange(new Control[] { _compare, _edit, _onlyDiffs, _keysOnly });

            // WinForms docks the last-added control first, so the Fill control goes in first.
            Controls.Add(grid);
            Controls.Add(_summary);
            Controls.Add(bar);
        }

        void Compare()
        {
            if (!_diffMode) { _leftSrc = _left.Text; _rightSrc = _right.Text; }

            DiffResult result;
            try { result = Differ.Compare(_leftSrc, _rightSrc, _keysOnly.Checked); }
            catch (FormatException ex)
            {
                MessageBox.Show(this, ex.Message, "Cannot compare", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var rows = result.Rows.Where(r => !_onlyDiffs.Checked || r.Kind != DiffKind.Same).ToList();
            _left.SetLines(rows.Select(r => Cell(r, r.Left, result.KeysOnly)).ToList());
            _right.SetLines(rows.Select(r => Cell(r, r.Right, result.KeysOnly)).ToList());
            _summary.Text = result.Summary(LeftName, RightName);
            SetDiffMode(true);
        }

        void Edit()
        {
            if (!_diffMode) return;
            SetDiffMode(false);
            _left.SetPlain(_leftSrc);
            _right.SetPlain(_rightSrc);
            _summary.Text = "";
        }

        void SetDiffMode(bool on)
        {
            _diffMode = on;
            _left.ReadOnly = _right.ReadOnly = on;
            _edit.Enabled = on;
        }

        // Added/Removed rows have a value on one side only; the other side renders as a gap.
        static DiffLine Cell(DiffRow row, string value, bool keysOnly)
        {
            if (value == null) return new DiffLine("", GapBg);
            var style = Style[row.Kind];
            string shown = keysOnly ? "" : " = " + value.Replace("\r", "").Replace("\n", "\\n");
            return new DiffLine(style.Marker + row.Path + shown, style.Tint);
        }

        void OnFileDrop(DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;

            Edit();
            if (files.Length > 1)
            {
                _left.SetPlain(File.ReadAllText(files[0]));
                _right.SetPlain(File.ReadAllText(files[1]));
                return;
            }
            bool toLeft = PointToClient(new Point(e.X, e.Y)).X < ClientSize.Width / 2;
            (toLeft ? _left : _right).SetPlain(File.ReadAllText(files[0]));
        }

        static Label Title(string text)
        {
            return new Label
            {
                Text = text, Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(4),
                Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold)
            };
        }
    }
}
