using System.Drawing.Drawing2D;
using System.Drawing.Text;
using DropWipe.App.Controls;
using DropWipe.App.Theme;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Localization;
using DropWipe.Core.Settings;
using CaptionButton = DropWipe.App.Controls.CaptionButton;

namespace DropWipe.App.Views;

/// <summary>
/// Inline expanded Settings view (340 x 460 px) matching Settings.dc.html and spec section 7.
/// Saves immediately on every change.
/// </summary>
public sealed class SettingsView : UserControl
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;

    private readonly Panel _headerPanel;
    private readonly CaptionButton _btnBack;
    private readonly Label _lblTitle;
    private readonly Panel _scrollPanel;

    private readonly Label _lblFileAlgTitle;
    private readonly AlgorithmRadioCard _fileAlgCard;
    private readonly Label _lblDriveAlgTitle;
    private readonly ComboBox _cmbDriveAlg;

    private readonly CheckBox _chkSsdLimit;
    private readonly CheckBox _chkNamesAndTimes;
    private readonly CheckBox _chkAds;
    private readonly CheckBox _chkMft;
    private readonly CheckBox _chkTrimAfterDrive;
    private readonly CheckBox _chkLegacy;
    private readonly CheckBox _chkAlwaysOnTop;
    private readonly CheckBox _chkEnableLog;

    private readonly Label _lblMaxConcurrent;
    private readonly NumericUpDown _numMaxConcurrent;
    private readonly Label _lblConcurrencyHint;
    private readonly Label _lblReserve;
    private readonly NumericUpDown _numReserveGb;
    private readonly Label _lblTheme;
    private readonly ComboBox _cmbTheme;
    private readonly Label _lblLanguage;
    private readonly ComboBox _cmbLanguage;
    private readonly AccentButton _btnRunAsAdmin;
    private readonly bool _isElevated;

    private bool _suppressEvents;

    public event EventHandler? CloseRequested;
    public event EventHandler? SettingsUpdated;
    public event EventHandler? RelaunchAsAdminRequested;

    public SettingsView(AppSettings settings, SettingsStore store, bool isElevated = false)
    {
        _settings = settings;
        _store = store;
        _isElevated = isElevated;

        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);

        _headerPanel = new Panel { Dock = DockStyle.Top };
        _btnBack = new CaptionButton
        {
            Glyph = "\uE72B", // Back arrow in Segoe Fluent Icons
            AccessibleName = "뒤로"
        };
        _btnBack.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);

        _lblTitle = new Label
        {
            Text = "환경설정",
            TextAlign = ContentAlignment.MiddleLeft
        };
        _headerPanel.Controls.AddRange([_btnBack, _lblTitle]);

        _scrollPanel = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true
        };

        _lblFileAlgTitle = new Label { Text = "파일 모드 알고리즘", AutoSize = false };
        _fileAlgCard = new AlgorithmRadioCard();
        _fileAlgCard.SelectedAlgorithmChanged += (_, id) =>
        {
            if (_suppressEvents) return;
            _settings.FileAlgorithmId = id;
            SaveAndNotify();
        };

        _lblDriveAlgTitle = new Label { Text = "드라이브 모드 알고리즘", AutoSize = false };
        _cmbDriveAlg = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "드라이브 모드 알고리즘"
        };
        _cmbDriveAlg.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            if (_cmbDriveAlg.SelectedItem is AlgComboItem item)
            {
                _settings.DriveAlgorithmId = item.Algorithm.Id;
                SaveAndNotify();
            }
        };

        _chkNamesAndTimes = CreateToggle("파일 이름과 시간 정보 지우기", () => _settings.WipeNamesAndTimestamps, v => _settings.WipeNamesAndTimestamps = v);
        _chkSsdLimit = CreateToggle("SSD에서는 1회로 제한", () => _settings.LimitSsdToSinglePass, v => _settings.LimitSsdToSinglePass = v);
        _chkAlwaysOnTop = CreateToggle("항상 위에 표시", () => _settings.AlwaysOnTop, v => _settings.AlwaysOnTop = v);
        _chkAds = CreateToggle("대체 데이터 스트림 포함", () => _settings.WipeAlternateDataStreams, v => _settings.WipeAlternateDataStreams = v);
        _chkMft = CreateToggle("MFT 빈 레코드 정리 (NTFS)", () => _settings.CleanMftFreeRecords, v => _settings.CleanMftFreeRecords = v);
        _chkTrimAfterDrive = CreateToggle("드라이브 완료 후 TRIM(Deallocate) 실행", () => _settings.TrimAfterDriveWipe, v => _settings.TrimAfterDriveWipe = v);
        _chkLegacy = CreateToggle("레거시 알고리즘 표시 (7회 · Gutmann 35회)", () => _settings.ShowLegacyAlgorithms, v =>
        {
            _settings.ShowLegacyAlgorithms = v;
            if (!v)
            {
                if (AlgorithmCatalog.GetById(_settings.FileAlgorithmId).IsLegacy)
                    _settings.FileAlgorithmId = AlgorithmCatalog.DefaultAlgorithmId;
                if (AlgorithmCatalog.GetById(_settings.DriveAlgorithmId).IsLegacy)
                    _settings.DriveAlgorithmId = AlgorithmCatalog.DefaultAlgorithmId;
            }
            PopulateAlgorithms();
            LayoutScrollContent();
        });
        _chkEnableLog = CreateToggle("작업 기록 남기기", () => _settings.EnableLog, v => _settings.EnableLog = v);

        _lblMaxConcurrent = new Label { Text = "동시 처리 파일 수 (최대 32)", TextAlign = ContentAlignment.MiddleLeft };
        _numMaxConcurrent = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 32,
            Value = Math.Clamp(_settings.MaxConcurrentFiles, 1, 32),
            AccessibleName = "최대 동시 처리 파일 수"
        };
        _numMaxConcurrent.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _settings.MaxConcurrentFiles = (int)_numMaxConcurrent.Value;
            SaveAndNotify();
        };
        _lblConcurrencyHint = new Label
        {
            Text = "파일 용량·디스크 I/O(50% 이하)에 맞춰 유동 조절",
            TextAlign = ContentAlignment.MiddleLeft
        };

        _lblReserve = new Label { Text = "시스템 드라이브 남길 여유 (GB)", TextAlign = ContentAlignment.MiddleLeft };
        _numReserveGb = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 10,
            Value = Math.Clamp(_settings.SystemDriveReserveGb, 0, 10),
            AccessibleName = "시스템 드라이브에 남길 여유 GB"
        };
        _numReserveGb.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _settings.SystemDriveReserveGb = (int)_numReserveGb.Value;
            SaveAndNotify();
        };

        _lblTheme = new Label { TextAlign = ContentAlignment.MiddleLeft };
        _cmbTheme = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Theme"
        };
        _cmbTheme.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _settings.Theme = (ThemePreference)Math.Clamp(_cmbTheme.SelectedIndex, 0, 2);
            ThemeManager.Apply(_settings.Theme);
            SaveAndNotify();
        };

        _lblLanguage = new Label { TextAlign = ContentAlignment.MiddleLeft };
        _cmbLanguage = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Language"
        };
        _cmbLanguage.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _settings.Language = (AppLanguage)Math.Clamp(_cmbLanguage.SelectedIndex, 0, 6);
            AppLocalizer.SetLanguage(_settings.Language);
            ApplyLocalization();
            SaveAndNotify();
        };

        _btnRunAsAdmin = new AccentButton
        {
            IsSecondaryStyle = true,
            Enabled = !isElevated
        };
        _btnRunAsAdmin.Click += (_, _) => RelaunchAsAdminRequested?.Invoke(this, EventArgs.Empty);

        _scrollPanel.Controls.AddRange([
            _lblFileAlgTitle,
            _fileAlgCard,
            _lblDriveAlgTitle,
            _cmbDriveAlg,
            _chkNamesAndTimes,
            _chkSsdLimit,
            _chkAlwaysOnTop,
            _chkAds,
            _chkMft,
            _chkTrimAfterDrive,
            _chkLegacy,
            _chkEnableLog,
            _lblMaxConcurrent,
            _numMaxConcurrent,
            _lblConcurrencyHint,
            _lblReserve,
            _numReserveGb,
            _lblTheme,
            _cmbTheme,
            _lblLanguage,
            _cmbLanguage,
            _btnRunAsAdmin
        ]);

        Controls.Add(_scrollPanel);
        Controls.Add(_headerPanel);

        ApplyLocalization();
        ApplyTheme();
        ThemeManager.ThemeChanged += (_, _) => ApplyTheme();
    }

    private CheckBox CreateToggle(string text, Func<bool> getter, Action<bool> setter)
    {
#pragma warning disable WFO5001
        var cb = new CheckBox
        {
            Text = text,
            Appearance = Appearance.ToggleSwitch,
            CheckAlign = ContentAlignment.MiddleRight,
            TextAlign = ContentAlignment.MiddleLeft,
            Checked = getter(),
            AccessibleName = text,
            Cursor = Cursors.Hand
        };
#pragma warning restore WFO5001
        cb.CheckedChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            setter(cb.Checked);
            SaveAndNotify();
        };
        return cb;
    }

    private void PopulateAlgorithms()
    {
        _suppressEvents = true;
        try
        {
            var algs = AlgorithmCatalog.GetVisible(_settings.ShowLegacyAlgorithms);
            _fileAlgCard.SetAlgorithms(algs, _settings.FileAlgorithmId);

            _cmbDriveAlg.Items.Clear();
            int selIdx = 0;
            for (int i = 0; i < algs.Count; i++)
            {
                _cmbDriveAlg.Items.Add(new AlgComboItem(algs[i]));
                if (string.Equals(algs[i].Id, _settings.DriveAlgorithmId, StringComparison.OrdinalIgnoreCase))
                    selIdx = i;
            }
            if (_cmbDriveAlg.Items.Count > 0)
                _cmbDriveAlg.SelectedIndex = selIdx;
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void SaveAndNotify()
    {
        _store.Save(_settings);
        SettingsUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void SyncAlwaysOnTop(bool enabled)
    {
        _suppressEvents = true;
        try
        {
            _chkAlwaysOnTop.Checked = enabled;
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    public void SyncTrimAfterDriveWipe(bool enabled)
    {
        _suppressEvents = true;
        try
        {
            _chkTrimAfterDrive.Checked = enabled;
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutScrollContent();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyTheme();
        LayoutScrollContent();
    }

    private void LayoutScrollContent()
    {
        int headerH = UiScale.Px(this, 32f);
        _headerPanel.Height = headerH;
        int backSz = UiScale.Px(this, 28f);
        _btnBack.Bounds = new Rectangle(0, (headerH - backSz) / 2, backSz, backSz);
        _lblTitle.Bounds = new Rectangle(backSz + UiScale.Px(this, 4f), 0, Math.Max(40, Width - backSz - 8), headerH);

        int contentW = Math.Max(120, Width - SystemInformation.VerticalScrollBarWidth - UiScale.Px(this, 4f));
        int y = UiScale.Px(this, 4f) + _scrollPanel.AutoScrollPosition.Y;
        int lblH = UiScale.Px(this, 18f);
        int gapSmall = UiScale.Px(this, 4f);
        int gapSection = UiScale.Px(this, 10f);

        _lblFileAlgTitle.Bounds = new Rectangle(0, y, contentW, lblH);
        y += lblH + gapSmall;

        int cardH = _fileAlgCard.PreferredHeight;
        _fileAlgCard.Bounds = new Rectangle(0, y, contentW, cardH);
        y += cardH + gapSection;

        _lblDriveAlgTitle.Bounds = new Rectangle(0, y, contentW, lblH);
        y += lblH + gapSmall;

        int comboH = UiScale.Px(this, 28f);
        _cmbDriveAlg.Bounds = new Rectangle(0, y, contentW, comboH);
        y += comboH + gapSection;

        int toggleH = UiScale.Px(this, 28f);
        CheckBox[] toggles = [_chkLegacy, _chkSsdLimit, _chkNamesAndTimes, _chkAds, _chkMft, _chkTrimAfterDrive, _chkAlwaysOnTop, _chkEnableLog];
        foreach (var t in toggles)
        {
            t.Bounds = new Rectangle(0, y, contentW, toggleH);
            y += toggleH + UiScale.Px(this, 2f);
        }

        y += gapSmall;
        int numW = UiScale.Px(this, 64f);
        _lblMaxConcurrent.Bounds = new Rectangle(0, y, contentW - numW - 8, toggleH);
        _numMaxConcurrent.Bounds = new Rectangle(contentW - numW, y + UiScale.Px(this, 2f), numW, toggleH - 4);
        y += toggleH;

        int hintH = UiScale.Px(this, 16f);
        _lblConcurrencyHint.Bounds = new Rectangle(0, y, contentW, hintH);
        y += hintH + gapSmall;

        _lblReserve.Bounds = new Rectangle(0, y, contentW - numW - 8, toggleH);
        _numReserveGb.Bounds = new Rectangle(contentW - numW, y + UiScale.Px(this, 2f), numW, toggleH - 4);
        y += toggleH + gapSmall;

        int themeComboW = UiScale.Px(this, 110f);
        _lblTheme.Bounds = new Rectangle(0, y, contentW - themeComboW - 8, toggleH);
        _cmbTheme.Bounds = new Rectangle(contentW - themeComboW, y + UiScale.Px(this, 2f), themeComboW, comboH);
        y += toggleH + gapSmall;

        _lblLanguage.Bounds = new Rectangle(0, y, contentW - themeComboW - 8, toggleH);
        _cmbLanguage.Bounds = new Rectangle(contentW - themeComboW, y + UiScale.Px(this, 2f), themeComboW, comboH);
        y += toggleH + gapSection;

        _btnRunAsAdmin.Bounds = new Rectangle(0, y, contentW, UiScale.Px(this, 30f));
    }

    public void ApplyLocalization()
    {
        _suppressEvents = true;
        try
        {
            _btnBack.AccessibleName = AppLocalizer.T("뒤로", "Back", "返回", "返回", "戻る", "Zurück");
            _lblTitle.Text = AppLocalizer.T("환경설정", "Settings", "设置", "設定", "設定", "Einstellungen");
            _lblFileAlgTitle.Text = AppLocalizer.T("파일 모드 알고리즘", "File Mode Algorithm", "文件模式算法", "檔案模式演算法", "ファイルモードのアルゴリズム", "Dateimodus-Algorithmus");
            _lblDriveAlgTitle.Text = AppLocalizer.T("드라이브 모드 알고리즘", "Drive Mode Algorithm", "驱动器模式算法", "磁碟機模式演算法", "ドライブモードのアルゴリズム", "Laufwerksmodus-Algorithmus");
            _cmbDriveAlg.AccessibleName = _lblDriveAlgTitle.Text;

            _chkLegacy.Text = AppLocalizer.T(
                "레거시 알고리즘 표시 (7회 · Gutmann 35회)",
                "Show legacy algorithms (7-Pass · Gutmann 35)",
                "显示传统算法 (7 次 · Gutmann 35 次)",
                "顯示傳統演算法 (7 次 · Gutmann 35 次)",
                "レガシーアルゴリズムを表示 (7回 · Gutmann 35回)",
                "Legacy-Algorithmen anzeigen (7x · Gutmann 35x)");
            _chkSsdLimit.Text = AppLocalizer.T("SSD에서는 1회로 제한", "Limit to 1 pass on SSD", "在 SSD 上限制为 1 次", "在 SSD 上限制為 1 次", "SSDでは1回に制限", "Auf SSD auf 1 Durchlauf begrenzen");
            _chkNamesAndTimes.Text = AppLocalizer.T("파일 이름과 시간 정보 지우기", "Scrub file names & timestamps", "擦除文件名和时间戳", "抹除檔案名稱與時間戳記", "ファイル名と日時情報を消去", "Dateinamen & Zeitstempel bereinigen");
            _chkAds.Text = AppLocalizer.T("대체 데이터 스트림 포함", "Include Alternate Data Streams", "包含备用数据流 (ADS)", "包含替代資料串流 (ADS)", "代替データストリームを含める", "Alternative Datenströme einbeziehen");
            _chkMft.Text = AppLocalizer.T("MFT 빈 레코드 정리 (NTFS)", "Clean empty MFT records (NTFS)", "清理空 MFT 记录 (NTFS)", "清理空 MFT 記錄 (NTFS)", "MFT 空レコードを整理 (NTFS)", "Leere MFT-Einträge bereinigen (NTFS)");
            _chkTrimAfterDrive.Text = AppLocalizer.T("드라이브 완료 후 TRIM(Deallocate) 실행", "Run TRIM (Deallocate) after drive wipe", "清理驱动器后执行 TRIM (Deallocate)", "清理磁碟機後執行 TRIM (Deallocate)", "ドライブ消去後に TRIM (Deallocate) を実行", "TRIM (Deallocate) nach Laufwerkslöschung");
            _chkAlwaysOnTop.Text = AppLocalizer.T("항상 위에 표시", "Always on top", "始终置顶", "永遠在最上層", "常に手前に表示", "Immer im Vordergrund");
            _chkEnableLog.Text = AppLocalizer.T("작업 기록 남기기", "Keep operation log", "保留操作日志", "保留作業記錄", "作業履歴を記録", "Aktivitätsprotokoll führen");

            _lblMaxConcurrent.Text = AppLocalizer.T("동시 처리 파일 수 (최대 32)", "Concurrent files (max 32)", "并发处理文件数 (最多 32)", "同時處理檔案數 (最多 32)", "同時処理ファイル数 (最大 32)", "Parallele Dateien (max. 32)");
            _numMaxConcurrent.AccessibleName = _lblMaxConcurrent.Text;
            _lblConcurrencyHint.Text = AppLocalizer.T(
                "파일 용량·디스크 I/O(50% 이하)에 맞춰 유동 조절",
                "Scales dynamically by file size & disk I/O (≤ 50%)",
                "按文件大小与磁盘 I/O（≤ 50%）动态调节",
                "依檔案大小與磁碟 I/O（≤ 50%）動態調整",
                "ファイル容量・ディスクI/O（50%以下）に応じ自動調整",
                "Dynamisch nach Dateigröße & Datenträger-I/O (≤ 50 %)");

            _lblReserve.Text = AppLocalizer.T("시스템 드라이브 남길 여유 (GB)", "System drive reserve (GB)", "系统盘保留空间 (GB)", "系統磁碟保留空間 (GB)", "システムドライブの確保容量 (GB)", "Systemlaufwerk-Reserve (GB)");
            _numReserveGb.AccessibleName = _lblReserve.Text;

            _lblTheme.Text = AppLocalizer.T("테마", "Theme", "主题", "主題", "テーマ", "Design");
            _cmbTheme.AccessibleName = _lblTheme.Text;
            _cmbTheme.Items.Clear();
            _cmbTheme.Items.AddRange([
                AppLocalizer.T("시스템", "System", "跟随系统", "跟隨系統", "システム", "System"),
                AppLocalizer.T("밝게", "Light", "浅色", "淺色", "ライト", "Hell"),
                AppLocalizer.T("어둡게", "Dark", "深色", "深色", "ダーク", "Dunkel")
            ]);
            _cmbTheme.SelectedIndex = Math.Clamp((int)_settings.Theme, 0, 2);

            _lblLanguage.Text = AppLocalizer.T("언어", "Language", "语言", "語言", "言語", "Sprache");
            _cmbLanguage.AccessibleName = _lblLanguage.Text;
            _cmbLanguage.Items.Clear();
            _cmbLanguage.Items.AddRange([
                AppLocalizer.T("시스템", "System", "跟随系统", "跟隨系統", "システム", "System"),
                "한국어",
                "English",
                "简体中文",
                "繁體中文",
                "日本語",
                "Deutsch"
            ]);
            _cmbLanguage.SelectedIndex = Math.Clamp((int)_settings.Language, 0, 6);

            _btnRunAsAdmin.Text = _isElevated
                ? AppLocalizer.T("관리자 권한으로 실행 중", "Running as Administrator", "正以管理员身份运行", "正以系統管理員身分執行", "管理者として実行中", "Wird als Administrator ausgeführt")
                : AppLocalizer.T("관리자 권한으로 다시 실행", "Restart as Administrator", "以管理员身份重新启动", "以系統管理員身分重新啟動", "管理者として再起動", "Als Administrator neu starten");
            _btnRunAsAdmin.AccessibleName = AppLocalizer.T("관리자 권한으로 실행", "Run as Administrator", "以管理员身份运行", "以系統管理員身分執行", "管理者として実行", "Als Administrator ausführen");
        }
        finally
        {
            _suppressEvents = false;
        }

        PopulateAlgorithms();
        LayoutScrollContent();
    }

    public void ApplyTheme()
    {
        var theme = ThemeManager.Current;
        BackColor = theme.Background;
        _headerPanel.BackColor = theme.Background;
        _scrollPanel.BackColor = theme.Background;

        _lblTitle.Font = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Bold);
        _lblTitle.ForeColor = theme.TextPrimary;

        Font secFont = ThemeManager.CreateFont(UiScale.PxF(this, 11.5f), FontStyle.Regular);
        _lblFileAlgTitle.Font = secFont;
        _lblFileAlgTitle.ForeColor = theme.TextSecondary;
        _lblDriveAlgTitle.Font = secFont;
        _lblDriveAlgTitle.ForeColor = theme.TextSecondary;
        _lblConcurrencyHint.Font = secFont;
        _lblConcurrencyHint.ForeColor = theme.TextSecondary;

        Font bodyFont = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Regular);
        foreach (Control c in _scrollPanel.Controls)
        {
            if (c is CheckBox cb)
            {
                cb.Font = bodyFont;
                cb.ForeColor = theme.TextPrimary;
                cb.BackColor = theme.Background;
            }
            else if (c is Label l && l != _lblFileAlgTitle && l != _lblDriveAlgTitle && l != _lblConcurrencyHint)
            {
                l.Font = bodyFont;
                l.ForeColor = theme.TextPrimary;
            }
        }

        _cmbDriveAlg.Font = bodyFont;
        _cmbDriveAlg.BackColor = theme.Surface;
        _cmbDriveAlg.ForeColor = theme.TextPrimary;

        _cmbTheme.Font = bodyFont;
        _cmbTheme.BackColor = theme.Surface;
        _cmbTheme.ForeColor = theme.TextPrimary;

        _cmbLanguage.Font = bodyFont;
        _cmbLanguage.BackColor = theme.Surface;
        _cmbLanguage.ForeColor = theme.TextPrimary;

        _numMaxConcurrent.Font = bodyFont;
        _numMaxConcurrent.BackColor = theme.Surface;
        _numMaxConcurrent.ForeColor = theme.TextPrimary;

        _numReserveGb.Font = bodyFont;
        _numReserveGb.BackColor = theme.Surface;
        _numReserveGb.ForeColor = theme.TextPrimary;

        _fileAlgCard.Invalidate();
        _btnBack.Invalidate();
        _btnRunAsAdmin.Invalidate();
    }

    private sealed class AlgComboItem(WipeAlgorithm alg)
    {
        public WipeAlgorithm Algorithm { get; } = alg;
        public override string ToString()
        {
            if (!Algorithm.IsRecommended) return Algorithm.LocalizedDisplayName;
            string rec = AppLocalizer.T("권장", "Recommended", "推荐", "推薦", "推奨", "Empfohlen");
            return $"{Algorithm.LocalizedDisplayName} ({rec})";
        }
    }

    private sealed class AlgorithmRadioCard : Control
    {
        private IReadOnlyList<WipeAlgorithm> _algorithms = [];
        private string _selectedId = AlgorithmCatalog.DefaultAlgorithmId;
        private int _hoverIndex = -1;

        public event EventHandler<string>? SelectedAlgorithmChanged;

        public AlgorithmRadioCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            AccessibleName = "파일 모드 알고리즘 선택";
            AccessibleRole = AccessibleRole.List;
        }

        private int RowHeight => UiScale.Px(this, 34f);

        public int PreferredHeight => Math.Max(RowHeight, _algorithms.Count * RowHeight + 2);

        public void SetAlgorithms(IReadOnlyList<WipeAlgorithm> algorithms, string selectedId)
        {
            _algorithms = algorithms;
            _selectedId = selectedId;
            Height = PreferredHeight;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = (e.Y - 1) / RowHeight;
            if (idx < 0 || idx >= _algorithms.Count) idx = -1;
            if (_hoverIndex != idx)
            {
                _hoverIndex = idx;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverIndex = -1;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = (e.Y - 1) / RowHeight;
            if (idx >= 0 && idx < _algorithms.Count)
            {
                _selectedId = _algorithms[idx].Id;
                Invalidate();
                SelectedAlgorithmChanged?.Invoke(this, _selectedId);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var theme = ThemeManager.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (var bg = new SolidBrush(theme.Background))
                g.FillRectangle(bg, ClientRectangle);

            float radius = UiScale.PxF(this, 12f);
            var cardRect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using var cardPath = UiScale.CreateRoundedRect(cardRect, radius);
            using (var surf = new SolidBrush(theme.Surface))
                g.FillPath(surf, cardPath);

            var oldClip = g.Clip;
            g.SetClip(cardPath);

            int rowH = RowHeight;
            int padX = UiScale.Px(this, 12f);
            int radioSz = UiScale.Px(this, 15f);
            int gap = UiScale.Px(this, 10f);

            using var fBold = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Bold);
            using var fReg = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Regular);
            using var fSub = ThemeManager.CreateFont(UiScale.PxF(this, 11.5f), FontStyle.Regular);
            using var fBadge = ThemeManager.CreateFont(UiScale.PxF(this, 11f), FontStyle.Regular);

            for (int i = 0; i < _algorithms.Count; i++)
            {
                var alg = _algorithms[i];
                int y = 1 + i * rowH;
                bool selected = string.Equals(alg.Id, _selectedId, StringComparison.OrdinalIgnoreCase);

                if (i == _hoverIndex)
                {
                    Color hov = theme.IsDark ? Color.FromArgb(46, 46, 52) : Color.FromArgb(248, 248, 251);
                    using var hb = new SolidBrush(hov);
                    g.FillRectangle(hb, 0, y, Width, rowH);
                }

                if (i < _algorithms.Count - 1)
                {
                    using var div = new Pen(theme.Divider, 1f);
                    g.DrawLine(div, 1, y + rowH - 1, Width - 2, y + rowH - 1);
                }

                // Radio circle
                var radioRect = new RectangleF(padX, y + (rowH - radioSz) / 2f, radioSz, radioSz);
                if (selected)
                {
                    using var p = new Pen(theme.Accent, 1.8f);
                    g.DrawEllipse(p, radioRect);
                    float dot = radioSz * 0.5f;
                    var dotRect = new RectangleF(radioRect.X + (radioSz - dot) / 2f, radioRect.Y + (radioSz - dot) / 2f, dot, dot);
                    using var b = new SolidBrush(theme.Accent);
                    g.FillEllipse(b, dotRect);
                }
                else
                {
                    using var p = new Pen(theme.TextSecondary, 1.3f);
                    g.DrawEllipse(p, radioRect);
                }

                // Name
                Font nameFont = selected ? fBold : fReg;
                string displayName = alg.LocalizedDisplayName;
                Size nameSz = TextRenderer.MeasureText(g, displayName, nameFont, Size.Empty, TextFormatFlags.NoPadding);
                int nameX = padX + radioSz + gap;
                TextRenderer.DrawText(
                    g,
                    displayName,
                    nameFont,
                    new Rectangle(nameX, y, nameSz.Width + 4, rowH),
                    theme.TextPrimary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);

                // Recommended badge
                if (alg.IsRecommended)
                {
                    string badgeText = AppLocalizer.T("권장", "Recommended", "推荐", "推薦", "推奨", "Empfohlen");
                    Size bSz = TextRenderer.MeasureText(g, badgeText, fBadge, Size.Empty, TextFormatFlags.NoPadding);
                    int bw = bSz.Width + UiScale.Px(this, 10f);
                    int bh = UiScale.Px(this, 18f);
                    int bx = nameX + nameSz.Width + UiScale.Px(this, 8f);
                    int by = y + (rowH - bh) / 2;
                    using var bPath = UiScale.CreateRoundedRect(new RectangleF(bx, by, bw, bh), UiScale.PxF(this, 4f));
                    using var bFill = new SolidBrush(theme.AccentSubtle);
                    g.FillPath(bFill, bPath);
                    TextRenderer.DrawText(
                        g,
                        badgeText,
                        fBadge,
                        new Rectangle(bx, by, bw, bh),
                        theme.AccentHover,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }

                // Summary right-aligned
                TextRenderer.DrawText(
                    g,
                    alg.LocalizedSummaryLine,
                    fSub,
                    new Rectangle(0, y, Width - padX, rowH),
                    theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
            }

            g.Clip = oldClip;
            using (var border = new Pen(theme.Border, 1f))
                g.DrawPath(border, cardPath);
        }
    }
}
