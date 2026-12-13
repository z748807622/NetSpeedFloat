using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NetSpeedFloat
{
    /// <summary>
    /// Borderless always-on-top widget. The window is a layered (per-pixel alpha)
    /// window so the panel and the text can have independent opacity.
    /// </summary>
    public sealed class WidgetForm : Form
    {
        private const int HistoryCount = 60;
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "NetSpeedFloat";
        private const int HotKeyId = 0x4E53;
        private const int HotKeyToggleVisibleId = 0x4E54;
        private const int GripLogical = 18;
        private const int AdapterRefreshTicks = 30;

        /// <summary>Per-row runtime data: its curve and the formatted numbers.</summary>
        private sealed class RowViewState
        {
            public readonly List<double> Down = new List<double>();
            public readonly List<double> Up = new List<double>();
            public string DownText = "0 B/s";
            public string UpText = "0 B/s";
        }

        private readonly Settings _settings;
        private readonly SpeedSampler _sampler = new SpeedSampler();
        private readonly List<double> _downHistory = new List<double>();
        private readonly List<double> _upHistory = new List<double>();
        private readonly List<SpeedRow> _rows = new List<SpeedRow>();
        private readonly Dictionary<int, RowViewState> _rowStates = new Dictionary<int, RowViewState>();
        private readonly List<AdapterInfo> _adapters = new List<AdapterInfo>();

        private Font _fontValue;
        private Font _fontUnit;
        private Font _fontArrow;
        private float _fontScale = -1f;

        private readonly Timer _timer;

        private NotifyIcon _tray;
        private ContextMenuStrip _menu;
        private Timer _menuWatchdog;
        private int _menuOpenedTick;
        private ToolStripMenuItem _showItem;
        private ToolStripMenuItem _rowsItem;
        private ToolStripMenuItem _appearanceItem;
        private ToolStripMenuItem _languageItem;
        private ToolStripMenuItem _languageChineseItem;
        private ToolStripMenuItem _languageEnglishItem;
        private ToolStripMenuItem _resetSizeItem;
        private ToolStripMenuItem _lockItem;
        private ToolStripMenuItem _topMostItem;
        private ToolStripMenuItem _autoStartItem;
        private ToolStripMenuItem _resetItem;
        private ToolStripMenuItem _exitItem;
        private Icon _trayIcon;
        private IntPtr _trayIconHandle = IntPtr.Zero;

        private Bitmap _buffer;
        private Bitmap _captureBuffer;
        private bool _hasPushedFrame;
        private Rectangle _lastPushedBounds;
        private int _lastPushedBgAlpha = -1;
        private bool _hasEvaluatedTheme;
        private bool _isLightBackground;
        private int _lastDragThemeTick;
        private bool _layeredOk = true;
        private bool _layeredErrorLogged;

        private float _dpiScale = 1f;
        private float _scale = 1f;
        private bool _dragging;
        private Point _dragOffset;
        private bool _resizing;
        private Point _resizeAnchor;
        private Size _resizeStartSize;
        private bool _locked;
        private bool _topMost;
        private bool _hasError;
        private bool _errorLogged;
        private bool _timerStarted;
        private bool _positionApplied;
        private bool _hotKeyRegistered;
        private bool _visibleHotKeyRegistered;
        private int _adapterRefreshTick;
        private string _overallDownText = "0 B/s";
        private string _overallUpText = "0 B/s";

        public WidgetForm(Settings settings)
        {
            _settings = settings;
            _locked = settings.Locked;
            _topMost = settings.TopMost;

            _rows.AddRange(SpeedRows.Clone(settings.Rows));
            SpeedRows.Normalize(_rows);

            Strings.SetLanguage(settings.Language);

            Text = "NetSpeedFloat";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = WidgetTheme.PanelColor;
            TopMost = _topMost;
            DoubleBuffered = true;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);

            for (int i = 0; i < HistoryCount; i++)
            {
                _downHistory.Add(0);
                _upHistory.Add(0);
            }

            BuildMenu();
            CreateTrayIcon();
            RefreshAdapters();
            RebuildRowStates();

            _timer = new Timer();
            _timer.Interval = 1000;
            _timer.Tick += OnTimerTick;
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
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_LAYERED;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            ApplySizeFromSettings();
            if (!_positionApplied)
            {
                ApplySavedPosition();
                _positionApplied = true;
            }
            ApplyClickThrough(_locked);
            RegisterUnlockHotKey();
            StartTimer();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // WinForms re-applies CreateParams when the form is first shown, which drops
            // the click-through bit, so the transient styles are set after that point.
            ApplyClickThrough(_locked);
            Render();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                _hasPushedFrame = false;
                return;
            }
            if (IsHandleCreated)
            {
                ApplyClickThrough(_locked);
                Render();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated && Visible)
            {
                Render();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_layeredOk)
            {
                // The compositor draws the layered surface; GDI painting is unused.
                return;
            }

            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            DrawContent(g, ClientSize.Width, ClientSize.Height);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HotKeyId)
                {
                    SetLocked(!_locked, true);
                    return;
                }
                if (id == HotKeyToggleVisibleId)
                {
                    ToggleVisible();
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || _locked)
            {
                return;
            }

            if (IsInResizeGrip(e.Location))
            {
                _resizing = true;
                _resizeAnchor = PointToScreen(e.Location);
                _resizeStartSize = Size;
            }
            else
            {
                _dragging = true;
                _dragOffset = new Point(e.X, e.Y);
            }
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_resizing)
            {
                Point now = PointToScreen(e.Location);
                int width = _resizeStartSize.Width + (now.X - _resizeAnchor.X);
                int height = _resizeStartSize.Height + (now.Y - _resizeAnchor.Y);
                width = Settings.Clamp(width, MinPixelWidth, MaxPixelWidth);
                height = Settings.Clamp(height, MinPixelHeight, MaxPixelHeight);
                if (width != Width || height != Height)
                {
                    Size = new Size(width, height);
                }
                return;
            }

            if (_dragging)
            {
                Point screenPoint = PointToScreen(new Point(e.X, e.Y));
                Location = new Point(screenPoint.X - _dragOffset.X, screenPoint.Y - _dragOffset.Y);
                ClampToDesktop();
                if (BackgroundAlpha <= WidgetTheme.MaxUnblendAlpha)
                {
                    int nowTick = Environment.TickCount;
                    if (unchecked(nowTick - _lastDragThemeTick) >= 100)
                    {
                        _lastDragThemeTick = nowTick;
                        bool prev = _isLightBackground;
                        UpdateThemeFromBackdrop(BackgroundAlpha);
                        if (prev != _isLightBackground)
                        {
                            Render();
                        }
                    }
                }
                return;
            }

            UpdateCursor(e.Location);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_resizing)
            {
                _resizing = false;
                Capture = false;
                ClampToDesktop();
                SaveState();
                return;
            }
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Render();
                SaveState();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragging && !_resizing && !_locked)
            {
                Cursor = Cursors.Default;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            SaveState();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                UnregisterUnlockHotKey();

                if (_timer != null)
                {
                    _timer.Stop();
                    _timer.Dispose();
                }

                if (_menuWatchdog != null)
                {
                    _menuWatchdog.Stop();
                    _menuWatchdog.Dispose();
                    _menuWatchdog = null;
                }

                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                    _tray = null;
                }

                if (_trayIcon != null)
                {
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }

                if (_trayIconHandle != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(_trayIconHandle);
                    _trayIconHandle = IntPtr.Zero;
                }

                if (_menu != null)
                {
                    _menu.Dispose();
                    _menu = null;
                }

                if (_buffer != null)
                {
                    _buffer.Dispose();
                    _buffer = null;
                }

                if (_captureBuffer != null)
                {
                    _captureBuffer.Dispose();
                    _captureBuffer = null;
                }

                DisposeFonts();
            }

            base.Dispose(disposing);
        }

        private void StartTimer()
        {
            if (_timerStarted)
            {
                return;
            }
            _timerStarted = true;
            _timer.Start();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            try
            {
                List<AdapterSample> samples = _sampler.SampleAdapters();

                _adapterRefreshTick++;
                if (_adapterRefreshTick >= AdapterRefreshTicks)
                {
                    _adapterRefreshTick = 0;
                    RefreshAdapters();
                }

                _hasError = false;
                _errorLogged = false;

                SpeedSample overall = SpeedRows.AggregateOverall(_rows, samples);
                _overallDownText = SpeedFormat.Format(overall.DownBytesPerSec);
                _overallUpText = SpeedFormat.Format(overall.UpBytesPerSec);
                AddHistory(_downHistory, overall.DownBytesPerSec);
                AddHistory(_upHistory, overall.UpBytesPerSec);

                for (int i = 0; i < _rows.Count; i++)
                {
                    SpeedRow row = _rows[i];
                    RowViewState state = GetRowState(row.Id);
                    SpeedSample sample = SpeedRows.Aggregate(row, samples);
                    state.DownText = SpeedFormat.Format(sample.DownBytesPerSec);
                    state.UpText = SpeedFormat.Format(sample.UpBytesPerSec);
                    AddHistory(state.Down, sample.DownBytesPerSec);
                    AddHistory(state.Up, sample.UpBytesPerSec);
                }
            }
            catch (Exception ex)
            {
                _hasError = true;
                _overallDownText = "-";
                _overallUpText = "-";
                for (int i = 0; i < _rows.Count; i++)
                {
                    RowViewState state = GetRowState(_rows[i].Id);
                    state.DownText = "-";
                    state.UpText = "-";
                }
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    Program.LogError(ex);
                }
            }

            UpdateTrayText();
            if (Visible)
            {
                Render();
            }
        }

        private static void AddHistory(List<double> history, double value)
        {
            history.Add(value);
            if (history.Count > HistoryCount)
            {
                history.RemoveAt(0);
            }
        }

        private RowViewState GetRowState(int id)
        {
            RowViewState state;
            if (_rowStates.TryGetValue(id, out state))
            {
                return state;
            }

            state = new RowViewState();
            for (int i = 0; i < HistoryCount; i++)
            {
                state.Down.Add(0);
                state.Up.Add(0);
            }
            _rowStates[id] = state;
            return state;
        }

        private void RebuildRowStates()
        {
            List<int> stale = new List<int>();
            foreach (int id in _rowStates.Keys)
            {
                bool found = false;
                for (int i = 0; i < _rows.Count; i++)
                {
                    if (_rows[i].Id == id)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    stale.Add(id);
                }
            }
            for (int i = 0; i < stale.Count; i++)
            {
                _rowStates.Remove(stale[i]);
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                GetRowState(_rows[i].Id);
            }
        }

        private void RefreshAdapters()
        {
            _adapters.Clear();
            _adapters.AddRange(SpeedSampler.GetAdapters());
        }

        // ---------------------------------------------------------------- layout

        private int MinPixelWidth
        {
            get { return (int)Math.Round(Settings.MinWidth * _dpiScale); }
        }

        private int MaxPixelWidth
        {
            get { return (int)Math.Round(Settings.MaxWidth * _dpiScale); }
        }

        private int MinPixelHeight
        {
            get
            {
                int structural = (int)Math.Round(Settings.MinHeight * _dpiScale);
                int content = (int)Math.Round(LogicalHeight * _dpiScale * 0.6f);
                return Math.Max(structural, content);
            }
        }

        private int MaxPixelHeight
        {
            get { return (int)Math.Round(Settings.MaxHeight * _dpiScale); }
        }

        private bool ShowRowLabels
        {
            get { return SpeedRows.ShowLabels(_rows); }
        }

        private bool[] RowGraphFlags()
        {
            bool[] flags = new bool[_rows.Count];
            for (int i = 0; i < _rows.Count; i++)
            {
                flags[i] = _rows[i].ShowGraph;
            }
            return flags;
        }

        /// <summary>Design height the current configuration needs; 100% size maps to it.</summary>
        private float LogicalHeight
        {
            get { return WidgetLayout.LogicalHeight(_settings.ShowOverallGraph, ShowRowLabels, RowGraphFlags()); }
        }

        private int ResizeGripSize
        {
            get { return Math.Max(10, (int)Math.Round(GripLogical * _scale)); }
        }

        private void ApplySizeFromSettings()
        {
            float dpi = 1f;
            try
            {
                using (Graphics g = CreateGraphics())
                {
                    dpi = (float)(g.DpiX / 96.0);
                }
            }
            catch
            {
                dpi = 1f;
            }

            _dpiScale = Settings.Clamp((int)Math.Round(dpi * 100), 75, 400) / 100f;

            int width = (int)Math.Round(_settings.Width * _dpiScale);
            int height = (int)Math.Round(_settings.Height * _dpiScale);

            Rectangle screen = SystemInformation.VirtualScreen;
            width = Math.Min(width, Math.Max(MinPixelWidth, screen.Width));
            height = Math.Min(height, Math.Max(MinPixelHeight, screen.Height));

            // Size, not ClientSize: during handle creation the window still carries its
            // temporary caption style, which would skew a ClientSize round-trip.
            Size = new Size(
                Settings.Clamp(width, MinPixelWidth, MaxPixelWidth),
                Settings.Clamp(height, MinPixelHeight, MaxPixelHeight));

            UpdateScale();
        }

        private void UpdateScale()
        {
            _scale = WidgetLayout.Scale(Height, _settings.ShowOverallGraph, ShowRowLabels, RowGraphFlags());
            EnsureFonts();
        }

        private void EnsureFonts()
        {
            if (_fontValue != null && Math.Abs(_fontScale - _scale) < 0.002f)
            {
                return;
            }

            DisposeFonts();
            _fontScale = _scale;

            float size = Math.Max(0.4f, _scale);
            _fontValue = new Font("Consolas", 13f * size, FontStyle.Bold, GraphicsUnit.Point);
            _fontUnit = new Font("Segoe UI", 8f * size, FontStyle.Regular, GraphicsUnit.Point);
            _fontArrow = new Font("Segoe UI Symbol", 10.5f * size, FontStyle.Bold, GraphicsUnit.Point);
        }

        private void DisposeFonts()
        {
            if (_fontValue != null)
            {
                _fontValue.Dispose();
                _fontValue = null;
            }
            if (_fontUnit != null)
            {
                _fontUnit.Dispose();
                _fontUnit = null;
            }
            if (_fontArrow != null)
            {
                _fontArrow.Dispose();
                _fontArrow = null;
            }
            _fontScale = -1f;
        }

        private bool IsInResizeGrip(Point point)
        {
            int grip = ResizeGripSize;
            return point.X >= Width - grip && point.Y >= Height - grip;
        }

        private void UpdateCursor(Point point)
        {
            Cursor = IsInResizeGrip(point) ? Cursors.SizeNWSE : Cursors.SizeAll;
        }

        // --------------------------------------------------------------- drawing

        private int BackgroundAlpha
        {
            get
            {
                int alpha = (int)Math.Round(255.0 * _settings.BackgroundOpacity / 100.0);
                if (alpha < 1)
                {
                    // Keep at least one alpha step so the panel still receives clicks.
                    alpha = 1;
                }
                return Settings.Clamp(alpha, 1, 255);
            }
        }

        private int ForegroundAlpha
        {
            get { return Settings.Clamp((int)Math.Round(255.0 * _settings.TextOpacity / 100.0), 0, 255); }
        }

        private static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(Settings.Clamp(alpha, 0, 255), color);
        }

        private void Render()
        {
            if (!IsHandleCreated || IsDisposed || !Visible)
            {
                return;
            }

            int width = Width;
            int height = Height;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            UpdateScale();
            int backgroundAlpha = BackgroundAlpha;
            UpdateThemeFromBackdrop(backgroundAlpha);

            if (_buffer == null || _buffer.Width != width || _buffer.Height != height)
            {
                if (_buffer != null)
                {
                    _buffer.Dispose();
                }
                _buffer = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            }

            using (Graphics g = Graphics.FromImage(_buffer))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                DrawContent(g, width, height);
            }

            if (_layeredOk)
            {
                if (PushLayeredWindow(_buffer))
                {
                    _hasPushedFrame = true;
                    _lastPushedBounds = Bounds;
                    _lastPushedBgAlpha = backgroundAlpha;
                }
            }
            else
            {
                Invalidate();
            }
        }

        private void UpdateThemeFromBackdrop(int newBackgroundAlpha)
        {
            if (newBackgroundAlpha > WidgetTheme.MaxUnblendAlpha)
            {
                _isLightBackground = false;
                _hasEvaluatedTheme = true;
                return;
            }

            try
            {
                Rectangle bounds = Bounds;
                if (bounds.Width <= 0 || bounds.Height <= 0)
                {
                    return;
                }

                Rectangle surfaceRect = _hasPushedFrame
                    ? new Rectangle(Location.X, Location.Y, _lastPushedBounds.Width, _lastPushedBounds.Height)
                    : Rectangle.Empty;

                List<double> luminances = (_hasPushedFrame && _lastPushedBgAlpha > WidgetTheme.MaxUnblendAlpha)
                    ? SamplePerimeterLuminances(surfaceRect, newBackgroundAlpha)
                    : SampleInteriorLuminances(bounds, surfaceRect, newBackgroundAlpha);

                if (luminances.Count == 0)
                {
                    return;
                }

                double effective = TrimmedMean(luminances);
                _isLightBackground = WidgetTheme.ChooseLightTheme(effective, _hasEvaluatedTheme, _isLightBackground);
                _hasEvaluatedTheme = true;
            }
            catch
            {
                // Keep the previous theme if screen capture is temporarily unavailable.
            }
        }

        private List<double> SampleInteriorLuminances(Rectangle bounds, Rectangle surfaceRect, int newBackgroundAlpha)
        {
            List<double> pure = new List<double>();
            List<double> fallback = new List<double>();

            Rectangle captureRect = Rectangle.Intersect(bounds, SystemInformation.VirtualScreen);
            if (captureRect.Width <= 0 || captureRect.Height <= 0)
            {
                return pure;
            }

            if (!CaptureScreenRegion(captureRect))
            {
                return pure;
            }

            BitmapData screenData = _captureBuffer.LockBits(
                new Rectangle(0, 0, captureRect.Width, captureRect.Height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppRgb);

            BitmapData bufData = null;
            bool hasSurface = _hasPushedFrame && _buffer != null && surfaceRect.Width > 0 && surfaceRect.Height > 0;
            if (hasSurface)
            {
                bufData = _buffer.LockBits(
                    new Rectangle(0, 0, _buffer.Width, _buffer.Height),
                    ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppPArgb);
            }

            try
            {
                const int cols = 7;
                const int rows = 4;
                for (int r = 0; r < rows; r++)
                {
                    int localY = (int)Math.Round(bounds.Height * (0.15 + 0.70 * r / (rows - 1)));
                    int screenY = bounds.Y + Settings.Clamp(localY, 0, bounds.Height - 1);
                    if (screenY < captureRect.Top || screenY >= captureRect.Bottom)
                    {
                        continue;
                    }

                    for (int c = 0; c < cols; c++)
                    {
                        int localX = (int)Math.Round(bounds.Width * (0.10 + 0.80 * c / (cols - 1)));
                        int screenX = bounds.X + Settings.Clamp(localX, 0, bounds.Width - 1);
                        if (screenX < captureRect.Left || screenX >= captureRect.Right)
                        {
                            continue;
                        }

                        int capX = screenX - captureRect.Left;
                        int capY = screenY - captureRect.Top;
                        int sp = Marshal.ReadInt32(screenData.Scan0, capY * screenData.Stride + capX * 4);
                        byte sr = (byte)((sp >> 16) & 0xFF);
                        byte sg = (byte)((sp >> 8) & 0xFF);
                        byte sb = (byte)(sp & 0xFF);

                        if (hasSurface && surfaceRect.Contains(screenX, screenY))
                        {
                            int bx = screenX - surfaceRect.X;
                            int by = screenY - surfaceRect.Y;
                            if (bx >= 0 && bx < _buffer.Width && by >= 0 && by < _buffer.Height)
                            {
                                int bp = Marshal.ReadInt32(bufData.Scan0, by * bufData.Stride + bx * 4);
                                byte ba = (byte)((bp >> 24) & 0xFF);
                                byte br = (byte)((bp >> 16) & 0xFF);
                                byte bg = (byte)((bp >> 8) & 0xFF);
                                byte bb = (byte)(bp & 0xFF);

                                if (ba <= WidgetTheme.MaxUnblendAlpha)
                                {
                                    Color backdrop = WidgetTheme.Unblend(sr, sg, sb, br, bg, bb, ba);
                                    double lum = WidgetTheme.EffectiveLuminance(backdrop, WidgetTheme.PanelColor, newBackgroundAlpha);
                                    if (Math.Abs(ba - _lastPushedBgAlpha) <= 2)
                                    {
                                        pure.Add(lum);
                                    }
                                    else
                                    {
                                        fallback.Add(lum);
                                    }
                                }
                                continue;
                            }
                        }

                        Color direct = Color.FromArgb(sr, sg, sb);
                        pure.Add(WidgetTheme.EffectiveLuminance(direct, WidgetTheme.PanelColor, newBackgroundAlpha));
                    }
                }
            }
            finally
            {
                if (bufData != null)
                {
                    _buffer.UnlockBits(bufData);
                }
                _captureBuffer.UnlockBits(screenData);
            }

            if (pure.Count >= 4)
            {
                return pure;
            }
            for (int i = 0; i < fallback.Count; i++)
            {
                pure.Add(fallback[i]);
            }
            return pure;
        }

        private List<double> SamplePerimeterLuminances(Rectangle surfaceRect, int newBackgroundAlpha)
        {
            List<double> samples = new List<double>();
            Rectangle expanded = Rectangle.Inflate(surfaceRect, 4, 4);
            Rectangle captureRect = Rectangle.Intersect(expanded, SystemInformation.VirtualScreen);
            if (captureRect.Width <= 0 || captureRect.Height <= 0)
            {
                return samples;
            }

            if (!CaptureScreenRegion(captureRect))
            {
                return samples;
            }

            BitmapData screenData = _captureBuffer.LockBits(
                new Rectangle(0, 0, captureRect.Width, captureRect.Height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppRgb);

            try
            {
                const int steps = 6;
                int topY = surfaceRect.Top - 3;
                int bottomY = surfaceRect.Bottom + 2;
                int leftX = surfaceRect.Left - 3;
                int rightX = surfaceRect.Right + 2;

                for (int i = 0; i < steps; i++)
                {
                    int x = surfaceRect.Left + (int)Math.Round(surfaceRect.Width * (0.1 + 0.8 * i / (steps - 1)));
                    AddPerimeterSample(screenData, captureRect, surfaceRect, x, topY, newBackgroundAlpha, samples);
                    AddPerimeterSample(screenData, captureRect, surfaceRect, x, bottomY, newBackgroundAlpha, samples);

                    int y = surfaceRect.Top + (int)Math.Round(surfaceRect.Height * (0.15 + 0.70 * i / (steps - 1)));
                    AddPerimeterSample(screenData, captureRect, surfaceRect, leftX, y, newBackgroundAlpha, samples);
                    AddPerimeterSample(screenData, captureRect, surfaceRect, rightX, y, newBackgroundAlpha, samples);
                }
            }
            finally
            {
                _captureBuffer.UnlockBits(screenData);
            }

            return samples;
        }

        private static void AddPerimeterSample(
            BitmapData screenData,
            Rectangle captureRect,
            Rectangle surfaceRect,
            int screenX,
            int screenY,
            int newBackgroundAlpha,
            List<double> samples)
        {
            if (surfaceRect.Contains(screenX, screenY) || !captureRect.Contains(screenX, screenY))
            {
                return;
            }
            int cx = screenX - captureRect.Left;
            int cy = screenY - captureRect.Top;
            int pixel = Marshal.ReadInt32(screenData.Scan0, cy * screenData.Stride + cx * 4);
            Color backdrop = Color.FromArgb(
                (byte)((pixel >> 16) & 0xFF),
                (byte)((pixel >> 8) & 0xFF),
                (byte)(pixel & 0xFF));
            samples.Add(WidgetTheme.EffectiveLuminance(backdrop, WidgetTheme.PanelColor, newBackgroundAlpha));
        }

        private bool CaptureScreenRegion(Rectangle screenRect)
        {
            if (_captureBuffer == null || _captureBuffer.Width != screenRect.Width || _captureBuffer.Height != screenRect.Height)
            {
                if (_captureBuffer != null)
                {
                    _captureBuffer.Dispose();
                }
                _captureBuffer = new Bitmap(screenRect.Width, screenRect.Height, PixelFormat.Format32bppRgb);
            }

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                using (Graphics g = Graphics.FromImage(_captureBuffer))
                {
                    IntPtr destDc = g.GetHdc();
                    try
                    {
                        return NativeMethods.BitBlt(
                            destDc,
                            0,
                            0,
                            screenRect.Width,
                            screenRect.Height,
                            screenDc,
                            screenRect.Left,
                            screenRect.Top,
                            NativeMethods.SRCCOPY);
                    }
                    finally
                    {
                        g.ReleaseHdc(destDc);
                    }
                }
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static double TrimmedMean(List<double> values)
        {
            values.Sort();
            int count = values.Count;
            if (count <= 2)
            {
                double sum = 0;
                for (int i = 0; i < count; i++)
                {
                    sum += values[i];
                }
                return sum / count;
            }

            int trim = count / 4;
            int start = trim;
            int end = count - trim;
            double total = 0;
            for (int i = start; i < end; i++)
            {
                total += values[i];
            }
            return total / (end - start);
        }

        private void DrawContent(Graphics g, int width, int height)
        {
            int background = BackgroundAlpha;
            int foreground = ForegroundAlpha;
            WidgetPalette palette = WidgetTheme.GetPalette(_isLightBackground);

            RectangleF outer = new RectangleF(0.5f, 0.5f, width - 1f, height - 1f);
            using (GraphicsPath path = CreateRoundedPath(outer, 13f * _scale))
            using (SolidBrush backgroundBrush = new SolidBrush(WithAlpha(WidgetTheme.PanelColor, background)))
            using (Pen border = new Pen(WithAlpha(palette.ChromeColor, background * palette.BorderAlphaScale / 255), 1f))
            {
                g.FillPath(backgroundBrush, path);
                g.DrawPath(border, path);
            }

            WidgetLayoutPlan plan = WidgetLayout.Compute(
                width,
                height,
                _settings.ShowOverallGraph,
                ShowRowLabels,
                RowGraphFlags());

            if (plan.HasHeader)
            {
                DrawOverallText(g, plan.HeaderText, palette, foreground);
                DrawGraph(g, plan.HeaderGraph, _downHistory, _upHistory, palette, foreground);
            }

            float gap = WidgetLayout.Gap * _scale;
            for (int i = 0; i < plan.Rows.Length && i < _rows.Count; i++)
            {
                SpeedRow row = _rows[i];
                RowSlice slice = plan.Rows[i];
                RowViewState state = GetRowState(row.Id);

                if (slice.HasLabel)
                {
                    bool showError = _hasError && i == 0 && !plan.HasHeader;
                    DrawRowLabel(
                        g,
                        slice.Label,
                        showError ? Strings.ReadFailed : SpeedRows.ResolveLabel(row, _adapters),
                        showError,
                        palette,
                        foreground);
                }

                float half = (slice.Text.Width - gap) / 2f;
                if (half < 0f)
                {
                    half = 0f;
                }
                RectangleF downBlock = new RectangleF(slice.Text.Left, slice.Text.Top, half, slice.Text.Height);
                RectangleF upBlock = new RectangleF(slice.Text.Left + half + gap, slice.Text.Top, half, slice.Text.Height);

                DrawSpeedBlock(g, downBlock, "\u2193", state.DownText, palette.TextColor, palette.DownColor, foreground);
                DrawSpeedBlock(g, upBlock, "\u2191", state.UpText, palette.TextColor, palette.UpColor, foreground);

                if (slice.HasGraph)
                {
                    DrawGraph(g, slice.Graph, state.Down, state.Up, palette, foreground);
                }
            }

            DrawResizeGrip(g, width, height, palette, foreground);
        }

        /// <summary>Small total line above the overall graph.</summary>
        private void DrawOverallText(Graphics g, RectangleF rect, WidgetPalette palette, int foreground)
        {
            if (_fontUnit == null || rect.Width <= 0f || rect.Height <= 0f)
            {
                return;
            }

            string text = _hasError
                ? Strings.ReadFailed
                : Strings.TotalPrefix + " \u2193 " + _overallDownText + "   \u2191 " + _overallUpText;

            Color color = _hasError ? palette.ErrorColor : palette.TextColor;
            using (SolidBrush brush = new SolidBrush(WithAlpha(color, foreground * palette.OverallTextAlphaScale / 255)))
            using (StringFormat format = new StringFormat(StringFormatFlags.NoWrap))
            {
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.Alignment = StringAlignment.Near;
                format.LineAlignment = StringAlignment.Center;
                g.DrawString(text, _fontUnit, brush, rect, format);
            }
        }

        private void DrawRowLabel(Graphics g, RectangleF rect, string text, bool isError, WidgetPalette palette, int foreground)
        {
            if (_fontUnit == null || rect.Width <= 0f || rect.Height <= 0f)
            {
                return;
            }

            Color color = isError ? palette.ErrorColor : palette.TextColor;
            using (SolidBrush brush = new SolidBrush(WithAlpha(color, foreground * palette.RowLabelAlphaScale / 255)))
            using (StringFormat format = new StringFormat(StringFormatFlags.NoWrap))
            {
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.Alignment = StringAlignment.Near;
                format.LineAlignment = StringAlignment.Center;
                g.DrawString(text, _fontUnit, brush, rect, format);
            }
        }

        private void DrawSpeedBlock(
            Graphics g,
            RectangleF block,
            string arrow,
            string text,
            Color textColor,
            Color accentColor,
            int foreground)
        {
            if (_fontValue == null || _fontUnit == null || _fontArrow == null)
            {
                return;
            }

            string value = text;
            string unit = string.Empty;
            int split = text.LastIndexOf(' ');
            if (split > 0)
            {
                value = text.Substring(0, split);
                unit = text.Substring(split + 1);
            }

            SizeF arrowSize = g.MeasureString(arrow, _fontArrow);
            SizeF valueSize = g.MeasureString(value, _fontValue);
            SizeF unitSize = SizeF.Empty;
            if (unit.Length > 0)
            {
                unitSize = g.MeasureString(unit, _fontUnit);
            }

            float arrowGap = 7f * _scale;
            float unitGap = 4f * _scale;
            float groupWidth = arrowSize.Width + arrowGap + valueSize.Width;
            if (unit.Length > 0)
            {
                groupWidth += unitGap + unitSize.Width;
            }

            float groupLeft = block.Left + Math.Max(0f, (block.Width - groupWidth) / 2f);
            float centerY = block.Top + block.Height / 2f;

            using (SolidBrush arrowBrush = new SolidBrush(WithAlpha(accentColor, foreground * 210 / 255)))
            {
                g.DrawString(arrow, _fontArrow, arrowBrush, groupLeft, centerY - arrowSize.Height / 2f);
            }

            float valueLeft = groupLeft + arrowSize.Width + arrowGap;
            using (SolidBrush valueBrush = new SolidBrush(WithAlpha(textColor, foreground)))
            {
                g.DrawString(value, _fontValue, valueBrush, valueLeft, centerY - valueSize.Height / 2f);
            }

            if (unit.Length > 0)
            {
                using (SolidBrush unitBrush = new SolidBrush(WithAlpha(accentColor, foreground * 205 / 255)))
                {
                    g.DrawString(
                        unit,
                        _fontUnit,
                        unitBrush,
                        valueLeft + valueSize.Width + unitGap,
                        centerY - unitSize.Height / 2f);
                }
            }
        }

        /// <summary>Grid lines plus the download/upload curves, scaled to their own maximum.</summary>
        private void DrawGraph(
            Graphics g,
            RectangleF plot,
            List<double> down,
            List<double> up,
            WidgetPalette palette,
            int foreground)
        {
            if (plot.Width <= 0f || plot.Height <= 0f)
            {
                return;
            }

            int grid = BackgroundAlpha * palette.GridAlphaScale / 255;
            if (grid > 0)
            {
                using (Pen gridPen = new Pen(WithAlpha(palette.ChromeColor, grid), 1f))
                {
                    g.DrawLine(gridPen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
                    g.DrawLine(gridPen, plot.Left, plot.Top + plot.Height / 2f, plot.Right, plot.Top + plot.Height / 2f);
                }
            }

            double maximum = 1024.0;
            for (int i = 0; i < down.Count; i++)
            {
                if (down[i] > maximum)
                {
                    maximum = down[i];
                }
            }
            for (int i = 0; i < up.Count; i++)
            {
                if (up[i] > maximum)
                {
                    maximum = up[i];
                }
            }

            DrawSeries(g, plot, down, maximum, palette.DownColor, foreground);
            DrawSeries(g, plot, up, maximum, palette.UpColor, foreground);
        }

        private void DrawSeries(Graphics g, RectangleF plot, List<double> history, double maximum, Color color, int foreground)
        {
            if (history.Count == 0 || plot.Width <= 0 || plot.Height <= 0)
            {
                return;
            }

            float step = plot.Width / (HistoryCount - 1);
            float startX = plot.Right - (history.Count - 1) * step;
            PointF[] points = new PointF[history.Count];

            for (int i = 0; i < history.Count; i++)
            {
                double value = history[i];
                if (value < 0 || double.IsNaN(value) || double.IsInfinity(value))
                {
                    value = 0;
                }
                float ratio = maximum <= 0 ? 0f : (float)(value / maximum);
                float x = startX + i * step;
                float y = plot.Bottom - ratio * (plot.Height - 2f) - 1f;
                points[i] = new PointF(x, y);
            }

            using (Pen pen = new Pen(WithAlpha(color, foreground * 225 / 255), Math.Max(1f, 1.5f * _scale)))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;

                if (points.Length >= 2)
                {
                    g.DrawLines(pen, points);
                }
                else
                {
                    using (SolidBrush dot = new SolidBrush(WithAlpha(color, foreground * 225 / 255)))
                    {
                        g.FillEllipse(dot, points[0].X - 2f * _scale, points[0].Y - 2f * _scale, 4f * _scale, 4f * _scale);
                    }
                }
            }
        }

        /// <summary>Small corner dots so the resize hot spot is discoverable.</summary>
        private void DrawResizeGrip(Graphics g, int width, int height, WidgetPalette palette, int foreground)
        {
            int alpha = foreground * palette.GripAlphaScale / 255;
            if (alpha <= 0)
            {
                return;
            }

            float step = 4f * _scale;
            float radius = Math.Max(0.8f, 1.1f * _scale);
            using (SolidBrush dot = new SolidBrush(WithAlpha(palette.ChromeColor, alpha)))
            {
                for (int i = 0; i < 3; i++)
                {
                    float distance = (8f + i * 4f) * _scale * 0.7071f;
                    float x = width - 4f * _scale - distance - i * step * 0.7071f;
                    float y = height - 4f * _scale - distance - i * step * 0.7071f;
                    g.FillEllipse(dot, x - radius, y - radius, radius * 2f, radius * 2f);
                }
            }
        }

        private bool PushLayeredWindow(Bitmap bitmap)
        {
            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
            {
                return false;
            }

            IntPtr memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr previous = IntPtr.Zero;

            try
            {
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                previous = NativeMethods.SelectObject(memoryDc, hBitmap);

                NativeMethods.Size size = new NativeMethods.Size(bitmap.Width, bitmap.Height);
                NativeMethods.Point source = new NativeMethods.Point(0, 0);
                NativeMethods.BlendFunction blend = new NativeMethods.BlendFunction();
                blend.BlendOp = NativeMethods.AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = NativeMethods.AC_SRC_ALPHA;

                bool updated = NativeMethods.UpdateLayeredWindow(
                    Handle,
                    screenDc,
                    IntPtr.Zero,
                    ref size,
                    memoryDc,
                    ref source,
                    0,
                    ref blend,
                    NativeMethods.ULW_ALPHA);

                if (!updated)
                {
                    _layeredOk = false;
                    if (!_layeredErrorLogged)
                    {
                        _layeredErrorLogged = true;
                        Program.LogError(new InvalidOperationException(
                            "UpdateLayeredWindow failed (" + Marshal.GetLastWin32Error() + "); falling back to window opacity."));
                    }
                    ApplyFallbackOpacity();
                }

                return updated;
            }
            finally
            {
                if (previous != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(memoryDc, previous);
                }
                if (hBitmap != IntPtr.Zero)
                {
                    NativeMethods.DeleteObject(hBitmap);
                }
                if (memoryDc != IntPtr.Zero)
                {
                    NativeMethods.DeleteDC(memoryDc);
                }
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        /// <summary>Last-resort path for systems where per-pixel alpha is unavailable.</summary>
        private void ApplyFallbackOpacity()
        {
            try
            {
                Opacity = Settings.Clamp(_settings.BackgroundOpacity, 10, 100) / 100.0;
            }
            catch
            {
            }
        }

        private static GraphicsPath CreateRoundedPath(RectangleF rectangle, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float diameter = Math.Min(radius * 2f, Math.Min(rectangle.Width, rectangle.Height));
            if (diameter <= 0)
            {
                path.AddRectangle(rectangle);
                return path;
            }

            path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180f, 90f);
            path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270f, 90f);
            path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0f, 90f);
            path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        // -------------------------------------------------------------- geometry

        private void ApplySavedPosition()
        {
            if (_settings.HasPosition && IsPositionUsable(_settings.Left, _settings.Top))
            {
                Location = new Point(_settings.Left, _settings.Top);
                return;
            }
            MoveToDefaultPosition();
        }

        private bool IsPositionUsable(int left, int top)
        {
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            Rectangle candidate = new Rectangle(left, top, Width, Height);
            Rectangle intersection = Rectangle.Intersect(virtualScreen, candidate);
            return intersection.Width >= (int)(60 * _scale) && intersection.Height >= (int)(24 * _scale);
        }

        private void MoveToDefaultPosition()
        {
            Rectangle workingArea = Screen.PrimaryScreen.WorkingArea;
            int margin = (int)Math.Round(24 * _scale);
            int left = workingArea.Right - Width - margin;
            int top = workingArea.Bottom - Height - margin;
            left = Math.Max(workingArea.Left, left);
            top = Math.Max(workingArea.Top, top);
            Location = new Point(left, top);
        }

        private void ClampToDesktop()
        {
            Rectangle virtualScreen = SystemInformation.VirtualScreen;
            int x = Location.X;
            int y = Location.Y;

            if (x > virtualScreen.Right - Width)
            {
                x = virtualScreen.Right - Width;
            }
            if (y > virtualScreen.Bottom - Height)
            {
                y = virtualScreen.Bottom - Height;
            }
            if (x < virtualScreen.Left)
            {
                x = virtualScreen.Left;
            }
            if (y < virtualScreen.Top)
            {
                y = virtualScreen.Top;
            }

            if (x != Location.X || y != Location.Y)
            {
                Location = new Point(x, y);
            }
        }

        // ---------------------------------------------------------------- click-through

        private void ApplyClickThrough(bool locked)
        {
            if (!IsHandleCreated)
            {
                return;
            }

            int style = NativeMethods.GetWindowLong(Handle, NativeMethods.GWL_EXSTYLE);
            if (locked)
            {
                style |= NativeMethods.WS_EX_TRANSPARENT;
            }
            else
            {
                style &= ~NativeMethods.WS_EX_TRANSPARENT;
            }
            NativeMethods.SetWindowLong(Handle, NativeMethods.GWL_EXSTYLE, style);
            NativeMethods.SetWindowPos(
                Handle,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE |
                NativeMethods.SWP_NOSIZE |
                NativeMethods.SWP_NOZORDER |
                NativeMethods.SWP_NOACTIVATE |
                NativeMethods.SWP_FRAMECHANGED);

            if (!locked && !_dragging && !_resizing)
            {
                Cursor = Cursors.Default;
            }
        }

        private void RegisterUnlockHotKey()
        {
            if (_hotKeyRegistered || !IsHandleCreated)
            {
                return;
            }

            _hotKeyRegistered = TryRegisterHotKey(HotKeyId, Keys.L, "Ctrl+Alt+L");
            _visibleHotKeyRegistered = TryRegisterHotKey(HotKeyToggleVisibleId, Keys.H, "Ctrl+Alt+H");
        }

        private bool TryRegisterHotKey(int id, Keys key, string name)
        {
            bool ok;
            try
            {
                ok = NativeMethods.RegisterHotKey(
                    Handle,
                    id,
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                    (uint)key);
            }
            catch
            {
                ok = false;
            }

            if (!ok)
            {
                Program.LogError(new InvalidOperationException(
                    name + " is already taken by another application; the tray menu still works."));
            }
            return ok;
        }

        private void UnregisterUnlockHotKey()
        {
            if (!IsHandleCreated)
            {
                return;
            }

            if (_hotKeyRegistered)
            {
                try
                {
                    NativeMethods.UnregisterHotKey(Handle, HotKeyId);
                }
                catch
                {
                }
                _hotKeyRegistered = false;
            }

            if (_visibleHotKeyRegistered)
            {
                try
                {
                    NativeMethods.UnregisterHotKey(Handle, HotKeyToggleVisibleId);
                }
                catch
                {
                }
                _visibleHotKeyRegistered = false;
            }
        }

        // ---------------------------------------------------------------- menu

        private void BuildMenu()
        {
            _menu = new ContextMenuStrip();
            _menu.Opening += OnMenuOpening;
            _menu.Opened += OnMenuOpened;
            _menu.Closed += OnMenuClosed;

            _showItem = new ToolStripMenuItem(Strings.MenuHide);
            _showItem.Click += delegate { ToggleVisible(); };
            _menu.Items.Add(_showItem);

            _rowsItem = new ToolStripMenuItem(Strings.MenuRows);
            _rowsItem.ToolTipText = Strings.MenuRowsTip;
            _rowsItem.Click += delegate
            {
                // Show the dialog after the drop-down has closed, otherwise its modal
                // loop would run inside the menu's own message loop.
                BeginInvoke(new MethodInvoker(ShowRowSettingsDialog));
            };
            _menu.Items.Add(_rowsItem);

            _menu.Items.Add(new ToolStripSeparator());

            _appearanceItem = new ToolStripMenuItem(Strings.MenuAppearance);
            _appearanceItem.ToolTipText = Strings.MenuAppearanceTip;
            _appearanceItem.Click += delegate
            {
                BeginInvoke(new MethodInvoker(ShowAppearanceDialog));
            };
            _menu.Items.Add(_appearanceItem);

            _languageItem = new ToolStripMenuItem(Strings.MenuLanguage);
            _languageItem.ToolTipText = Strings.LanguageMenuTip;
            _languageChineseItem = new ToolStripMenuItem(Strings.LanguageChinese);
            _languageChineseItem.Click += delegate { SetLanguage(UiLanguage.Chinese); };
            _languageEnglishItem = new ToolStripMenuItem(Strings.LanguageEnglish);
            _languageEnglishItem.Click += delegate { SetLanguage(UiLanguage.English); };
            _languageItem.DropDownItems.Add(_languageChineseItem);
            _languageItem.DropDownItems.Add(_languageEnglishItem);
            _menu.Items.Add(_languageItem);

            _resetSizeItem = new ToolStripMenuItem(Strings.MenuResetSize);
            _resetSizeItem.Click += delegate { ResetSize(); };
            _menu.Items.Add(_resetSizeItem);

            _menu.Items.Add(new ToolStripSeparator());

            _lockItem = new ToolStripMenuItem(Strings.MenuLock);
            _lockItem.Click += delegate { SetLocked(!_locked, true); };
            _menu.Items.Add(_lockItem);

            _topMostItem = new ToolStripMenuItem(Strings.MenuTopMost);
            _topMostItem.Click += delegate { SetTopMost(!_topMost); };
            _menu.Items.Add(_topMostItem);

            _autoStartItem = new ToolStripMenuItem(Strings.MenuAutoStart);
            _autoStartItem.Click += delegate { ToggleAutoStart(); };
            _menu.Items.Add(_autoStartItem);

            _menu.Items.Add(new ToolStripSeparator());

            _resetItem = new ToolStripMenuItem(Strings.MenuResetPosition);
            _resetItem.Click += delegate { ResetPosition(); };
            _menu.Items.Add(_resetItem);

            _exitItem = new ToolStripMenuItem(Strings.MenuExit);
            _exitItem.Click += delegate { Close(); };
            _menu.Items.Add(_exitItem);

            ContextMenuStrip = _menu;
        }

        private void OnMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            UpdateMenuState();
        }

        private void UpdateMenuState()
        {
            _showItem.Text = Visible ? Strings.MenuHide : Strings.MenuShow;
            _rowsItem.Text = Strings.MenuRows;
            _rowsItem.ToolTipText = Strings.MenuRowsTip;
            _appearanceItem.Text = Strings.MenuAppearance;
            _appearanceItem.ToolTipText = Strings.MenuAppearanceTip;
            _languageItem.Text = Strings.MenuLanguage;
            _languageItem.ToolTipText = Strings.LanguageMenuTip;
            _languageChineseItem.Checked = Strings.Language == UiLanguage.Chinese;
            _languageEnglishItem.Checked = Strings.Language == UiLanguage.English;
            _resetSizeItem.Text = Strings.MenuResetSize;
            _lockItem.Checked = _locked;
            _lockItem.Text = _locked ? Strings.MenuUnlock : Strings.MenuLock;
            _topMostItem.Checked = TopMost;
            _topMostItem.Text = Strings.MenuTopMost;
            _autoStartItem.Text = Strings.MenuAutoStart;
            _resetItem.Text = Strings.MenuResetPosition;
            _exitItem.Text = Strings.MenuExit;

            try
            {
                _autoStartItem.Checked = IsAutoStartEnabled();
            }
            catch
            {
                _autoStartItem.Checked = false;
            }
        }


        /// <summary>Switches the UI language and persists the choice.</summary>
        private void SetLanguage(UiLanguage language)
        {
            if (_settings.Language == language && Strings.Language == language)
            {
                return;
            }

            _settings.Language = language;
            Strings.SetLanguage(language);
            UpdateMenuState();
            UpdateTrayText();
            Render();
            SaveState();
        }
        private void OnMenuOpened(object sender, EventArgs e)
        {
            _menuOpenedTick = Environment.TickCount;
            if (_menuWatchdog == null)
            {
                _menuWatchdog = new Timer();
                _menuWatchdog.Interval = 30;
                _menuWatchdog.Tick += OnMenuWatchdogTick;
            }
            _menuWatchdog.Start();
        }

        private void OnMenuClosed(object sender, ToolStripDropDownClosedEventArgs e)
        {
            StopMenuWatchdog();
        }

        private void StopMenuWatchdog()
        {
            if (_menuWatchdog != null)
            {
                _menuWatchdog.Stop();
            }
        }

        /// <summary>
        /// A menu shown from this non-activating tool window does not always receive the click
        /// that lands outside it (the click can go straight to another application), so the
        /// button state is polled while the menu is open. A real user click is far slower than
        /// the poll interval, so this only ever sees the same click the menu would have seen.
        /// </summary>
        private void OnMenuWatchdogTick(object sender, EventArgs e)
        {
            if (_menu == null || !_menu.Visible)
            {
                StopMenuWatchdog();
                return;
            }

            // Ignore the button press that opened the menu.
            if (unchecked(Environment.TickCount - _menuOpenedTick) < 300)
            {
                return;
            }

            if (Control.MouseButtons == MouseButtons.None)
            {
                return;
            }

            if (IsInsideMenuTree(Control.MousePosition))
            {
                return;
            }

            try
            {
                _menu.Close(ToolStripDropDownCloseReason.AppClicked);
            }
            catch
            {
            }
        }

        /// <summary>
        /// The menu plus any open submenu: a drop-down is its own window, so its bounds are
        /// outside the parent menu's rectangle.
        /// </summary>
        private bool IsInsideMenuTree(Point screenPoint)
        {
            if (_menu == null)
            {
                return false;
            }
            if (_menu.Visible && _menu.Bounds.Contains(screenPoint))
            {
                return true;
            }
            for (int i = 0; i < _menu.Items.Count; i++)
            {
                ToolStripMenuItem item = _menu.Items[i] as ToolStripMenuItem;
                if (item != null && item.DropDown.Visible && item.DropDown.Bounds.Contains(screenPoint))
                {
                    return true;
                }
            }
            return false;
        }

        // ---------------------------------------------------------------- appearance

        private int CurrentSizePercent
        {
            get { return WidgetGeometry.PercentForHeight(Height, _dpiScale, LogicalHeight, 60, 250); }
        }

        internal void ShowAppearanceDialog()
        {
            int originalBackground = _settings.BackgroundOpacity;
            int originalText = _settings.TextOpacity;
            int originalPercent = CurrentSizePercent;

            using (AppearanceForm dialog = new AppearanceForm(
                originalBackground,
                originalText,
                originalPercent,
                _topMost,
                delegate (int background, int text, int percent)
                {
                    ApplyAppearance(background, text, percent, false);
                }))
            {
                DialogResult result = dialog.ShowDialog();
                if (result == DialogResult.OK)
                {
                    ApplyAppearance(dialog.BackgroundOpacity, dialog.TextOpacity, dialog.SizePercent, true);
                }
                else
                {
                    ApplyAppearance(originalBackground, originalText, originalPercent, true);
                }
            }
        }

        private void ApplyAppearance(int backgroundOpacity, int textOpacity, int sizePercent, bool persist)
        {
            _settings.BackgroundOpacity = Settings.Clamp(backgroundOpacity, 0, 100);
            _settings.TextOpacity = Settings.Clamp(textOpacity, 0, 100);

            if (sizePercent > 0)
            {
                Size target = WidgetGeometry.SizeForPercent(
                    sizePercent,
                    _dpiScale,
                    Width,
                    Height,
                    LogicalHeight,
                    MinPixelWidth,
                    MaxPixelWidth,
                    MinPixelHeight,
                    MaxPixelHeight);

                if (target.Width != Width || target.Height != Height)
                {
                    Point center = new Point(Left + Width / 2, Top + Height / 2);
                    Size = target;
                    Location = new Point(center.X - Width / 2, center.Y - Height / 2);
                    ClampToDesktop();
                }
            }

            Render();
            if (persist)
            {
                SaveState();
            }
        }

        private void ResetSize()
        {
            int width = Settings.Clamp(
                (int)Math.Round(Settings.DefaultWidth * _dpiScale),
                MinPixelWidth,
                MaxPixelWidth);
            int height = Settings.Clamp(
                (int)Math.Round(LogicalHeight * _dpiScale),
                MinPixelHeight,
                MaxPixelHeight);

            Point center = new Point(Left + Width / 2, Top + Height / 2);
            Size = new Size(width, height);
            Location = new Point(center.X - Width / 2, center.Y - Height / 2);
            ClampToDesktop();
            Render();
            SaveState();
        }

        // ---------------------------------------------------------------- rows

        internal void ShowRowSettingsDialog()
        {
            using (RowSettingsForm dialog = new RowSettingsForm(SpeedRows.Clone(_rows), _settings.ShowOverallGraph, _topMost))
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    return;
                }
                ApplyDisplayConfig(dialog.Rows, dialog.ShowOverallGraph);
            }
        }

        /// <summary>
        /// Commits a new row/header configuration, keeping the current zoom so the text does not
        /// jump: the window grows or shrinks by exactly the height the new content needs.
        /// </summary>
        private void ApplyDisplayConfig(IList<SpeedRow> rows, bool showOverallGraph)
        {
            float logicalOld = LogicalHeight;
            float zoom = 1f;
            if (logicalOld > 0f && _dpiScale > 0f && Height > 0)
            {
                zoom = Height / (logicalOld * _dpiScale);
            }

            _settings.ShowOverallGraph = showOverallGraph;
            _settings.SetRows(rows);

            _rows.Clear();
            _rows.AddRange(SpeedRows.Clone(_settings.Rows));
            SpeedRows.Normalize(_rows);

            RefreshAdapters();
            RebuildRowStates();

            int target = (int)Math.Round(LogicalHeight * _dpiScale * zoom);
            target = Settings.Clamp(target, MinPixelHeight, MaxPixelHeight);
            if (target != Height)
            {
                Size = new Size(Width, target);
            }

            ClampToDesktop();
            UpdateScale();
            Render();
            SaveState();
        }

        // ---------------------------------------------------------------- state

        private void SetLocked(bool locked, bool notify)
        {
            if (_locked == locked)
            {
                return;
            }

            _locked = locked;
            _settings.Locked = locked;
            ApplyClickThrough(locked);
            SaveState();

            if (notify && _tray != null)
            {
                try
                {
                    if (locked)
                    {
                        _tray.ShowBalloonTip(
                            4000,
                            Strings.BalloonLockedTitle,
                            Strings.BalloonLockedText,
                            ToolTipIcon.Info);
                    }
                    else
                    {
                        _tray.ShowBalloonTip(
                            3000,
                            Strings.BalloonUnlockedTitle,
                            Strings.BalloonUnlockedText,
                            ToolTipIcon.Info);
                    }
                }
                catch
                {
                }
            }
        }

        private void SetTopMost(bool topMost)
        {
            _topMost = topMost;
            TopMost = topMost;
            ApplyClickThrough(_locked);
            _settings.TopMost = topMost;
            SaveState();
        }

        private void ResetPosition()
        {
            MoveToDefaultPosition();
            if (!Visible)
            {
                ShowWidget();
            }
            SaveState();
        }

        private void ToggleVisible()
        {
            if (Visible)
            {
                Hide();
                return;
            }
            ShowWidget();
        }

        private void ShowWidget()
        {
            Show();
            TopMost = _topMost;
            ApplyClickThrough(_locked);
            Render();
        }

        private void ToggleAutoStart()
        {
            try
            {
                bool enabled = IsAutoStartEnabled();
                SetAutoStart(!enabled);
                _autoStartItem.Checked = !enabled;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    Strings.AutoStartFailed + Environment.NewLine + ex.Message,
                    Strings.MessageBoxTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private static bool IsAutoStartEnabled()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
            {
                if (key == null)
                {
                    return false;
                }
                object value = key.GetValue(RunValueName);
                if (value == null)
                {
                    return false;
                }
                string expected = "\"" + Application.ExecutablePath + "\"";
                return string.Equals(value.ToString(), expected, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static void SetAutoStart(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Cannot open the current user Run key.");
                }

                if (enabled)
                {
                    key.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\"", RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(RunValueName, false);
                }
            }
        }

        private void SaveState()
        {
            if (!_positionApplied)
            {
                return;
            }

            try
            {
                _settings.HasPosition = true;
                _settings.Left = Location.X;
                _settings.Top = Location.Y;
                _settings.TopMost = TopMost;
                _settings.Locked = _locked;

                float dpi = _dpiScale > 0 ? _dpiScale : 1f;
                _settings.Width = Settings.Clamp((int)Math.Round(Width / dpi), Settings.MinWidth, Settings.MaxWidth);
                _settings.Height = Settings.Clamp((int)Math.Round(Height / dpi), Settings.MinHeight, Settings.MaxHeight);
                _settings.SetRows(_rows);

                _settings.Save();
            }
            catch (Exception ex)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    Program.LogError(ex);
                }
            }
        }

        // ---------------------------------------------------------------- tray

        private void CreateTrayIcon()
        {
            _trayIconHandle = BuildTrayIconHandle();
            _trayIcon = Icon.FromHandle(_trayIconHandle);

            _tray = new NotifyIcon();
            _tray.Icon = _trayIcon;
            _tray.Text = Strings.TrayName;
            _tray.Visible = true;
            _tray.ContextMenuStrip = _menu;
            _tray.MouseClick += OnTrayMouseClick;
        }

        private static IntPtr BuildTrayIconHandle()
        {
            using (Bitmap bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (GraphicsPath path = CreateRoundedPath(new RectangleF(1, 1, 30, 30), 8f))
                using (SolidBrush background = new SolidBrush(Color.FromArgb(30, 36, 48)))
                using (Pen border = new Pen(Color.FromArgb(90, 255, 255, 255), 1f))
                {
                    g.FillPath(background, path);
                    g.DrawPath(border, path);
                }

                using (Pen down = new Pen(WidgetTheme.DarkBackground.DownColor, 2.4f))
                {
                    down.StartCap = LineCap.Round;
                    down.EndCap = LineCap.Round;
                    down.LineJoin = LineJoin.Round;
                    g.DrawLine(down, 11f, 7f, 11f, 21f);
                    g.DrawLine(down, 7f, 17f, 11f, 21f);
                    g.DrawLine(down, 15f, 17f, 11f, 21f);
                }

                using (Pen up = new Pen(WidgetTheme.DarkBackground.UpColor, 2.4f))
                {
                    up.StartCap = LineCap.Round;
                    up.EndCap = LineCap.Round;
                    up.LineJoin = LineJoin.Round;
                    g.DrawLine(up, 21f, 25f, 21f, 11f);
                    g.DrawLine(up, 17f, 15f, 21f, 11f);
                    g.DrawLine(up, 25f, 15f, 21f, 11f);
                }

                return bitmap.GetHicon();
            }
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleVisible();
            }
        }

        private void UpdateTrayText()
        {
            if (_tray == null)
            {
                return;
            }

            string text;
            if (SpeedRows.NothingSelected(_rows))
            {
                text = Strings.TrayNoAdapters;
            }
            else if (_hasError)
            {
                text = Strings.TrayReadFailed;
            }
            else
            {
                text = "\u2193 " + _overallDownText + "  \u2191 " + _overallUpText;
            }

            if (text.Length > 63)
            {
                text = text.Substring(0, 63);
            }

            try
            {
                _tray.Text = text;
            }
            catch
            {
            }
        }
    }
}