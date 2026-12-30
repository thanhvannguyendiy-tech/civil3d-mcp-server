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

        private const int FORM_WIDTH = 620;
        private const int FORM_HEIGHT = 82;
        private const int CLOSE_BTN_SIZE = 28;

        private readonly string _brandName;
        private readonly Rectangle _closeRect;
        private bool _closeHover;
        private HudMode _mode = HudMode.Hidden;
        private string _titleText = "";
        private string _subText = "";
        private float _progress = 0f;
        private int _pulsePhase = 0;

        private readonly Font _fontTitle;
        private readonly Font _fontSub;
        private readonly Font _fontBrand;
        private readonly Font _fontClose;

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

        public HudOverlayForm(string brandName)
        {
            _brandName = brandName;
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.Manual;
            this.ShowInTaskbar = false;
            this.TopMost = false;
            this.DoubleBuffered = true;
            this.Size = new Size(FORM_WIDTH, FORM_HEIGHT);
            this.BackColor = Color.FromArgb(17, 24, 39);
            this.Text = brandName + " Activity HUD";
            this._closeRect = new Rectangle(FORM_WIDTH - CLOSE_BTN_SIZE - 10, 10, CLOSE_BTN_SIZE, CLOSE_BTN_SIZE);

            _fontTitle = new Font("Segoe UI", 15.0f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontSub = new Font("Segoe UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontBrand = new Font("Segoe UI", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontClose = new Font("Segoe UI", 16.0f, FontStyle.Bold, GraphicsUnit.Pixel);

            ApplyRoundedRegion();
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
            IntPtr hRgn = CreateRoundRectRgn(0, 0, this.Width + 1, this.Height + 1, 16, 16);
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

        public void SetHudState(HudMode mode, string titleText, string subText, float progress, int pulsePhase)
        {
            _mode = mode;
            _titleText = titleText ?? "";
            _subText = subText ?? "";
            _progress = progress;
            _pulsePhase = pulsePhase;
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
                int y = rc.Top + 18;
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

            Color bg = Color.FromArgb(17, 24, 39);
            Color accent = Color.FromArgb(245, 158, 11); // Amber
            Color titleColor = Color.FromArgb(254, 243, 199);
            Color subColor = Color.FromArgb(203, 213, 225);

            if (_mode == HudMode.BusyRead)
            {
                accent = Color.FromArgb(56, 189, 248); // Sky blue
                titleColor = Color.FromArgb(224, 242, 254);
            }
            else if (_mode == HudMode.Done)
            {
                bg = Color.FromArgb(6, 44, 35);
                accent = Color.FromArgb(16, 185, 129); // Emerald
                titleColor = Color.FromArgb(209, 250, 229);
                subColor = Color.FromArgb(167, 243, 208);
            }

            using (SolidBrush bgBrush = new SolidBrush(bg))
            {
                g.FillRectangle(bgBrush, 0, 0, this.Width, this.Height);
            }

            // Left vertical accent stripe
            using (SolidBrush stripeBrush = new SolidBrush(accent))
            {
                g.FillRectangle(stripeBrush, 0, 0, 6, this.Height);
            }

            // Outer rounded border
            using (Pen borderPen = new Pen(accent, 1.5f))
            {
                using (GraphicsPath path = CreateRoundRectPath(new RectangleF(0.75f, 0.75f, this.Width - 1.5f, this.Height - 1.5f), 8f))
                {
                    g.DrawPath(borderPen, path);
                }
            }

            // Pulsing indicator dot or checkmark
            int dotX = 18;
            int dotY = 18;
            if (_mode == HudMode.Done)
            {
                using (SolidBrush b = new SolidBrush(accent))
                {
                    g.FillEllipse(b, dotX, dotY, 18, 18);
                }
                using (Pen checkPen = new Pen(Color.FromArgb(6, 44, 35), 2.2f))
                {
                    checkPen.StartCap = LineCap.Round;
                    checkPen.EndCap = LineCap.Round;
                    g.DrawLine(checkPen, dotX + 4.5f, dotY + 9.5f, dotX + 8.0f, dotY + 13.0f);
                    g.DrawLine(checkPen, dotX + 8.0f, dotY + 13.0f, dotX + 13.5f, dotY + 5.5f);
                }
            }
            else
            {
                float alphaFrac = 0.45f + 0.55f * (float)Math.Abs(Math.Sin(_pulsePhase * 0.25));
                Color halo = Color.FromArgb((int)(85 * alphaFrac), accent);
                using (SolidBrush hBrush = new SolidBrush(halo))
                {
                    g.FillEllipse(hBrush, dotX - 3, dotY - 3, 22, 22);
                }
                using (SolidBrush dBrush = new SolidBrush(accent))
                {
                    g.FillEllipse(dBrush, dotX + 1, dotY + 1, 14, 14);
                }
            }

            // Title & subtitle
            RectangleF titleRect = new RectangleF(48, 15, this.Width - 96, 26);
            RectangleF subRect = new RectangleF(48, 43, this.Width - 156, 22);
            StringFormat sf = new StringFormat();
            sf.Trimming = StringTrimming.EllipsisCharacter;
            sf.FormatFlags = StringFormatFlags.NoWrap;

            using (SolidBrush tBrush = new SolidBrush(titleColor))
            {
                g.DrawString(_titleText, _fontTitle, tBrush, titleRect, sf);
            }
            using (SolidBrush sBrush = new SolidBrush(subColor))
            {
                g.DrawString(_subText, _fontSub, sBrush, subRect, sf);
            }
            sf.Dispose();

            // Right small brand tag
            using (SolidBrush tagBrush = new SolidBrush(Color.FromArgb(148, 163, 184)))
            {
                StringFormat rsf = new StringFormat();
                rsf.Alignment = StringAlignment.Far;
                g.DrawString(_brandName, _fontBrand, tagBrush, new RectangleF(this.Width - 132, 46, 114, 18), rsf);
                rsf.Dispose();
            }

            // Close button (X)
            if (_closeHover)
            {
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(55, 255, 255, 255)))
                {
                    g.FillEllipse(hb, _closeRect);
                }
            }
            using (SolidBrush cb = new SolidBrush(_closeHover ? Color.White : Color.FromArgb(148, 163, 184)))
            {
                StringFormat csf = new StringFormat();
                csf.Alignment = StringAlignment.Center;
                csf.LineAlignment = StringAlignment.Center;
                g.DrawString("×", _fontClose, cb, _closeRect, csf);
                csf.Dispose();
            }

            // Bottom progress / animation bar
            int barTop = this.Height - 5;
            using (SolidBrush track = new SolidBrush(Color.FromArgb(30, 41, 59)))
            {
                g.FillRectangle(track, 0, barTop, this.Width, 5);
            }
            if (_mode == HudMode.BusyWrite || _mode == HudMode.BusyRead)
            {
                int segW = 160;
                float cycle = (_pulsePhase * 0.055f) % 1.4f;
                int segX = (int)((cycle - 0.2f) * this.Width);
                using (SolidBrush bBrush = new SolidBrush(accent))
                {
                    g.FillRectangle(bBrush, segX, barTop, segW, 5);
                }
            }
            else if (_mode == HudMode.Cooldown)
            {
                int w = (int)(this.Width * Math.Max(0f, Math.Min(1f, _progress)));
                using (SolidBrush bBrush = new SolidBrush(accent))
                {
                    g.FillRectangle(bBrush, 0, barTop, w, 5);
                }
            }
            else if (_mode == HudMode.Done)
            {
                using (SolidBrush bBrush = new SolidBrush(accent))
                {
                    g.FillRectangle(bBrush, 0, barTop, this.Width, 5);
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
                if (_fontSub != null) _fontSub.Dispose();
                if (_fontBrand != null) _fontBrand.Dispose();
                if (_fontClose != null) _fontClose.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public static class ActivityOverlay
    {
        private const int COOLDOWN_MS = 4000;
        private const int DONE_FLASH_MS = 1300;
        private const string BRAND_NAME = "Civil 3D MCP";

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
        private static int _pulsePhase = 0;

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
                _form = new HudOverlayForm(BRAND_NAME);
            }
            if (_timer == null)
            {
                _timer = new System.Windows.Forms.Timer();
                _timer.Interval = 90;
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
                    _pulsePhase++;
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
                phase = _pulsePhase;
            }

            if (mode == HudMode.Hidden) return;

            string title = "";
            string sub = "";
            float progress = 0f;

            if (mode == HudMode.BusyWrite)
            {
                double elapsed = Math.Max(0.0, (DateTime.UtcNow - busyStart).TotalSeconds);
                title = "AI / MCP ĐANG XỬ LÝ BẢN VẼ — VUI LÒNG KHÔNG THAO TÁC";
                sub = string.Format("Lệnh: {0}  ·  {1:0.0}s", action, elapsed);
            }
            else if (mode == HudMode.BusyRead)
            {
                double elapsed = Math.Max(0.0, (DateTime.UtcNow - busyStart).TotalSeconds);
                title = "AI / MCP ĐANG ĐỌC DỮ LIỆU BẢN VẼ...";
                sub = string.Format("Lệnh: {0}  ·  {1:0.0}s", action, elapsed);
            }
            else if (mode == HudMode.Cooldown)
            {
                double remainMs = Math.Max(0.0, (cooldownEnd - DateTime.UtcNow).TotalMilliseconds);
                double remainSec = Math.Ceiling(remainMs / 1000.0);
                progress = (float)(remainMs / COOLDOWN_MS);
                title = "AI / MCP ĐANG XỬ LÝ TIẾP — VUI LÒNG CHỜ...";
                sub = string.Format("Tự ẩn sau {0:0}s nếu AI đã xong  ·  Gần nhất: {1}", remainSec, action);
            }
            else if (mode == HudMode.Done)
            {
                progress = 1f;
                title = "AI / MCP ĐÃ HOÀN TẤT — BẠN CÓ THỂ THAO TÁC LẠI";
                sub = string.Format("Hoàn tất: {0}", action);
            }

            _form.SetHudState(mode, title, sub, progress, phase);
        }
    }
}
