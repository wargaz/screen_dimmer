using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ScreenDimmer
{
    abstract class ThemedControl : Control
    {
        public Theme Theme;
        public float UiScale = 1f;
        protected bool hover;

        protected ThemedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            // Otherwise the second of two quick clicks is lost.
            SetStyle(ControlStyles.StandardDoubleClick, false);
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnChangeUICues(UICuesEventArgs e) { base.OnChangeUICues(e); Invalidate(); }

        // Control raises Click for every mouse button. The keyboard sends no MouseEventArgs.
        protected static bool IsOtherButton(EventArgs e)
        {
            var m = e as MouseEventArgs;
            return m != null && m.Button != MouseButtons.Left;
        }

        // Shows which control has the focus, but only once the keyboard is being used.
        protected void DrawFocus(Graphics g)
        {
            if (!Focused || !ShowFocusCues) return;
            using (var path = Theme.RoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), 4 * UiScale))
            using (var p = new Pen(Theme.Text, Math.Max(1f, UiScale)) { Alignment = PenAlignment.Inset })
                g.DrawPath(p, path);
        }
    }

    // Windows 11 style slider.
    class Slider : ThemedControl
    {
        int val, minimum, maximum = 100;
        bool dragging;
        int wheel;
        public event EventHandler ValueChanged;

        public int Minimum
        {
            get { return minimum; }
            set { minimum = value; if (val < minimum) Value = minimum; Invalidate(); }
        }

        public int Value
        {
            get { return val; }
            set
            {
                int v = Math.Max(minimum, Math.Min(maximum, value));
                if (v == val) return;
                val = v;
                Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>A value to show with a small tick on the track.</summary>
        public int? Mark;

        /// <summary>Changes the range and value without raising ValueChanged.</summary>
        public void SetSilently(int min, int value)
        {
            minimum = min;
            val = Math.Max(minimum, Math.Min(maximum, value));
            Invalidate();
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }

        class Accessible : ControlAccessibleObject
        {
            readonly Slider slider;
            public Accessible(Slider s) : base(s) { slider = s; }
            public override AccessibleRole Role { get { return AccessibleRole.Slider; } }
            public override string Value
            {
                get { return slider.Value + "%"; }
                set { int v; if (value != null && int.TryParse(value.TrimEnd('%'), out v)) slider.Value = v; }
            }
        }

        float ThumbRadius { get { return 10f * UiScale; } }
        float TrackLeft { get { return ThumbRadius + 1; } }
        float TrackRight { get { return Width - ThumbRadius - 1; } }
        float ThumbX { get { return XOf(val); } }

        float XOf(int value)
        {
            return TrackLeft + (TrackRight - TrackLeft) * (value - minimum) / (float)(maximum - minimum);
        }

        public bool Dragging { get { return dragging; } }

        void SetFromX(int x)
        {
            float t = (x - TrackLeft) / (TrackRight - TrackLeft);
            t = Math.Max(0f, Math.Min(1f, t));
            Value = minimum + (int)Math.Round(t * (maximum - minimum));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            dragging = true;
            SetFromX(e.X);
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging && (e.Button & MouseButtons.Left) == 0) EndDrag();
            if (dragging) SetFromX(e.X);
        }

        // The button can be released somewhere else, for example if the panel closes during a drag.
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) EndDrag();
        }

        void EndDrag()
        {
            dragging = false;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            EndDrag();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            // Touchpads send many small movements, a normal wheel sends 120 per notch.
            wheel += e.Delta;
            int notches = wheel / 120;
            wheel -= notches * 120;
            Value += 2 * notches;
            var h = e as HandledMouseEventArgs;
            if (h != null) h.Handled = true;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: case Keys.Down: Value -= 1; break;
                case Keys.Right: case Keys.Up: Value += 1; break;
                case Keys.PageDown: Value -= 10; break;
                case Keys.PageUp: Value += 10; break;
                case Keys.Home: Value = minimum; break;
                case Keys.End: Value = maximum; break;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Theme == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float cy = Height / 2f;
            float tx = ThumbX;
            float th = 4f * UiScale;

            using (var p = new Pen(Theme.Track, th) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                if (TrackRight > tx) g.DrawLine(p, tx, cy, TrackRight, cy);
            using (var p = new Pen(Theme.Accent, th) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                if (tx > TrackLeft) g.DrawLine(p, TrackLeft, cy, tx, cy);

            if (Mark.HasValue && Mark > minimum && Mark < maximum)
                using (var p = new Pen(Theme.SubText, Math.Max(1f, UiScale)))
                    g.DrawLine(p, XOf(Mark.Value), cy + 6f * UiScale, XOf(Mark.Value), cy + 11f * UiScale);

            float r = ThumbRadius;
            using (var b = new SolidBrush(Theme.ThumbOuter))
                g.FillEllipse(b, tx - r, cy - r, 2 * r, 2 * r);
            using (var p = new Pen(Theme.ThumbBorder, 1f))
                g.DrawEllipse(p, tx - r, cy - r, 2 * r, 2 * r);

            float ir = r * (dragging ? 0.5f : (hover ? 0.7f : 0.6f));
            using (var b = new SolidBrush(Theme.Accent))
                g.FillEllipse(b, tx - ir, cy - ir, 2 * ir, 2 * ir);
            DrawFocus(g);
        }
    }

    // Windows 11 style toggle switch with a label next to it.
    class ToggleSwitch : ThemedControl
    {
        bool isChecked;
        public event EventHandler CheckedChanged;

        public ToggleSwitch() { Cursor = Cursors.Hand; }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }

        class Accessible : ControlAccessibleObject
        {
            readonly ToggleSwitch toggle;
            public Accessible(ToggleSwitch t) : base(t) { toggle = t; }
            public override AccessibleRole Role { get { return AccessibleRole.CheckButton; } }
            public override AccessibleStates State
            {
                get { return base.State | (toggle.Checked ? AccessibleStates.Checked : AccessibleStates.None); }
            }
            public override string DefaultAction { get { return toggle.Checked ? "Turn off" : "Turn on"; } }
            public override void DoDefaultAction() { toggle.Checked = !toggle.Checked; }
        }

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (value == isChecked) return;
                isChecked = value;
                Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public void SetSilently(bool value)
        {
            isChecked = value;
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            if (IsOtherButton(e)) return;
            base.OnClick(e);
            Checked = !Checked;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space) Checked = !Checked;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Theme == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float w = 40f * UiScale, h = 20f * UiScale;
            // Room for the focus frame. Popup places the control as much further left.
            float x = 1f + (float)Math.Round(4 * UiScale), y = (Height - h) / 2f, cy = Height / 2f;

            using (var path = new GraphicsPath())
            {
                path.AddArc(x, y, h, h, 90, 180);
                path.AddArc(x + w - h, y, h, h, 270, 180);
                path.CloseFigure();

                if (isChecked)
                {
                    using (var b = new SolidBrush(Theme.Accent)) g.FillPath(b, path);
                    float kr = h * (hover ? 0.35f : 0.3f);
                    float kx = x + w - h / 2f;
                    using (var b = new SolidBrush(Theme.KnobOn)) g.FillEllipse(b, kx - kr, cy - kr, 2 * kr, 2 * kr);
                }
                else
                {
                    if (hover) using (var b = new SolidBrush(Theme.Hover)) g.FillPath(b, path);
                    using (var p = new Pen(Theme.SubText, Math.Max(1f, UiScale))) g.DrawPath(p, path);
                    float kr = h * (hover ? 0.3f : 0.25f);
                    float kx = x + h / 2f;
                    using (var b = new SolidBrush(Theme.SubText)) g.FillEllipse(b, kx - kr, cy - kr, 2 * kr, 2 * kr);
                }
            }

            int tx = (int)(x + w + 10 * UiScale);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(tx, 0, Width - tx, Height), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            DrawFocus(g);
        }
    }

    // Flat text button that gets a background on hover.
    class FlatButton : ThemedControl
    {
        public FlatButton() { Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.PushButton; }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }

        class Accessible : ControlAccessibleObject
        {
            readonly FlatButton button;
            public Accessible(FlatButton b) : base(b) { button = b; }
            public override string DefaultAction { get { return "Press"; } }
            public override void DoDefaultAction() { button.OnClick(EventArgs.Empty); }
        }

        protected override void OnClick(EventArgs e)
        {
            if (!IsOtherButton(e)) base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Theme == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (hover)
                using (var path = Theme.RoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), 4 * UiScale))
                using (var b = new SolidBrush(Theme.Hover))
                    g.FillPath(b, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            DrawFocus(g);
        }
    }
}
