using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenDimmer
{
    // Lets another program of the same user (the app ring) read and change the two sliders.
    //
    // It finds the invisible window by its title and posts the registered message to it:
    //   wParam  low word: 0 = only answer, 1 = step the brightness, 2 = step the red tint
    //           high word: the step in percent, signed
    //   lParam  the window that gets the answer, as the same message with Pack() in wParam
    // Posted and not sent, since Windows refuses the call that reads its brightness while a program
    // is answering a sent message from another one.
    class Remote : NativeWindow, IDisposable
    {
        public const string Name = "ScreenDimmer.Remote";
        const int MaxStep = 50;
        static readonly IntPtr MessageOnly = new IntPtr(-3);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        readonly int message = RegisterWindowMessage(Name);
        readonly Popup popup;

        public Remote(Popup popup)
        {
            this.popup = popup;
            CreateHandle(new CreateParams { Caption = Name, Parent = MessageOnly });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg != message || message == 0) { base.WndProc(ref m); return; }
            int command, step;
            Unpack(m.WParam.ToInt64(), out command, out step);
            if (command == 0) Backlight.Refresh();
            if (command == 1) popup.Step(step);
            if (command == 2) popup.StepRed(step);
            if (m.LParam != IntPtr.Zero)
                PostMessage(m.LParam, message, new IntPtr(Pack(Brightness.Minimum, Brightness.Value, Settings.Red)), IntPtr.Zero);
        }

        public static void Unpack(long wParam, out int command, out int step)
        {
            command = (int)(wParam & 0xFFFF);
            step = Math.Max(-MaxStep, Math.Min(MaxStep, (int)(short)((wParam >> 16) & 0xFFFF)));
        }

        /// <summary>One byte each: the brightness + 100, its minimum + 100 and the red tint.</summary>
        public static int Pack(int minimum, int brightness, int red)
        {
            return (brightness + 100) | (minimum + 100) << 8 | red << 16;
        }

        public void Dispose() { DestroyHandle(); }
    }
}
