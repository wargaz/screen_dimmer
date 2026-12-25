using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ScreenDimmer
{
    // Runs without touching the screen, the registry or a running copy of the app: never call
    // ColorFilter, Pointer, Autostart, Settings.Load/Save, Popup, TrayApp or Backlight.Set/Refresh here.
    static class Tests
    {
        const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

        static readonly FieldInfo worker = typeof(Backlight).GetField("worker", PrivateStatic);
        static readonly FieldInfo pending = typeof(Backlight).GetField("pending", PrivateStatic);
        static readonly FieldInfo lastSet = typeof(Backlight).GetField("lastSet", PrivateStatic);
        static int failures;

        [STAThread]
        static int Main()
        {
            if (worker == null || pending == null || lastSet == null)
            {
                Console.WriteLine("FAIL  Backlight has new private fields, update the safety net in Tests.cs");
                return 1;
            }
            // Safety net: Backlight.Set only starts its thread, the one that talks to Windows, if
            // there is none. With this one, which never runs, a mistake cannot change the screen.
            worker.SetValue(null, new Thread(delegate() { }));

            BrightnessCases();
            BacklightCases();
            SliderCases();
            SliderInputCases();
            RemoteCases();

            Console.WriteLine(failures == 0 ? "All passed" : failures + " failed");
            return failures;
        }

        // ---- Helpers ----

        static void Case(string name, Action body)
        {
            string error = null;
            Unsupported();
            pending.SetValue(null, -1);
            lastSet.SetValue(null, Environment.TickCount - 10000);
            try
            {
                body();
                if ((int)pending.GetValue(null) != -1) error = "the test reached Backlight.Set";
            }
            catch (TargetInvocationException e) { error = (e.InnerException ?? e).Message; }
            catch (Exception e) { error = e.Message; }

            if (error != null) failures++;
            Console.WriteLine(error == null ? "PASS  " + name : "FAIL  " + name + ": " + error);
        }

        static void Check(string what, object expected, object actual)
        {
            if (!Equals(expected, actual))
                throw new Exception(what + " should be " + expected + " but is " + actual);
        }

        static void Unsupported()
        {
            Backlight.Current = -1;
            Settings.Brightness = 100;
            Settings.BacklightAtZero = false;
        }

        // Brightness.Set on a screen that Windows controls. The Windows brightness is moved to the
        // target first, so that there is nothing left to send to Windows.
        static void SetSupported(int value)
        {
            Backlight.Current = Math.Max(0, value);
            Brightness.Set(value);
        }

        // ---- Remote ----

        static void RemoteCases()
        {
            Case("Remote: commands and steps are read, also negative ones", delegate
            {
                foreach (int step in new[] { -50, -5, 0, 5, 50 })
                {
                    int command, read;
                    Remote.Unpack(1 | (long)(ushort)(short)step << 16, out command, out read);
                    Check("command", 1, command);
                    Check("step", step, read);
                }
            });
            Case("Remote: a huge step is limited", delegate
            {
                int command, step;
                Remote.Unpack(2 | 30000L << 16, out command, out step);
                Check("step", 50, step);
            });
            Case("Remote: the answer holds all three values", delegate
            {
                int p = Remote.Pack(-80, -35, 100);
                Check("brightness", -35, (p & 0xFF) - 100);
                Check("minimum", -80, (p >> 8 & 0xFF) - 100);
                Check("red", 100, p >> 16 & 0xFF);
                Check("brightest", 100, (Remote.Pack(20, 100, 0) & 0xFF) - 100);
            });
        }

        // ---- Brightness ----

        static void BrightnessCases()
        {
            Case("Unsupported: the scale is 20 to 100", delegate
            {
                Check("Minimum", 20, Brightness.Minimum);
                foreach (int v in new[] { 20, 21, 60, 99, 100 })
                {
                    Brightness.Set(v);
                    Check("Value", v, Brightness.Value);
                    Check("Text", v + "%", Brightness.Text);
                    Check("Filter", v, Settings.Brightness);
                }
                Check("Backlight", -1, Backlight.Current);
            });

            Case("Unsupported: reset goes to 100", delegate
            {
                Brightness.Set(20);
                Check("ResetValue", 100, Brightness.ResetValue);
            });

            Case("Supported: below 0 the filter darkens and the backlight stays at 0", delegate
            {
                SetSupported(-1);
                Check("Filter at -1", 99, Settings.Brightness);
                Check("BacklightAtZero at -1", true, Settings.BacklightAtZero);
                Check("Value at -1", -1, Brightness.Value);
                Check("Text at -1", "\u22121%", Brightness.Text);

                Check("Minimum", -80, Brightness.Minimum);
                SetSupported(-80);
                Check("Filter at the minimum", 20, Settings.Brightness);
                Check("BacklightAtZero at the minimum", true, Settings.BacklightAtZero);
                Check("Text at the minimum", "\u221280%", Brightness.Text);
            });

            Case("Supported: from 0 and up the filter is off", delegate
            {
                foreach (int v in new[] { 0, 1, 100 })
                {
                    SetSupported(-80);
                    SetSupported(v);
                    Check("Filter at " + v, 100, Settings.Brightness);
                    Check("BacklightAtZero at " + v, false, Settings.BacklightAtZero);
                    Check("Text at " + v, v + "%", Brightness.Text);
                }
            });

            Case("Supported: above 0 the value follows Windows", delegate
            {
                SetSupported(40);
                Backlight.Current = 70;
                Check("Value", 70, Brightness.Value);
            });

            Case("Supported: every value from -80 to 100 survives Set and Value", delegate
            {
                for (int v = -80; v <= 100; v++)
                {
                    // Come from the other part of the scale, so that leftovers would show.
                    SetSupported(v < 0 ? 100 : -80);
                    SetSupported(v);
                    Check("Value", v, Brightness.Value);
                    // Settings.Load only accepts this range, anything else would change on restart.
                    Check("Filter " + Settings.Brightness + " can be saved", true,
                        Settings.Brightness >= Settings.MinBrightness && Settings.Brightness <= 100);
                }
            });

            Case("Supported: reset gives at least 50 and never darkens", delegate
            {
                int[] current = { 0, 49, 50, 51, 100 };
                int[] expected = { 50, 50, 50, 51, 100 };
                for (int i = 0; i < current.Length; i++)
                {
                    SetSupported(current[i]);
                    Check("ResetValue at " + current[i], expected[i], Brightness.ResetValue);
                }
                SetSupported(-80);
                Check("ResetValue at -80", 50, Brightness.ResetValue);
            });
        }

        // ---- Backlight ----

        // Reports a brightness and returns how many times Changed was raised.
        static int Report(int percent)
        {
            int raised = 0;
            Action count = delegate { raised++; };
            Backlight.Changed += count;
            try { Backlight.OnReported(percent); }
            finally { Backlight.Changed -= count; }
            return raised;
        }

        static void BacklightCases()
        {
            Case("Report: still followed 25 days after the last change by the app", delegate
            {
                lastSet.SetValue(null, unchecked(Environment.TickCount - int.MaxValue - 1000));
                Backlight.Current = 40;
                Check("Changed count", 1, Report(41));
                Check("Current", 41, Backlight.Current);
            });

            Case("Set: a value from the other scale never gives a black or invalid filter", delegate
            {
                // The panel can still show -80..100 when the screen has just disappeared.
                foreach (int v in new[] { -80, -31, 0, 19 })
                {
                    Unsupported();
                    Brightness.Set(v);
                    Check("Filter for " + v, 20, Settings.Brightness);
                }
                Brightness.Set(500);
                Check("Filter for 500", 100, Settings.Brightness);
            });

            Case("Report: a real change is stored and raises Changed once", delegate
            {
                Backlight.Current = 40;
                foreach (int v in new[] { 41, 0, 100 })
                {
                    Check("Changed count", 1, Report(v));
                    Check("Current", v, Backlight.Current);
                }
            });

            Case("Report: Changed handlers already see the new value", delegate
            {
                Backlight.Current = 40;
                int seen = -1;
                Action look = delegate { seen = Brightness.Value; };
                Backlight.Changed += look;
                try { Backlight.OnReported(65); }
                finally { Backlight.Changed -= look; }
                Check("Value in the handler", 65, seen);
            });

            Case("Report: the same value is ignored", delegate
            {
                Backlight.Current = 40;
                Check("Changed count", 0, Report(40));
                Check("Current", 40, Backlight.Current);
            });

            Case("Report: values outside 0 to 100 are ignored", delegate
            {
                Backlight.Current = 40;
                foreach (int v in new[] { -1, 101, int.MinValue, int.MaxValue })
                {
                    Check("Changed count for " + v, 0, Report(v));
                    Check("Current after " + v, 40, Backlight.Current);
                }
            });

            Case("Report: ignored when the screen is not supported", delegate
            {
                Check("Changed count", 0, Report(50));
                Check("Current", -1, Backlight.Current);
            });

            Case("Report: ignored right after a change made by the app", delegate
            {
                Backlight.Current = 40;
                lastSet.SetValue(null, Environment.TickCount);
                Check("Changed count", 0, Report(35));
                Check("Current", 40, Backlight.Current);
            });
        }

        // ---- Slider ----

        // Counts ValueChanged for a slider with the range -80..100. At scale 1 the thumb travels
        // from x = 11 to x = 211.
        class TestSlider : IDisposable
        {
            public readonly Slider Slider = new Slider { Width = 222 };
            public int Raised;

            public TestSlider(int value)
            {
                Slider.SetSilently(-80, value);
                Slider.ValueChanged += delegate { Raised++; };
            }

            public void Expect(string when, int value, int raised)
            {
                Check("Value " + when, value, Slider.Value);
                Check("ValueChanged count " + when, raised, Raised);
            }

            // The slider is never shown, so its protected handlers are called directly.
            object Call(string method, object argument)
            {
                MethodInfo m = typeof(Slider).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
                if (m == null) throw new Exception("Slider." + method + " is missing");
                return m.Invoke(Slider, new[] { argument });
            }

            public void Down(MouseButtons button, int x) { Call("OnMouseDown", new MouseEventArgs(button, 1, x, 16, 0)); }
            public void Move(MouseButtons button, int x) { Call("OnMouseMove", new MouseEventArgs(button, 0, x, 16, 0)); }
            public void Up(MouseButtons button, int x) { Call("OnMouseUp", new MouseEventArgs(button, 1, x, 16, 0)); }
            public void Key(Keys key) { Call("OnKeyDown", new KeyEventArgs(key)); }
            public bool IsInput(Keys key) { return (bool)Call("IsInputKey", key); }

            public bool Wheel(int delta)
            {
                var e = new HandledMouseEventArgs(MouseButtons.None, 0, 111, 16, delta);
                Call("OnMouseWheel", e);
                return e.Handled;
            }

            public void Dispose() { Slider.Dispose(); }
        }

        static void SliderCases()
        {
            Case("Slider: Value raises one event per change", delegate
            {
                using (var t = new TestSlider(10))
                {
                    t.Slider.Value = 11;
                    t.Expect("after a change", 11, 1);
                    t.Slider.Value = 11;
                    t.Expect("after setting the same value", 11, 1);
                }
            });

            Case("Slider: Value stays inside the range", delegate
            {
                using (var t = new TestSlider(10))
                {
                    t.Slider.Value = 500;
                    t.Expect("above the range", 100, 1);
                    t.Slider.Value = 101;
                    t.Expect("still above the range", 100, 1);
                    t.Slider.Value = -500;
                    t.Expect("below the range", -80, 2);
                }
            });

            Case("Slider: SetSilently clamps and raises no event", delegate
            {
                using (var t = new TestSlider(10))
                {
                    t.Slider.SetSilently(-80, -30);
                    t.Expect("inside the range", -30, 0);
                    t.Slider.SetSilently(20, -30);
                    t.Expect("below the new range", 20, 0);
                    Check("Minimum", 20, t.Slider.Minimum);
                    t.Slider.SetSilently(-80, 500);
                    t.Expect("above the range", 100, 0);
                }
            });

            Case("Slider: raising Minimum pushes the value up", delegate
            {
                using (var t = new TestSlider(10))
                {
                    t.Slider.Minimum = 0;
                    t.Expect("while still inside the range", 10, 0);
                    t.Slider.Minimum = 20;
                    t.Expect("when it would fall outside", 20, 1);
                }
            });
        }

        static void SliderInputCases()
        {
            Case("Mouse: a drag ends if the button was released somewhere else", delegate
            {
                using (var t = new TestSlider(50))
                {
                    t.Down(MouseButtons.Left, 111);
                    t.Move(MouseButtons.None, 11);
                    t.Expect("after moving without a button", 10, 1);
                    Check("Dragging", false, t.Slider.Dragging);
                }
            });

            Case("Mouse: small wheel movements add up to one notch", delegate
            {
                using (var t = new TestSlider(0))
                {
                    for (int i = 0; i < 3; i++) t.Wheel(30);
                    t.Expect("before a whole notch", 0, 0);
                    t.Wheel(30);
                    t.Expect("after a whole notch", 2, 1);
                    t.Wheel(-240);
                    t.Expect("after two notches down", -2, 2);
                }
            });

            Case("Buttons: only the left button and the keyboard press them", delegate
            {
                MethodInfo click = typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
                int clicks = 0;
                using (var button = new FlatButton())
                using (var toggle = new ToggleSwitch())
                {
                    button.Click += delegate { clicks++; };
                    foreach (Control c in new Control[] { button, toggle })
                    {
                        click.Invoke(c, new object[] { new MouseEventArgs(MouseButtons.Right, 1, 5, 5, 0) });
                        click.Invoke(c, new object[] { new MouseEventArgs(MouseButtons.Middle, 1, 5, 5, 0) });
                    }
                    Check("Button clicks after right and middle", 0, clicks);
                    Check("Switch after right and middle", false, toggle.Checked);
                    foreach (Control c in new Control[] { button, toggle })
                        click.Invoke(c, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0) });
                    Check("Button clicks after left", 1, clicks);
                    Check("Switch after left", true, toggle.Checked);
                    foreach (Control c in new Control[] { button, toggle })
                        click.Invoke(c, new object[] { EventArgs.Empty });
                    Check("Button clicks after the keyboard", 2, clicks);
                    Check("Switch after the keyboard", false, toggle.Checked);
                }
            });

            Case("Screen readers: name the kind of control and its value", delegate
            {
                using (var t = new TestSlider(-30))
                using (var toggle = new ToggleSwitch())
                using (var button = new FlatButton())
                {
                    Check("Slider role", AccessibleRole.Slider, t.Slider.AccessibilityObject.Role);
                    Check("Slider value", "-30%", t.Slider.AccessibilityObject.Value);
                    Check("Switch role", AccessibleRole.CheckButton, toggle.AccessibilityObject.Role);
                    toggle.AccessibilityObject.DoDefaultAction();
                    Check("Switch checked", true, (toggle.AccessibilityObject.State & AccessibleStates.Checked) != 0);
                    Check("Button role", AccessibleRole.PushButton, button.AccessibilityObject.Role);
                }
            });

            Case("Mouse: a click picks the value under the pointer", delegate
            {
                int[] x = { 11, 111, 211, 0, -500, 222, 5000 };
                int[] expected = { -80, 10, 100, -80, -80, 100, 100 };
                for (int i = 0; i < x.Length; i++)
                    using (var t = new TestSlider(50))
                    {
                        t.Down(MouseButtons.Left, x[i]);
                        t.Expect("at x = " + x[i], expected[i], 1);
                    }
            });

            Case("Mouse: a click is right at 200 % display scale", delegate
            {
                using (var t = new TestSlider(50))
                {
                    t.Slider.UiScale = 2f;
                    t.Slider.Width = 442;
                    t.Down(MouseButtons.Left, 221);
                    t.Expect("in the middle", 10, 1);
                    t.Move(MouseButtons.Left, 21);
                    t.Expect("at the left end", -80, 2);
                    t.Move(MouseButtons.Left, 421);
                    t.Expect("at the right end", 100, 3);
                }
            });

            Case("Mouse: dragging follows the pointer until the button is released", delegate
            {
                using (var t = new TestSlider(50))
                {
                    t.Move(MouseButtons.None, 11);
                    t.Expect("when only hovering", 50, 0);

                    t.Down(MouseButtons.Left, 111);
                    Check("Dragging after down", true, t.Slider.Dragging);
                    t.Move(MouseButtons.Left, 121);
                    t.Expect("while dragging", 19, 2);
                    t.Move(MouseButtons.Left, 121);
                    t.Expect("without movement", 19, 2);

                    t.Up(MouseButtons.Left, 121);
                    Check("Dragging after up", false, t.Slider.Dragging);
                    t.Move(MouseButtons.None, 211);
                    t.Expect("after release", 19, 2);
                }
            });

            Case("Mouse: the right button does nothing", delegate
            {
                using (var t = new TestSlider(50))
                {
                    t.Down(MouseButtons.Right, 11);
                    t.Move(MouseButtons.Right, 111);
                    t.Expect("after a right drag", 50, 0);
                    Check("Dragging", false, t.Slider.Dragging);
                }
            });

            Case("Mouse: each wheel notch is 2 steps and stops at the ends", delegate
            {
                using (var t = new TestSlider(97))
                {
                    Check("Handled", true, t.Wheel(120));
                    t.Expect("after one notch up", 99, 1);
                    t.Wheel(120);
                    t.Expect("at the end", 100, 2);
                    t.Wheel(120);
                    t.Expect("past the end", 100, 2);
                    t.Wheel(-120);
                    t.Expect("after one notch down", 98, 3);
                }
            });

            Case("Keyboard: every key moves the right way", delegate
            {
                Keys[] keys = { Keys.Left, Keys.Down, Keys.Right, Keys.Up, Keys.PageDown, Keys.PageUp, Keys.Home, Keys.End };
                int[] expected = { -1, -1, 1, 1, -10, 10, -80, 100 };
                for (int i = 0; i < keys.Length; i++)
                    using (var t = new TestSlider(0))
                    {
                        t.Key(keys[i]);
                        t.Expect("after " + keys[i], expected[i], 1);
                    }
            });

            Case("Keyboard: stops at the ends and ignores other keys", delegate
            {
                using (var t = new TestSlider(-75))
                {
                    t.Key(Keys.A);
                    t.Expect("after A", -75, 0);
                    t.Key(Keys.PageDown);
                    t.Expect("after Page Down near the end", -80, 1);
                    t.Key(Keys.Left);
                    t.Expect("after Left at the end", -80, 1);
                }
            });

            Case("Keyboard: arrow keys reach the slider instead of moving focus", delegate
            {
                using (var t = new TestSlider(0))
                    foreach (Keys key in new[] { Keys.Left, Keys.Right, Keys.Up, Keys.Down })
                        Check(key + " is an input key", true, t.IsInput(key));
            });
        }
    }
}
