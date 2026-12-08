using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VbaArgTip
{
    public class Seg { public string Text; public bool Bold; }
    public class Line : List<Seg>
    {
        public void Add(string t, bool bold) { Add(new Seg { Text = t, Bold = bold }); }
    }

    /// پنجرهٔ شناور بدون فوکوس (فوکوس از سلول/فرمول‌بار گرفته نمی‌شود)
    public class TipForm : Form
    {
        const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;
        readonly Font _reg = new Font("Segoe UI", 9f);
        readonly Font _bold = new Font("Segoe UI", 9f, FontStyle.Bold);
        List<Line> _lines = new List<Line>();
        const int Pad = 6;
        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.Left;

        public TipForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.FromArgb(255, 255, 225);
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        static int Measure(Line l, Font reg, Font bold)
        {
            int w = 0;
            foreach (var s in l)
                w += TextRenderer.MeasureText(s.Text, s.Bold ? bold : reg,
                        new Size(int.MaxValue, int.MaxValue), F).Width;
            return w;
        }

        public void ShowTip(List<Line> lines, Point pt)
        {
            _lines = lines;
            int w = 0;
            foreach (var l in lines) w = Math.Max(w, Measure(l, _reg, _bold));
            int lh = _reg.Height + 2;
            Size = new Size(Math.Min(w, 700) + Pad * 2, lines.Count * lh + Pad * 2);

            var wa = Screen.FromPoint(pt).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(pt.X, wa.Right - Width));
            int y = pt.Y;
            if (y + Height > wa.Bottom) y = Math.Max(wa.Top, pt.Y - Height - 60);
            Location = new Point(x, y);
            Invalidate();
            if (!Visible) Show();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.DrawRectangle(Pens.Gray, 0, 0, Width - 1, Height - 1);
            int lh = _reg.Height + 2, y = Pad;
            foreach (var l in _lines)
            {
                int x = Pad;
                foreach (var s in l)
                {
                    var f = s.Bold ? _bold : _reg;
                    TextRenderer.DrawText(e.Graphics, s.Text, f, new Point(x, y), Color.Black, F);
                    x += TextRenderer.MeasureText(s.Text, f, new Size(int.MaxValue, int.MaxValue), F).Width;
                }
                y += lh;
            }
        }
    }
}
