using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Civil3DMcpBridge
{
    internal enum HudMode
    {
        Hidden = 0,
        BusyWrite = 1,
        BusyRead = 2,
        Cooldown = 3,
        Done = 4
    }

    internal sealed class OwnedWin32Handle : IWin32Window
    {
        private readonly IntPtr _hwnd;
        public OwnedWin32Handle(IntPtr hwnd) { _hwnd = hwnd; }
        public IntPtr Handle { get { return _hwnd; } }
    }

    internal sealed class HudOverlayForm : Form
    {
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int SW_SHOWNOACTIVATE = 4;
        private const int SWP_NOSIZE = 0x0001;
        private const int SWP_NOMOVE = 0x0002;
        private const int SWP_NOACTIVATE = 0x0010;
        private const int SWP_SHOWWINDOW = 0x0040;
        private static readonly IntPtr HWND_TOP = IntPtr.Zero;

        // Strict 4px grid dimensions
        private const int FORM_WIDTH = 560;
        private const int FORM_HEIGHT = 68;
        private const int OUTER_RADIUS = 12;
        private const int PAD_X = 16;
        private const int PAD_Y = 16;
        private const int RETICLE_SIZE = 36;
        private const int RETICLE_RADIUS = 8;
        private const int CLOSE_BTN_SIZE = 28;

        // Quiet graphite ramp (matching Autodesk dark canvas)
        private static readonly Color BgSurface = Color.FromArgb(24, 26, 31);          // #181A1F
        private static readonly Color BgReticle = Color.FromArgb(34, 37, 44);          // #22252C
        private static readonly Color BgCloseHover = Color.FromArgb(40, 44, 53);       // #282C35
        private static readonly Color HairlineOuter = Color.FromArgb(30, 238, 240, 245);
        private static readonly Color HairlineInner = Color.FromArgb(24, 238, 240, 245);
        private static readonly Color TopHighlight = Color.FromArgb(18, 255, 255, 255);
        private static readonly Color ProgressTrack = Color.FromArgb(22, 238, 240, 245);
        private static readonly Color TextPrimary = Color.FromArgb(238, 240, 245);     // #EEF0F5
        private static readonly Color TextSecondary = Color.FromArgb(156, 163, 175);   // #9CA3AF
        private static readonly Color TextMuted = Color.FromArgb(118, 125, 140);       // #767D8C
        private static readonly Color ReticleTicks = Color.FromArgb(120, 163, 169, 184);

        // Restrained semantic accents (state meaning only)
        private static readonly Color AccentAmber = Color.FromArgb(229, 169, 59);      // #E5A93B
        private static readonly Color AccentBlue = Color.FromArgb(96, 165, 250);       // #60A5FA
        private static readonly Color AccentGreen = Color.FromArgb(76, 195, 138);      // #4CC38A

        private readonly string _brandLabel;
        private readonly Rectangle _closeRect;
        private bool _closeHover;
        private HudMode _mode = HudMode.Hidden;
        private string _titleText = "";
        private string _telemetryText = "";
        private float _progress = 0f;
        private int _tickPhase = 0;

        private readonly Font _fontTitle;
        private readonly Font _fontTelemetry;
        private readonly Font _fontPort;

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string windowTitle);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        public HudOverlayForm(string brandLabel)
        {
            _brandLabel = brandLabel;
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.Manual;
            this.ShowInTaskbar = false;
            this.TopMost = false;
            this.DoubleBuffered = true;
            this.Size = new Size(FORM_WIDTH, FORM_HEIGHT);
            this.BackColor = BgSurface;
            this.Text = brandLabel + " Activity HUD";
            this._closeRect = new Rectangle(FORM_WIDTH - CLOSE_BTN_SIZE - 12, 12, CLOSE_BTN_SIZE, CLOSE_BTN_SIZE);

            _fontTitle = CreateTitleFont();
            _fontTelemetry = new Font("Consolas", 12.0f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontPort = new Font("Consolas", 11.0f, FontStyle.Regular, GraphicsUnit.Pixel);

            ApplyRoundedRegion();
        }

        private static Font CreateTitleFont()
        {
            try
            {
                Font f = new Font("Segoe UI Semibold", 14.0f, FontStyle.Regular, GraphicsUnit.Pixel);
                if (f.Name.IndexOf("Semibold", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return f;
                }
                f.Dispose();
            }
            catch { }
            return new Font("Segoe UI", 14.0f, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        private void ApplyRoundedRegion()
        {
            int diam = OUTER_RADIUS * 2;
            IntPtr hRgn = CreateRoundRectRgn(0, 0, this.Width + 1, this.Height + 1, diam, diam);
            if (hRgn != IntPtr.Zero)
            {
                try
                {
                    this.Region = Region.FromHrgn(hRgn);
                }
                finally
                {
                    DeleteObject(hRgn);
                }
            }
        }

        public void SetHudState(HudMode mode, string titleText, string telemetryText, float progress, int tickPhase)
        {
            _mode = mode;
            _titleText = titleText ?? "";
            _telemetryText = telemetryText ?? "";
            _progress = progress;
            _tickPhase = tickPhase;
            this.Invalidate();
        }

        private static IntPtr GetAcadMainWindowHandle()
        {
            try
            {
                return Process.GetCurrentProcess().MainWindowHandle;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        public void PositionOverModelSpace()
        {
            try
            {
                IntPtr mainHwnd = GetAcadMainWindowHandle();
                if (mainHwnd == IntPtr.Zero) return;

                IntPtr targetHwnd = FindWindowEx(mainHwnd, IntPtr.Zero, "MDIClient", null);
                RECT rc;
                if (targetHwnd == IntPtr.Zero || !GetWindowRect(targetHwnd, out rc))
                {
                    if (!GetWindowRect(mainHwnd, out rc)) return;
                }

                int areaWidth = rc.Right - rc.Left;
                int areaHeight = rc.Bottom - rc.Top;
                if (areaWidth < 200 || areaHeight < 120) return;

                int x = rc.Left + (areaWidth - this.Width) / 2;
                int y = rc.Top + 16;
                if (x < rc.Left + 8) x = rc.Left + 8;

                if (this.Left != x || this.Top != y)
                {
                    this.Location = new Point(x, y);
                }
            }
            catch { }
        }

        public void ShowOwnedNoActivate()
        {
            PositionOverModelSpace();
            IntPtr mainHwnd = GetAcadMainWindowHandle();

            if (!this.Visible)
            {
                if (mainHwnd != IntPtr.Zero)
                {
                    this.Show(new OwnedWin32Handle(mainHwnd));
                }
                else
                {
                    this.Show();
                }
                ShowWindow(this.Handle, SW_SHOWNOACTIVATE);
                SetWindowPos(this.Handle, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hover = _closeRect.Contains(e.Location);
            if (hover != _closeHover)
            {
                _closeHover = hover;
                this.Cursor = hover ? Cursors.Hand : Cursors.Default;
                this.Invalidate(_closeRect);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_closeHover)
            {
                _closeHover = false;
                this.Cursor = Cursors.Default;
                this.Invalidate(_closeRect);
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (_closeRect.Contains(e.Location))
            {
                ActivityOverlay.DismissNow();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color accent = AccentAmber;
            if (_mode == HudMode.BusyRead)
            {
                accent = AccentBlue;
            }
            else if (_mode == HudMode.Done)
            {
                accent = AccentGreen;
            }

            // Quiet neutral graphite surface (consistent across all states)
            using (SolidBrush bgBrush = new SolidBrush(BgSurface))
            {
                g.FillRectangle(bgBrush, 0, 0, this.Width, this.Height);
            }

            // Subtle 1px top inset highlight (quiet dark depth without shadows/glows)
            using (Pen hlPen = new Pen(TopHighlight, 1.0f))
            {
                g.DrawLine(hlPen, OUTER_RADIUS, 1, this.Width - OUTER_RADIUS, 1);
            }

            // Neutral 1px outer hairline border
            using (Pen borderPen = new Pen(HairlineOuter, 1.0f))
            using (GraphicsPath outerPath = CreateRoundRectPath(new RectangleF(0.5f, 0.5f, this.Width - 1.0f, this.Height - 1.0f), OUTER_RADIUS - 0.5f))
            {
                g.DrawPath(borderPen, outerPath);
            }

            // Signature moment: 36x36 recessed geodetic crosshair reticle module (nested radius 8px)
            RectangleF reticleBox = new RectangleF(PAD_X, PAD_Y, RETICLE_SIZE, RETICLE_SIZE);
            using (GraphicsPath retPath = CreateRoundRectPath(reticleBox, RETICLE_RADIUS))
            {
                using (SolidBrush retBg = new SolidBrush(BgReticle))
                {
                    g.FillPath(retBg, retPath);
                }
                using (Pen retBorder = new Pen(HairlineInner, 1.0f))
                {
                    g.DrawPath(retBorder, retPath);
                }
            }

            float cx = PAD_X + (RETICLE_SIZE / 2.0f); // 34
            float cy = PAD_Y + (RETICLE_SIZE / 2.0f); // 34
            if (_mode == HudMode.Done)
            {
                // Crisp vector checkmark (stroke 1.8px, round caps)
                using (Pen checkPen = new Pen(accent, 1.8f))
                {
                    checkPen.StartCap = LineCap.Round;
                    checkPen.EndCap = LineCap.Round;
                    checkPen.LineJoin = LineJoin.Round;
                    g.DrawLine(checkPen, cx - 6.5f, cy + 0.5f, cx - 2.0f, cy + 5.0f);
                    g.DrawLine(checkPen, cx - 2.0f, cy + 5.0f, cx + 6.5f, cy - 4.5f);
                }
            }
            else
            {
                // Four surveying crosshair ticks
                using (Pen tickPen = new Pen(ReticleTicks, 1.0f))
                {
                    g.DrawLine(tickPen, cx, cy - 13f, cx, cy - 9f);
                    g.DrawLine(tickPen, cx, cy + 9f, cx, cy + 13f);
                    g.DrawLine(tickPen, cx - 13f, cy, cx - 9f, cy);
                    g.DrawLine(tickPen, cx + 9f, cy, cx + 13f, cy);
                }

                // Calm rotating orbital arc while actively working (no fuzzy glow)
                if (_mode == HudMode.BusyWrite || _mode == HudMode.BusyRead)
                {
                    float startAngle = (_tickPhase * 18) % 360;
                    using (Pen arcPen = new Pen(accent, 1.5f))
                    {
                        arcPen.StartCap = LineCap.Round;
                        arcPen.EndCap = LineCap.Round;
                        g.DrawArc(arcPen, cx - 9f, cy - 9f, 18f, 18f, startAngle, 92f);
                    }
                }

                // Crisp 6px solid center target dot
                using (SolidBrush dotBrush = new SolidBrush(accent))
                {
                    g.FillEllipse(dotBrush, cx - 3f, cy - 3f, 6f, 6f);
                }
            }

            // Primary sentence-case status line (x=64, 12px gap from reticle module)
            RectangleF titleRect = new RectangleF(64, 14, 444, 24);
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                using (SolidBrush tBrush = new SolidBrush(TextPrimary))
                {
                    g.DrawString(_titleText, _fontTitle, tBrush, titleRect, sf);
                }
            }

            // Tabular mono telemetry line
            RectangleF telRect = new RectangleF(64, 38, 336, 18);
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                using (SolidBrush sBrush = new SolidBrush(TextSecondary))
                {
                    g.DrawString(_telemetryText, _fontTelemetry, sBrush, telRect, sf);
                }
            }

            // Quiet right-aligned host & port tag (no pill badge)
            RectangleF portRect = new RectangleF(404, 39, 140, 16);
            using (StringFormat rsf = new StringFormat())
            {
                rsf.Alignment = StringAlignment.Far;
                rsf.FormatFlags = StringFormatFlags.NoWrap;
                using (SolidBrush pBrush = new SolidBrush(TextMuted))
                {
                    g.DrawString(_brandLabel, _fontPort, pBrush, portRect, rsf);
                }
            }

            // Crisp vector close button (1.5px stroke X inside 28x28 hit-box, 6px hover radius)
            if (_closeHover)
            {
                using (GraphicsPath hoverPath = CreateRoundRectPath(new RectangleF(_closeRect.X, _closeRect.Y, _closeRect.Width, _closeRect.Height), 6f))
                using (SolidBrush hb = new SolidBrush(BgCloseHover))
                {
                    g.FillPath(hb, hoverPath);
                }
            }
            float xMid = _closeRect.X + (_closeRect.Width / 2.0f);
            float yMid = _closeRect.Y + (_closeRect.Height / 2.0f);
            using (Pen xPen = new Pen(_closeHover ? TextPrimary : TextMuted, 1.5f))
            {
                xPen.StartCap = LineCap.Round;
                xPen.EndCap = LineCap.Round;
                g.DrawLine(xPen, xMid - 4f, yMid - 4f, xMid + 4f, yMid + 4f);
                g.DrawLine(xPen, xMid + 4f, yMid - 4f, xMid - 4f, yMid + 4f);
            }

            // Hairline 2px inset bottom progress indicator (aligned to 16px horizontal padding)
            int barX = PAD_X;
            int barY = this.Height - 4;
            int barW = this.Width - (PAD_X * 2); // 528
            using (SolidBrush trackBrush = new SolidBrush(ProgressTrack))
            {
                g.FillRectangle(trackBrush, barX, barY, barW, 2);
            }

            if (_mode == HudMode.BusyWrite || _mode == HudMode.BusyRead)
            {
                int segW = 128;
                float travel = barW - segW;
                float wave = 0.5f - (0.5f * (float)Math.Cos(_tickPhase * 0.16));
                int segX = barX + (int)(wave * travel);
                using (SolidBrush bBrush = new SolidBrush(accent))
                {
                    g.FillRectangle(bBrush, segX, barY, segW, 2);
                }
            }
            else if (_mode == HudMode.Cooldown)
            {
                int fillW = (int)(barW * Math.Max(0f, Math.Min(1f, _progress)));
                if (fillW > 0)
                {
                    using (SolidBrush bBrush = new SolidBrush(accent))
                    {
                        g.FillRectangle(bBrush, barX, barY, fillW, 2);
                    }
                }
            }
            else if (_mode == HudMode.Done)
            {
                using (SolidBrush bBrush = new SolidBrush(accent))
                {
                    g.FillRectangle(bBrush, barX, barY, barW, 2);
                }
            }
        }

        private static GraphicsPath CreateRoundRectPath(RectangleF bounds, float radius)
        {
            float d = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_fontTitle != null) _fontTitle.Dispose();
                if (_fontTelemetry != null) _fontTelemetry.Dispose();
                if (_fontPort != null) _fontPort.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public static class ActivityOverlay
    {
        private const int COOLDOWN_MS = 4000;
        private const int DONE_FLASH_MS = 1300;
        private const string HOST_PREFIX = "Civil 3D";

        private static Control _dispatcher;
        private static HudOverlayForm _form;
        private static System.Windows.Forms.Timer _timer;
        private static readonly object _stateLock = new object();

        private static bool _enabled = true;
        private static int _activeCount = 0;
        private static bool _activeIsWrite = false;
        private static string _currentAction = "";
        private static DateTime _busyStartUtc = DateTime.UtcNow;
        private static DateTime _cooldownEndUtc = DateTime.MinValue;
        private static DateTime _doneEndUtc = DateTime.MinValue;
        private static HudMode _mode = HudMode.Hidden;
        private static int _tickPhase = 0;

        public static bool IsEnabled { get { return _enabled; } }

        public static void Initialize(Control uiDispatcher)
        {
            _dispatcher = uiDispatcher;
            string env = Environment.GetEnvironmentVariable("CIVIL3D_MCP_HUD");
            if (!string.IsNullOrWhiteSpace(env))
            {
                string norm = env.Trim().ToLowerInvariant();
                if (norm == "0" || norm == "false" || norm == "off" || norm == "no")
                {
                    _enabled = false;
                }
            }
        }

        public static bool ToggleEnabled()
        {
            _enabled = !_enabled;
            if (!_enabled)
            {
                DismissNow();
            }
            return _enabled;
        }

        public static void Shutdown()
        {
            try
            {
                if (_dispatcher != null && !_dispatcher.IsDisposed)
                {
                    if (_dispatcher.InvokeRequired)
                    {
                        _dispatcher.BeginInvoke((MethodInvoker)DisposeUiObjects);
                    }
                    else
                    {
                        DisposeUiObjects();
                    }
                }
            }
            catch { }
        }

        private static void DisposeUiObjects()
        {
            try
            {
                if (_timer != null)
                {
                    _timer.Stop();
                    _timer.Dispose();
                    _timer = null;
                }
                if (_form != null && !_form.IsDisposed)
                {
                    _form.Hide();
                    _form.Dispose();
                    _form = null;
                }
            }
            catch { }
        }

        public static void BeginActivity(string action, bool isWrite)
        {
            if (!_enabled) return;
            lock (_stateLock)
            {
                if (_activeCount == 0)
                {
                    _busyStartUtc = DateTime.UtcNow;
                }
                _activeCount++;
                if (isWrite) _activeIsWrite = true;
                _currentAction = string.IsNullOrEmpty(action) ? "working" : action;
                _mode = _activeIsWrite ? HudMode.BusyWrite : HudMode.BusyRead;
                _cooldownEndUtc = DateTime.MinValue;
                _doneEndUtc = DateTime.MinValue;
            }
            PostUiRefresh();
        }

        public static void EndActivity(string action, bool isWrite, bool succeeded)
        {
            if (!_enabled) return;
            lock (_stateLock)
            {
                if (_activeCount > 0) _activeCount--;
                if (_activeCount > 0)
                {
                    _mode = _activeIsWrite ? HudMode.BusyWrite : HudMode.BusyRead;
                }
                else
                {
                    bool wasWrite = _activeIsWrite || isWrite;
                    _activeIsWrite = false;
                    if (wasWrite && succeeded)
                    {
                        _mode = HudMode.Cooldown;
                        _cooldownEndUtc = DateTime.UtcNow.AddMilliseconds(COOLDOWN_MS);
                        _doneEndUtc = DateTime.MinValue;
                    }
                    else
                    {
                        _mode = HudMode.Done;
                        _doneEndUtc = DateTime.UtcNow.AddMilliseconds(DONE_FLASH_MS);
                        _cooldownEndUtc = DateTime.MinValue;
                    }
                }
            }
            PostUiRefresh();
        }

        public static void HideForCapture()
        {
            try
            {
                if (_form != null && !_form.IsDisposed && _form.Visible)
                {
                    _form.Hide();
                }
            }
            catch { }
        }

        public static void DismissNow()
        {
            lock (_stateLock)
            {
                _activeCount = 0;
                _activeIsWrite = false;
                _mode = HudMode.Hidden;
                _cooldownEndUtc = DateTime.MinValue;
                _doneEndUtc = DateTime.MinValue;
            }
            PostUiHide();
        }

        private static void PostUiRefresh()
        {
            try
            {
                if (_dispatcher == null || _dispatcher.IsDisposed) return;
                if (_dispatcher.InvokeRequired)
                {
                    _dispatcher.BeginInvoke((MethodInvoker)RefreshOnUiThread);
                }
                else
                {
                    RefreshOnUiThread();
                }
            }
            catch { }
        }

        private static void PostUiHide()
        {
            try
            {
                if (_dispatcher == null || _dispatcher.IsDisposed) return;
                if (_dispatcher.InvokeRequired)
                {
                    _dispatcher.BeginInvoke((MethodInvoker)HideOnUiThread);
                }
                else
                {
                    HideOnUiThread();
                }
            }
            catch { }
        }

        private static void EnsureUiObjects()
        {
            if (_form == null || _form.IsDisposed)
            {
                string brandLabel = string.Format("{0} :{1}", HOST_PREFIX, BridgePlugin.Port);
                _form = new HudOverlayForm(brandLabel);
            }
            if (_timer == null)
            {
                _timer = new System.Windows.Forms.Timer();
                _timer.Interval = 60;
                _timer.Tick += OnAnimationTick;
            }
        }

        private static void RefreshOnUiThread()
        {
            try
            {
                if (!_enabled)
                {
                    HideOnUiThread();
                    return;
                }
                EnsureUiObjects();
                RenderCurrentState();
                if (_mode != HudMode.Hidden)
                {
                    _form.ShowOwnedNoActivate();
                    if (!_timer.Enabled) _timer.Start();
                }
            }
            catch { }
        }

        private static void HideOnUiThread()
        {
            try
            {
                if (_timer != null && _timer.Enabled) _timer.Stop();
                if (_form != null && !_form.IsDisposed && _form.Visible) _form.Hide();
            }
            catch { }
        }

        private static void OnAnimationTick(object sender, EventArgs e)
        {
            try
            {
                bool shouldHide = false;
                lock (_stateLock)
                {
                    DateTime now = DateTime.UtcNow;
                    if (_mode == HudMode.Cooldown && now >= _cooldownEndUtc)
                    {
                        _mode = HudMode.Done;
                        _doneEndUtc = now.AddMilliseconds(DONE_FLASH_MS);
                    }
                    else if (_mode == HudMode.Done && now >= _doneEndUtc)
                    {
                        _mode = HudMode.Hidden;
                        shouldHide = true;
                    }
                    else if (_mode == HudMode.Hidden)
                    {
                        shouldHide = true;
                    }
                    _tickPhase++;
                }

                if (shouldHide)
                {
                    HideOnUiThread();
                    return;
                }

                if (_form != null && !_form.IsDisposed && _form.Visible)
                {
                    _form.PositionOverModelSpace();
                    RenderCurrentState();
                }
            }
            catch { }
        }

        private static void RenderCurrentState()
        {
            if (_form == null || _form.IsDisposed) return;

            HudMode mode;
            string action;
            DateTime busyStart;
            DateTime cooldownEnd;
            int phase;

            lock (_stateLock)
            {
                mode = _mode;
                action = _currentAction;
                busyStart = _busyStartUtc;
                cooldownEnd = _cooldownEndUtc;
                phase = _tickPhase;
            }

            if (mode == HudMode.Hidden) return;

            string title = "";
            string telemetry = "";
            float progress = 0f;

            if (mode == HudMode.BusyWrite)
            {
                double elapsed = Math.Max(0.0, (DateTime.UtcNow - busyStart).TotalSeconds);
                title = "Đang ghi bản vẽ — vui lòng tạm dừng thao tác";
                telemetry = string.Format("{0}  ·  {1:0.0}s", action, elapsed);
            }
            else if (mode == HudMode.BusyRead)
            {
                double elapsed = Math.Max(0.0, (DateTime.UtcNow - busyStart).TotalSeconds);
                title = "Đang đọc dữ liệu bản vẽ";
                telemetry = string.Format("{0}  ·  {1:0.0}s", action, elapsed);
            }
            else if (mode == HudMode.Cooldown)
            {
                double remainMs = Math.Max(0.0, (cooldownEnd - DateTime.UtcNow).TotalMilliseconds);
                double remainSec = Math.Ceiling(remainMs / 1000.0);
                progress = (float)(remainMs / COOLDOWN_MS);
                title = "Đang chờ bước tiếp theo";
                telemetry = string.Format("xong {0}  ·  tự ẩn sau {1:0}s", action, remainSec);
            }
            else if (mode == HudMode.Done)
            {
                progress = 1f;
                title = "Hoàn tất — bạn có thể thao tác lại";
                telemetry = string.Format("{0}  ·  hoàn tất", action);
            }

            _form.SetHudState(mode, title, telemetry, progress, phase);
        }
    }
}
