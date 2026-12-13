using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Security.Principal;
using DropWipe.App.Controls;
using DropWipe.App.Interop;
using DropWipe.App.Theme;
using DropWipe.App.Views;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;
using DropWipe.Core.Settings;
using CaptionButton = DropWipe.App.Controls.CaptionButton;

namespace DropWipe.App;

public sealed class MainForm : Form
{
    private const int LogicalWidth = 340;
    private const int LogicalCompactHeight = 260;
    private const int LogicalSettingsHeight = 460;

    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly uint _activateMessage;
    private readonly bool _isElevated;

    private readonly CaptionButton _btnPin;
    private readonly CaptionButton _btnSettings;
    private readonly CaptionButton _btnMinimize;
    private readonly CaptionButton _btnClose;
    private readonly ToolTip _titleToolTip;
    private readonly SegmentedControl _modeSwitch;
    private readonly FileModeView _fileView;
    private readonly DriveModeView _driveView;
    private readonly SettingsView _settingsView;

    private readonly System.Windows.Forms.Timer _heightAnimTimer;
    private int _animStartH;
    private int _animTargetH;
    private long _animStartTicks;

    private bool _settingsOpen;
    private bool _isBusy;
    private bool _closeAfterStop;
    private WipeMode _currentMode;

    public MainForm(AppSettings settings, SettingsStore store, uint activateMessage)
    {
        _settings = settings;
        _store = store;
        _activateMessage = activateMessage;
        _currentMode = settings.LastMode;
        _isElevated = CheckIsElevated();

        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);

        Text = "DropWipe";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = true;
        KeyPreview = true;
        TopMost = settings.AlwaysOnTop;
        Icon = CreateAppIcon(ThemeManager.Current);

        _btnPin = new CaptionButton
        {
            Icon = CaptionIcon.Pin,
            IsToggled = settings.AlwaysOnTop,
            UseAccentWhenToggled = true,
            AccessibleName = "항상 위에 표시"
        };
        _btnPin.Click += (_, _) => SetAlwaysOnTop(!_settings.AlwaysOnTop);

        _btnSettings = new CaptionButton { Icon = CaptionIcon.Settings, AccessibleName = "환경설정" };
        _btnSettings.Click += (_, _) => ToggleSettings();

        _btnMinimize = new CaptionButton { Icon = CaptionIcon.Minimize, AccessibleName = "최소화" };
        _btnMinimize.Click += (_, _) => WindowState = FormWindowState.Minimized;

        _btnClose = new CaptionButton { Icon = CaptionIcon.Close, IsCloseButton = true, AccessibleName = "닫기" };
        _btnClose.Click += (_, _) => Close();

        _titleToolTip = new ToolTip { AutoPopDelay = 5000, InitialDelay = 400 };
        _titleToolTip.SetToolTip(_btnPin, "항상 위에 표시 (Ctrl+T)");
        _titleToolTip.SetToolTip(_btnSettings, "환경설정 (Ctrl+,)");

        _modeSwitch = new SegmentedControl { SelectedMode = _currentMode };
        _modeSwitch.ModeChanged += (_, mode) => SwitchMode(mode);

        _fileView = new FileModeView(_settings, _store, _isElevated);
        _fileView.BusyStateChanged += (_, busy) => OnBusyChanged(busy);

        _driveView = new DriveModeView(_settings, _store);
        _driveView.BusyStateChanged += (_, busy) => OnBusyChanged(busy);

        _settingsView = new SettingsView(_settings, _store, _isElevated) { Visible = false };
        _settingsView.CloseRequested += (_, _) => SetSettingsOpen(false);
        _settingsView.SettingsUpdated += (_, _) => OnSettingsUpdated();
        _settingsView.RelaunchAsAdminRequested += (_, _) => RelaunchAsAdministrator();
        _settingsView.RelaunchAsAdminRequested += (_, _) => RelaunchAsAdministrator();

        Controls.AddRange([
            _btnPin,
            _btnSettings,
            _btnMinimize,
            _btnClose,
            _modeSwitch,
            _fileView,
            _driveView,
            _settingsView
        ]);

        _heightAnimTimer = new System.Windows.Forms.Timer { Interval = 15 };
        _heightAnimTimer.Tick += OnHeightAnimTick;

        ThemeManager.ThemeChanged += (_, _) => ApplyTheme();
        AppLocalizer.LanguageChanged += OnLanguageChanged;

        ApplyInitialBounds();
        UpdateModeVisibility();
        LayoutControls();
        ApplyTheme();
        ApplyLocalization();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            AppLocalizer.LanguageChanged -= OnLanguageChanged;
        }
        base.Dispose(disposing);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
            BeginInvoke(ApplyLocalization);
        else
            ApplyLocalization();
    }

    public void ApplyLocalization()
    {
        _btnPin.AccessibleName = AppLocalizer.T("항상 위에 표시", "Always on top", "始终置顶", "永遠在最上層", "常に手前に表示", "Immer im Vordergrund");
        _btnSettings.AccessibleName = AppLocalizer.T("환경설정", "Settings", "设置", "設定", "設定", "Einstellungen");
        _btnMinimize.AccessibleName = AppLocalizer.T("최소화", "Minimize", "最小化", "最小化", "最小化", "Minimieren");
        _btnClose.AccessibleName = AppLocalizer.T("닫기", "Close", "关闭", "關閉", "閉じる", "Schließen");

        _titleToolTip.SetToolTip(_btnPin, AppLocalizer.T("항상 위에 표시 (Ctrl+T)", "Always on top (Ctrl+T)", "始终置顶 (Ctrl+T)", "永遠在最上層 (Ctrl+T)", "常に手前に表示 (Ctrl+T)", "Immer im Vordergrund (Strg+T)"));
        _titleToolTip.SetToolTip(_btnSettings, AppLocalizer.T("환경설정 (Ctrl+,)", "Settings (Ctrl+,)", "设置 (Ctrl+,)", "設定 (Ctrl+,)", "設定 (Ctrl+,)", "Einstellungen (Strg+,)"));

        _modeSwitch.Invalidate();
        _fileView.ApplyLocalization();
        _driveView.ApplyLocalization();
        _settingsView.ApplyLocalization();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= NativeMethods.WS_MINIMIZEBOX | NativeMethods.WS_SYSMENU;
            cp.ClassStyle |= NativeMethods.CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemeManager.ApplyWindowFrame(this);
        var margins = new NativeMethods.MARGINS { cxLeftWidth = 1, cxRightWidth = 1, cyTopHeight = 1, cyBottomHeight = 1 };
        NativeMethods.DwmExtendFrameIntoClientArea(Handle, ref margins);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyInitialBounds();
        LayoutControls();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        int targetH = _settingsOpen ? LogicalSettingsHeight : LogicalCompactHeight;
        Size = new Size(UiScale.Px(this, LogicalWidth), UiScale.Px(this, targetH));
        LayoutControls();
        ApplyTheme();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == _activateMessage && _activateMessage != 0)
        {
            if (NativeMethods.IsIconic(Handle))
                NativeMethods.ShowWindow(Handle, NativeMethods.SW_RESTORE);
            NativeMethods.SetForegroundWindow(Handle);
            Activate();
            return;
        }

        if (m.Msg == NativeMethods.WM_DEVICECHANGE)
        {
            int evt = m.WParam.ToInt32();
            if (evt is NativeMethods.DBT_DEVICEARRIVAL or NativeMethods.DBT_DEVICEREMOVECOMPLETE or NativeMethods.DBT_DEVNODES_CHANGED)
            {
                BeginInvoke(() => _driveView.RefreshDrives());
            }
        }

        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int titleH = UiScale.Px(this, 36f);
        if (e.Button == MouseButtons.Left && e.Y <= titleH && e.X < _btnPin.Left)
        {
            NativeMethods.ReleaseCapture();
            NativeMethods.SendMessageW(Handle, NativeMethods.WM_NCLBUTTONDOWN, NativeMethods.HTCAPTION, 0);
        }
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        if (WindowState == FormWindowState.Normal && !_heightAnimTimer.Enabled)
        {
            _settings.WindowX = Left;
            _settings.WindowY = Top;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Control && e.KeyCode is Keys.D1 or Keys.NumPad1)
        {
            if (!_isBusy)
            {
                if (_settingsOpen) SetSettingsOpen(false);
                SwitchMode(WipeMode.File);
            }
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode is Keys.D2 or Keys.NumPad2)
        {
            if (!_isBusy)
            {
                if (_settingsOpen) SetSettingsOpen(false);
                SwitchMode(WipeMode.Drive);
            }
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.Tab)
        {
            if (!_isBusy && !_settingsOpen)
            {
                SwitchMode(_currentMode == WipeMode.File ? WipeMode.Drive : WipeMode.File);
            }
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.Oemcomma)
        {
            ToggleSettings();
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.T)
        {
            SetAlwaysOnTop(!_settings.AlwaysOnTop);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Escape)
        {
            if (_settingsOpen)
            {
                SetSettingsOpen(false);
                e.Handled = true;
            }
            else if (_isBusy)
            {
                if (_currentMode == WipeMode.File) _fileView.RequestStop();
                else _driveView.RequestStop();
                e.Handled = true;
            }
        }
        else if (e.Control && e.KeyCode == Keys.V)
        {
            if (!_settingsOpen && _currentMode == WipeMode.File && Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                var list = new List<string>(files.Count);
                foreach (string? f in files)
                {
                    if (!string.IsNullOrEmpty(f)) list.Add(f);
                }
                if (list.Count > 0)
                {
                    _fileView.HandlePaths(list);
                    e.Handled = true;
                }
            }
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_isBusy && !_closeAfterStop && e.CloseReason == CloseReason.UserClosing)
        {
            var res = MessageBox.Show(
                this,
                AppLocalizer.T(
                    "지금 중지할까요? 이미 지운 항목은 되돌릴 수 없습니다",
                    "Stop now? Items already wiped cannot be recovered.",
                    "立即停止吗？已擦除的项目无法恢复。",
                    "立即停止嗎？已抹除的項目無法復原。",
                    "今すぐ停止しますか？すでに消去された項目は元に戻せません。",
                    "Jetzt stoppen? Bereits gelöschte Elemente können nicht wiederhergestellt werden."),
                "DropWipe",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (res != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        if (_isBusy)
        {
            // Windows shutdown/restart/sign-out: hold it back and show why on the shutdown screen.
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                NativeMethods.ShutdownBlockReasonCreate(Handle, AppLocalizer.T(
                    "작업을 중지하고 임시 파일을 정리하는 중입니다",
                    "Stopping and cleaning up temporary files",
                    "正在停止并清理临时文件",
                    "正在停止並清理暫存檔案",
                    "停止して一時ファイルを削除しています",
                    "Wird gestoppt, temporäre Dateien werden bereinigt"));
            }

            // Stop the job but keep the process alive until it has deleted its temp files
            // (~DropWipe.tmp); OnBusyChanged(false) closes the window afterwards.
            _closeAfterStop = true;
            if (_currentMode == WipeMode.File) _fileView.RequestStop();
            else _driveView.RequestStop();
            e.Cancel = true;
            return;
        }

        if (WindowState == FormWindowState.Normal)
        {
            _settings.WindowX = Left;
            _settings.WindowY = Top;
        }
        _store.Save(_settings);

        NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
        base.OnFormClosing(e);
    }

    private void ApplyInitialBounds()
    {
        int w = UiScale.Px(this, LogicalWidth);
        int h = UiScale.Px(this, LogicalCompactHeight);
        Size = new Size(w, h);

        if (_settings.WindowX is { } sx && _settings.WindowY is { } sy)
        {
            var candidate = new Rectangle(sx, sy, w, h);
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(candidate)))
            {
                Location = new Point(sx, sy);
                return;
            }
        }

        // Spec 6.1: Bottom-right of primary working area inset by 24 px
        Rectangle work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        int inset = UiScale.Px(this, 24f);
        Location = new Point(work.Right - w - inset, work.Bottom - h - inset);
    }

    public WipeMode CurrentMode => _currentMode;

    public void SwitchMode(WipeMode mode)
    {
        if (_isBusy || _currentMode == mode) return;
        _currentMode = mode;
        _modeSwitch.SelectedMode = mode;
        _settings.LastMode = mode;

        UpdateModeVisibility();
        if (mode == WipeMode.Drive)
            _driveView.RefreshDrives();

        try
        {
            _store.Save(_settings);
        }
        catch
        {
            // Mode switch in UI must succeed even if settings persistence fails.
        }
    }

    private void ToggleSettings() => SetSettingsOpen(!_settingsOpen);

    private void SetSettingsOpen(bool open)
    {
        if (_settingsOpen == open) return;
        _settingsOpen = open;
        _btnSettings.IsToggled = open;

        int targetH = UiScale.Px(this, open ? LogicalSettingsHeight : LogicalCompactHeight);

        if (open)
        {
            // Keep window within screen working area if expanding near bottom edge
            Rectangle work = Screen.FromControl(this).WorkingArea;
            if (Top + targetH > work.Bottom)
            {
                Top = Math.Max(work.Top, work.Bottom - targetH);
            }
        }

        UpdateModeVisibility();

        if (ThemeManager.AnimationsEnabled)
        {
            _animStartH = Height;
            _animTargetH = targetH;
            _animStartTicks = Environment.TickCount64;
            _heightAnimTimer.Start();
        }
        else
        {
            _heightAnimTimer.Stop();
            Height = targetH;
            LayoutControls();
        }
    }

    private void OnHeightAnimTick(object? sender, EventArgs e)
    {
        const double durationMs = 150.0;
        double elapsed = Environment.TickCount64 - _animStartTicks;
        double t = Math.Clamp(elapsed / durationMs, 0.0, 1.0);
        // Cubic ease-out
        double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

        int nextH = (int)Math.Round(_animStartH + (_animTargetH - _animStartH) * eased);
        Height = nextH;
        LayoutControls();

        if (t >= 1.0)
        {
            _heightAnimTimer.Stop();
            Height = _animTargetH;
            LayoutControls();
        }
    }

    private void UpdateModeVisibility()
    {
        _settingsView.Visible = _settingsOpen;
        _modeSwitch.Visible = !_settingsOpen;
        _fileView.Visible = !_settingsOpen && _currentMode == WipeMode.File;
        _driveView.Visible = !_settingsOpen && _currentMode == WipeMode.Drive;
    }

    private void OnBusyChanged(bool busy)
    {
        _isBusy = busy;
        _modeSwitch.IsLocked = busy;

        if (busy)
        {
            // FR-07: Prevent system sleep while wiping
            NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED);
        }
        else
        {
            NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);

            if (_closeAfterStop)
            {
                NativeMethods.ShutdownBlockReasonDestroy(Handle);
                BeginInvoke(Close);
            }
        }
    }

    public void SetAlwaysOnTop(bool enabled)
    {
        _settings.AlwaysOnTop = enabled;
        TopMost = enabled;
        _btnPin.IsToggled = enabled;
        _settingsView.SyncAlwaysOnTop(enabled);

        try
        {
            _store.Save(_settings);
        }
        catch { }
    }

    private void OnSettingsUpdated()
    {
        TopMost = _settings.AlwaysOnTop;
        _btnPin.IsToggled = _settings.AlwaysOnTop;
        _fileView.UpdateSettings(_settings);
        _driveView.UpdateSettings(_settings);
    }

    private void RelaunchAsAdministrator()
    {
        if (_isElevated || _isBusy) return;

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath)) return;

        if (WindowState == FormWindowState.Normal)
        {
            _settings.WindowX = Left;
            _settings.WindowY = Top;
        }
        _store.Save(_settings);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--relaunch",
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Environment.CurrentDirectory
            };
            Process.Start(psi);
            Close();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User cancelled UAC prompt; keep current instance running.
        }
        catch
        {
            // Ignore relaunch failure and keep current instance running.
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutControls();
    }

    private void LayoutControls()
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;

        int titleH = UiScale.Px(this, 36f);
        int btnSz = titleH;
        _btnClose.Bounds = new Rectangle(w - btnSz, 0, btnSz, titleH);
        _btnMinimize.Bounds = new Rectangle(_btnClose.Left - btnSz, 0, btnSz, titleH);
        _btnSettings.Bounds = new Rectangle(_btnMinimize.Left - btnSz, 0, btnSz, titleH);
        _btnPin.Bounds = new Rectangle(_btnSettings.Left - btnSz, 0, btnSz, titleH);

        int segW = UiScale.Px(this, 196f);
        int segH = UiScale.Px(this, 30f);
        int segY = UiScale.Px(this, 44f);
        _modeSwitch.Bounds = new Rectangle((w - segW) / 2, segY, segW, segH);

        int padX = UiScale.Px(this, 16f);
        int padBottom = UiScale.Px(this, 16f);
        int bodyY = UiScale.Px(this, 84f);
        int bodyW = Math.Max(40, w - padX * 2);
        int bodyH = Math.Max(40, h - bodyY - padBottom);

        _fileView.Bounds = new Rectangle(padX, bodyY, bodyW, bodyH);
        _driveView.Bounds = new Rectangle(padX, bodyY, bodyW, bodyH);

        int settingsH = Math.Max(40, h - titleH - padBottom);
        _settingsView.Bounds = new Rectangle(padX, titleH, bodyW, settingsH);
    }

    private void ApplyTheme()
    {
        var theme = ThemeManager.Current;
        BackColor = theme.Background;
        ForeColor = theme.TextPrimary;
        Icon = CreateAppIcon(theme);
        ThemeManager.ApplyWindowFrame(this);

        _btnPin.Invalidate();
        _btnSettings.Invalidate();
        _btnMinimize.Invalidate();
        _btnClose.Invalidate();
        _modeSwitch.Invalidate();
        _fileView.ApplyTheme();
        _driveView.ApplyTheme();
        _settingsView.ApplyTheme();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using (var bg = new SolidBrush(theme.Background))
            g.FillRectangle(bg, ClientRectangle);

        // 1px outer frame border matching design
        using (var borderPen = new Pen(theme.Border, 1f))
            g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);

        // Titlebar icon (16x16 at x=12, vertically centered in 36px) + title text
        int titleH = UiScale.Px(this, 36f);
        int iconSz = UiScale.Px(this, 16f);
        int iconX = UiScale.Px(this, 12f);
        int iconY = (titleH - iconSz) / 2;
        DrawLogoGlyph(g, new RectangleF(iconX, iconY, iconSz, iconSz), theme);

        int textX = iconX + iconSz + UiScale.Px(this, 8f);
        int textW = Math.Max(40, _btnPin.Left - textX - 4);
        using var titleFont = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Bold);
        TextRenderer.DrawText(
            g,
            "DropWipe",
            titleFont,
            new Rectangle(textX, 0, textW, titleH),
            theme.TextPrimary,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
    }

    // Titlebar mark from the design: accent rounded square with three text lines (16-unit viewBox).
    private static void DrawLogoGlyph(Graphics g, RectangleF box, ThemeColors theme)
    {
        float s = box.Width / 16f;
        using (var path = UiScale.CreateRoundedRect(box, 4f * s))
        using (var fill = new SolidBrush(theme.Accent))
            g.FillPath(fill, path);

        using var pen = new Pen(theme.AccentButtonText, 1.4f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, box.X + 4.5f * s, box.Y + 5.2f * s, box.X + 11.5f * s, box.Y + 5.2f * s);
        g.DrawLine(pen, box.X + 4.5f * s, box.Y + 8f * s, box.X + 11.5f * s, box.Y + 8f * s);
        g.DrawLine(pen, box.X + 4.5f * s, box.Y + 10.8f * s, box.X + 8.5f * s, box.Y + 10.8f * s);
    }

    private static Icon CreateAppIcon(ThemeColors theme)
    {
        using var bmp = AppIconRenderer.RenderBitmap(48, includeOuterShadow: true);
        return Icon.FromHandle(bmp.GetHicon());
    }

    private static bool CheckIsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
