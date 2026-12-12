using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AgentNet
{
    // Toggle switch 40 x 20 with on/off, focus ring and disabled state (design: Components).
    internal sealed class ToggleSwitch : Control
    {
        public Theme T;
        private bool _on;
        public event EventHandler CheckedChanged;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(40, 20);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public bool Checked
        {
            get { return _on; }
            set { if (_on != value) { _on = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); } }
        }

        protected override void OnClick(EventArgs e) { if (Enabled) { Checked = !Checked; Focus(); } base.OnClick(e); }
        protected override void OnEnter(EventArgs e) { Invalidate(); base.OnEnter(e); }
        protected override void OnLeave(EventArgs e) { Invalidate(); base.OnLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override bool IsInputKey(Keys key)
        {
            if (key == Keys.Space || key == Keys.Enter) return true;
            return base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && Enabled) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            Theme t = T ?? Theme.Get(true);
            Color track = _on ? t.Accent : t.Surface3;
            Color edge = _on ? t.Accent : t.Border;
            if (!Enabled) { track = Blend(track, t.Surface, 0.5f); }
            var r = new Rectangle(0, 2, 39, 15);
            using (var p = RoundedRect(r, 7.5f))
            using (var br = new SolidBrush(track)) g.FillPath(br, p);
            using (var pen = new Pen(edge)) g.DrawPath(pen, RoundedRectPath(r, 7.5f));
            int knob = 12;
            int kx = _on ? 39 - knob - 4 : 4;
            Color kc = _on ? t.OnAccent : t.Muted;
            if (!Enabled) kc = Blend(kc, t.Surface, 0.5f);
            using (var br = new SolidBrush(kc)) g.FillEllipse(br, kx, 2 + (15 - knob) / 2 + 1, knob, knob);
            if (Focused) using (var pen = new Pen(t.Focus, 2)) g.DrawPath(pen, RoundedRectPath(new Rectangle(-1, 0, 42, 19), 9.5f));
        }

        internal static GraphicsPath RoundedRectPath(Rectangle r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        internal static GraphicsPath RoundedRect(Rectangle r, float radius) { return RoundedRectPath(r, radius); }

        internal static Color Blend(Color a, Color b, float amount)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));
        }
    }

    // Checkbox 16 x 16, 4 px radius, checked / indeterminate, focus ring (design: Components).
    internal sealed class StyledCheck : Control
    {
        public Theme T;
        private bool _checked;
        public event EventHandler CheckedChanged;

        public StyledCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(16, 16);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public bool Checked
        {
            get { return _checked; }
            set { if (_checked != value) { _checked = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); } }
        }

        protected override void OnClick(EventArgs e) { if (Enabled) { Checked = !Checked; Focus(); } base.OnClick(e); }
        protected override void OnEnter(EventArgs e) { Invalidate(); base.OnEnter(e); }
        protected override void OnLeave(EventArgs e) { Invalidate(); base.OnLeave(e); }
        protected override bool IsInputKey(Keys key) { return key == Keys.Space || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && Enabled) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            Theme t = T ?? Theme.Get(true);
            var r = new Rectangle(1, 1, 14, 14);
            Color fill = _checked ? t.Accent : t.Surface2;
            Color edge = _checked ? t.Accent : t.Border;
            if (!Enabled) { fill = ToggleSwitch.Blend(fill, t.Surface, 0.5f); edge = ToggleSwitch.Blend(edge, t.Surface, 0.5f); }
            using (var br = new SolidBrush(fill)) g.FillPath(br, ToggleSwitch.RoundedRectPath(r, 4));
            using (var pen = new Pen(edge)) g.DrawPath(pen, ToggleSwitch.RoundedRectPath(r, 4));
            Color mark = t.OnAccent;
            if (_checked)
            {
                using (var pen = new Pen(mark, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(4, 8.5f), new PointF(6.8f, 11.2f), new PointF(12, 5) });
            }
            if (Focused) using (var pen = new Pen(t.Focus, 2)) g.DrawPath(pen, ToggleSwitch.RoundedRectPath(new Rectangle(-1, -1, 18, 18), 5));
        }
    }

    // Modal dialogs from the design: unblock with evidence, two-step uninstall, error with copy.
    internal static class Dialogs
    {
        public static bool ConfirmUnblock(IWin32Window owner, string app, string evidence, Theme t)
        {
            using (var f = Base("Unblock " + app, t, 520, 300))
            {
                f.Controls.Add(Title("Unblock " + app + "?", 18, t));
                f.Controls.Add(Body("The kill-switch blocked this app because it opened a connection outside the tunnel. If you unblock it, the app can reach the internet directly until the next check.", 50, t, 480));
                var ev = new TextBox
                {
                    Multiline = true, ReadOnly = true, Text = evidence, Font = new Font("Consolas", 9f),
                    BackColor = t.CodeBg, ForeColor = t.Text, BorderStyle = BorderStyle.None
                };
                ev.SetBounds(18, 120, 484, 84);
                f.Controls.Add(ev);
                Button keep = Btn("Keep blocked", 300, 226, 110, t, true);
                Button unblock = Btn("Unblock " + app, 416, 226, 110, t, false);
                keep.DialogResult = DialogResult.Cancel;
                unblock.DialogResult = DialogResult.OK;
                f.Controls.Add(keep); f.Controls.Add(unblock);
                f.AcceptButton = unblock; f.CancelButton = keep;
                return f.ShowDialog(owner) == DialogResult.OK;
            }
        }

        // Two-choice dialog with a longer message. Returns true when the primary button is pressed.
        public static bool Ask(IWin32Window owner, string title, string message, string yes, string no, Theme t)
        {
            using (var f = Base(title, t, 520, 260))
            {
                f.Controls.Add(Title(title, 18, t));
                var body = new Label { Text = message, Location = new Point(18, 50), Size = new Size(484, 110), ForeColor = t.Muted };
                f.Controls.Add(body);
                Button cancel = Btn(no, 228, 196, 96, t, false);
                Button ok = Btn(yes, 332, 196, 170, t, true);
                cancel.DialogResult = DialogResult.Cancel;
                ok.DialogResult = DialogResult.OK;
                f.Controls.Add(cancel); f.Controls.Add(ok);
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK;
            }
        }

        // Three-choice dialog. Returns 0 for the primary button, 1 for the secondary button, 2 for cancel (also when closed).
        public static int Choose(IWin32Window owner, string title, string message, string primary, string secondary, string cancel, Theme t)
        {
            using (var f = Base(title, t, 520, 260))
            {
                f.Controls.Add(Title(title, 18, t));
                f.Controls.Add(new Label { Text = message, Location = new Point(18, 50), Size = new Size(484, 110), ForeColor = t.Muted });
                Button cancelBtn = Btn(cancel, 18, 196, 96, t, false);
                Button second = Btn(secondary, 180, 196, 160, t, false);
                Button first = Btn(primary, 346, 196, 150, t, true);
                cancelBtn.DialogResult = DialogResult.Cancel;
                second.DialogResult = DialogResult.Yes;
                first.DialogResult = DialogResult.OK;
                f.Controls.Add(cancelBtn); f.Controls.Add(second); f.Controls.Add(first);
                f.AcceptButton = first; f.CancelButton = cancelBtn;
                DialogResult r = f.ShowDialog(owner);
                if (r == DialogResult.OK) return 0;
                if (r == DialogResult.Yes) return 1;
                return 2;
            }
        }

        public static bool ConfirmUninstall(IWin32Window owner, Theme t)
        {
            using (var f = Base("Uninstall AgentNet", t, 520, 260))
            {
                f.Controls.Add(Title("Uninstall AgentNet?", 18, t));
                f.Controls.Add(Body("This restores your network settings (IPv6, DNS, Shecan and firewall rules), removes the guard task and shortcuts, and deletes AgentNet's settings and logs. Protected apps will use the network without a guard.", 50, t, 480));
                Button cancel = Btn("Cancel", 300, 186, 96, t, false);
                Button next = Btn("Continue…", 404, 186, 96, t, false);
                cancel.DialogResult = DialogResult.Cancel;
                next.DialogResult = DialogResult.OK;
                f.Controls.Add(cancel); f.Controls.Add(next);
                f.CancelButton = cancel;
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
            }
            using (var f = Base("Confirm uninstall", t, 520, 250))
            {
                f.Controls.Add(Title("Type UNINSTALL to confirm", 18, t));
                f.Controls.Add(Body("This cannot be undone. Your settings and logs are deleted. Setup can install AgentNet again later.", 50, t, 480));
                var box = new TextBox { Text = "", BackColor = t.Surface2, ForeColor = t.Text, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 10f) };
                box.SetBounds(18, 110, 260, 26);
                f.Controls.Add(box);
                Button back = Btn("Back", 300, 176, 96, t, false);
                Button go = Btn("Uninstall", 404, 176, 96, t, false);
                back.DialogResult = DialogResult.Cancel;
                go.DialogResult = DialogResult.OK;
                f.Controls.Add(back); f.Controls.Add(go);
                f.CancelButton = back;
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                return box.Text.Trim() == "UNINSTALL";
            }
        }

        public static void ShowError(IWin32Window owner, string title, string message, string details, Theme t)
        {
            using (var f = Base(title, t, 520, 280))
            {
                f.Controls.Add(Title(title, 18, t));
                f.Controls.Add(Body(message, 50, t, 480));
                var box = new TextBox { Multiline = true, ReadOnly = true, Text = details, Font = new Font("Consolas", 9f), BackColor = t.CodeBg, ForeColor = t.Text, BorderStyle = BorderStyle.None };
                box.SetBounds(18, 110, 484, 60);
                f.Controls.Add(box);
                Button copy = Btn("Copy details", 300, 226, 110, t, false);
                Button close = Btn("Close", 416, 226, 96, t, true);
                copy.Click += (s, e) => Clipboard.SetText(details);
                close.DialogResult = DialogResult.OK;
                f.Controls.Add(copy); f.Controls.Add(close);
                f.AcceptButton = close;
                f.ShowDialog(owner);
            }
        }

        private static Form Base(string title, Theme t, int w, int h)
        {
            var f = new Form
            {
                Text = title, ClientSize = new Size(w, h), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, BackColor = t.Surface, ForeColor = t.Text,
                Font = new Font("Segoe UI", 9.5f)
            };
            return f;
        }

        private static Label Title(string text, int top, Theme t)
        {
            return new Label { Text = text, Location = new Point(18, top), AutoSize = true, ForeColor = t.Text, Font = new Font("Segoe UI Semibold", 12f) };
        }

        private static Label Body(string text, int top, Theme t, int width)
        {
            return new Label { Text = text, Location = new Point(18, top), Size = new Size(width, 56), ForeColor = t.Muted };
        }

        private static Button Btn(string text, int left, int top, int width, Theme t, bool primary)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat };
            b.SetBounds(left, top, width, 30);
            b.FlatAppearance.BorderSize = 1;
            if (primary) { b.BackColor = t.Accent; b.ForeColor = t.OnAccent; b.FlatAppearance.BorderColor = t.Accent; }
            else { b.BackColor = t.Surface3; b.ForeColor = t.Text; b.FlatAppearance.BorderColor = t.Border; }
            return b;
        }
    }
}


