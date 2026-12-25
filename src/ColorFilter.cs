using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace ScreenDimmer
{
    // Applies a color matrix to the whole screen through the Windows Magnification API.
    // Dimming and red tint are combined into one diagonal matrix: R' = R*b, G' = G*b*g, B' = B*b*bl.
    static class ColorFilter
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MAGCOLOREFFECT
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)]
            public float[] transform;
        }

        [DllImport("Magnification.dll", SetLastError = true)]
        static extern bool MagInitialize();

        [DllImport("Magnification.dll", SetLastError = true)]
        static extern bool MagUninitialize();

        [DllImport("Magnification.dll", SetLastError = true)]
        static extern bool MagSetFullscreenColorEffect(ref MAGCOLOREFFECT pEffect);

        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);

        const int SM_SHUTTINGDOWN = 0x2000;
        const int EaseOutMs = 400;

        static bool initialized;
        static double lastBrightness = 1.0;
        static double lastRed = 0.0;
        static bool active;

        static bool EnsureInitialized()
        {
            if (!initialized) initialized = MagInitialize();
            return initialized;
        }

        /// <param name="brightness">0..1, where 1 leaves the screen unchanged.</param>
        /// <param name="red">0..1, where 0 is no tint and 1 is fully red.</param>
        public static bool Apply(double brightness, double red)
        {
            lastBrightness = Clamp01(brightness);
            lastRed = Clamp01(red);
            bool wanted = lastBrightness < 1.0 || lastRed > 0.0;
            // Without a filter of our own, stay away from the setting: other tools use it too.
            if (!wanted && !active) { Pointer.Restore(); return true; }
            if (!EnsureInitialized()) return false;

            // Blue fades out linearly, green more slowly. Values in between give a warm
            // orange and the maximum is fully red.
            double green = 1.0 - lastRed * lastRed;
            double blue = 1.0 - lastRed;

            var effect = new MAGCOLOREFFECT { transform = new float[25] };
            effect.transform[0] = (float)lastBrightness;
            effect.transform[6] = (float)(lastBrightness * green);
            effect.transform[12] = (float)(lastBrightness * blue);
            effect.transform[18] = 1f;
            effect.transform[24] = 1f;
            bool ok = MagSetFullscreenColorEffect(ref effect);
            if (ok) active = wanted;
            Pointer.Update(wanted);
            return ok;
        }

        public static bool Reapply()
        {
            return Apply(lastBrightness, lastRed);
        }

        public static void Shutdown()
        {
            if (!initialized) return;
            // Do not hold up Windows when it is signing out or shutting down.
            if (active && GetSystemMetrics(SM_SHUTTINGDOWN) == 0) EaseOut();
            Apply(1.0, 0.0);
            MagUninitialize();
            Pointer.Restore();
            initialized = false;
        }

        // Brightens gradually, so that exiting does not blind. The message loop is about to end, so
        // this waits here instead of using a timer.
        static void EaseOut()
        {
            double brightness = lastBrightness, red = lastRed;
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < EaseOutMs)
            {
                double t = clock.ElapsedMilliseconds / (double)EaseOutMs;
                if (!Apply(brightness + (1.0 - brightness) * t, red * (1.0 - t))) return;
                Thread.Sleep(15);
            }
        }

        static double Clamp01(double v)
        {
            return v < 0 ? 0 : (v > 1 ? 1 : v);
        }
    }
}
