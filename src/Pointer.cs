using System;
using System.Runtime.InteropServices;

namespace ScreenDimmer
{
    // The color filter does not reach the mouse pointer, which Windows normally draws on its own
    // hardware layer. With pointer trails turned on, Windows draws the pointer into the picture
    // instead, so it gets dimmed and tinted like everything else. The shortest trail length is
    // used, and the change is never saved, so it is gone after a reboot even if the app crashes.
    static class Pointer
    {
        [DllImport("user32.dll")]
        static extern bool SystemParametersInfo(uint action, uint uiParam, IntPtr pvParam, uint winIni);

        [DllImport("user32.dll")]
        static extern bool SystemParametersInfo(uint action, uint uiParam, ref uint pvParam, uint winIni);

        const uint SPI_GETMOUSETRAILS = 0x005E, SPI_SETMOUSETRAILS = 0x005D;
        const uint ShortestTrail = 2;

        static bool changed;
        static uint original;

        static uint Current()
        {
            uint v = 0;
            SystemParametersInfo(SPI_GETMOUSETRAILS, 0, ref v, 0);
            return v;
        }

        /// <param name="active">true while the screen is dimmed or tinted.</param>
        public static void Update(bool active)
        {
            if (!active) { Restore(); return; }
            uint now = Current();
            if (now >= ShortestTrail) return; // trails already on, by us or by the user
            if (!changed) { original = now; changed = true; }
            SystemParametersInfo(SPI_SETMOUSETRAILS, ShortestTrail, IntPtr.Zero, 0);
        }

        public static void Restore()
        {
            if (!changed) return;
            SystemParametersInfo(SPI_SETMOUSETRAILS, original, IntPtr.Zero, 0);
            changed = false;
        }
    }
}
