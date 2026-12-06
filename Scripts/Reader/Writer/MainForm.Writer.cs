using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// Muvel식 글쓰기 화면: 볼트 창 안에서 바로 고치는 txt(회차)는 글을 창 가운데 일정한 폭의 칸에 놓고,
/// 그 위에 작은 "N편"과 큰 회차 제목을 단다. 글이 비어 있으면 "이야기를 시작해 보세요…"가 흐리게 보이고,
/// 오른쪽 아래에는 목표 글자 수까지의 진행을 보여 주는 "글자 수 세기" 위젯이 떠 있다.
/// 편집 용지(PaperSetup)를 고른 문서는 용지 폭을 그대로 따른다.
/// </summary>
public partial class MainForm
{
    /// <summary>글 칸의 폭(96 DPI · 100% 기준 px). 한 줄에 한글 40자 남짓.</summary>
    private const int WriterColumnWidth = 560;
    private WriterHeader? writerTitle;
    /// <summary>제목을 직접 고쳤을 때(파일 이름 바꾸기는 파일 트리 쪽에서 한다).</summary>
    public event Action<string, string>? TitleRenameRequested;
    /// <summary>유형 · 상태를 바꿨을 때(파일 트리 · 소설 메인 목록을 다시 읽게).</summary>
    public event Action? EpisodeMetaChanged;
    private bool writerPlaceholder; // 빈 글 안내("이야기를 시작해 보세요…")를 쓸 준비가 됐다 — 글 상자가 직접 그린다(PageLockTextBox.Placeholder)
    private CharGoalWidget? goalWidget;
    private string? writerKeyPath;
    private TallScroller? tall;

    /// <summary>글 위에 회차 머리(번호 · 제목 · 상세 정보)를 다는 화면인가 — 편집 용지를 켠 글에서도 단다(머리는 용지 글 칸 폭에 맞춘다).</summary>
    private bool HeaderLayout => directEdit && shownKind == ContentKind.Txt && editorHost.Visible;
    /// <summary>머리 + 창 가운데 일정한 폭의 글 칸(편집 용지를 안 쓸 때). 용지는 용지 폭을 따른다.</summary>
    private bool WriterLayout => HeaderLayout && EffPaper == null;

    private void InitWriter()
    {
        writerTitle = new WriterHeader { Dock = DockStyle.Top, Visible = false };
        tall = new TallScroller { Dock = DockStyle.Fill, Visible = false }; // 머리 + 글 상자를 한 장으로 같이 스크롤시킨다
        editorHost.Controls.Add(tall);
        goalWidget = new CharGoalWidget { Visible = false }; // 글자 수 세기 위젯: 사이드바의 아이콘으로 켜고 끈다
        editorHost.Controls.Add(goalWidget);
        goalWidget.SettingsRequested += OpenGoalSettings;
        goalWidget.CloseRequested += () => { goalShown = false; settings.WriterGoalWidget = false; settings.Save(); SyncGoalWidget(); };
        goalShown = true; // 에피소드를 열면 글자 수 위젯은 늘 켜진 채로 시작한다(이전에 닫아 두었어도)
        InitFloatingWidgets(); // 특수문자 · 시계 · 맞춤법 검사기 위젯(Widget 폴더의 독립 클래스)
        goalWidget.Moved += () => { goalMoved = true; goalPos = goalWidget.Location; };
        goalWidget.ExpandedChanged += () => { goalMoved = true; ResizeGoalWidget(); };
        editorHost.SizeChanged += (_, _) => { if (goalWidget.Visible) PlaceGoalWidget(); else if (goalShown) SyncGoalWidget(); };
        editorHost.VisibleChanged += (_, _) => { if (goalShown) SyncGoalWidget(); }; // 글 칸이 나타날 때 켜져 있어야 할 위젯이 빠지지 않게 다시 맞춘다
        FormClosed += (_, _) => { goalWidget.Parent?.Controls.Remove(goalWidget); };
        writerTitle.TypeChosen += OnEpisodeTypeChosen;
        writerTitle.StatusChosen += OnEpisodeStatusChosen;
        writerTitle.TitleChanged += t => { if (currentPath != null) TitleRenameRequested?.Invoke(currentPath, t); };
        writerTitle.PropsChanged += p => { if (currentPath != null) NovelStore.SaveProps(currentPath, p); };
        writerTitle.WikiLister = () => WikiStore.List(currentPath == null ? "" : Path.GetDirectoryName(currentPath)!).Select(d => (WikiCategory.Find(d.Category).Label, d.Title)).ToList();

        writerPlaceholder = true;
        mainEditor.TextChanged += (_, _) => SyncPlaceholder();

        // 오른쪽 아래 "글자 수 세기" 위젯은 뺐다(사용자 요청, 2026-11-05). 글자 수는 맨 아래 상태 줄에 그대로 보인다.

        mainEditor.SizeChanged += (_, _) => { if (WriterLayout) ApplySideMargin(); };
        ApplyWriterOptions();
    }

    /// <summary>사이드바 [타입라이터] · [빠른 따옴표]의 켜짐 상태를 글 상자에 반영한다.</summary>
    internal void ApplyWriterOptions()
    {
        mainEditor.TypewriterDim = AppShared.Settings.TypewriterDim;
        mainEditor.TypewriterMode = AppShared.Settings.Typewriter;
        mainEditor.QuickQuotes = AppShared.Settings.QuickQuotes;
        tall?.Relayout();
        tall?.EnsureCaretVisible();
    }

    /// <summary>글 칸이 가운데 오도록 하는 좌우 여백(설정의 여백보다 작아지지는 않는다).</summary>
    private int WriterSideMargin(int baseMargin)
    {
        int col = LogicalToDeviceUnits(WriterColumnWidth) * ViewZoom / 100;
        return Math.Clamp(Math.Max(baseMargin, (mainEditor.ClientSize.Width - col) / 2), 0, 4000);
    }

    /// <summary>
    /// 글 칸의 왼쪽 · 오른쪽 여백. 파일 트리를 끄고 이 글 하나가 창 전체를 차지할 때는, 왼쪽 아이콘 막대와 오른쪽 스크롤바 폭이 달라서
    /// 칸이 창 한가운데에서 비껴 보이지 않게 칸의 가운데를 창(최상위 창)의 가로 가운데에 맞춘다. 맞출 수 없으면(칸을 나눴거나 트리가 열렸거나 폭이 모자라면) 예전처럼 좌우 같게.
    /// </summary>
    private (int Left, int Right) WriterMargins(int baseMargin)
    {
        int sym = WriterSideMargin(baseMargin);
        var top = TopLevelControl;
        if (top == null || !mainEditor.IsHandleCreated) return (sym, sym);
        int col = LogicalToDeviceUnits(WriterColumnWidth) * ViewZoom / 100;
        int w = mainEditor.ClientSize.Width;
        int editorLeft = top.PointToClient(mainEditor.PointToScreen(Point.Empty)).X;
        int editorRight = editorLeft + editorHost.ClientSize.Width; // 스크롤바까지 포함한 오른쪽 끝
        if (editorLeft > LogicalToDeviceUnits(90) || editorRight < top.ClientSize.Width - LogicalToDeviceUnits(4)) return (sym, sym); // 트리가 열렸거나 칸이 나뉜 경우
        int left = top.ClientSize.Width / 2 - col / 2 - editorLeft;
        int right = w - left - col;
        if (left < baseMargin || right < baseMargin) return (sym, sym);
        return (left, right);
    }

    /// <summary>제목 줄 · 빈 글 안내 · 글자 수 위젯을 지금 상태(보이기 · 글자 · 색 · 글 칸 여백)에 맞춘다.</summary>
    private void SyncWriterTitle(int sideMargin, int rightMargin = -1)
    {
        if (writerTitle == null) return;
        bool on = HeaderLayout;
        if (tall != null && (tall.Visible != on))
        {
            bool hadFocus = mainEditor.ContainsFocus;
            if (on)
            {
                editorHost.Controls.Remove(mainEditor);
                tall.Visible = true;
                tall.Attach(writerTitle, mainEditor);
            }
            else
            {
                tall.Detach();
                tall.Visible = false;
                mainEditor.Dock = DockStyle.Fill;
                mainEditor.ScrollBars = ScrollBars.Vertical;
                editorHost.Controls.Add(mainEditor);
                mainEditor.BringToFront();
            }
            if (hadFocus) mainEditor.Focus();
        }
        if (writerTitle.Visible != on) writerTitle.Visible = on;
        SyncPlaceholder(sideMargin);
        SyncGoalWidget(); SyncFloatingWidgets();
        if (!on) return;
        if (!string.Equals(writerKeyPath, currentPath, StringComparison.OrdinalIgnoreCase))
        {
            writerKeyPath = currentPath;
            RefreshWriterProps();
        }
        writerTitle.SetColors(mainEditor.BackColor, mainEditor.ForeColor);
        writerTitle.SetMargin(sideMargin, rightMargin);
        UpdateSavedDot();
    }

    /// <summary>제목 위 작은 글(유형이 일반이면 "N편", 아니면 유형 이름)과 상세 정보의 유형 · 상태를 파일에 저장된 값으로 맞춘다.</summary>
    private void RefreshWriterProps()
    {
        if (writerTitle == null || currentPath == null) return;
        string type = NovelStore.GetEpisodeType(currentPath);
        string? number = null; // 유형과 상관없이 늘 "N편"
        if (Path.GetDirectoryName(currentPath) is string dir)
        {
            // 목록과 같은 순서(그룹 밖 회차 먼저, 그다음 그룹 순서대로)로 000부터 센다: 000.EP · 001.EP …
            var eps = NovelStore.Episodes(dir);
            var order = eps.Where(p => NovelStore.GroupOfEpisode(p) == null).ToList();
            foreach (var g in NovelStore.Groups(dir)) order.AddRange(eps.Where(p => NovelStore.GroupOfEpisode(p) == g));
            int i = order.FindIndex(p => string.Equals(p, currentPath, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) number = $"{i:000}.EP";
        }
        writerTitle.SetText(number, Path.GetFileNameWithoutExtension(currentPath));
        writerTitle.SetProps(type, NovelStore.GetWriteStatus(currentPath), NovelStore.GetProps(currentPath));
    }

    private void OnEpisodeTypeChosen(string type)
    {
        if (currentPath == null) return;
        NovelStore.SaveEpisodeType(currentPath, type);
        RefreshWriterProps();
        EpisodeMetaChanged?.Invoke();
    }

    private void OnEpisodeStatusChosen(string status)
    {
        if (currentPath == null) return;
        NovelStore.SaveWriteStatus(currentPath, status);
        EpisodeMetaChanged?.Invoke();
        ApplyManuscriptProtection();
        RefreshWriterProps();
        if (status == "집필 완료") ShowToast("원고 보호 — 집필 완료한 원고는 고칠 수 없어요. 상태를 바꾸면 다시 고칠 수 있어요.");
    }

    /// <summary>집필 상태가 [집필 완료]인 회차는 원고 보호로 글 상자를 잠근다(상태를 바꾸면 풀린다). 참고 자료 · 에피소드가 아닌 문서는 해당 없다.</summary>
    private void ApplyManuscriptProtection()
    {
        if (!directEdit || currentPath == null || shownKind != ContentKind.Txt || IsReferenceFile(currentPath)) return;
        bool protect = NovelStore.GetWriteStatus(currentPath) == "집필 완료";
        if (mainEditor.ReadOnly == protect) return;
        if (protect) FlushAutoSave(); // 잠그기 전에 고친 글부터 저장
        mainEditor.ReadOnly = protect;
    }

    private int lastPlaceholderMargin;

    private void SyncPlaceholder(int? sideMargin = null)
    {
        if (!writerPlaceholder) return;
        if (sideMargin is int m) lastPlaceholderMargin = m;
        bool show = WriterLayout && mainEditor.TextLength == 0;
        string? text = show ? "이야기를 시작해 보세요…" : null;
        var color = Themes.Blend(mainEditor.BackColor, mainEditor.ForeColor, 0.4f);
        var at = new Point(lastPlaceholderMargin, 1);
        if (text == mainEditor.Placeholder && (!show || (color == mainEditor.PlaceholderColor && at == mainEditor.PlaceholderAt))) return;
        mainEditor.Placeholder = text;
        mainEditor.PlaceholderColor = color;
        mainEditor.PlaceholderAt = at;
        mainEditor.Invalidate(); // 나타나거나 지워지게 다시 그린다
    }

    // ───────── 글자 수 세기 위젯 ─────────

    private bool goalShown;  // 글자 수 위젯이 켜져 있는가(창을 열 때마다 꺼진 채로 시작)
    private bool goalMoved;  // 끌어서 옮겨 놓았는가
    private Point goalPos;     // 옮겨 놓은 자리(창 좌표). 위젯이 숨겨졌다 돌아올 때 이 값으로 되돌린다
    /// <summary>사이드바의 글자 수 세기 아이콘: 위젯을 켜고 끈다.</summary>
    internal void ToggleCountWidget() => ToggleGoalWidget();
    internal bool GoalWidgetOn => goalWidget is { Visible: true };

    private void SyncGoalWidget()
    {
        if (goalWidget == null) return;
        bool show = directEdit && shownKind == ContentKind.Txt && editorHost.Visible && goalShown; // 편집 용지를 켠 글에서도 글자 수 위젯은 뜬다
        goalWidget.ShowBar = settings.GoalBarLength != 3;
        if (goalWidget.Visible != show) { goalWidget.Visible = show; if (show) { PlaceGoalWidget(); goalWidget.BringToFront(); } }
        if (show) { goalWidget.SetColors(mainEditor.BackColor, mainEditor.ForeColor, theme.Link); UpdateGoalWidget(charsAll, charsSolid); }
    }

    /// <summary>상태 줄이 글자 수를 새로 셀 때마다 위젯에도 알린다.</summary>
    private void UpdateGoalWidget(int all, int solid)
    {
        if (goalWidget == null) return;
        string text = pageMode || txtWeb ? fullText : mainEditor.Text;
        goalWidget.SetCount(GoalCounter.Count(text, settings), Math.Max(1, settings.WriterGoalChars), GoalCounter.UnitLabel(settings));
    }

    /// <summary>위젯의 설정(톱니바퀴): 글자 수 세기 설정 창.</summary>
    internal void OpenGoalSettings()
    {
        using var dlg = new GoalSettingsDialog(settings);
        dlg.ShowDialogOver(HostForm);
        UpdateGoalWidget(0, 0);
        ResizeGoalWidget(); // 막대 길이를 바꿨으면 위젯 폭도
        EpisodeMetaChanged?.Invoke(); // 목록 글자 수 방식이 바뀌었을 수 있으니 목록을 다시 읽게
    }

    /// <summary>글자 수 위젯의 폭(96 DPI 기준). 넓은 모양은 설정의 진행 막대 길이(짧게 · 보통 · 길게)에 따라 달라진다.</summary>
    private int GoalWidgetWidth(bool expanded) => !expanded ? 262 : Math.Clamp(settings.GoalBarLength, 0, 3) switch { 3 => 190, 0 => 206 + 80, 2 => 206 + 320, _ => 206 + 160 }; // 막대 없음 · 짧게 · 길게 · 보통(글자와 퍼센트 자리 206 + 막대)

    /// <summary>접거나 펼칠 때 폭을 바꾼다(오른쪽 끝은 그대로 두고 왼쪽이 늘고 줄게).</summary>
    private void ResizeGoalWidget()
    {
        if (goalWidget == null) return;
        goalWidget.ShowBar = settings.GoalBarLength != 3;
        int w = LogicalToDeviceUnits(GoalWidgetWidth(goalWidget.Expanded));
        int right = goalWidget.Right;
        goalWidget.Bounds = new Rectangle(Math.Max(0, right - w), goalWidget.Top, w, goalWidget.Height);
        goalPos = goalWidget.Location;
    }

    /// <summary>위젯이 얹히는 곳: 창 전체(그래서 글 칸뿐 아니라 파일 트리 위로도 끌어 옮길 수 있다).</summary>
    private Control GoalHost => TopLevelControl ?? (Control)editorHost;

    private void EnsureGoalParent()
    {
        if (goalWidget == null) return;
        var host = GoalHost;
        if (goalWidget.Parent == host) return;
        Point? screen = goalWidget.Parent != null ? goalWidget.Parent.PointToScreen(goalWidget.Location) : null;
        goalWidget.Parent?.Controls.Remove(goalWidget);
        host.Controls.Add(goalWidget);
        if (screen is Point sp) goalWidget.Location = host.PointToClient(sp);
        goalWidget.BringToFront();
    }

    private void PlaceGoalWidget()
    {
        if (goalWidget == null) return;
        EnsureGoalParent();
        var host = GoalHost;
        var size = new Size(LogicalToDeviceUnits(GoalWidgetWidth(goalWidget.Expanded)), LogicalToDeviceUnits(38));
        // 창이 아직 숨어 있거나 크기가 잡히기 전이면 자리를 건드리지 않는다(그때 계산하면 왼쪽 위(0,0)로 눌려 버린다)
        if (host.ClientSize.Width < size.Width || host.ClientSize.Height < size.Height || !host.IsHandleCreated) return;
        if (goalMoved)
        {
            // 옮겨 놓은 자리(기억해 둔 값)를 지키되 창 밖으로 나가지 않게
            int x = Math.Clamp(goalPos.X, 0, Math.Max(0, host.ClientSize.Width - size.Width));
            int y = Math.Clamp(goalPos.Y, 0, Math.Max(0, host.ClientSize.Height - size.Height));
            goalWidget.Bounds = new Rectangle(x, y, size.Width, size.Height);
            goalWidget.BringToFront();
            return;
        }
        // 처음 자리: 글 칸 오른쪽 아래(창 좌표로 바꿔서)
        int right = editorHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - LogicalToDeviceUnits(24);
        int bottom = editorHost.ClientSize.Height - editorHost.Padding.Bottom - LogicalToDeviceUnits(20);
        var at = host.PointToClient(editorHost.PointToScreen(new Point(Math.Max(0, right - size.Width), Math.Max(0, bottom - size.Height))));
        goalWidget.Bounds = new Rectangle(at, size);
        goalWidget.BringToFront();
    }

    /// <summary>상태 줄의 글자 수 칸을 누르면 위젯을 켜고 끈다.</summary>
    private void ToggleGoalWidget()
    {
        goalShown = !goalShown;
        settings.WriterGoalWidget = goalShown; // 켜고 끈 상태를 기억해서 다음 에피소드에도 이어간다
        settings.Save();
        SyncGoalWidget(); SyncFloatingWidgets();
    }

    private ContextMenuStrip? goalMenu;

    private void ShowGoalMenu(Point screen)
    {
        goalMenu?.Dispose();
        var m = goalMenu = new ContextMenuStrip();
        MenuGuard.Attach(m);
        m.Items.Add($"목표 글자 수 바꾸기… (지금 {settings.WriterGoalChars:N0}자)", null, (_, _) => BeginInvoke(AskGoal));
        var spaces = new ToolStripMenuItem("공백 포함해서 세기") { Checked = settings.WriterGoalWithSpaces };
        spaces.Click += (_, _) => { settings.WriterGoalWithSpaces = !settings.WriterGoalWithSpaces; settings.Save(); UpdateGoalWidget(charsAll, charsSolid); };
        m.Items.Add(spaces);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("위젯 닫기 (사이드바의 글자 수 세기 아이콘으로 다시 열어요)", null, (_, _) => { goalShown = false; settings.WriterGoalWidget = false; settings.Save(); SyncGoalWidget(); });
        m.Show(screen);
    }

    private void AskGoal()
    {
        using var dlg = new NovelInputDialog("목표 글자 수", "한 회차의 목표 글자 수", settings.WriterGoalChars.ToString(), firstIsName: false);
        if (dlg.ShowDialogOver(this) != DialogResult.OK) return;
        if (int.TryParse(dlg.FirstValue.Replace(",", ""), out int n) && n > 0)
        {
            settings.WriterGoalChars = Math.Min(n, 10_000_000);
            settings.Save();
            UpdateGoalWidget(charsAll, charsSolid);
        }
    }

}
