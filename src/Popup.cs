using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenDimmer
{
    // The small panel that pops up in the bottom right corner when the tray icon is clicked.
    class Popup : Form
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        const int DWMWCP_ROUND = 2;

        // A reset brightens over this time, so that it does not blind. It skips the first bit, so that
        // something happens right away when the screen is too dark to read.
        const int FadeMs = 600, FadeHeadStartMs = 60;

        readonly Slider bright, red;
        readonly ToggleSwitch autostart;
        readonly FlatButton reset;
        readonly float s;
        Theme theme;
        Rectangle captionBright, captionRed, footer;
        DateTime lastHidden = DateTime.MinValue;
        DateTime lastStep = DateTime.MinValue;

        readonly Timer fade = new Timer { Interval = 15 };
        readonly Stopwatch fadeClock = new Stopwatch();
        double filterFrom, redFrom;
        int backlightFrom, backlightTo;

        public event EventHandler ValuesChanged;

        public Popup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Text = "ScreenDimmer";
            Font = new Font("Segoe UI", 9f);

            using (var g = CreateGraphics()) s = g.DpiX / 96f;

            bright = new Slider { UiScale = s, AccessibleName = "Brightness" };
            SyncBrightness();
            red = new Slider { UiScale = s, AccessibleName = "Red tint" };
            red.Value = Settings.Red;
            bright.ValueChanged += (o, e) => { Brightness.Set(bright.Value); OnSliderChanged(o, e); };
            red.ValueChanged += OnSliderChanged;
            Backlight.Changed += OnBacklightChanged;
            fade.Tick += (o, e) => StepFade();

            autostart = new ToggleSwitch { UiScale = s, Text = "Start with Windows" };
            autostart.CheckedChanged += (o, e) =>
            {
                Autostart.Set(autostart.Checked);
                autostart.SetSilently(Autostart.IsEnabled());
            };

            reset = new FlatButton { UiScale = s, Text = "Reset" };
            reset.Click += (o, e) => ResetValues();

            Controls.AddRange(new Control[] { bright, red, autostart, reset });
            LayoutControls();
            ApplyTheme();
        }

        int S(float v) { return (int)Math.Round(v * s); }

        void LayoutControls()
        {
            int w = S(340), pad = S(20), inset = S(11);
            int y = S(16);

            captionBright = new Rectangle(pad, y, w - 2 * pad, S(20));
            y += S(22);
            bright.Bounds = new Rectangle(pad - inset, y, w - 2 * pad + 2 * inset, S(32));
            y += S(32) + S(12);

            captionRed = new Rectangle(pad, y, w - 2 * pad, S(20));
            y += S(22);
            red.Bounds = new Rectangle(pad - inset, y, w - 2 * pad + 2 * inset, S(32));
            y += S(32) + S(16);

            int footerH = S(56);
            footer = new Rectangle(0, y, w, footerH);
            autostart.Bounds = new Rectangle(pad - S(4), y + (footerH - S(28)) / 2, S(204), S(28));
            reset.Bounds = new Rectangle(w - S(12) - S(90), y + (footerH - S(32)) / 2, S(90), S(32));

            ClientSize = new Size(w, y + footerH);
        }

        void ApplyTheme()
        {
            theme = Theme.Current();
            BackColor = theme.Back;
            foreach (Control c in Controls)
            {
                var tc = c as ThemedControl;
                if (tc == null) continue;
                tc.Theme = theme;
                tc.BackColor = footer.Contains(c.Bounds) ? theme.Footer : theme.Back;
                tc.Invalidate();
            }
            Invalidate();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                cp.ExStyle |= 0x80;       // WS_EX_TOOLWINDOW, hidden from Alt+Tab
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int pref = DWMWCP_ROUND;
            try { DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int)); }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(theme.Back);
            using (var b = new SolidBrush(theme.Footer)) g.FillRectangle(b, footer);

            var left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;

            TextRenderer.DrawText(g, "Brightness", Font, captionBright, theme.Text, left);
            TextRenderer.DrawText(g, Brightness.Text, Font, captionBright, theme.SubText, right);
            TextRenderer.DrawText(g, "Red tint", Font, captionRed, theme.Text, left);
            TextRenderer.DrawText(g, red.Value + "%", Font, captionRed, theme.SubText, right);
        }

        void OnSliderChanged(object sender, EventArgs e)
        {
            fade.Stop(); // the user wins over a reset that is still fading
            Settings.Red = red.Value;
            // Save right away, so nothing is lost if the app is killed while the panel is open.
            Settings.Save();
            ColorFilter.Apply(Settings.Brightness / 100.0, red.Value / 100.0);
            Invalidate(captionBright);
            Invalidate(captionRed);
            if (ValuesChanged != null) ValuesChanged(this, EventArgs.Empty);
        }

        // Moves the slider to the actual brightness without changing anything.
        void SyncBrightness()
        {
            bright.Mark = Backlight.Supported ? 0 : (int?)null;
            bright.SetSilently(Brightness.Minimum, Brightness.Value);
            Invalidate(captionBright);
        }

        // The Fn keys or Windows itself changed the brightness.
        void OnBacklightChanged()
        {
            if (!bright.Dragging) SyncBrightness();
            if (ValuesChanged != null) ValuesChanged(this, EventArgs.Empty);
        }

        // The way out of a screen that is too dark to read, so it does not trust any state: the filter
        // goes first, and the brightness is sent to Windows even if it seems to be right already. The
        // new values are saved at once, only the picture takes a moment to get there.
        public void ResetValues()
        {
            if (fade.Enabled) return;
            filterFrom = Settings.Brightness / 100.0;
            redFrom = Settings.Red / 100.0;
            fadeClock.Restart();
            FadeFilter(FadeProgress());

            Settings.Brightness = 100;
            Settings.Red = 0;
            Settings.BacklightAtZero = false;
            Settings.Save();
            red.SetSilently(0, 0);
            Invalidate(captionRed);

            Backlight.Refresh();
            backlightFrom = Backlight.Current;
            backlightTo = Brightness.ResetValue;
            fade.Start();
            StepFade();
        }

        // Goes by the clock, so a slow computer takes fewer steps instead of more time.
        double FadeProgress()
        {
            return Math.Min(1.0, (FadeHeadStartMs + fadeClock.ElapsedMilliseconds) / (double)FadeMs);
        }

        void FadeFilter(double t)
        {
            ColorFilter.Apply(filterFrom + (1.0 - filterFrom) * t, redFrom * (1.0 - t));
        }

        void StepFade()
        {
            double t = FadeProgress();
            FadeFilter(t);
            if (backlightFrom >= 0) // there was a screen to control when the fade began
                Backlight.Set(backlightFrom + (int)Math.Round((backlightTo - backlightFrom) * t));
            SyncBrightness();
            if (ValuesChanged != null) ValuesChanged(this, EventArgs.Empty);
            if (t >= 1.0) fade.Stop();
        }

        /// <summary>Called when the app exits, which can be in the middle of a fade.</summary>
        public void FinishFade()
        {
            if (!fade.Enabled) return;
            fade.Stop();
            if (backlightFrom >= 0) Backlight.Set(backlightTo);
        }

        public void Toggle()
        {
            if (Visible) { Hide(); return; }
            // Clicking the icon while the panel is open first closes it (Deactivate),
            // which would otherwise reopen it right away.
            if ((DateTime.Now - lastHidden).TotalMilliseconds < 300) return;
            ShowAtTray();
        }

        /// <summary>Moves the brightness slider by delta percent, also while the panel is closed.</summary>
        public void Step(int delta)
        {
            if (bright.Dragging) return;
            // Asking Windows is too slow to do for every repeat while a key is held down. The
            // presses would queue up and the brightness would keep moving after the key is released.
            if (Math.Abs((DateTime.UtcNow - lastStep).TotalMilliseconds) > 500) Backlight.Refresh();
            SyncBrightness();

            int from = bright.Value, to = from + delta;
            // Stop at 0, where the scale changes between the Windows brightness and the filter.
            if ((from > 0 && to < 0) || (from < 0 && to > 0)) to = 0;
            bright.Value = to;
            lastStep = DateTime.UtcNow;
        }

        /// <summary>Moves the red slider by delta percent, also while the panel is closed.</summary>
        public void StepRed(int delta)
        {
            if (red.Dragging) return;
            red.Value += delta;
        }

        void ShowAtTray()
        {
            ApplyTheme();
            autostart.SetSilently(Autostart.IsEnabled());
            Backlight.Refresh();
            SyncBrightness();
            Screen screen = Screen.FromPoint(Cursor.Position);
            Rectangle wa = screen.WorkingArea;
            // An auto-hidden taskbar takes no room, so leave space for it or the panel covers the icon.
            if (wa.Bottom >= screen.Bounds.Bottom - S(4)) wa.Height -= S(48);
            Location = new Point(wa.Right - Width - S(12), wa.Bottom - Height - S(12));
            Show();
            Activate();
            SetForegroundWindow(Handle);
            bright.Focus();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            lastHidden = DateTime.Now;
            Hide();
            Settings.Save();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Hide();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Alt+F4 only hides the panel, it never really closes it.
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }
    }
}
