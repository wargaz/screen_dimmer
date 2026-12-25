using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ScreenDimmer
{
    // The color filter does not reach the mouse pointer, which Windows normally draws on its own
    // hardware layer. With pointer trails turned on, Windows draws the pointer into the picture
    // instead, so it gets dimmed and tinted like everything else. The length -1 is undocumented:
    // it has that effect without drawing a trail. A real trail (2 or more) draws extra copies of
    // the pointer, which could look like a second cursor. The change is never saved, so it is
    // gone after a reboot even if the app crashes.
    static class Pointer
    {
        [DllImport("user32.dll")]
        static extern bool SystemParametersInfo(uint action, uint uiParam, IntPtr pvParam, uint winIni);

        [DllImport("user32.dll")]
        static extern bool SystemParametersInfo(uint action, uint uiParam, ref int pvParam, uint winIni);

        const uint SPI_GETMOUSETRAILS = 0x005E, SPI_SETMOUSETRAILS = 0x005D;
        const int NoVisibleTrail = -1;

        static bool changed;
        static int original;

        static int Current()
        {
            int v = 0;
            SystemParametersInfo(SPI_GETMOUSETRAILS, 0, ref v, 0);
            return v;
        }

        static void Set(int length)
        {
            SystemParametersInfo(SPI_SETMOUSETRAILS, unchecked((uint)length), IntPtr.Zero, 0);
        }

        // The user's own setting, as Windows loads it at sign-in.
        static int Saved()
        {
            int v;
            string s = Convert.ToString(Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Mouse", "MouseTrails", "0"));
            return int.TryParse(s, out v) ? v : 0;
        }

        /// <param name="active">true while the screen is dimmed or tinted.</param>
        public static void Update(bool active)
        {
            if (!active) { Restore(); return; }
            int now = Current();
            if (now >= 2) return; // the user has trails on, which works too
            if (!changed)
            {
                // If it is already -1, an earlier run was killed before it could restore the setting.
                original = now == NoVisibleTrail ? Saved() : now;
                changed = true;
            }
            if (now != NoVisibleTrail) Set(NoVisibleTrail);
        }

        public static void Restore()
        {
            if (!changed) return;
            // Leave it alone if the user picked another setting in the meantime.
            if (Current() == NoVisibleTrail) Set(original);
            changed = false;
        }
    }
}
