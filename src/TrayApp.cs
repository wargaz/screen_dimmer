using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenDimmer
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, @"Local\ScreenDimmer.SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("ScreenDimmer is already running. Its icon is in the tray, next to the clock.\n\n" +
                        "To update, right click that icon and choose Exit, then start the new version.", "ScreenDimmer");
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }
    }

    class TrayApp : ApplicationContext
    {
        const int BrightnessStep = 5;

        readonly NotifyIcon tray;
        readonly Popup popup;
        readonly HotkeyWindow hotkeys;
        readonly Remote remote;
        readonly System.Windows.Forms.Timer reapplyTimer;
        Icon icon;
        bool restoreBacklight;
        bool away; // another user is at the screen
        PowerLineStatus powerLine = SystemInformation.PowerStatus.PowerLineStatus;

        public TrayApp()
        {
            bool firstRun = Settings.Load();
            // First of all, so the screen is not bright any longer than needed at sign-in.
            bool filterOk = ColorFilter.Apply(Settings.Brightness / 100.0, Settings.Red / 100.0);
            if (firstRun) Settings.Save();
            Backlight.Refresh();

            popup = new Popup();
            popup.ValuesChanged += (o, e) => UpdateTooltip();

            var resetItem = new ToolStripMenuItem("Reset", null, (o, e) => popup.ResetValues());
            var autoItem = new ToolStripMenuItem("Start with Windows");
            autoItem.Click += (o, e) => Autostart.Set(!Autostart.IsEnabled());
            var menu = new ContextMenuStrip();
            menu.Opening += (o, e) => autoItem.Checked = Autostart.IsEnabled();
            menu.Items.Add(resetItem);
            menu.Items.Add(autoItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Version " + Application.ProductVersion).Enabled = false;
            menu.Items.Add("Exit", null, (o, e) => ExitThread());

            tray = new NotifyIcon { ContextMenuStrip = menu };
            tray.MouseUp += (o, e) => { if (e.Button == MouseButtons.Left) popup.Toggle(); };
            UpdateIcon();
            UpdateTooltip();
            tray.Visible = true;

            if (!filterOk)
                tray.ShowBalloonTip(5000, "ScreenDimmer",
                    "Could not turn on the color filter. Is Windows Magnifier running?", ToolTipIcon.Warning);

            hotkeys = new HotkeyWindow();
            hotkeys.Pressed += () => popup.ResetValues();
            hotkeys.Darker += () => popup.Step(-BrightnessStep);
            hotkeys.Brighter += () => popup.Step(BrightnessStep);
            if (hotkeys.ResetRegistered) resetItem.ShortcutKeyDisplayString = "Ctrl+Alt+End";
            // Closing the lid often only turns the display off (modern standby) without a real
            // sleep, so PowerModeChanged never fires. The display coming back on is when the color
            // filter can get lost.
            hotkeys.DisplayOn += Reapply;
            remote = new Remote(popup);

            // Windows can drop the filter after sleep, display changes or unlock, so apply it again.
            // The graphics driver may still be waking up the first time, so repeat after 1.5 and 5 s.
            reapplyTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            reapplyTimer.Tick += (o, e) =>
            {
                ColorFilter.Reapply();
                // A laptop lid may have been opened, or Windows was not ready to answer at sign-in.
                bool appeared = !Backlight.Supported;
                Backlight.Refresh();
                // Above 0 means it was raised with the Fn keys, so leave it.
                appeared = appeared && Backlight.Supported && Backlight.LostAt <= 0;
                if ((restoreBacklight || appeared) && !away) Brightness.RestoreBacklight();
                if (reapplyTimer.Interval == 1500) { reapplyTimer.Interval = 3500; return; }
                reapplyTimer.Stop();
                restoreBacklight = false;
            };

            SystemEvents.DisplaySettingsChanged += OnSystemChanged;
            SystemEvents.PowerModeChanged += OnPowerChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;

            Brightness.RestoreBacklight();
            restoreBacklight = true;
            reapplyTimer.Start();

            // First run: turn autostart on. Otherwise: update the path in case the exe was moved.
            // Last, since it starts another program and waits for it.
            Autostart.SyncOnStartup(firstRun);
        }

        void Reapply()
        {
            ColorFilter.Reapply();
            reapplyTimer.Stop();
            reapplyTimer.Interval = 1500;
            reapplyTimer.Start();
        }

        void OnSystemChanged(object sender, EventArgs e) { Reapply(); }

        void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) Reapply();
            PowerLineStatus now = SystemInformation.PowerStatus.PowerLineStatus;
            if (now == powerLine) return;
            powerLine = now;
            restoreBacklight = true;
            Reapply();
        }

        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.ConsoleDisconnect) away = true;
            if (e.Reason == SessionSwitchReason.ConsoleConnect) { away = false; restoreBacklight = true; }
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect) Reapply();
        }

        void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General) UpdateIcon();
        }

        void UpdateTooltip()
        {
            tray.Text = "ScreenDimmer\nBrightness " + Brightness.Text + "  ·  Red tint " + Settings.Red + "%";
        }

        void UpdateIcon()
        {
            var old = icon;
            icon = MakeIcon(Theme.SystemIsDark());
            tray.Icon = icon;
            if (old != null) old.Dispose();
        }

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr hIcon);

        // A half-filled circle, the usual symbol for contrast/brightness.
        static Icon MakeIcon(bool darkTaskbar)
        {
            int size = SystemInformation.SmallIconSize.Width;
            using (var bmp = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Color c = darkTaskbar ? Color.White : Color.Black;
                    float stroke = Math.Max(1f, size / 14f);
                    float m = size * 0.1f + stroke / 2f;
                    float d = size - 2 * m;
                    using (var b = new SolidBrush(c)) g.FillPie(b, m, m, d, d, 90, 180);
                    using (var p = new Pen(c, stroke)) g.DrawEllipse(p, m, m, d, d);
                }
                IntPtr h = bmp.GetHicon();
                var result = (Icon)Icon.FromHandle(h).Clone();
                DestroyIcon(h);
                return result;
            }
        }

        protected override void ExitThreadCore()
        {
            SystemEvents.DisplaySettingsChanged -= OnSystemChanged;
            SystemEvents.PowerModeChanged -= OnPowerChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            reapplyTimer.Dispose();
            hotkeys.Dispose();
            remote.Dispose();
            tray.Visible = false;
            tray.Dispose();
            popup.FinishFade();
            Settings.Save();
            ColorFilter.Shutdown();
            popup.Dispose();
            base.ExitThreadCore();
        }
    }

    // Global hotkeys: Ctrl+Alt+End resets the screen if it has been dimmed too much, and
    // Ctrl+Alt+PageDown/PageUp make it darker or brighter.
    class HotkeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);

        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSetting, int flags);

        [DllImport("user32.dll")]
        static extern bool UnregisterPowerSettingNotification(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        struct POWERBROADCAST_SETTING
        {
            public Guid PowerSetting;
            public uint DataLength;
            public uint Data;
        }

        // GUID_CONSOLE_DISPLAY_STATE: Data is 0 for off, 1 for on and 2 for dimmed.
        static Guid DisplayState = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
        // GUID_VIDEO_CURRENT_MONITOR_BRIGHTNESS: Data is the Windows brightness in percent.
        static Guid MonitorBrightness = new Guid("8ffee2c6-2d01-46be-adb9-398addc5b4ff");
        const int WM_POWERBROADCAST = 0x0218, PBT_POWERSETTINGCHANGE = 0x8013;
        IntPtr powerNotify, brightnessNotify;
        bool displayWasOff;

        const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
        const int Id = 1, DarkerId = 2, BrighterId = 3;

        /// <summary>false if another program already uses Ctrl+Alt+End.</summary>
        public readonly bool ResetRegistered;

        public event Action Pressed;
        public event Action Darker;
        public event Action Brighter;
        public event Action DisplayOn;

        public HotkeyWindow()
        {
            CreateHandle(new CreateParams());
            ResetRegistered = RegisterHotKey(Handle, Id, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.End);
            // Each key is registered on its own, so one that is taken does not affect the others.
            // These two repeat while they are held down.
            RegisterHotKey(Handle, DarkerId, MOD_CONTROL | MOD_ALT, (uint)Keys.PageDown);
            RegisterHotKey(Handle, BrighterId, MOD_CONTROL | MOD_ALT, (uint)Keys.PageUp);
            powerNotify = RegisterPowerSettingNotification(Handle, ref DisplayState, 0);
            brightnessNotify = RegisterPowerSettingNotification(Handle, ref MonitorBrightness, 0);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == Id && Pressed != null) Pressed();
                if (id == DarkerId && Darker != null) Darker();
                if (id == BrighterId && Brighter != null) Brighter();
            }
            if (m.Msg == WM_POWERBROADCAST && m.WParam.ToInt32() == PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero)
            {
                var setting = (POWERBROADCAST_SETTING)Marshal.PtrToStructure(m.LParam, typeof(POWERBROADCAST_SETTING));
                if (setting.PowerSetting == MonitorBrightness) Backlight.OnReported((int)setting.Data);
                if (setting.PowerSetting == DisplayState)
                {
                    if (setting.Data == 0) displayWasOff = true;
                    else if (setting.Data == 1 && displayWasOff)
                    {
                        displayWasOff = false;
                        if (DisplayOn != null) DisplayOn();
                    }
                }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            UnregisterHotKey(Handle, Id);
            UnregisterHotKey(Handle, DarkerId);
            UnregisterHotKey(Handle, BrighterId);
            if (powerNotify != IntPtr.Zero) UnregisterPowerSettingNotification(powerNotify);
            if (brightnessNotify != IntPtr.Zero) UnregisterPowerSettingNotification(brightnessNotify);
            DestroyHandle();
        }
    }
}
