using System;
using System.Management;
using System.Threading;

namespace ScreenDimmer
{
    // The brightness setting in Windows itself, i.e. the backlight of a built-in screen. It is the
    // same value that the Fn keys and the slider in quick settings change.
    static class Backlight
    {
        const int EchoMs = 700;

        static readonly object gate = new object();
        static Thread worker;
        static int pending = -1;
        static bool busy;
        static int lastSet = Environment.TickCount - EchoMs;
        static System.Windows.Forms.Timer recheck;

        /// <summary>0..100, or -1 if no screen lets Windows control its brightness.</summary>
        public static int Current = -1;
        public static bool Supported { get { return Current >= 0; } }

        /// <summary>The brightness when the screen was last lost, or -1 if there has been none.</summary>
        public static int LostAt = -1;

        /// <summary>Raised on the UI thread when something other than this app changed the brightness, or when
        /// a screen that Windows can control appeared or disappeared.</summary>
        public static event Action Changed;

        /// <summary>Asks Windows for the current value.</summary>
        public static void Refresh()
        {
            if (RecentlySet()) return;
            int value;
            if (!TryRead(out value) || value == Current) return;
            if (value < 0) LostAt = Current;
            Current = value;
            if (Changed != null) Changed();
        }

        // Returns false if the question itself failed, so that one failed call does not look like the
        // screen has disappeared. The value is -1 when there is no screen to control.
        static bool TryRead(out int value)
        {
            value = -1;
            try
            {
                using (var search = new ManagementObjectSearcher(@"root\wmi",
                    "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE"))
                using (var found = search.Get())
                    foreach (ManagementObject o in found)
                        using (o)
                        {
                            value = Convert.ToInt32(o["CurrentBrightness"]);
                            return true;
                        }
                return true;
            }
            catch (ManagementException e) { return e.ErrorCode == ManagementStatus.NotSupported; }
            catch { return false; }
        }

        /// <summary>
        /// Sets the brightness in the background. The call to Windows is too slow to make for every
        /// step while a slider is dragged, so only the latest value is sent.
        /// </summary>
        public static void Set(int percent)
        {
            lock (gate)
            {
                pending = Math.Max(0, Math.Min(100, percent));
                Current = pending;
                if (worker == null)
                {
                    worker = new Thread(Work) { IsBackground = true, Name = "Backlight" };
                    worker.Start();
                }
                Monitor.Pulse(gate);
            }
        }

        static void Work()
        {
            while (true)
            {
                int value;
                lock (gate)
                {
                    while (pending < 0) Monitor.Wait(gate);
                    value = pending;
                    pending = -1;
                    busy = true;
                }
                Write(value);
                lock (gate)
                {
                    busy = false;
                    lastSet = Environment.TickCount;
                }
            }
        }

        static void Write(int percent)
        {
            try
            {
                using (var search = new ManagementObjectSearcher(@"root\wmi",
                    "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE"))
                using (var found = search.Get())
                    foreach (ManagementObject o in found)
                        using (o) o.InvokeMethod("WmiSetBrightness", new object[] { 0u, (byte)percent });
            }
            catch { }
        }

        static bool RecentlySet()
        {
            lock (gate) return busy || pending >= 0 || unchecked((uint)(Environment.TickCount - lastSet)) < (uint)EchoMs;
        }

        /// <summary>Called on the UI thread when Windows reports a new brightness.</summary>
        public static void OnReported(int percent)
        {
            // Our own changes are reported back too, some of them late. Following those would make
            // the slider jump while it is dragged.
            if (percent < 0 || percent > 100 || !Supported || percent == Current) return;
            if (RecentlySet()) { RecheckLater(); return; }
            Current = percent;
            if (Changed != null) Changed();
        }

        // A report ignored as an echo can also be a press on the Fn keys right after a drag, so ask
        // Windows for the real value once things have settled.
        static void RecheckLater()
        {
            if (recheck == null)
            {
                recheck = new System.Windows.Forms.Timer { Interval = EchoMs + 100 };
                recheck.Tick += (o, e) =>
                {
                    if (RecentlySet()) return;
                    recheck.Stop();
                    Refresh();
                };
            }
            recheck.Start();
        }
    }

    // One brightness scale made of two parts. From 100 down to 0 it is the Windows brightness.
    // Below 0 the Windows brightness stays at 0 and the color filter darkens the picture further.
    // Without a screen that Windows can control, it is only the color filter.
    static class Brightness
    {
        // Resetting must give a readable screen without being blinding.
        const int ResetLevel = 50;

        public static int Minimum
        {
            get { return Backlight.Supported ? Settings.MinBrightness - 100 : Settings.MinBrightness; }
        }

        public static int Value
        {
            get
            {
                if (!Backlight.Supported) return Settings.Brightness;
                return Settings.Brightness < 100 ? Settings.Brightness - 100 : Backlight.Current;
            }
        }

        public static string Text
        {
            get { int v = Value; return (v < 0 ? "\u2212" + -v : v.ToString()) + "%"; }
        }

        public static int ResetValue
        {
            get { return Backlight.Supported ? Math.Max(Backlight.Current, ResetLevel) : 100; }
        }

        /// <summary>Stores the filter part and sends the rest to Windows. Does not apply the filter.</summary>
        public static void Set(int value)
        {
            value = Math.Max(Minimum, Math.Min(100, value));
            if (!Backlight.Supported) { Settings.Brightness = value; return; }
            Settings.Brightness = value < 0 ? 100 + value : 100;
            Settings.BacklightAtZero = value < 0;
            int target = Math.Max(0, value);
            if (Backlight.Current != target) Backlight.Set(target);
        }

        /// <summary>
        /// Windows can pick another brightness after a restart or when the charger is plugged in or
        /// out. Below 0 on the scale that would make the picture brighter, so put it back.
        /// </summary>
        public static void RestoreBacklight()
        {
            if (!Settings.BacklightAtZero || Settings.Brightness >= 100) return;
            Backlight.Refresh();
            if (Backlight.Current > 0) Backlight.Set(0);
        }
    }
}
