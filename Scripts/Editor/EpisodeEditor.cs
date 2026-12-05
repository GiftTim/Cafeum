using System.Text;

namespace Cafeum;

/// <summary>
/// 회차 전용 편집기. 뷰어(MainForm)와 코드를 나누지 않는 독립 화면이다 — epub · PDF · 만화 · 낭독 · 쪽 넘김 같은 읽기 코드는 하나도 없다.
/// 작품 화면(NovelWorkspace)의 문서 칸이 회차(txt)를 열 때 설정(AppSettings.NewEpisodeEditor)이 켜져 있으면 이 화면을 쓴다.
///
/// 들어 있는 것: 회차 머리(WriterHeader: 번호 · 제목 · 유형 · 상태 · 상세 정보), 글 상자(PageLockTextBox)와 함께 스크롤하는 자리(TallScroller),
/// 창 가운데 일정한 폭의 글 칸, 자동 저장(쉬면 저장 + 계속 쳐도 일정 간격마다), 글자 형식 유지, 글자 서식(.rtf) 보관, 원고 보호(집필 완료면 잠금),
/// 글자 수 위젯, 떠 있는 글쓰기 위젯(시계 · 특수문자 · 맞춤법 · 이름)과 AI 도구(IWriterHost로 연결), 아래쪽 상태 줄.
///
/// 칸에 끼워 넣는 모양(TopLevel 없음)으로 쓰려고 Form을 바탕으로 한다 — 위젯 · AI 도구가 기대하는 FormClosed · HostForm이 그대로 통한다.
/// </summary>
internal sealed partial class EpisodeEditor : Form, IWriterHost
{
    /// <summary>글 칸 폭(96 DPI 기준). 뷰어의 글쓰기 모양과 같은 값.</summary>
    private const int ColumnWidth = 560;

    private readonly AppSettings settings = AppShared.Settings;
    private readonly LibraryStore library = AppShared.Library;
    private ReaderTheme theme = Themes.All[0];
    private BookRecord? lookRec;

    private readonly Panel editorHost = new() { Dock = DockStyle.Fill };
    private readonly TallScroller tall = new() { Dock = DockStyle.Fill };
    private readonly PageLockTextBox editor = new();
    private readonly WriterHeader header = new();
    private readonly CharGoalWidget goalWidget = new() { Visible = false };
    private readonly Label statusLabel = new() { Dock = DockStyle.Bottom, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToastLabel toast = new();

    private readonly System.Windows.Forms.Timer autoSaveTimer = new();     // 아무것도 안 치고 이 시간이 지나면 저장
    private readonly System.Windows.Forms.Timer autoSaveMaxTimer = new();  // 계속 치고 있어도 최소 이 간격으로는 저장
    private readonly System.Windows.Forms.Timer countTimer = new() { Interval = 300 }; // 글자 수는 잠깐 멈췄을 때 한 번만 센다

    private string? path;
    private Encoding saveEncoding = new UTF8Encoding(false);
    private string? savedSnapshot;  // 마지막으로 디스크와 맞춘 글
    private bool formatDirty;       // 글자는 그대로인데 서식(굵게 등)만 바뀌었다
    private bool? lastSavedState;
    private string lastSavedAt = "";

    private ClockWidgetController? clock;
    private SpecialWidgetController? special;
    private SpellWidgetController? spell;
    private NameWidgetController? names;
    private LlamaWriterTools? llama;

    /// <summary>저장됐는지(디스크와 같은 글인지). 고칠 수 없는 상태(원고 보호)면 null.</summary>
    public event Action<bool?>? SavedStateChanged;
    /// <summary>유형 · 상태 · 요약처럼 목록에 보이는 값이 바뀌었다(파일 트리를 다시 읽게).</summary>
    public event Action? EpisodeMetaChanged;
    /// <summary>머리에서 제목을 고쳤다(파일 트리가 이름을 바꾼다: 경로, 새 제목).</summary>
    public event Action<string, string>? TitleRenameRequested;

    public string? CurrentPath => path;

    public EpisodeEditor(string episodePath)
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = Path.GetFileNameWithoutExtension(episodePath);
        KeyPreview = true;

        editorHost.Controls.Add(tall);
        tall.Attach(header, editor);
        Controls.Add(editorHost);
        statusLabel.Height = LogicalToDeviceUnits(26);
        statusLabel.Padding = new Padding(LogicalToDeviceUnits(14), 0, LogicalToDeviceUnits(14), 0);
        statusLabel.Font = new Font(NovelStore.UiFontFamily, 9f);
        Controls.Add(statusLabel);
        Controls.Add(toast);
        editorHost.Controls.Add(goalWidget);

        InitHeader();
        InitGoalWidget();
        InitAutoSave();
        special = new SpecialWidgetController(this);
        clock = new ClockWidgetController(this, () => special?.VisibleHeight is int h ? h + LogicalToDeviceUnits(12) : 0);
        spell = new SpellWidgetController(this);
        names = new NameWidgetController(this, () => { int h = 0; if (special?.VisibleHeight is int a) h += a + LogicalToDeviceUnits(12); if (clock?.VisibleHeight is int c) h += c + LogicalToDeviceUnits(12); return h; });

        editor.TextChanged += (_, _) => { SyncPlaceholder(); countTimer.Stop(); countTimer.Start(); };
        editor.SizeChanged += (_, _) => ApplySideMargin();
        editor.KeyUp += (_, e) => { if (e.Control && e.KeyCode is Keys.B or Keys.I or Keys.U) MarkFormatDirty(); }; // RichEdit가 직접 처리하는 Ctrl+B/I/U도 저장 대상
        countTimer.Tick += (_, _) => { countTimer.Stop(); UpdateCounts(); };
        editor.MouseWheel += (_, e) =>
        {
            // Ctrl+휠: 글 상자가 제멋대로 배율을 바꾸지 않게 막고, 글 칸 폭과 함께 바꾼다
            if ((ModifierKeys & Keys.Control) == 0) return;
            if (e is HandledMouseEventArgs h) h.Handled = true;
            SetZoom(Zoom + (e.Delta > 0 ? 10 : -10));
        };

        AppShared.SettingsChanged += OnSettingsChanged;
        Disposed += (_, _) =>
        {
            AppShared.SettingsChanged -= OnSettingsChanged;
            countTimer.Dispose();
            goalWidget.Parent?.Controls.Remove(goalWidget);
            goalWidget.Dispose();
        };

        ApplyTheme();
        ApplyWriterOptions();
        Load += (_, _) => { LoadEpisode(episodePath); SyncFloatingWidgets(); };
        Shown += (_, _) => editor.Focus();
        VisibleChanged += (_, _) => { SyncGoalWidget(); SyncFloatingWidgets(); };
    }

    // ───────── 열기 ─────────

    private void LoadEpisode(string p)
    {
        if (!EpisodeText.LooksLikeText(p))
        {
            MessageBox.Show(this, "글 파일이 아닌 것 같아서 열지 않았어요.", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            editor.ReadOnly = true;
            return;
        }
        string text;
        try
        {
            var (t, enc) = EpisodeText.ReadDetectEncoding(p, null, CancellationToken.None);
            text = t.Replace("\r\n", "\n").Replace('\r', '\n');
            saveEncoding = enc;
        }
        catch (Exception ex)
        {
            AppLog.Write($"회차를 열지 못했어요: {p}", ex);
            MessageBox.Show(this, $"파일을 여는 데 실패했어요: {ex.Message}", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            editor.ReadOnly = true; // 빈 글을 자동 저장해 원고를 덮어쓰지 않게
            return;
        }
        path = Path.GetFullPath(p);
        lookRec = library.Touch(path);
        library.SaveIfDirty();

        editor.Text = text;
        EpisodeText.TryLoadFormatSidecar(path, editor, text); // 입혀 둔 서식이 있으면(글자가 똑같을 때만)
        savedSnapshot = editor.Text;
        formatDirty = false;
        editor.ClearUndo();
        editor.Select(0, 0);
        ApplyLook();
        RefreshWriterProps();
        ApplyManuscriptProtection();
        SyncPlaceholder();
        UpdateCounts();
        lastSavedAt = "";
        UpdateSavedDot();
        tall.Relayout();
    }

    // ───────── 모양(테마 · 글꼴 · 글 칸) ─────────

    private void ApplyTheme()
    {
        theme = Themes.Find(settings.Theme);
        BackColor = theme.Back;
        ForeColor = theme.Fore;
        editorHost.BackColor = theme.Back;
        editor.BackColor = theme.Back;
        editor.ForeColor = theme.Fore;
        header.SetColors(theme.Back, theme.Fore);
        statusLabel.BackColor = theme.Back;
        statusLabel.ForeColor = Themes.Blend(theme.Back, theme.Fore, 0.55f);
        SyncPlaceholder(force: true);
        SyncGoalWidget();
        SyncFloatingWidgets();
    }

    private string EffFont => lookRec?.LookFont ?? settings.FontFamily;
    private int EffSize => Math.Clamp(lookRec?.LookSize ?? settings.FontSize, 8, 48);
    private int EffLine => Math.Clamp(lookRec?.LookLine ?? settings.LineHeight, 100, 300);
    private string EffAlign => lookRec?.LookAlign ?? settings.DefaultPara?.Align ?? "left";
    private int Zoom => Math.Clamp(lookRec?.LookZoom ?? 100, 50, 300);

    /// <summary>이 회차에 기억해 둔 서식(없으면 설정의 기본값): 글꼴 · 크기 · 배율 · 문단 서식. 뷰어와 같은 기록(BookRecord)을 읽어서 두 화면이 똑같이 보인다.</summary>
    private void ApplyLook()
    {
        if (editor.Font.Name != EffFont || Math.Abs(editor.Font.SizeInPoints - EffSize) > 0.01f) editor.Font = new Font(EffFont, EffSize);
        try { editor.ZoomFactor = Math.Clamp(Zoom / 100f, 0.2f, 5f); } catch { }
        var para = (lookRec?.Para ?? settings.DefaultPara)?.Clone() ?? new ParaFormat();
        para.Align = EffAlign;
        if (para.LineMode == 0) para.LinePercent = EffLine;
        editor.ApplyParaFormat(para, force: true);
        editorHost.Padding = new Padding(0, settings.VerticalMargin, 0, 0);
        ApplySideMargin();
        tall.Relayout();
    }

    /// <summary>글 칸이 가운데 오도록 좌우 여백을 잡는다(설정의 여백보다 작아지지는 않는다).</summary>
    private void ApplySideMargin()
    {
        if (!editor.IsHandleCreated) return;
        int baseMargin = Math.Clamp(settings.SideMargin, 0, 300);
        int col = LogicalToDeviceUnits(ColumnWidth) * Zoom / 100;
        int m = Math.Clamp(Math.Max(baseMargin, (editor.ClientSize.Width - col) / 2), 0, 4000);
        editor.SetSideMargins(m, -1);
        header.SetMargin(m, -1);
        if (m != lastPlaceholderMargin) { lastPlaceholderMargin = m; SyncPlaceholder(force: true); }
    }

    private int lastPlaceholderMargin;

    private void SyncPlaceholder(bool force = false)
    {
        bool show = editor.TextLength == 0 && !editor.ReadOnly;
        string? text = show ? "이야기를 시작해 보세요…" : null;
        var color = Themes.Blend(editor.BackColor, editor.ForeColor, 0.4f);
        var at = new Point(lastPlaceholderMargin, 1);
        if (!force && text == editor.Placeholder && (!show || (color == editor.PlaceholderColor && at == editor.PlaceholderAt))) return;
        editor.Placeholder = text;
        editor.PlaceholderColor = color;
        editor.PlaceholderAt = at;
        editor.Invalidate();
    }

    /// <summary>사이드바 [타입라이터] · [빠른 따옴표]의 켜짐 상태를 글 상자에 반영한다.</summary>
    internal void ApplyWriterOptions()
    {
        editor.TypewriterDim = settings.TypewriterDim;
        editor.TypewriterMode = settings.Typewriter;
        editor.QuickQuotes = settings.QuickQuotes;
        tall.Relayout();
        tall.EnsureCaretVisible();
    }

    private void OnSettingsChanged(SettingKind kind)
    {
        if (IsDisposed) return;
        switch (kind)
        {
            case SettingKind.Theme: ApplyTheme(); break;
            case SettingKind.Font or SettingKind.FontSize or SettingKind.Margin: ApplyLook(); break;
            case SettingKind.Writer:
                ApplyWriterOptions();
                autoSaveTimer.Interval = Math.Max(1, settings.AutoSaveIdleSeconds) * 1000;
                autoSaveMaxTimer.Interval = Math.Max(1, settings.AutoSaveMaxSeconds) * 1000;
                break;
        }
    }

    /// <summary>Ctrl+휠 · Ctrl+± · Ctrl+0: 화면 배율(글자 크기 pt는 그대로). 이 회차에만 기억한다.</summary>
    private void SetZoom(int percent)
    {
        if (lookRec == null) return;
        int z = Math.Clamp(percent, 50, 300);
        lookRec.LookZoom = z == 100 ? null : z;
        library.MarkDirty();
        library.SaveIfDirty();
        ApplyLook();
        ShowToast($"화면 배율 {z}%", 1200);
    }

    // ───────── 상태 줄 · 알림 ─────────

    private int charsAll, charsSolid;

    private void UpdateCounts()
    {
        string t = editor.Text;
        int all = 0, solid = 0;
        foreach (char c in t)
        {
            if (c == '\n' || c == '\r' || char.IsLowSurrogate(c)) continue;
            all++;
            if (!char.IsWhiteSpace(c)) solid++;
        }
        charsAll = all; charsSolid = solid;
        UpdateGoalWidget();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        string saved = editor.ReadOnly ? "원고 보호 중(집필 완료)" : lastSavedState == true ? (lastSavedAt.Length > 0 ? $"저장됨 · {lastSavedAt}" : "저장됨") : "저장 전";
        statusLabel.Text = $"{charsAll:N0}자  ·  공백 제외 {charsSolid:N0}자      {saved}";
    }

    internal void ShowToast(string text, int milliseconds = 2200)
    {
        toast.ShowMessage(text, milliseconds);
        toast.Left = Math.Max(0, (ClientSize.Width - toast.Width) / 2);
        toast.Top = Math.Max(0, statusLabel.Top - toast.Height - LogicalToDeviceUnits(24));
        toast.BringToFront();
    }

    private Form HostForm => TopLevelControl is Form f ? f : this;

    // ───────── 키 ─────────

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.S: FlushAutoSave(); ShowToast("저장했어요", 1000); return true;
            case Keys.Control | Keys.Oemcomma: AppShared.ShowSettings(HostForm); return true;
            case Keys.Control | Keys.OemMinus or Keys.Control | Keys.Subtract: SetZoom(Zoom - 10); return true;
            case Keys.Control | Keys.Oemplus or Keys.Control | Keys.Shift | Keys.Oemplus or Keys.Control | Keys.Add: SetZoom(Zoom + 10); return true;
            case Keys.Control | Keys.D0 or Keys.Control | Keys.NumPad0: SetZoom(100); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ───────── IWriterHost: 위젯 · AI 도구가 쓰는 창구 ─────────

    PageLockTextBox IWriterHost.Editor => editor;
    Control IWriterHost.EditorHost => editorHost;
    Control IWriterHost.FloatingParent => TopLevelControl ?? (Control)editorHost;
    Form IWriterHost.HostForm => HostForm;
    AppSettings IWriterHost.Settings => settings;
    ReaderTheme IWriterHost.Theme => theme;
    bool IWriterHost.TxtEditing => path != null && Visible;
    bool IWriterHost.TxtWritable => path != null;
    string? IWriterHost.CurrentPath => path;
    int IWriterHost.Dpi(int logical) => LogicalToDeviceUnits(logical);
    void IWriterHost.ShowToast(string text) => ShowToast(text);
    void IWriterHost.EnsureCaretVisible() => tall.EnsureCaretVisible(false);
    void IWriterHost.SummarySaved() { RefreshWriterProps(); EpisodeMetaChanged?.Invoke(); }
    event FormClosedEventHandler IWriterHost.FormClosed { add => FormClosed += value; remove => FormClosed -= value; }

    private void SyncFloatingWidgets() { special?.Sync(); clock?.Sync(); spell?.Sync(); names?.Sync(); }

    // 위젯 모음 · 사이드바가 부르는 입구(NovelWorkspace → DocPane → 여기). 뷰어(MainForm)와 같은 이름.
    internal void ToggleClockWidget() => clock?.Toggle();
    internal bool ClockWidgetOn => clock?.IsOn ?? false;
    internal void ApplyClockPlace() => clock?.ApplyPlace();
    internal void ToggleSpecialWidget() => special?.Toggle();
    internal bool SpecialWidgetOn => special?.IsOn ?? false;
    internal void ApplySpecialSize() => special?.ApplySize();
    internal void ToggleSpellWidget() => spell?.Toggle();
    internal bool SpellWidgetOn => spell?.IsOn ?? false;
    internal void ToggleNameWidget() => names?.Toggle();
    internal bool NameWidgetOn => names?.IsOn ?? false;
}
