using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace JsonXmlDiff
{
    public struct DiffLine
    {
        public DiffLine(string text, Color back) { Text = text; Back = back; }
        public string Text { get; }
        public Color Back { get; }   // Color.Empty = no highlight
    }

    /// <summary>Monospace RichTextBox that renders highlighted lines and mirrors its scroll position to a peer.</summary>
    public sealed class DiffBox : RichTextBox
    {
        const int WM_SETREDRAW = 0x0B, WM_KEYDOWN = 0x100, WM_HSCROLL = 0x114, WM_VSCROLL = 0x115,
                  WM_MOUSEWHEEL = 0x20A, EM_GETSCROLLPOS = 0x4DD, EM_SETSCROLLPOS = 0x4DE;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr w, ref POINT p);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);

        static bool _syncing;

        public DiffBox()
        {
            Dock = DockStyle.Fill;
            Font = new Font("Consolas", 10);
            WordWrap = false;
            BackColor = Color.White;   // explicit, so ReadOnly doesn't grey it
            DetectUrls = false;
            HideSelection = false;
            ScrollBars = RichTextBoxScrollBars.Both;
        }

        public DiffBox Peer { get; set; }

        public void SetPlain(string text)
        {
            Reset();
            AppendText(text ?? "");
            Select(0, 0);
            ScrollToCaret();
        }

        /// <summary>Lines are padded to equal width so highlights render as solid blocks.</summary>
        public void SetLines(IReadOnlyList<DiffLine> lines)
        {
            int width = lines.Count == 0 ? 0 : lines.Max(l => l.Text.Length);
            Redraw(false);
            try
            {
                Reset();
                foreach (var line in lines)
                {
                    Select(TextLength, 0);
                    SelectionBackColor = line.Back.IsEmpty ? BackColor : line.Back;
                    AppendText(line.Text.PadRight(width) + "\n");
                }
                Select(0, 0);
            }
            finally { Redraw(true); }
        }

        void Reset()
        {
            Clear();
            SelectionBackColor = BackColor;   // don't inherit the last highlight
        }

        void Redraw(bool on)
        {
            SendMessage(Handle, WM_SETREDRAW, (IntPtr)(on ? 1 : 0), IntPtr.Zero);
            if (on) Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (Peer == null || _syncing) return;
            if (m.Msg != WM_VSCROLL && m.Msg != WM_HSCROLL && m.Msg != WM_MOUSEWHEEL && m.Msg != WM_KEYDOWN) return;

            _syncing = true;
            try
            {
                var pos = new POINT();
                SendMessage(Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref pos);
                SendMessage(Peer.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref pos);
            }
            finally { _syncing = false; }
        }
    }
}
