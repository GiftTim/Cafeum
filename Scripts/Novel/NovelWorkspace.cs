using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 작품 안의 작업 화면(Muvel의 워크스페이스). 작품에 들어가면 늘 이 화면이다.
/// [아이콘 막대] | [파일 트리 칸] | [문서 칸] (| [옆 문서 칸])
///  · 아이콘 막대: 로고(작품 목록으로) · 파일 트리 · 볼트 파일 · 검색 … 아래쪽 도움말 · 설정 · 전체 화면 · 항상 위.
///  · 파일 트리 칸: EpisodePanel(작품 카드 · 에피소드 · 위키 문서).
///  · 문서 칸: 머리(아이콘 · 이름 · ⋯ · ×) + 회차(MainForm) · 위키(WikiPage) · 비어 있으면 작품 화면(NovelOverview).
///    파일 트리에서 누르면 지금 고른 칸에, Ctrl+누르면 옆 칸에 나눠 연다. 칸마다 문서 하나(탭 없음).
/// 작품에 들어오면 늘 소설 메인에서 시작한다(열어 둔 칸은 기억하지 않는다).
/// </summary>
internal sealed class NovelWorkspace : Panel
{
    private readonly WorkspaceRail rail;
    private readonly MainHeaderBar mainHeader;
    private readonly SplitContainer outer, inner;
    private readonly PaneFrame treeFrame;
    private readonly Panel treeFloat; // 고정하지 않은 파일 트리가 얹히는 자리(문서 위에 덮어 뜬다 · 문서 칸 크기는 그대로)
    private bool treeShown; // 파일 트리가 펼쳐져 있는가(덮어 뜬 것이든 화면을 나눈 것이든)
    private readonly StickyListPanel memoList; // 사이드바 [메모]: 파일 트리 자리에 대신 뜨는 메모 목록
    private readonly string treeGlyph;
    private bool memoShown;
    private readonly WidgetPanel widgetPanel; // 사이드바 [위젯 모음]: 문서 영역 위에 덮어 뜨는 위젯 목록
    private readonly WidgetOverlayForm widgetFrame; // 위젯 모음 덮개(칸 크기를 바꾸지 않고 문서 위에 얹히는 소유 창 · 투명도 조절)
    private bool widgetShown;
    private bool fromWidgetPanel; // 위젯 모음 안의 카드에서 온 요청인가
    private DictionaryWindow? dictWin; // 아이콘 막대 [사전]: 따로 떠 있는 사전 창
    private readonly DocPane left, right;
    private DocPane focused;
    private LibraryPalette? palette;
    private bool chromeHidden;
    private bool restoring;
    private bool centerPending; // 나눈 칸을 반반으로 — 아직 폭이 안 잡혔으면 잡히는 대로

    public EpisodePanel Tree { get; }

    // ───────── 뽀모도로 타이머 위젯 ─────────
    private PomodoroWidget? pomo;
    private readonly System.Windows.Forms.Timer markTimer = new() { Interval = 300 };

    /// <summary>떠 있는 위젯(타이머 · 글자 수 세기)의 사이드바 아이콘을 눌린 모양으로 맞춘다.</summary>
    private void SyncWidgetMarks()
    {
        rail.SetActive("timer", pomo is { Visible: true });
        rail.SetActive("count", focused.CountWidgetOn);
        rail.SetActive("typewriter", AppShared.Settings.Typewriter);
        rail.SetActive("quote", AppShared.Settings.QuickQuotes);
        rail.SetActive("dict", dictWin is { IsDisposed: false, Visible: true });
        // 위젯 목록의 카드도 같은 상태로(켜진 위젯은 눌린 모양)
        widgetPanel.SetActive("timer", pomo is { Visible: true });
        widgetPanel.SetActive("count", focused.CountWidgetOn);
        widgetPanel.SetActive("special", focused.SpecialWidgetOn);
        widgetPanel.SetActive("clock", focused.ClockWidgetOn);
        widgetPanel.SetActive("spell", focused.SpellWidgetOn);
        widgetPanel.SetActive("name", focused.NameWidgetOn);
        widgetPanel.SetActive("formatbar", focused.FormatBarOn);
        widgetPanel.SetActive("memolist", NovelPath != null && MemoWindow.IsOpen(NovelPath));
        widgetPanel.SetActive("typewriter", AppShared.Settings.Typewriter);
        widgetPanel.SetActive("quote", AppShared.Settings.QuickQuotes);
        widgetPanel.SetActive("dict", dictWin is { IsDisposed: false, Visible: true });
    }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (IsHandleCreated) BeginInvoke(SyncPomodoro); }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        BeginInvoke(SyncPomodoro);
        markTimer.Tick -= MarkTick; markTimer.Tick += MarkTick; markTimer.Start();
    }
    private void MarkTick(object? s, EventArgs e) { if (!IsDisposed) SyncWidgetMarks(); }
    private Control? sizedHost; // 위젯 자리를 다시 잡으려고 SizeChanged를 구독한 창(없앨 때 구독을 풀기 위해 기억)
    private void HostSizeChanged(object? s, EventArgs e) { if (pomo is { Visible: true }) PlacePomodoro(); }

    protected override void Dispose(bool disposing)
    {
        if (disposing && sizedHost != null) { sizedHost.SizeChanged -= HostSizeChanged; sizedHost = null; }
        if (disposing) markTimer.Dispose();
        if (disposing && pomo != null) { pomo.Parent?.Controls.Remove(pomo); pomo.Dispose(); pomo = null; }
        base.Dispose(disposing);
    }

    private void TogglePomodoro()
    {
        Pomodoro.Init();
        Pomodoro.S.WidgetShown = !Pomodoro.S.WidgetShown;
        Pomodoro.Save();
        SyncPomodoro();
    }

    private void SyncPomodoro()
    {
        if (IsDisposed) return;
        var host = TopLevelControl;
        bool onMain = inner.Panel2Collapsed && left.DocPath == null; // 소설 메인에서는 위젯을 숨긴다(문서에 들어가면 다시 나타남)
        bool show = Pomodoro.S.WidgetShown && Visible && !onMain && host != null && host.IsHandleCreated;
        if (!show)
        {
            // 에피소드(문서)에서 나가면 타이머도 끝낸다: 도는 중이던 시간과 소리가 멈추고 처음으로 돌아간다
            if (pomo is { Visible: true })
            {
                if (Pomodoro.State != PomoState.Idle) Pomodoro.Reset();
                Pomodoro.S.WidgetShown = false; // 다시 들어와도 저절로 뜨지 않는다(아이콘을 눌러야 켜진다)
            }
            if (pomo != null) pomo.Visible = false;
            return;
        }
        Pomodoro.Init();
        var pal = palette ?? LibraryPalette.From(AppShared.LibraryTheme);
        if (pomo == null)
        {
            pomo = new PomodoroWidget(pal) { Visible = false };
            pomo.CloseRequested += () => { Pomodoro.S.WidgetShown = false; Pomodoro.Save(); SyncPomodoro(); };
            pomo.ModeChanged += PlacePomodoro;
            pomo.Moved += () => { Pomodoro.S.PosX = pomo.Left; Pomodoro.S.PosY = pomo.Top; Pomodoro.Save(); };
            sizedHost = host!;
            sizedHost.SizeChanged += HostSizeChanged;
        }
        else pomo.SetPalette(pal);
        if (pomo.Parent != host) { pomo.Parent?.Controls.Remove(pomo); host!.Controls.Add(pomo); }
        PlacePomodoro();
        pomo.Visible = true;
        pomo.BringToFront();
        SyncWidgetMarks();
    }

    private void PlacePomodoro()
    {
        var host = TopLevelControl;
        if (pomo == null || host == null) return;
        var size = PomodoroWidget.SizeFor(DeviceDpi);
        if (host.ClientSize.Width < size.Width || host.ClientSize.Height < size.Height) return;
        int x, y;
        if (Pomodoro.S.PosX >= 0) { x = Pomodoro.S.PosX; y = Pomodoro.S.PosY; }
        else { x = host.ClientSize.Width - size.Width - LogicalToDeviceUnits(24); y = LogicalToDeviceUnits(80); }
        x = Math.Clamp(x, 0, host.ClientSize.Width - size.Width);
        y = Math.Clamp(y, 0, host.ClientSize.Height - size.Height);
        pomo.Bounds = new Rectangle(new Point(x, y), size);
    }
    public string? NovelPath => Tree.NovelPath;
    public DocPane Focused => focused;

    public event Action? HomeRequested;
    /// <summary>사이드 바의 [도서관]을 눌렀다: 메인 창의 도서관(모든 작품의 참고 자료)으로.</summary>
    public event Action? ReferenceLibraryRequested;
    public event Action? HelpRequested;
    public event Action? SettingsRequested;
    internal void RaiseSettings() => SettingsRequested?.Invoke();
    public event Action? FullScreenRequested;
    public event Action? PinRequested;
    public event Action? SearchRequested;
    /// <summary>몰입 모드로 아이콘 막대 · 칸 머리를 숨기거나 되돌릴 때(창 제목줄도 따라 숨기려고).</summary>
    public event Action<bool>? ChromeVisibilityChanged;
    /// <summary>창 제목을 바꿀 때(지금 고른 칸의 문서 이름).</summary>
    public event Action<string>? TitleChanged;

    public NovelWorkspace(Control vaultFiles)
    {
        DoubleBuffered = true;
        Tree = new EpisodePanel(vaultFiles) { Dock = DockStyle.Fill };
        Tree.BackRequested += () => HomeRequested?.Invoke();
        Tree.OverviewRequested += () => { focused.ShowOverview(); BackToMain(); FocusPane(focused); }; // 작품 카드를 누르면 소설 메인 화면으로
        Tree.OpenRequested += p => Open(p, split: false);
        Tree.OpenSplitRequested += p => Open(p, split: true);
        Tree.PipRequested += p => OpenPip(p);
        Tree.RefClicked += p => { if (focused.DocPath == null) Open(p, split: false); else OpenPip(p); }; // 소설 메인 화면이면 바로 뷰어로, 문서를 보는 중이면 PIP 창으로
        Tree.WikiOpenRequested += p => Open(p, split: false);
        Tree.WikiOpenSplitRequested += p => Open(p, split: true);
        Tree.WikiClassRenamed += (o, n) => { left.GroupRenamed(o, n); right.GroupRenamed(o, n); }; // 분류 이름을 바꾸면 열려 있던 그 분류의 쪽도 새 이름으로
        Tree.GroupOpenRequested += (k, key) => OpenGroup(k, key); // 파일 트리 분류 줄의 [분류 문서 열기]
        Tree.CanvasRequested += g => { if (NovelPath is string d) Open(PlotBoardStore.PathFor(d, g), split: false); }; // 에피소드 그룹의 플롯 보드
        Tree.SnapDragging += ShowSnap;
        Tree.SnapDropped += DropSnap;
        Tree.WikiAboutToChange += p => CloseDocsUnder(p);
        var renamedPanes = new List<DocPane>();
        Tree.PathAboutToChange += p => { renamedPanes.Clear(); renamedPanes.AddRange(CloseDocsUnder(p)); };
        Tree.EpisodeRenamed += (op, np) => { foreach (var pane in renamedPanes) pane.Open(np); renamedPanes.Clear(); RelinkBoards(op, np); };

        treeFrame = new PaneFrame(Icons.FolderGlyph, "파일 트리") { Dock = DockStyle.Fill };
        treeFrame.Body.Controls.Add(Tree);
        treeFrame.ShowClose = false; // 파일 트리는 [×] 없이(아이콘 막대의 [파일 트리]로 여닫는다)
        treeFrame.ShowPin = true; // 오른쪽 위 압정: 켜면 화면을 나눠 붙이고, 끄면 문서 위에 덮어 띄운다
        treeFrame.PinOn = AppShared.Settings.TreePinned;
        treeFrame.PinClicked += ToggleTreePin;
        treeFloat = new Panel { Visible = false };
        treeFloat.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 1, Name = "edge" }); // 문서와 구분하는 오른쪽 선
        treeGlyph = treeFrame.Glyph;
        memoList = new StickyListPanel { Dock = DockStyle.Fill, Visible = false };
        treeFrame.Body.Controls.Add(memoList);
        widgetPanel = new WidgetPanel { Dock = DockStyle.Fill, Visible = false };
        widgetPanel.Toggled += key => { fromWidgetPanel = true; try { OnRail(key); } finally { fromWidgetPanel = false; } }; // 덮개 안에서 누른 것은 덮개를 닫지 않는다. // 카드를 누르면 사이드바 아이콘을 누른 것과 같다
        widgetPanel.SettingsRequested += ShowWidgetMenu; // 카드 오른쪽 위 톱니바퀴: 공통(사이드바에 넣기 · 빼기) + 그 위젯의 설정
        // 위젯 모음은 파일 트리 칸을 늘리고 줄이지 않고, 문서 위에 그냥 덮어 얹는다(칸 크기는 그대로)
        widgetFrame = new WidgetOverlayForm(widgetPanel, AppShared.Settings.WidgetOverlayOpacity);
        widgetFrame.CloseClicked += () => ShowWidgetOverlay(false);
        widgetFrame.OpacityChanged += v => { AppShared.Settings.WidgetOverlayOpacity = v; AppShared.Settings.Save(); };
        StickyNotes.ListRequested += OnMemoListRequested;
        MemoWindow.StateChanged += SyncWidgetMarks; // 메모 목록 창이 열리거나 닫히면 카드의 눌린 모양도 맞춘다
        Disposed += (_, _) => { StickyNotes.ListRequested -= OnMemoListRequested; MemoWindow.StateChanged -= SyncWidgetMarks; };

        left = new DocPane(this) { Dock = DockStyle.Fill };
        right = new DocPane(this) { Dock = DockStyle.Fill };
        focused = left;
        foreach (var pane in new[] { left, right })
        {
            pane.FocusRequested += FocusPane;
            pane.CloseRequested += ClosePane;
            pane.ContentChanged += () =>
            {
                bool has = left.DocPath != null;
                if (!restoring && leftHadDoc && !has) BackToMain(); // 문서가 닫혀 소설 메인으로 돌아왔다(위키의 [뒤로] · 문서 창 닫힘 등)
                leftHadDoc = has;
                SyncFocusVisuals();
            };
            pane.HomeRequested += () => HomeRequested?.Invoke();
        }

        inner = new SplitContainer { Dock = DockStyle.Fill, Panel2Collapsed = true, SplitterWidth = 4 };
        inner.SizeChanged += (_, _) => { if (centerPending && inner.Width > 200) { centerPending = false; inner.SplitterDistance = inner.Width / 2; } };
        inner.Panel1.Controls.Add(left);
        inner.Panel2.Controls.Add(right);
        outer = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 4, Panel1Collapsed = true };
        outer.Panel1.Controls.Add(treeFrame);
        outer.Panel2.Controls.Add(inner);

        rail = new WorkspaceRail { Dock = DockStyle.Left };
        rail.Clicked += OnRail;
        mainHeader = new MainHeaderBar { Dock = DockStyle.Top, Visible = false };
        mainHeader.Clicked += OnHeader;

        Controls.Add(outer);
        Controls.Add(rail);
        Controls.Add(mainHeader);
        Controls.Add(treeFloat);
        treeFloat.BringToFront();
        outer.SizeChanged += (_, _) => { LayoutWidgetFrame(); LayoutTreeFloat(); };
        outer.LocationChanged += (_, _) => { LayoutWidgetFrame(); LayoutTreeFloat(); };
        ParentChanged += (_, _) => HookOverlayOwner();
        Disposed += (_, _) => widgetFrame.Dispose();
        // 핸들이 생길 때는 아직 폭이 작아서 SplitterDistance가 반토막으로 눌린다 — 폭이 잡힌 뒤 한 번만 정한다.
        HandleCreated += (_, _) => outer.SplitterWidth = inner.SplitterWidth = Math.Max(3, LogicalToDeviceUnits(4));
        outer.SizeChanged += (_, _) => ApplyTreeWidth();
        outer.SplitterMoved += (_, _) => { SyncTreeReserve(); LayoutWidgetFrame(); };
        SyncRail();
    }

    // ───────── 작품 열기 · 닫기 ─────────

    /// <summary>이 작품을 연다. 지난번에 열어 둔 칸들을 되살린다.</summary>
    public void LoadNovel(string novelDir)
    {
        CloseAll();
        Tree.LoadNovel(novelDir);
        memoList.SetNovel(novelDir);
        ShowMemo(false);
        restoring = true;
        try
        {
            left.ShowOverview();
            right.ShowOverview();
            inner.Panel2Collapsed = true;
            // 작품을 열면 늘 소설 메인에서 시작한다(마지막에 열어 둔 회차를 되살리지 않는다).
            focused = left;
            SetTreeVisible(left.DocPath != null); // 소설 메인으로 들어갈 때는 파일 트리를 닫아 둔다(문서가 열려 있던 작품은 그대로 연다)
            leftHadDoc = left.DocPath != null;
        }
        finally { restoring = false; }
        SyncFocusVisuals();
    }

    /// <summary>열린 문서를 모두 저장하고 닫는다(작품 목록으로 나갈 때 · 창을 닫을 때).</summary>
    public void CloseAll()
    {
        restoring = true;
        try { left.CloseContent(); right.CloseContent(); }
        finally { restoring = false; }
    }

    /// <summary>문서를 연다. 이미 어느 칸에 열려 있으면 그 칸을 고른다. split이면 옆 칸에.</summary>
    /// <summary>대분류("category", 키) · 분류("class", 이름)의 쪽을 지금 고른 칸에 연다(이미 열려 있으면 그 칸으로).</summary>
    public void OpenGroup(string kind, string key)
    {
        if (treeShown && !chromeHidden && !restoring) SetTreeVisible(false); // 대분류 · 분류 쪽은 파일 트리를 닫고 넓게 본다
        string vp = DocPane.GroupPath(kind, key);
        var already = new[] { left, right }.FirstOrDefault(p => (p == left || !inner.Panel2Collapsed) && string.Equals(p.DocPath, vp, StringComparison.OrdinalIgnoreCase));
        if (already != null) { FocusPane(already); return; }
        focused.OpenGroup(kind, key);
        FocusPane(focused);
    }

    public void Open(string path, bool split)
    {
        string full = Path.GetFullPath(path);
        var already = new[] { left, right }.FirstOrDefault(p => (p == left || !inner.Panel2Collapsed) && p.HasOpen(full));
        if (already != null)
        {
            if (!string.Equals(already.DocPath, full, StringComparison.OrdinalIgnoreCase)) already.Open(full); // 숨어 있던 참고 자료 탭이면 그 탭으로
            FocusPane(already);
            return;
        }
        DocPane target = focused;
        if (split)
        {
            if (inner.Panel2Collapsed) { inner.Panel2Collapsed = false; CenterSplit(); right.ShowOverview(); }
            target = focused == left ? right : left;
        }
        target.Open(full);
        FocusPane(target);
    }

    // ───────── 끌어서 열기(창 스냅처럼) ─────────

    private SnapPreview? snapPreview;

    /// <summary>
    /// 파일 트리에서 끌고 온 문서를 놓을 칸. 나뉘어 있으면 마우스 밑 칸, 한 칸뿐이면 왼쪽 반 · 오른쪽 반
    /// (소설 메인뿐이면 그 칸 전체). area는 미리보기 자리(화면 좌표). 문서 칸 밖이면 null.
    /// </summary>
    private DocPane? SnapTarget(Point screen, out Rectangle area)
    {
        area = Rectangle.Empty;
        if (treeFloat.Visible && treeFloat.RectangleToScreen(treeFloat.ClientRectangle).Contains(screen)) return null; // 덮어 뜬 파일 트리 위에서는 밑의 문서 칸에 놓지 않는다
        var pt = inner.PointToClient(screen);
        if (!inner.ClientRectangle.Contains(pt)) return null;
        if (!inner.Panel2Collapsed)
        {
            bool r = pt.X >= inner.Panel2.Left;
            area = inner.RectangleToScreen((r ? inner.Panel2 : inner.Panel1).Bounds);
            return r ? right : left;
        }
        if (left.DocPath == null) { area = inner.RectangleToScreen(inner.ClientRectangle); return left; }
        int half = inner.Width / 2;
        bool onRight = pt.X >= half;
        area = inner.RectangleToScreen(onRight ? new Rectangle(half, 0, inner.Width - half, inner.Height) : new Rectangle(0, 0, half, inner.Height));
        return onRight ? right : left;
    }

    /// <summary>플롯 보드에서 에피소드 · 위키 문서를 눌렀을 때: 옆 칸에 같은 종류(에피소드면 에피소드, 위키면 위키)가 열려 있으면 그 칸을 누른 문서로 바꾸고(보드는 그대로),
    /// 아니면 보드를 닫고 보드가 있던 칸에 연다.</summary>
    public void OpenFromBoard(DocPane board, string path, bool episode)
    {
        string full = Path.GetFullPath(path);
        var other = board == left ? right : left;
        bool otherShown = other == left || !inner.Panel2Collapsed;
        var target = otherShown && (episode ? other.HasEpisode : other.HasWiki) ? other : board;
        if (!string.Equals(target.DocPath, full, StringComparison.OrdinalIgnoreCase)) target.Open(full);
        FocusPane(target);
    }

    /// <summary>회차 이름이 바뀌면 플롯 보드의 링크도 새 이름을 가리키게 한다(열려 있는 보드는 먼저 저장하고, 고친 뒤 다시 읽는다).</summary>
    private void RelinkBoards(string oldPath, string newPath)
    {
        if (NovelPath is not string d || PlotBoardStore.IsBoard(newPath)) return;
        left.SaveBoard(); right.SaveBoard();
        PlotBoardStore.RelinkAll(d, oldPath, newPath);
        left.ReloadBoard(); right.ReloadBoard();
    }

    private void ShowSnap(Point screen)
    {
        if (SnapTarget(screen, out var area) == null) { snapPreview?.Hide(); return; }
        int pad = LogicalToDeviceUnits(6);
        area.Inflate(-pad, -pad);
        snapPreview ??= new SnapPreview();
        snapPreview.BackColor = palette?.Accent ?? SystemColors.Highlight;
        if (snapPreview.Bounds != area) snapPreview.Bounds = area;
        if (!snapPreview.Visible) snapPreview.Show(FindForm());
    }

    private void DropSnap(string path, Point? screen)
    {
        snapPreview?.Hide();
        if (screen is not Point pt || SnapTarget(pt, out _) is not DocPane target) return;
        string full = Path.GetFullPath(path);
        bool Same(string? p) => p != null && string.Equals(p, full, StringComparison.OrdinalIgnoreCase);
        if (!inner.Panel2Collapsed || left.DocPath == null)
        {
            var other = target == left ? right : left;
            if (!inner.Panel2Collapsed && Same(other.DocPath) && target.DocPath is string mine && !NovelStore.IsReferencePath(mine))
            {
                // 옆 칸에 열려 있던 문서를 이쪽으로 끌었다: 두 칸이 자리를 바꾼다
                restoring = true;
                try { other.CloseContent(); target.Open(full); other.Open(mine); }
                finally { restoring = false; }
                leftHadDoc = left.DocPath != null;
                SyncFocusVisuals();
                FocusPane(target);
                return;
            }
            if (!inner.Panel2Collapsed && Same(other.DocPath)) { FocusPane(other); return; }
            if (!Same(target.DocPath)) target.Open(full);
            FocusPane(target);
            return;
        }
        // 한 칸에 문서가 열려 있다: 둘로 나눠 놓은 쪽에 열고, 있던 문서는 반대쪽으로
        if (Same(left.DocPath)) { FocusPane(left); return; }
        inner.Panel2Collapsed = false;
        CenterSplit();
        if (target == left && left.DocPath is string moving && !NovelStore.IsReferencePath(moving))
        {
            restoring = true;
            try { left.CloseContent(); right.Open(moving); left.Open(full); }
            finally { restoring = false; }
            leftHadDoc = true;
        }
        else
        {
            target = right; // 참고 자료 탭 묶음은 옮기지 않고 새 문서를 오른쪽에
            right.Open(full);
        }
        SyncFocusVisuals();
        FocusPane(target);
    }

    private void CenterSplit()
    {
        if (inner.Width > 200) inner.SplitterDistance = inner.Width / 2;
        else centerPending = true;
    }

    /// <summary>이 경로(폴더면 그 안 전부)를 연 칸을 닫는다. 닫은 칸들을 돌려준다(이름 바꾼 뒤 다시 열 때).</summary>
    public List<DocPane> CloseDocsUnder(string path)
    {
        var closed = new List<DocPane>();
        foreach (var pane in new[] { left, right })
        {
            if (pane.CloseRefsUnder(path)) closed.Add(pane); // 참고 자료 탭은 그 탭만 닫는다
            string? p = pane.DocPath;
            if (p != null && (string.Equals(p, path, StringComparison.OrdinalIgnoreCase) || p.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                pane.ShowOverview();
                closed.Add(pane);
            }
        }
        return closed;
    }

    private void FocusPane(DocPane pane)
    {
        if (pane == right && inner.Panel2Collapsed) pane = left;
        focused = pane;
        SyncFocusVisuals();
        Tree.MarkCurrent(pane.DocPath);
        TitleChanged?.Invoke(pane.DocPath is string p && !DocPane.IsGroupPath(p) ? Path.GetFileNameWithoutExtension(p) : Path.GetFileName(NovelPath ?? ""));
    }

    private void SyncFocusVisuals()
    {
        bool two = !inner.Panel2Collapsed;
        left.Focused = two && focused == left;
        right.Focused = two && focused == right;
        UpdateChrome(); // 소설 메인이면 막대 대신 위쪽 머리 줄, 문서 안이면 왼쪽 아이콘 막대
        // 소설 메인 화면 한 칸뿐이면 [×]는 할 일이 없으니 숨긴다(문서가 열려 있거나 칸이 둘이면 보인다)
        left.ShowClose = two || left.DocPath != null;
        right.ShowClose = true;
        Tree.MarkCurrent(focused.DocPath);
    }

    /// <summary>칸의 × : 옆 칸이 있으면 이 칸을 없애고(오른쪽 칸 문서는 왼쪽으로), 하나뿐이면 작품 화면으로.</summary>
    private void ClosePane(DocPane pane)
    {
        if (inner.Panel2Collapsed) { left.ShowOverview(); BackToMain(); FocusPane(left); return; }
        if (pane == left)
        {
            string? moving = right.DocPath;
            right.CloseContent();
            if (moving != null) left.Open(moving); else left.ShowOverview();
        }
        else right.CloseContent();
        inner.Panel2Collapsed = true;
        FocusPane(left);
    }

    /// <summary>참고 자료를 항상 위에 뜨는 작은 창(PIP)으로 옮긴다. 칸의 탭은 닫는다.</summary>
    public void OpenPip(string path)
    {
        BeginInvoke(() => // 눌린 버튼이 든 문서를 그 자리에서 닫지 않게 한 박자 늦춘다
        {
            var held = new List<DocPane>();
            foreach (var pane in new[] { left, right }) if (pane.BeginPip(path)) held.Add(pane); // 참고 자료 탭은 칸을 그대로 두고 안내 글만 남긴다
            if (held.Count == 0) CloseDocsUnder(path); // 회차 · 위키는 같은 문서를 두 곳에서 고치지 않게 칸을 닫는다
            // PIP 창은 하나만: 이미 떠 있으면 그 창에 탭으로 더한다. 새로 뜰 때는 Cafeum 창이 전체 화면이어도(항상 위여도) 그 앞에 뜬다(소유 창)
            var pip = PipForm.Open(path, FindForm(), out _);
            void Closed(string p)
            {
                if (!string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) return;
                pip.TabClosed -= Closed;
                foreach (var pane in held) if (!pane.IsDisposed) pane.EndPip(path); // 그 탭을 닫으면 칸에 남겨 둔 안내 글도 걷는다
            }
            pip.TabClosed += Closed;
        });
    }

    /// <summary>창 제목을 지금 고른 칸 기준으로 다시 알린다(작품 이름을 바꾼 뒤).</summary>
    public void RefreshTitle() => FocusPane(focused);

    /// <summary>문서 칸이 둘로 나뉘어 있는가(반반).</summary>
    public bool IsSplit => !inner.Panel2Collapsed;

    /// <summary>창의 항상 위 상태를 머리 줄의 압정 아이콘에 알린다.</summary>
    public void SetPinned(bool on) => mainHeader.Pinned = on;

    /// <summary>창의 전체 화면 상태를 머리 줄의 아이콘에 알린다.</summary>
    public void SetFullScreenIcon(bool on) { mainHeader.FullOn = on; left.FullOn = on; right.FullOn = on; }

    /// <summary>Ctrl+W: 지금 고른 칸을 닫는다.</summary>
    public void CloseFocused() => ClosePane(focused);

    /// <summary>Ctrl+Tab: 옆 칸으로.</summary>
    public void CycleFocus() { if (!inner.Panel2Collapsed) FocusPane(focused == left ? right : left); }

    // ───────── 아이콘 막대 ─────────

    private ContextMenuStrip? widgetMenu;

    /// <summary>위젯 카드의 톱니바퀴: 모든 위젯 공통 [사이드바에 넣기 · 빼기], 설정이 있는 위젯은 그 설정도.</summary>
    private void ShowWidgetMenu(string key)
    {
        if (key == "formatbar") { BeginInvoke(() => { using var dlg = new EpisodeFormatBarSettingsDialog(AppShared.Settings); dlg.ShowDialogOver(FindForm()); }); return; } // 서식줄은 사이드바 아이콘이 없어서 곧바로 설정 창
        widgetMenu?.Dispose();
        var m = widgetMenu = new ContextMenuStrip();
        MenuGuard.Attach(m);
        var s = AppShared.Settings;
        bool shown = WorkspaceRail.IsShown(s, key);
        m.Items.Add(shown ? "사이드바에서 빼기" : "사이드바에 넣기", null, (_, _) => BeginInvoke(() => { WorkspaceRail.SetShown(s, key, !shown); s.Save(); ApplyRailSettings(); }));
        if (key == "clock")
        {
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add($"시계 위치… ({s.ClockCity})", null, (_, _) => BeginInvoke(() =>
            {
                using var dlg = new ClockZoneDialog(s.ClockZoneId);
                if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK) return;
                s.ClockZoneId = dlg.ZoneId; s.ClockCity = dlg.City; s.Save();
                left.ApplyClockPlace(); right.ApplyClockPlace();
            }));
        }
        if (key == "special")
        {
            m.Items.Add(new ToolStripSeparator());
            var size = new ToolStripMenuItem("특수문자 크기");
            string[] names = { "작게", "중간", "크게" };
            for (int i = 0; i < 3; i++)
            {
                int level = i;
                size.DropDownItems.Add(new ToolStripMenuItem(names[i], null, (_, _) => BeginInvoke(() => { s.SpecialCharSize = level; s.Save(); left.ApplySpecialSize(); right.ApplySpecialSize(); })) { Checked = s.SpecialCharSize == i });
            }
            m.Items.Add(size);
        }
        if (key == "spell")
        {
            // 맞춤법 검사기 설정: 회차 글의 빨간 줄과, 한국어 사전으로 찾은 "사전에 없는 말"까지 보일지
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem("회차 글에 빨간 줄 긋기", null, (_, _) => BeginInvoke(() => { s.EpisodeSpellUnderline = !s.EpisodeSpellUnderline; s.Save(); left.RefreshSpell(); right.RefreshSpell(); }))
                { Checked = s.EpisodeSpellUnderline, ToolTipText = "맞춤법이 틀린 곳 밑에 빨간 물결 줄을 그어요(오른쪽 클릭으로 고치기)" });
            m.Items.Add(new ToolStripMenuItem("사전에 없는 말도 표시", null, (_, _) => BeginInvoke(() => { s.EpisodeSpellDictionary = !s.EpisodeSpellDictionary; s.Save(); left.RefreshSpell(); right.RefreshSpell(); }))
                { Checked = s.EpisodeSpellDictionary, Enabled = s.EpisodeSpellUnderline, ToolTipText = "한국어 사전에 없는 말에도 빨간 줄을 그어요. 끄면 되/돼 · 띄어쓰기 같은 확실한 규칙만" });
        }
        if (key == "count")
        {
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("글자 수 세기 설정…", null, (_, _) => BeginInvoke(() => focused.OpenCountSettings()));
        }
        if (key == "typewriter")
        {
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("타입라이터 설정…", null, (_, _) => BeginInvoke(() =>
            {
                using var dlg = new TypewriterSettingsDialog(s.TypewriterDim);
                if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK) return;
                s.TypewriterDim = dlg.Dim; s.Save();
                left.ApplyWriterOptions(); right.ApplyWriterOptions(); // 열려 있는 글 칸들에 바로 반영
            }));
        }
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(Cursor.Position);
    }

    private void OnRail(string key)
    {
        switch (key)
        {
            case "library": case "reflib": case "novel": case "back": case "memo": case "tree": case "files": case "search": case "dict":
            case "help": case "settings": case "full": case "pin":
                if (!fromWidgetPanel) ShowWidgetOverlay(false); // 다른 사이드 바 아이콘을 누르면 위젯 모음 덮개는 닫고 그 창으로 돌아간다
                break;
        }
        switch (key)
        {
            case "library": HomeRequested?.Invoke(); break; // 서재 아이콘: 작품 목록으로
            case "reflib": ReferenceLibraryRequested?.Invoke(); break; // 도서관 아이콘: 메인 창의 [도서관](모든 작품의 참고 자료)으로
            case "novel": focused.ShowOverview(); BackToMain(); FocusPane(focused); break; // 책 아이콘: 소설 메인으로
            case "back": HomeRequested?.Invoke(); break;
            case "memo": StickyNotes.NewNote(NovelPath, FindForm()); break; // 새 메모(목록은 메모 창의 [메모 목록]에서)
            case "widget": // 문서 위에 위젯 모음을 덮어 띄운다(다시 누르면 닫는다)
                ShowWidgetOverlay(!widgetShown);
                break;
            case "dict": ToggleDictionary(); break; // 사전 창 켜고 끄기
            case "tree":
                if (!treeShown || memoShown || Tree.ShowingFiles) { ShowMemo(false); SetTreeVisible(true); Tree.ShowPage(0); treeFrame.Title = "파일 트리"; }
                else SetTreeVisible(false);
                break;
            case "files":
                if (!treeShown || memoShown || !Tree.ShowingFiles) { ShowMemo(false); SetTreeVisible(true); Tree.ShowPage(2); treeFrame.Title = "볼트 파일"; }
                else SetTreeVisible(false);
                break;
            case "search": NotReady("검색 보드"); break;
            case "timer": TogglePomodoro(); break; // 뽀모도로 타이머 위젯 켜고 끄기
            case "count": focused.ToggleCountWidget(); break; // 글자 수 세기 위젯 켜고 끄기
            case "memolist": MemoWindow.Toggle(NovelPath, FindForm(), palette ?? LibraryPalette.From(AppShared.LibraryTheme)); SyncWidgetMarks(); break; // 메모 목록 창 열고 닫기
            case "name": focused.ToggleNameWidget(); SyncWidgetMarks(); break; // 이름 생성기 위젯 켜고 끄기
            case "spell": focused.ToggleSpellWidget(); SyncWidgetMarks(); break; // 맞춤법 검사기 위젯 켜고 끄기
            case "formatbar": focused.ToggleFormatBar(); SyncWidgetMarks(); break; // 서식줄 추가(회차 전용 편집기)
            case "clock": focused.ToggleClockWidget(); SyncWidgetMarks(); break; // 시계 위젯(플립 시계) 켜고 끄기
            case "special": focused.ToggleSpecialWidget(); SyncWidgetMarks(); break; // 특수문자 위젯 켜고 끄기(위젯 모음에서)
            case "typewriter": ToggleWriterOption(true); break; // 타입라이터 켜고 끄기
            case "quote": ToggleWriterOption(false); break; // 빠른 따옴표 켜고 끄기
            case "help": HelpRequested?.Invoke(); break;
            case "settings": SettingsRequested?.Invoke(); break;
            case "full": FullScreenRequested?.Invoke(); break;
            case "pin": PinRequested?.Invoke(); break;
        }
        SyncRail();
    }

    /// <summary>소설 메인(칸이 하나뿐이고 문서가 없을 때)에는 왼쪽 막대 대신 위쪽 머리 줄을, 문서 안에서는 왼쪽 막대를 보인다. 몰입 모드에서는 둘 다 숨긴다.</summary>
    private void UpdateChrome()
    {
        bool onMain = inner.Panel2Collapsed && left.DocPath == null;
        rail.Visible = !chromeHidden && !onMain;
        rail.DocMode = !onMain;
        if (onMain && widgetShown) ShowWidgetOverlay(false); // 소설 메인 창에는 위젯 모음이 없다
        if (IsHandleCreated) BeginInvoke(SyncPomodoro);
        mainHeader.Visible = !chromeHidden && onMain;
        left.HeaderVisible = !chromeHidden && !onMain; // 소설 메인에는 칸 머리 줄(이름 · ×)도 없다
        right.HeaderVisible = !chromeHidden;
        bool two = !inner.Panel2Collapsed;
        left.ShowTools = !two; // 칸이 하나면 그 칸 머리 오른쪽 위에, 둘이면 오른쪽 칸 머리에만 전체 화면 · 배경음악 · 새로고침
        right.ShowTools = two;
    }

    /// <summary>소설 메인 머리 줄의 로고 · 버튼.</summary>
    private void OnHeader(string key)
    {
        switch (key)
        {
            case "logo": HomeRequested?.Invoke(); break;
            case "help": HelpRequested?.Invoke(); break;
            case "pin": PinRequested?.Invoke(); break;
            case "full": FullScreenRequested?.Invoke(); break;
            case "settings": SettingsRequested?.Invoke(); break;
            case "refresh": RefreshMain(); break;
        }
    }

    /// <summary>F5 · 새로고침(소설 메인): 열린 문서가 없을 때 작품을 디스크에서 다시 읽는다.</summary>
    public void RefreshMain()
    {
        if (NovelPath is string d && inner.Panel2Collapsed && left.DocPath == null) LoadNovel(d);
    }

    /// <summary>새로고침(어느 화면에서든): 소설 메인이면 작품을 다시 읽고, 문서가 열려 있으면 문서는 그대로 두고 회차 · 위키 · 참고 자료 목록만 다시 읽는다.</summary>
    public void RefreshWorkspace()
    {
        if (NovelPath is not string d) return;
        if (inner.Panel2Collapsed && left.DocPath == null) { LoadNovel(d); return; }
        Tree.Reload(); Tree.ReloadWiki(); Tree.ReloadRefs();
    }

    /// <summary>지금 고른 칸이 참고 자료(읽는 글)를 보고 있는가 — 뷰어에서는 F5가 낭독 시작/정지라서 새로고침으로 가로채지 않는다.</summary>
    public bool FocusedIsReference => focused.DocPath is string p && !DocPane.IsGroupPath(p) && NovelStore.IsReferencePath(p);

    /// <summary>칸 머리의 전체 화면 아이콘이 부른다.</summary>
    public void RaiseFullScreen() => FullScreenRequested?.Invoke();

    /// <summary>아직 기능을 넣지 않은 아이콘(검색 보드).</summary>
    private void NotReady(string what) =>
        MessageBox.Show(FindForm(), $"{what}는 아직 준비 중이에요. 아이콘 자리만 먼저 만들어 두었어요.", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);

    /// <summary>[타입라이터] · [빠른 따옴표]를 켜고 끈다(설정에 저장하고, 열려 있는 글 칸들에 바로 반영).</summary>
    private void ToggleWriterOption(bool typewriter)
    {
        var s = AppShared.Settings;
        if (typewriter && !s.Typewriter && (focused.TypewriterBlocked() || left.TypewriterBlocked() || right.TypewriterBlocked())) return; // 2쪽 이상 나란히 보기에서는 켜지 않는다
        if (typewriter) s.Typewriter = !s.Typewriter; else s.QuickQuotes = !s.QuickQuotes;
        s.Save();
        left.ApplyWriterOptions();
        right.ApplyWriterOptions();
    }

    /// <summary>설정 > 아이콘 막대의 순서 · 켜고 끄기를 반영한다.</summary>
    public void ApplyRailSettings() { rail.ApplySettings(AppShared.Settings); SyncRail(); }

    private bool leftHadDoc;

    /// <summary>에피소드나 위키에 들어갔다가 소설 메인으로 돌아올 때: 칸이 하나뿐이면 파일 트리를 다시 닫는다.</summary>
    private void BackToMain()
    {
        leftHadDoc = false;
        if (!inner.Panel2Collapsed) return;
        if (chromeHidden) treeClosedBeforeChromeHid = true; // 몰입 모드 중이면 몰입을 끝낼 때 닫힌 채로 돌아온다
        else SetTreeVisible(false);
    }

    private bool treeWidthPending = true;

    /// <summary>파일 트리 칸 폭(340)을 폭이 잡힌 뒤 한 번만 정한다. 닫혀 있으면 열릴 때 정한다.</summary>
    private void ApplyTreeWidth()
    {
        if (!treeWidthPending || outer.Panel1Collapsed || outer.Width < LogicalToDeviceUnits(700)) return;
        treeWidthPending = false;
        outer.SplitterDistance = LogicalToDeviceUnits(340);
    }

    private int treeW; // 파일 트리를 펼쳤을 때의 폭(px). 0이면 아직 정해지지 않은 처음 폭(340)

    /// <summary>파일 트리의 폭: 열려 있으면 지금 폭을 기억하고, 닫혀 있으면 마지막으로 열었던 폭(처음엔 340).</summary>
    private int TreePx() { if (!outer.Panel1Collapsed && outer.SplitterDistance > 0) treeW = outer.SplitterDistance; return treeW > 0 ? treeW : LogicalToDeviceUnits(340); }

    /// <summary>나란히 보기 배율의 기준: 트리가 닫혀 있으면 펼쳤을 때 줄어들 폭을 EpisodeEditor에 알린다.</summary>
    private void SyncTreeReserve() => EpisodeEditor.TreeReserve = outer.Panel1Collapsed ? TreePx() + outer.SplitterWidth : 0;

    private void SetTreeVisible(bool v) { PlaceTree(v); SyncRail(); }

    /// <summary>파일 트리를 펼치거나 접는다. 고정했으면 화면을 나눠 왼쪽 칸에, 아니면 문서 위에 덮어 띄운다(문서 칸 크기는 그대로).</summary>
    private void PlaceTree(bool show)
    {
        TreePx(); // 닫히기 전의 폭을 기억해 둔다
        treeShown = show;
        bool pinned = AppShared.Settings.TreePinned;
        Control host = pinned ? outer.Panel1 : treeFloat;
        if (show && treeFrame.Parent != host)
        {
            host.Controls.Add(treeFrame);
            treeFrame.BringToFront(); // 오른쪽 선이 먼저 자리를 잡고 나머지를 트리가 채운다
        }
        outer.Panel1Collapsed = !(show && pinned);
        ApplyTreeWidth();
        if (show && !pinned && !treeFloat.Visible) { treeFloat.Bounds = OverlayBounds(); treeFloat.Visible = true; }
        else if (!show || pinned) treeFloat.Visible = false;
        SyncTreeReserve();
    }

    /// <summary>파일 트리 오른쪽 위 압정: 고정(화면 나누기)과 덮어 띄우기를 바꾼다. 다음에 켤 때도 그대로다.</summary>
    private void ToggleTreePin()
    {
        var s = AppShared.Settings;
        s.TreePinned = !s.TreePinned;
        s.Save();
        treeFrame.PinOn = s.TreePinned;
        SetTreeVisible(true);
    }

    private void LayoutTreeFloat() { if (treeShown && !AppShared.Settings.TreePinned) treeFloat.Bounds = OverlayBounds(); }

    /// <summary>덮개(위젯 모음 · 고정하지 않은 파일 트리)의 자리(이 칸 기준): 아이콘 막대 바로 옆에서 위 · 아래 끝까지, 폭은 파일 트리와 같게(창이 좁으면 창의 반).</summary>
    private Rectangle OverlayBounds()
    {
        int min = LogicalToDeviceUnits(240);
        return new Rectangle(outer.Left, outer.Top, Math.Min(Math.Max(min, TreePx()), Math.Max(min, outer.Width / 2)), outer.Height);
    }

    private void SyncRail()
    {
        SyncTreeReserve();
        rail.Selected = !treeShown ? null : memoShown ? "memo" : Tree.ShowingFiles ? "files" : "tree";
        rail.SetActive("widget", widgetShown); // 위젯 모음이 떠 있으면 눌린 모양
        SyncWidgetMarks();
    }

    /// <summary>왼쪽 칸에 메모 목록(true) 또는 파일 트리(false)를 보인다.</summary>
    private void ShowMemo(bool on)
    {
        memoShown = on;
        memoList.Visible = on;
        Tree.Visible = !on;
        if (on) { treeFrame.Title = "메모"; treeFrame.Glyph = WorkspaceRail.Catalog.First(c => c.Key == "memo").Glyph; memoList.BringToFront(); }
        else { treeFrame.Title = Tree.ShowingFiles ? "볼트 파일" : "파일 트리"; treeFrame.Glyph = treeGlyph; }
    }

    /// <summary>위젯 모음을 문서 위에 덮어 띄우거나(true) 닫는다(false). 칸 크기는 바꾸지 않는다.</summary>
    private void ShowWidgetOverlay(bool on)
    {
        widgetShown = on;
        if (on)
        {
            if (treeShown && !AppShared.Settings.TreePinned) SetTreeVisible(false); // 같은 자리에 덮어 뜨는 파일 트리는 닫는다
            HookOverlayOwner();
            LayoutWidgetFrame();
            if (!widgetFrame.Visible) { if (FindForm() is Form f) widgetFrame.Show(f); else widgetFrame.Show(); }
        }
        else if (widgetFrame.Visible) widgetFrame.Hide();
        SyncRail();
    }

    private Form? overlayOwner;
    /// <summary>주 창이 움직이거나 크기가 바뀌거나 가려질 때 덮개도 따라가게 한다.</summary>
    private void HookOverlayOwner()
    {
        var f = FindForm();
        if (f == overlayOwner) return;
        if (overlayOwner != null) { overlayOwner.LocationChanged -= OnOwnerMoved; overlayOwner.SizeChanged -= OnOwnerMoved; }
        overlayOwner = f;
        if (f != null) { f.LocationChanged += OnOwnerMoved; f.SizeChanged += OnOwnerMoved; }
    }
    private void OnOwnerMoved(object? s, EventArgs e)
    {
        if (overlayOwner?.WindowState == FormWindowState.Minimized) return;
        LayoutWidgetFrame();
    }

    /// <summary>덮개의 자리: 왼쪽 아이콘 막대 바로 옆에서 위 · 아래 끝까지, 폭은 파일 트리와 같게(창이 좁으면 창의 반).</summary>
    private void LayoutWidgetFrame()
    {
        if (!widgetShown) return;
        widgetFrame.Bounds = RectangleToScreen(OverlayBounds());
    }

    /// <summary>[사전] 아이콘: 사전 창을 켜고(다시 누르면 끈다). 창은 이 창 위에 따로 떠서 옮기고 접을 수 있다.</summary>
    private void ToggleDictionary()
    {
        if (dictWin is { IsDisposed: false, Visible: true }) { dictWin.Close(); return; }
        var owner = FindForm();
        if (owner == null) return;
        dictWin = new DictionaryWindow(palette ?? LibraryPalette.From(AppShared.LibraryTheme));
        dictWin.FormClosed += (_, _) => { dictWin = null; if (!IsDisposed) SyncWidgetMarks(); };
        dictWin.Show(owner); // 이 창의 소유 창: 늘 이 창 위에 뜨고, 이 창이 닫히면 같이 닫힌다
        SyncWidgetMarks();
    }

    /// <summary>메모 창의 [메모 목록]: 이 작품의 메모면 왼쪽 칸에 목록을 띄운다.</summary>
    private void OnMemoListRequested(string dir)
    {
        if (!string.Equals(dir, NovelPath, StringComparison.OrdinalIgnoreCase)) return;
        MemoWindow.ShowFor(NovelPath, FindForm(), palette ?? LibraryPalette.From(AppShared.LibraryTheme)); // 메모 목록 창(따로 뜬다)
    }

    /// <summary>몰입 모드: 아이콘 막대 · 파일 트리 · 칸 머리를 숨긴다(문서의 툴바와 함께).</summary>
    public void SetChromeVisible(bool v)
    {
        if (chromeHidden == !v) return;
        if (!v) treeClosedBeforeChromeHid = !treeShown; // 몰입 모드에 들어가기 전의 파일 트리 상태를 기억해 둔다
        chromeHidden = !v;
        UpdateChrome();
        ChromeVisibilityChanged?.Invoke(v);
        PlaceTree(v && !treeClosedBeforeChromeHid);
        if (v) SyncRail();
    }

    private bool treeClosedBeforeChromeHid;

    // ───────── 테마 ─────────

    public void ApplyTheme(LibraryPalette p)
    {
        palette = p;
        BackColor = outer.BackColor = inner.BackColor = p.Line;
        outer.Panel1.BackColor = p.Side;
        rail.SetPalette(p);
        mainHeader.SetPalette(p);
        treeFrame.SetPalette(p);
        treeFloat.BackColor = p.Side;
        if (treeFloat.Controls["edge"] is Control edge) edge.BackColor = p.Line;
        widgetFrame.ApplyTheme(p);
        Tree.ApplyTheme(p);
        memoList.ApplyTheme(p);
        widgetPanel.ApplyTheme(p);
        dictWin?.ApplyTheme(p);
        left.ApplyTheme(p);
        right.ApplyTheme(p);
    }

    public void ApplyFont(Font f) => Tree.ApplyFont(f);
}

/// <summary>
/// 왼쪽 끝 아이콘 막대(문서 안에서만 보인다 — 소설 메인에는 위쪽 머리 줄이 대신한다). 위에서부터 [서재] [책 = 소설 메인] [파일 트리] [메모] [검색], 맨 아래 [설정].
/// 항목의 순서 · 켜고 끄기는 설정 > 아이콘 막대에서 정한다. "spacer"(── 여기부터 아래쪽 ──) 뒤의 항목은 막대 아래쪽에 붙는다.
/// </summary>
internal sealed class WorkspaceRail : Control
{
    /// <summary>아이콘 막대에 둘 수 있는 항목(키, 아이콘, 이름). 기본 순서이기도 하다.</summary>
    public static readonly (string Key, string Glyph, string Label)[] Catalog =
    {
        ("library", "", "서재로 돌아가기"),
        ("reflib", "", "도서관"), // 아이콘은 직접 그린다(Icons.Temple — 메인 창 왼쪽 메뉴의 [도서관]과 같은 신전 모양)
        ("novel", "", "소설 메인으로"),
        ("tree", "", "파일 트리"),
        ("memo", "", "메모"),
        ("widget", "", "위젯 모음"), // 아이콘은 직접 그린다(Icons.Widget). 글자는 칸 머리 이름 옆에만 쓴다.
        ("dict", "", "사전"),
        ("search", "", "검색 보드"),
        ("timer", "\uE916", "뽀모도로 타이머"),
        ("count", "", "글자 수 세기"), // 아이콘은 직접 그린다(WorkspaceRail.OnPaint)
        ("typewriter", "", "타입라이터 (쓰는 줄을 화면 가운데로)"),
        ("quote", "", "빠른 따옴표"),
        ("special", "", "특수문자"), // 아이콘은 직접 그린다(Ω). 처음엔 사이드바에 없고 [위젯 모음]에서 넣는다.
        ("clock", "\uE121", "시계"), // 처음엔 사이드바에 없고 [위젯 모음]에서 넣는다.
        ("spell", "\uE73E", "맞춤법 검사기"), // 처음엔 사이드바에 없고 [위젯 모음]에서 넣는다.
        ("memolist", "\uE8FD", "메모 목록"), // 처음엔 사이드바에 없고 [위젯 모음]에서 넣는다.
        ("name", "", "이름 생성기"), // 아이콘은 직접 그린다(Aa). 처음엔 사이드바에 없고 [위젯 모음]에서 넣는다.
        ("spacer", "", "── 여기부터 아래쪽 ──"),
        ("settings", "", "설정 (Ctrl+,)"),
    };

    /// <summary>처음엔 사이드바에 없는 항목(켜려면 RailOn에 들어 있어야 한다).</summary>
    private static readonly HashSet<string> DefaultOff = new() { "special", "clock", "spell", "name", "memolist" };
    public static bool IsShown(AppSettings s, string k) => DefaultOff.Contains(k) ? s.RailOn.Contains(k) : !s.RailHidden.Contains(k);
    /// <summary>항목을 사이드바에 넣거나 뺀다(저장은 부른 쪽이 한다).</summary>
    public static void SetShown(AppSettings s, string k, bool show)
    {
        s.RailHidden.RemoveAll(x => x == k); s.RailOn.RemoveAll(x => x == k);
        if (DefaultOff.Contains(k)) { if (show) s.RailOn.Add(k); }
        else if (!show) s.RailHidden.Add(k);
    }

    /// <summary>사용자가 직접 넣은 항목: 구분선(sepX1 …) · 빈 아이콘(blankX1 …).</summary>
    public static bool IsCustom(string k) => k.StartsWith("sepX") || k.StartsWith("blankX");

    /// <summary>설정에 저장된 순서(모르는 키는 빼고, 빠진 항목은 기본 자리 근처에 끼워 넣는다).</summary>
    public static List<string> OrderFor(AppSettings s)
    {
        var known = Catalog.Select(c => c.Key).ToList();
        var order = s.RailOrder.Where(k => known.Contains(k) || IsCustom(k)).Distinct().ToList();
        foreach (var k in known.Where(k => !order.Contains(k)))
        {
            int at = known.IndexOf(k);
            string? before = known.Take(at).LastOrDefault(order.Contains);
            order.Insert(before == null ? 0 : order.IndexOf(before) + 1, k);
        }
        return order;
    }

    public static string LabelOf(string key) => key.StartsWith("sepX") ? "구분선" : key.StartsWith("blankX") ? "빈 아이콘" : Catalog.FirstOrDefault(c => c.Key == key).Label ?? key;

    private LibraryPalette? palette;
    private int hover = -1;
    private string? selected;
    private readonly ToolTip tip = new();
    private List<(string Key, string Glyph, string Label, bool Bottom)> items = new();
    public event Action<string>? Clicked;

    public WorkspaceRail()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ApplySettings(AppShared.Settings);
    }

    private bool docMode;
    /// <summary>문서 안인지(파일 트리 · 메모 · 검색 아이콘은 문서 안에서만 보인다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool DocMode { get => docMode; set { if (docMode == value) return; docMode = value; ApplySettings(AppShared.Settings); } }

    /// <summary>설정의 순서 · 숨김을 반영한다.</summary>
    public void ApplySettings(AppSettings s)
    {
        var list = new List<(string, string, string, bool)>();
        bool bottom = false;
        foreach (var k in OrderFor(s))
        {
            if (k == "spacer") { bottom = true; continue; }
            if (!IsShown(s, k)) continue;
            if (k is "tree" or "memo" or "widget" or "dict" or "search" or "count" or "typewriter" or "quote" or "special" or "clock" or "spell" or "name" or "memolist" && !docMode) continue;
            if (IsCustom(k)) { list.Add((k, "", LabelOf(k), bottom)); continue; }
            var c = Catalog.First(x => x.Key == k);
            list.Add((c.Key, c.Glyph, c.Label, bottom));
        }
        items = list;
        hover = -1;
        Invalidate();
    }

    private readonly HashSet<string> active = new();
    /// <summary>눌러 둔 채로 켜져 있는 항목(떠 있는 위젯: 타이머 · 글자 수 세기)을 눌린 모양으로 보인다.</summary>
    public void SetActive(string key, bool on) { if (on ? active.Add(key) : active.Remove(key)) Invalidate(); }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Selected { get => selected; set { if (selected == value) return; selected = value; Invalidate(); } }

    public void SetPalette(LibraryPalette p) { palette = p; Invalidate(); }
    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Width = S(42); }
    protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }

    private bool IsSep(int i) => items[i].Key.StartsWith("sepX");
    private bool IsBlank(int i) => items[i].Key.StartsWith("blankX");
    private int ItemH(int i) => IsSep(i) ? S(12) : S(34); // 구분선은 얇은 칸

    private Rectangle ItemRect(int i)
    {
        int size = S(34), x = (Width - size) / 2, gap = S(1); // 아이콘 칸 34 · 칸 사이 1(아주 촘촘하게)
        int h = ItemH(i);
        if (!items[i].Bottom)
        {
            int y = S(10);
            for (int k = 0; k < i; k++) if (!items[k].Bottom) y += ItemH(k) + gap;
            return new Rectangle(x, y, size, h);
        }
        int fromBottom = 0; // 아래쪽 묶음에서 이 항목과 그 뒤 항목들의 높이 합
        for (int k = i; k < items.Count; k++) if (items[k].Bottom) fromBottom += ItemH(k) + gap;
        return new Rectangle(x, Height - S(12) - fromBottom + gap, size, h);
    }

    /// <summary>항목 i의 화면 좌표 아래쪽(메뉴를 띄울 자리).</summary>
    public Point MenuAnchor(string key)
    {
        int i = items.FindIndex(it => it.Key == key);
        if (i < 0) return PointToScreen(new Point(Width, S(14)));
        var r = ItemRect(i);
        return PointToScreen(new Point(r.Right + S(4), r.Top));
    }

    private int IndexAt(Point pt)
    {
        for (int i = 0; i < items.Count; i++) if (!IsSep(i) && !IsBlank(i) && ItemRect(i).Contains(pt)) return i; // 구분선 · 빈 아이콘은 누를 수 없다
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = IndexAt(e.Location);
        if (i == hover) return;
        hover = i;
        Cursor = i != -1 ? Cursors.Hand : Cursors.Default;
        tip.SetToolTip(this, i >= 0 ? items[i].Label : null);
        Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        int i = IndexAt(e.Location);
        if (i >= 0) Clicked?.Invoke(items[i].Key);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = palette;
        var g = e.Graphics;
        g.Clear(p?.Side ?? BackColor);
        if (p == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using var icon = new Font(MainForm.IconFontName(), 12.5f);
        for (int i = 0; i < items.Count; i++)
        {
            var r = ItemRect(i);
            if (IsSep(i)) { using var sp = new Pen(p.Line); g.DrawLine(sp, r.Left + S(6), r.Top + r.Height / 2, r.Right - S(6), r.Top + r.Height / 2); continue; }
            if (IsBlank(i)) continue;
            bool sel = items[i].Key == selected || active.Contains(items[i].Key);
            if (sel || i == hover)
            {
                using var path = LibraryPalette.Rounded(r, S(8));
                using var b = new SolidBrush(sel ? Themes.Blend(p.Side, p.Fore, p.Dark ? 0.12f : 0.08f) : p.CardHover);
                g.FillPath(b, path);
            }
            float du = DeviceDpi / 96f;
            if (items[i].Key == "typewriter") { Icons.Typewriter(g, r, sel ? p.Fore : p.Dim, p.Side, du); continue; }
            if (items[i].Key == "quote") { Icons.Quote(g, r, sel ? p.Fore : p.Dim, du); continue; }
            if (items[i].Key == "widget") { Icons.Widget(g, r, sel ? p.Fore : p.Dim, du); continue; }
            if (items[i].Key == "reflib") { Icons.Temple(g, r, sel ? p.Fore : p.Dim, du); continue; }
            if (items[i].Key == "memo") { Icons.Memo(g, r, sel ? p.Fore : p.Dim, du); continue; }
            if (items[i].Key == "spell")
            {
                using var sf = new Font(NovelStore.UiFontFamily, 13f * 0.75f * du, FontStyle.Bold, GraphicsUnit.Point);
                TextRenderer.DrawText(g, "가", sf, r, sel ? p.Fore : p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                using var up = new Pen(sel ? p.Fore : p.Dim, Math.Max(1.4f, 1.5f * du));
                g.DrawLine(up, r.X + r.Width * 0.32f, r.Bottom - r.Height * 0.28f, r.Right - r.Width * 0.32f, r.Bottom - r.Height * 0.28f);
                continue;
            }
            if (items[i].Key == "name")
            {
                using var nf = new Font(NovelStore.UiFontFamily, 11f * 0.75f * du, FontStyle.Bold, GraphicsUnit.Point);
                TextRenderer.DrawText(g, "Aa", nf, r, sel ? p.Fore : p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                continue;
            }
            if (items[i].Key == "special")
            {
                using var sf = new Font("Segoe UI", 15f * 0.75f * du, FontStyle.Bold, GraphicsUnit.Point);
                TextRenderer.DrawText(g, "Ω", sf, r, sel ? p.Fore : p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                continue;
            }
            if (items[i].Key == "count")
            {
                int cs = S(20);
                using var cb = PurpleIcons.CountDoc(cs * 3, sel ? p.Fore : p.Dim);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(cb, new Rectangle(r.X + (r.Width - cs) / 2, r.Y + (r.Height - cs) / 2, cs, cs));
                continue;
            }
            TextRenderer.DrawText(g, items[i].Glyph, icon, r, sel ? p.Fore : p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        using (var pen = new Pen(p.Line)) g.DrawLine(pen, Width - 1, 0, Width - 1, Height);
    }
}

/// <summary>칸 하나의 틀: 머리 줄(아이콘 · 이름 · [⋯] · [×]) + 몸통. 고른 칸은 이름 옆에 강조색 점.</summary>
internal class PaneFrame : Panel
{
    /// <summary>머리 아이콘 자리에 글자 대신 위젯 모음 그림(Icons.Widget)을 그리라는 표시.</summary>
    public const string WidgetGlyph = "[widget]";
    private readonly PaneHeader header;
    public Panel Body { get; }
    public event Action? CloseRequested;
    public event Action<Control, Point>? MoreRequested;
    public event Action? HeaderClicked;
    /// <summary>머리줄 오른쪽 위의 [전체 화면] · [새로고침]을 눌렀다(배경음악 음표는 스스로 처리한다).</summary>
    public event Action? FullScreenToolClicked, RefreshToolClicked;
    /// <summary>머리줄 오른쪽 위에 전체 화면 · 배경음악 · 새로고침 아이콘을 둔다(켜면 [⋯] · [×]는 이름을 눌러 나오는 메뉴로 옮겨 간다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowTools { get => header.ToolsVisible; set => header.ToolsVisible = value; }
    /// <summary>문서 칸 머리 모양(높이 68 · 큰 이름 글씨 · [⋯] [×]는 이름 메뉴).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool TallHeader { get => header.Tall; set => header.Tall = value; }
    /// <summary>전체 화면 중인가(아이콘이 "나가기" 모양으로).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool FullOn { set => header.FullOn = value; }
    /// <summary>머리줄의 [수정 | 보기] 스위치(⋯ 왼쪽). 위키 문서를 볼 때만 켠다.</summary>
    public ModeSwitch Mode => header.Switch;

    /// <summary>머리줄의 [<] 뒤로 가기를 눌렀다.</summary>
    public event Action? BackClicked;
    /// <summary>머리줄 오른쪽 끝의 압정(고정)을 눌렀다.</summary>
    public event Action? PinClicked;

    public PaneFrame(string glyph, string title, bool showMore = false)
    {
        header = new PaneHeader { Dock = DockStyle.Top, Glyph = glyph, Title = title, ShowMore = showMore };
        header.BackClicked += () => BackClicked?.Invoke();
        header.PinClicked += () => PinClicked?.Invoke();
        header.CloseClicked += () => CloseRequested?.Invoke();
        header.MoreClicked += pt => MoreRequested?.Invoke(header, pt);
        header.Clicked += () => HeaderClicked?.Invoke();
        header.FullClicked += () => FullScreenToolClicked?.Invoke();
        header.RefreshClicked += () => RefreshToolClicked?.Invoke();
        header.TitleClicked += pt => ShowTitleMenu(pt);
        Body = new Panel { Dock = DockStyle.Fill };
        Controls.Add(Body);
        Controls.Add(header);
    }

[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Title { get => header.Title; set { header.Title = value; header.Invalidate(); } }
[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Glyph { get => header.Glyph; set { header.Glyph = value; header.Invalidate(); } }
[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Dot { get => header.Dot; set { if (header.Dot == value) return; header.Dot = value; header.Invalidate(); } }
[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    /// <summary>점 모양: 0 = 이 칸을 골랐다(강조색 점) · 1 = 저장 안 됨(검은 테두리 + 흰색) · 2 = 저장됨(검은 테두리 + 검은색).</summary>
    public int DotStyle { get => header.DotStyle; set { if (header.DotStyle == value) return; header.DotStyle = value; header.Invalidate(); } }
[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool HeaderVisible { get => header.Visible; set => header.Visible = value; }
[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowMore { set { header.ShowMore = value; header.Invalidate(); } }
[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    /// <summary>머리줄 [⋯] 왼쪽의 [<] 뒤로 가기.</summary>
    public bool ShowBack { set { header.ShowBack = value; header.Invalidate(); } }
[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    /// <summary>머리줄 오른쪽 끝 [×](칸 닫기). 소설 메인 화면 한 칸뿐일 때는 할 일이 없어서 숨긴다.</summary>
    public bool ShowClose { set { header.ShowClose = value; header.Invalidate(); } }

    /// <summary>머리줄 오른쪽 끝([×] 자리)에 압정을 둔다. [×]와 같이 쓰지 않는다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowPin { set { header.ShowPin = value; header.Invalidate(); } }
    /// <summary>압정이 켜진(고정된) 모양인가.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool PinOn { set { header.PinOn = value; header.Invalidate(); } }

    public virtual void SetPalette(LibraryPalette p) { header.SetPalette(p); BackColor = Body.BackColor = p.Main; }

    /// <summary>[더보기]에 마우스를 올리면 옆으로 펼칠 메뉴 항목들(문서 · 위키의 `···` 메뉴). 주지 않으면(null) 눌렀을 때 예전 `···` 메뉴가 뜬다. restore는 메뉴가 닫힌 뒤 항목을 제자리로 돌려놓는다.</summary>
    protected virtual ToolStripItem[]? MoreItems(out Action? restore) { restore = null; return null; }
    /// <summary>MoreItems를 줄 수 있는 상태인가(하위 메뉴를 만들지 정한다).</summary>
    protected virtual bool HasMoreItems => false;

    /// <summary>이름을 눌렀을 때: [더보기](마우스를 올리면 `···` 메뉴가 옆으로 펼쳐진다)와 [닫기] 두 항목.</summary>
    private void ShowTitleMenu(Point at)
    {
        var m = new ContextMenuStrip { Font = new Font(NovelStore.UiFontFamily, 10f) };
        MenuGuard.Attach(m);
        ToolStripMenuItem? more = null;
        ToolStripItem[]? taken = null;
        Action? restore = null;
        if (header.ShowMore)
        {
            if (HasMoreItems)
            {
                more = new ToolStripMenuItem("더보기");
                more.DropDownItems.Add(new ToolStripMenuItem(" ")); // 하위 메뉴가 있다는 표시(올리면 진짜 항목으로 채운다)
                bool filled = false;
                more.DropDownOpening += (_, _) =>
                {
                    if (filled) return;
                    filled = true;
                    taken = MoreItems(out restore);
                    more.DropDownItems.Clear();
                    if (taken == null || taken.Length == 0) more.DropDownItems.Add(new ToolStripMenuItem("항목이 없어요") { Enabled = false });
                    else more.DropDownItems.AddRange(taken);
                };
                m.Items.Add(more);
            }
            else m.Items.Add("더보기", null, (_, _) => BeginInvoke(() => MoreRequested?.Invoke(header, at)));
        }
        if (header.ShowClose) m.Items.Add("닫기", null, (_, _) => BeginInvoke(() => CloseRequested?.Invoke()));
        if (m.Items.Count == 0) { m.Dispose(); return; }
        m.Closed += (_, _) => BeginInvoke(() =>
        {
            if (taken != null && more != null) { more.DropDownItems.Clear(); restore?.Invoke(); } // 빌린 항목은 제자리로
            m.Dispose();
        });
        m.Show(header, at);
    }

    private sealed class PaneHeader : Control
    {
        private LibraryPalette? palette;
        private int hover; // 0 없음, 1 ⋯, 2 ×, 3 <, 4 압정
        private readonly ToolTip pinTip = new();
        public string Glyph = "", Title = "";
        public bool ShowMore, ShowBack, ShowPin, PinOn, Dot, ShowClose = true;
        public int DotStyle;
        public event Action? CloseClicked, PinClicked, Clicked, BackClicked, FullClicked, RefreshClicked;
        public event Action<Point>? MoreClicked, TitleClicked;
        public readonly ModeSwitch Switch = new() { Visible = false };
        private readonly FullScreenButton fullBtn = new() { Visible = false };
        private readonly MusicButton musicBtn = new() { Visible = false };
        private readonly GlyphIconButton refreshBtn = new("", "새로고침 (F5)", 11f) { Visible = false };
        private bool toolsVisible, tall;
        private Font? smallFont;
        /// <summary>문서 칸 머리 모양: 높이 68 · 큰 이름 글씨 · [⋯] [×]는 이름을 눌러 나오는 메뉴로. 칸이 둘이어도 두 칸이 같은 높이가 되게 도구 아이콘 유무와 따로 정한다.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool Tall { get => tall; set { if (tall == value) return; tall = value; Font = new Font(NovelStore.UiFontFamily, 9f); Height = HeaderH; PerformLayout(); Invalidate(); } }
        private int HeaderH => S(34);
        private int TitleX => tall ? S(44) : S(36);
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool FullOn { set => fullBtn.On = value; }
        /// <summary>오른쪽 위 도구 아이콘(전체 화면 · 배경음악 · 새로고침)을 보인다.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool ToolsVisible { get => toolsVisible; set { if (toolsVisible == value) return; toolsVisible = value; fullBtn.Visible = musicBtn.Visible = refreshBtn.Visible = value; PerformLayout(); Invalidate(); } }
        private int ToolsW => toolsVisible ? S(8) + S(30) * 3 + S(2) * 2 : 0; // 칸 머리 줄 높이(34)에 맞춘 작은 아이콘(30)
        private int RightEdge => tall ? Width - (toolsVisible ? ToolsW : S(8)) : MoreRect.Left; // 오른쪽에 붙는 단추들이 시작되는 자리
        private Rectangle TitleRect => new(S(8), 0, Math.Min(Width - S(40), TitleX + TitleWidth() + S(34)), Height);
        private int TitleWidth() => Math.Min(TextRenderer.MeasureText(Title, Font, Size.Empty, TextFormatFlags.NoPadding).Width, Width - S(100));

        public PaneHeader()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = new Font(NovelStore.UiFontFamily, 9f);
            Switch.Font = new Font(NovelStore.UiFontFamily, 9f);
            Controls.Add(Switch);
            Disposed += (_, _) => pinTip.Dispose();
            Controls.Add(fullBtn); Controls.Add(musicBtn); Controls.Add(refreshBtn);
            fullBtn.Click += (_, _) => FullClicked?.Invoke();
            refreshBtn.Click += (_, _) => RefreshClicked?.Invoke();
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            // 서재 · 소설 메인의 아이콘과 같은 크기(가로 40, 그림 크기 기준 40)로 — 줄 높이(34)가 낮아서 버튼은 줄 높이만큼만 세운다
            int sw = S(30), sh = S(30), y = Math.Max(0, (Height - sh) / 2);
            fullBtn.SetBounds(Width - S(8) - sw, y, sw, sh);
            musicBtn.SetBounds(fullBtn.Left - S(2) - sw, y, sw, sh);
            refreshBtn.SetBounds(musicBtn.Left - S(2) - sw, y, sw, sh);
            Switch.Location = new Point((tall ? RightEdge - (ShowBack ? S(30) : 0) : MoreRect.Left) - Switch.Width - S(6), (Height - Switch.Height) / 2);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); PerformLayout(); }
        private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        public void SetPalette(LibraryPalette p)
        {
            palette = p; Switch.BackColor = p.Main; Switch.SetPalette(p);
            fullBtn.BackColor = musicBtn.BackColor = refreshBtn.BackColor = p.Main;
            fullBtn.SetPalette(p); musicBtn.SetPalette(p); refreshBtn.SetPalette(p);
            Invalidate();
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Height = HeaderH; PerformLayout(); }
        private Rectangle CloseRect => new(Width - S(30), (Height - S(24)) / 2, S(24), S(24));
        private Rectangle MoreRect => new(Width - S(56), (Height - S(24)) / 2, S(24), S(24));
        private Rectangle BackRect => new(tall ? RightEdge - S(30) : Width - S(86), (Height - S(24)) / 2, S(24), S(24));
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = ShowPin && CloseRect.Contains(e.Location) ? 4 : !tall && ShowClose && CloseRect.Contains(e.Location) ? 2 : !tall && ShowMore && MoreRect.Contains(e.Location) ? 1 : ShowBack && BackRect.Contains(e.Location) ? 3 : 0;
            bool onTitle = tall && (ShowMore || ShowClose) && TitleRect.Contains(e.Location);
            if (h != hover) { hover = h; Invalidate(); if (ShowPin) pinTip.SetToolTip(this, h == 4 ? (PinOn ? "고정 풀기 (문서 위에 띄우기)" : "고정 (화면 나누기)") : null); }
            Cursor = h > 0 || onTitle ? Cursors.Hand : Cursors.Default;
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = 0; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (tall && (ShowMore || ShowClose) && TitleRect.Contains(e.Location)) { Clicked?.Invoke(); TitleClicked?.Invoke(new Point(TitleX, Height)); }
            else if (ShowPin && CloseRect.Contains(e.Location)) PinClicked?.Invoke();
            else if (!tall && ShowClose && CloseRect.Contains(e.Location)) CloseClicked?.Invoke();
            else if (!tall && ShowMore && MoreRect.Contains(e.Location)) MoreClicked?.Invoke(new Point(MoreRect.Left, MoreRect.Bottom));
            else if (ShowBack && BackRect.Contains(e.Location)) BackClicked?.Invoke();
            else Clicked?.Invoke();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = palette;
            var g = e.Graphics;
            g.Clear(p?.Main ?? BackColor);
            if (p == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            float k = 1f; // 이름 · 점 · 아이콘은 원래 크기(줄만 높다)
            using var icon = new Font(MainForm.IconFontName(), 9.5f * k);
            bool savedMark = Dot && DotStyle != 0; // 회차 글쓰기 창: 이름 옆 아이콘 자리를 저장 표시 동그라미가 채운다
            if (!savedMark && Glyph == PaneFrame.WidgetGlyph) Icons.Widget(g, new Rectangle(S(12), 0, (int)(S(18) * k), Height), p.Dim, DeviceDpi / 96f * 0.72f); // 위젯 모음: 사이드 바와 같은 그림(네모 셋), 머리 글자 아이콘 크기에 맞춰 작게
            else if (!savedMark) TextRenderer.DrawText(g, Glyph, icon, new Rectangle(S(12), 0, (int)(S(18) * k), Height), p.Dim, flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoClipping); // 자르지 않는다(폴더처럼 칸보다 넓은 아이콘이 세로로 잘려 보이지 않게)
            int tw = Math.Min(TextRenderer.MeasureText(Title, Font, Size.Empty, TextFormatFlags.NoPadding).Width, Width - S(100));
            TextRenderer.DrawText(g, Title, Font, new Rectangle(TitleX, 0, Math.Max(0, tw + 2), Height), p.Dim, flags);
            if (Dot && DotStyle == 0) using (var db = new SolidBrush(p.Accent)) { float dd = S(6) * k; g.FillEllipse(db, TitleX + tw + S(8), Height / 2f - dd / 2, dd, dd); }
            else if (Dot)
            {
                // 저장 표시: 늘 회색 테두리가 있고, 저장 안 됨 = 안이 흰색 · 저장됨 = 안이 회색
                float d = 9f * k * DeviceDpi / 96f, dx = S(12) + (S(18) * k - d) / 2f, dy = Height / 2f - d / 2f;
                var prevSm = g.SmoothingMode; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var fb = new SolidBrush(DotStyle == 2 ? Color.FromArgb(150, 148, 146) : Color.White)) g.FillEllipse(fb, dx, dy, d, d);
                using (var op = new Pen(Color.FromArgb(150, 148, 146), Math.Max(1.2f, DeviceDpi / 96f * 1.3f))) g.DrawEllipse(op, dx, dy, d, d);
                g.SmoothingMode = prevSm;
            }
            // 이름 옆 ∨ 화살표는 그리지 않는다(이름을 누르면 [더보기] · [닫기] 메뉴가 뜨는 것은 그대로)
            foreach (var (r, glyph, h) in new[] { (CloseRect, "", 2), (MoreRect, "", 1), (BackRect, "", 3) })
            {
                if (tall && h != 3) continue; // 문서 칸 머리에서는 [⋯] · [×]를 이름 메뉴로
                if (h == 1 && !ShowMore) continue;
                if (h == 2 && !ShowClose) continue;
                if (h == 3 && !ShowBack) continue;
                if (hover == h) using (var hb = new SolidBrush(p.CardHover)) using (var hp = LibraryPalette.Rounded(r, S(5))) g.FillPath(hb, hp);
                using var f = new Font(MainForm.IconFontName(), 8f);
                TextRenderer.DrawText(g, glyph, f, r, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (ShowPin)
            {
                var r = CloseRect;
                if (hover == 4 || PinOn) using (var hb = new SolidBrush(p.CardHover)) using (var hp = LibraryPalette.Rounded(r, S(5))) g.FillPath(hb, hp);
                int ps = S(16);
                using var pin = PinIcon.Make(hover == 4 || PinOn ? p.Fore : p.Dim, ps, PinOn);
                g.DrawImage(pin, new Rectangle(r.X + (r.Width - ps) / 2, r.Y + (r.Height - ps) / 2, ps, ps));
            }
            using var pen = new Pen(p.Line);
            g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }
    }
}

/// <summary>문서 칸: 회차(MainForm) · 위키 문서(WikiPage) · 비어 있으면 작품 화면(NovelOverview) 가운데 하나를 보여 준다.</summary>
internal sealed class DocPane : PaneFrame
{
    private readonly NovelWorkspace owner;
    private MainForm? doc;                       // 지금 보이는 회차 · 참고 자료 문서(참고 자료 탭 묶음이면 그중 고른 탭)
    private EpisodeEditor? episode;              // 회차 편집기로 연 회차. doc와 함께 쓰이지 않는다
    private readonly List<(string Path, MainForm? Doc)> refTabs = new(); // 이 칸에 열어 둔 참고 자료들(탭마다 독립된 문서)
    private readonly DocTabStrip tabStrip = new() { Dock = DockStyle.Top, Visible = false };
    // PIP로 내보낸 참고 자료 탭 자리에 남겨 두는 안내(네모는 그대로 두고 가운데에 글만): "PIP 모드에서 진행 중"
    private readonly Label pipNote = new() { Text = "PIP 모드에서 진행 중", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false, UseMnemonic = false, AutoSize = false };
    private WikiPage? wiki;
    private PlotBoardPage? canvas; // 에피소드 그룹의 플롯 보드
    private WikiGroupPage? group;   // 대분류 · 분류 쪽
    private readonly List<(string Kind, string Key)> groupBack = new(); // 대분류 · 분류 쪽에서 거쳐 온 쪽들([<] 뒤로 가기)
    private Action? groupReload;
    private NovelOverview? overview;
    private LibraryPalette? palette;

    public string? DocPath { get; private set; }
    /// <summary>이 칸에 플롯 보드가 열려 있으면 저장한다 · 파일에서 다시 읽는다(회차 이름이 바뀌어 링크를 고칠 때).</summary>
    public void SaveBoard() => canvas?.Save();
    /// <summary>이 칸에 회차 편집기가 열려 있는가.</summary>
    public bool HasEpisode => episode != null;
    /// <summary>이 칸에 위키 문서가 열려 있는가.</summary>
    public bool HasWiki => wiki?.DocPath != null;
    public void ReloadBoard() => canvas?.Reload();
    /// <summary>이 칸에 열린 에피소드의 글자 수 세기 위젯을 켜고 끈다(에피소드가 아니면 아무 일도 없다).</summary>
    public void ToggleCountWidget() { doc?.ToggleCountWidget(); episode?.ToggleCountWidget(); }
    /// <summary>글자 수 세기 설정 창을 연다(에피소드가 아니면 아무 일도 없다).</summary>
    public void OpenCountSettings() { doc?.OpenGoalSettings(); episode?.OpenGoalSettings(); }
    /// <summary>맞춤법 설정(빨간 줄 · 사전 검사)이 바뀌었다: 이 칸의 회차가 빨간 줄을 다시 긋는다.</summary>
    public void RefreshSpell() => episode?.RefreshSpellUnderline();
    /// <summary>이 칸의 글 상자에 타입라이터 · 빠른 따옴표 설정을 다시 반영한다(에피소드가 아니면 아무 일도 없다).</summary>
    public void ApplyWriterOptions() { doc?.ApplyWriterOptions(); episode?.ApplyWriterOptions(); }
    /// <summary>회차가 2쪽 이상 나란히 보기 중이면 타입라이터를 켤 수 없다(알림을 띄운다).</summary>
    public bool TypewriterBlocked() { if (episode == null || AppShared.Settings.EpisodePageCols <= 1) return false; episode.ShowToast("2쪽 이상 나란히 볼 때는 타입라이터를 쓸 수 없어요. 1쪽으로 보면 쓸 수 있어요"); return true; }
    /// <summary>특수문자 위젯의 크기 설정을 반영한다.</summary>
    public void ApplySpecialSize() { doc?.ApplySpecialSize(); episode?.ApplySpecialSize(); }
    /// <summary>글자 수 세기 위젯이 지금 떠 있는가.</summary>
    public bool CountWidgetOn => doc?.GoalWidgetOn ?? episode?.GoalWidgetOn ?? false;
    /// <summary>이 칸에 열린 에피소드의 특수문자 위젯을 켜고 끈다(에피소드가 아니면 아무 일도 없다).</summary>
    public void ToggleSpecialWidget() { doc?.ToggleSpecialWidget(); episode?.ToggleSpecialWidget(); }
    public bool SpecialWidgetOn => doc?.SpecialWidgetOn ?? episode?.SpecialWidgetOn ?? false;
    /// <summary>이 칸에 열린 에피소드의 시계 위젯을 켜고 끄고, 시계 위치를 다시 반영한다.</summary>
    public void ToggleClockWidget() { doc?.ToggleClockWidget(); episode?.ToggleClockWidget(); }
    public bool ClockWidgetOn => doc?.ClockWidgetOn ?? episode?.ClockWidgetOn ?? false;
    /// <summary>이 칸에 열린 에피소드의 맞춤법 검사기 위젯을 켜고 끈다.</summary>
    public void ToggleSpellWidget() { doc?.ToggleSpellWidget(); episode?.ToggleSpellWidget(); }
    public bool SpellWidgetOn => doc?.SpellWidgetOn ?? episode?.SpellWidgetOn ?? false;
    /// <summary>이 칸에 열린 에피소드의 이름 생성기 위젯을 켜고 끈다.</summary>
    public void ToggleNameWidget() { doc?.ToggleNameWidget(); episode?.ToggleNameWidget(); }
    /// <summary>서식줄 켜고 끄기(회차 전용 편집기에서만. 예전 글쓰기 화면은 서식줄이 따로 있다).</summary>
    public void ToggleFormatBar()
    {
        if (episode != null) { episode.ToggleFormatBar(); return; }
        MessageBox.Show(FindForm(), "서식줄은 새 회차 편집기에서 만들어요. 칸 이름의 [더보기] 맨 아래 [새 회차 편집기로 쓰기 (시험)]를 먼저 켜 주세요.", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
    public bool FormatBarOn => episode?.FormatBarOn ?? false;
    public bool NameWidgetOn => doc?.NameWidgetOn ?? episode?.NameWidgetOn ?? false;
    public void ApplyClockPlace() { doc?.ApplyClockPlace(); episode?.ApplyClockPlace(); }
    public event Action<DocPane>? FocusRequested;
    public event Action<DocPane>? CloseRequested;
    public event Action? ContentChanged;
    public event Action? HomeRequested;

    public DocPane(NovelWorkspace owner) : base("", "작품")
    {
        this.owner = owner;
        base.CloseRequested += () => CloseRequested?.Invoke(this);
        TallHeader = true; // 칸이 둘이어도 두 칸 머리 높이가 같게
        FullScreenToolClicked += () => owner.RaiseFullScreen();
        RefreshToolClicked += () => owner.RefreshWorkspace();
        HeaderClicked += () => FocusRequested?.Invoke(this);
        MoreRequested += ShowPaneMenu;
        BackClicked += () => { FocusRequested?.Invoke(this); GroupBack(); };
        Body.ControlAdded += (_, e) => Hook(e.Control!);
        tabStrip.Height = LogicalToDeviceUnits(36);
        pipNote.Font = new Font(NovelStore.UiFontFamily, 16f);
        Body.Controls.Add(pipNote);
        tabStrip.TabSelected += key =>
        {
            int i = refTabs.FindIndex(t => t.Path.Equals(key as string, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            ActivateRef(i);
            ContentChanged?.Invoke();
            FocusRequested?.Invoke(this);
        };
        tabStrip.TabCloseRequested += key =>
        {
            int i = refTabs.FindIndex(t => t.Path.Equals(key as string, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) CloseRefTab(i, closeForm: true);
        };
        Body.Controls.Add(tabStrip);
    }

    /// <summary>칸 안 어디를 눌러도(글 상자 · 목록 …) 이 칸을 고른 것으로.</summary>
    private void Hook(Control c)
    {
        c.Enter += (_, _) => FocusRequested?.Invoke(this);
        c.MouseDown += (_, _) => FocusRequested?.Invoke(this);
        foreach (Control child in c.Controls) Hook(child);
        c.ControlAdded += (_, e) => { if (e.Control != null) Hook(e.Control); };
    }

[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public new bool Focused { set { focusDot = value; UpdateDot(); } }

    // 칸 머리 제목 옆 보라색 점: 회차를 보고 있으면 "저장됨"을, 그 밖(소설 메인 · 위키 · 참고 자료)에는 이 칸을 골랐다는 뜻을 나타낸다.
    private bool focusDot;
    private bool? savedDot;
    private void UpdateDot()
    {
        DotStyle = savedDot == null ? 0 : savedDot.Value ? 2 : 1;
        Dot = savedDot != null || focusDot;
    }

    public override void SetPalette(LibraryPalette p) => ApplyTheme(p);

    public void ApplyTheme(LibraryPalette p)
    {
        palette = p;
        base.SetPalette(p);
        wiki?.ApplyTheme(p);
        canvas?.ApplyTheme(p);
        group?.SetPalette(p);
        overview?.ApplyTheme(p);
        tabStrip.SetPalette(p);
    }

    private const string GroupPrefix = "wikigroup|";
    /// <summary>대분류 · 분류 쪽은 파일이 아니라서 이런 가짜 경로로 칸이 무엇을 열었는지 가린다.</summary>
    public static string GroupPath(string kind, string key) => GroupPrefix + kind + "|" + key;
    public static bool IsGroupPath(string? path) => path != null && path.StartsWith(GroupPrefix, StringComparison.Ordinal);

    /// <summary>대분류 · 분류 쪽을 이 칸에 연다(있던 문서는 저장하고 닫는다).</summary>
    public void OpenGroup(string kind, string key, bool fromBack = false)
    {
        var prev = group != null ? (group.Kind, group.Key) : ((string, string)?)null;
        CloseContent();
        if (prev is (string pk, string pn) && !fromBack && (pk != kind || pn != key)) groupBack.Add((pk, pn));
        else if (prev == null) groupBack.Clear();
        DocPath = GroupPath(kind, key);
        var g = group = new WikiGroupPage { Dock = DockStyle.Fill };
        if (palette != null) g.SetPalette(palette);
        g.BackRequested += () => { ShowOverview(); ContentChanged?.Invoke(); };
        g.DocChosen += p => owner.Open(p, split: false);
        g.GroupChosen += (k, name) => OpenGroup(k, name);
        g.ClassAttrsEdited += (name, attrs) =>
        {
            owner.Tree.EditWikiClass(name, attributes: attrs);
            g.SetData(WikiViewData.Build(owner.NovelPath ?? "", owner.Tree.WikiDocs));
        };
        g.ClassTagsEdited += (name, tags) =>
        {
            owner.Tree.EditWikiClass(name, tags: tags);
            g.SetData(WikiViewData.Build(owner.NovelPath ?? "", owner.Tree.WikiDocs));
        };
        groupReload = () =>
        {
            if (group != g || owner.NovelPath is not string nd) return;
            var d = WikiViewData.Build(nd, owner.Tree.WikiDocs);
            if (kind == "class" && !d.Parents.ContainsKey(key)) { GroupBack(); return; } // 지워진 분류
            g.SetData(d);
        };
        owner.Tree.WikiReloaded += groupReload;
        g.ClassEdited += (name, summary, cat, parents, imp) =>
        {
            owner.Tree.EditWikiClass(name, summary, cat, parents, imp);
            g.SetData(WikiViewData.Build(owner.NovelPath ?? "", owner.Tree.WikiDocs));
        };
        Body.Controls.Add(g);
        g.BringToFront();
        g.Open(WikiViewData.Build(owner.NovelPath ?? "", owner.Tree.WikiDocs), kind, key);
        Glyph = kind == "category" ? WikiCategory.Find(key).Glyph : Icons.FolderGlyph; // 분류: 사이드 바 [파일 트리]와 같은 폴더
        Title = g.TitleText;
        ShowMore = true;
        ShowBack = true;
        if (overview != null) overview.Visible = false;
        ContentChanged?.Invoke();
    }

    /// <summary>[<] 뒤로 가기: 거쳐 온 대분류 · 분류 쪽이 있으면 그리로, 없으면 작품 화면으로.</summary>
    private void GroupBack()
    {
        if (groupBack.Count > 0)
        {
            var (k, n) = groupBack[^1];
            groupBack.RemoveAt(groupBack.Count - 1);
            OpenGroup(k, n, fromBack: true);
        }
        else { ShowOverview(); ContentChanged?.Invoke(); }
    }

    private static bool IsWiki(string path) =>
        string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "wiki", StringComparison.OrdinalIgnoreCase)
        || (WikiStore.IsTemplatePath(path) && string.Equals(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(path))), "wiki", StringComparison.OrdinalIgnoreCase)); // 템플릿도 위키 문서처럼 열어서 고친다

    /// <summary>문서를 이 칸에 연다(있던 문서는 저장하고 닫는다).</summary>
    public void Open(string path)
    {
        if (IsRefFile(path)) { OpenRef(path); return; } // 참고 자료는 한 칸 안에서 탭으로 여러 개 연다
        CloseContent();
        DocPath = path;
        if (PlotBoardStore.IsBoard(path))
        {
            // 플롯 보드: 블록의 위키 · 에피소드 링크를 누르면 원본을 옆 칸에 연다(보드는 그대로 두고)
            canvas = new PlotBoardPage(path, owner.NovelPath ?? Path.GetDirectoryName(Path.GetDirectoryName(path))!) { Dock = DockStyle.Fill };
            if (palette != null) canvas.ApplyTheme(palette);
            canvas.OpenRequested += p => owner.OpenFromBoard(this, p, episode: false);
            canvas.EpisodeRequested += p => owner.OpenFromBoard(this, p, episode: true);
            Body.Controls.Add(canvas);
            canvas.BringToFront();
            Glyph = PlotBoardStore.Glyph;
            Title = PlotBoardStore.GroupOf(path) + " 플롯";
            ShowMore = false;
        }
        else if (IsWiki(path))
        {
            wiki = new WikiPage { Dock = DockStyle.Fill, ShowTopBar = false };
            if (palette != null) wiki.ApplyTheme(palette);
            Mode.Editing = !wiki.ViewMode;
            Mode.Visible = true;
            Mode.EditingChanged += OnModeSwitched;
            wiki.ViewModeChanged += v => Mode.Editing = !v;
            wiki.Changed += () => owner.Tree.ReloadWiki();
            wiki.BackRequested += () => { ShowOverview(); ContentChanged?.Invoke(); };
            wiki.CategoryRequested += key => OpenGroup("category", key); // 경로의 대분류를 누르면 그 대분류의 쪽
            Body.Controls.Add(wiki);
            wiki.Open(path, owner.NovelPath ?? Path.GetDirectoryName(Path.GetDirectoryName(path))!);
            var d = TryLoadWiki(path);
            Glyph = d != null ? WikiCategory.Find(d.Category).Glyph : "";
            Title = Path.GetFileNameWithoutExtension(path);
            ShowMore = true;
        }
        else if (UseEpisodeEditor(path))
        {
            var e = episode = CreateEpisodeEditor(path);
            savedDot = null; UpdateDot();
            Body.Controls.Add(e);
            e.Show();
            tabStrip.SendToBack();
            Glyph = "";
            Title = Path.GetFileNameWithoutExtension(path);
            ShowMore = true;
        }
        else
        {
            var m = doc = CreateDoc(path);
            savedDot = null; UpdateDot();
            Body.Controls.Add(m);
            m.Show();
            tabStrip.SendToBack(); // 탭 막대는 항상 맨 위(문서 칸보다 먼저 자리를 잡게)
            bool isRef = string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), NovelStore.ReferenceFolder, StringComparison.OrdinalIgnoreCase);
            Glyph = isRef ? NovelStore.ReferenceGlyph(path) : ""; // 참고 자료는 종류별 아이콘, 회차는 책 모양
            Title = Path.GetFileNameWithoutExtension(path);
            ShowMore = true;
        }
        if (overview != null) overview.Visible = false;
        ContentChanged?.Invoke();
    }

    private static bool IsRefFile(string path) =>
        string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), NovelStore.ReferenceFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>문서(MainForm) 하나를 만든다. 칸 안에 끼워 넣을 모양(TopLevel 없음 · 테두리 없음 · 꽉 채움)으로.</summary>
    private MainForm CreateDoc(string path)
    {
        var m = new MainForm(path) { TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill };
        m.HomeRequested += () => HomeRequested?.Invoke();
        m.SavedStateChanged += s => { if (doc == m) { savedDot = s; UpdateDot(); } };
        m.EpisodeMetaChanged += () => m.BeginInvoke(() => owner.Tree.Reload());
        m.TitleRenameRequested += (p, t) => m.BeginInvoke(() => owner.Tree.RenameEpisodeTo(p, t));
        // 몰입 모드(F11): 문서 툴바와 함께 워크스페이스의 아이콘 막대 · 파일 트리 · 칸 머리도 숨긴다.
        m.ToolbarVisibilityHost = v => owner.SetChromeVisible(v);
        if (IsRefFile(path)) m.AddReferenceRequested += () => owner.Tree.AddReferences(); // 참고 자료 서식창의 [파일 추가]
        if (IsRefFile(path)) m.PipRequested += p => owner.OpenPip(p); // 참고 자료 서식창의 [PIP 모드]
        m.FormClosed += (_, _) => OnDocClosed(m);
        AppShared.RegisterReader(m);
        return m;
    }

    /// <summary>
    /// 회차를 회차 편집기(EpisodeEditor)로 열지: 참고 자료가 아닌 작품 폴더 바로 안의 txt일 때(늘 이 편집기로 쓴다).
    /// </summary>
    private static bool UseEpisodeEditor(string path) =>
        !IsRefFile(path) && string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase);

    /// <summary>회차 전용 편집기 하나를 만든다. 칸 안에 끼워 넣을 모양(TopLevel 없음 · 테두리 없음 · 꽉 채움)으로.</summary>
    private EpisodeEditor CreateEpisodeEditor(string path)
    {
        var e = new EpisodeEditor(path) { TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill };
        e.SavedStateChanged += s => { if (episode == e) { savedDot = s; UpdateDot(); } };
        e.EpisodeMetaChanged += () => e.BeginInvoke(() => owner.Tree.Reload());
        e.TitleRenameRequested += (p, t) => e.BeginInvoke(() => owner.Tree.RenameEpisodeTo(p, t));
        e.FormClosed += (_, _) => { if (episode == e) { episode = null; DocPath = null; Body.Controls.Remove(e); ShowOverview(); ContentChanged?.Invoke(); } };
        return e;
    }

    /// <summary>문서 스스로 닫혔을 때(문서 안의 닫기 등): 탭이면 그 탭만, 아니면 칸을 작품 화면으로.</summary>
    private void OnDocClosed(MainForm m)
    {
        int ti = refTabs.FindIndex(t => t.Doc == m);
        if (ti >= 0) { CloseRefTab(ti, closeForm: false); return; }
        if (doc == m) { doc = null; DocPath = null; Body.Controls.Remove(m); ShowOverview(); ContentChanged?.Invoke(); }
    }

    /// <summary>이 칸에서 참고 자료를 새 탭으로 연다(이미 열려 있으면 그 탭으로 옮겨 간다). 다른 종류(회차 · 위키)가 열려 있었다면 닫고 참고 자료 탭 묶음으로 바꾼다.</summary>
    private void OpenRef(string path)
    {
        int i = refTabs.FindIndex(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) { ActivateRef(i); ContentChanged?.Invoke(); return; }
        if (refTabs.Count == 0) CloseContent();
        var m = CreateDoc(path);
        refTabs.Add((path, m));
        Body.Controls.Add(m);
        m.Show();
        tabStrip.Add(path, Path.GetFileNameWithoutExtension(path));
        tabStrip.SendToBack();
        ActivateRef(refTabs.Count - 1);
        if (overview != null) overview.Visible = false;
        ContentChanged?.Invoke();
    }

    /// <summary>i번째 참고 자료 탭을 보이고 나머지는 숨긴다(숨긴 탭은 열린 채 그대로 — 탭마다 독립).</summary>
    private void ActivateRef(int i)
    {
        for (int k = 0; k < refTabs.Count; k++) if (refTabs[k].Doc is { } d) d.Visible = k == i;
        doc = refTabs[i].Doc;
        pipNote.Visible = doc == null; // PIP로 나간 탭이면 빈 네모 + 안내 글
        if (doc == null) { if (palette != null) { pipNote.BackColor = palette.Main; pipNote.ForeColor = palette.Dim; } pipNote.BringToFront(); }
        DocPath = refTabs[i].Path;
        tabStrip.SelectTab(DocPath);
        tabStrip.Visible = true;
        tabStrip.SendToBack();
        Glyph = NovelStore.ReferenceGlyph(DocPath);
        savedDot = null; UpdateDot();
        Title = Path.GetFileNameWithoutExtension(DocPath);
        ShowMore = true;
    }

    private void CloseRefTab(int i, bool closeForm)
    {
        var (path, m) = refTabs[i];
        bool wasActive = string.Equals(DocPath, path, StringComparison.OrdinalIgnoreCase);
        if (wasActive) { doc = null; DocPath = null; } // 닫는 동안 FormClosed가 칸 전체를 닫지 않게 먼저 비운다
        refTabs.RemoveAt(i);
        object? next = tabStrip.Remove(path);
        if (m != null)
        {
            Body.Controls.Remove(m);
            if (closeForm) { try { m.Close(); } catch { } }
            m.Dispose();
        }
        if (wasActive) pipNote.Visible = false;
        if (refTabs.Count == 0)
        {
            tabStrip.Visible = false;
            // 마지막 탭을 닫았다: 반반(두 칸)이면 칸의 [닫기]와 같이 이 칸을 닫고, 한 칸이면 소설 메인으로
            if (owner.IsSplit) BeginInvoke(() => { if (refTabs.Count == 0 && DocPath == null && owner.IsSplit) CloseRequested?.Invoke(this); }); // 그 사이 다시 열린 게 있으면(이름 바꾸기 등) 닫지 않는다
            else ShowOverview();
        }
        else if (wasActive) ActivateRef(next is string np ? Math.Max(0, refTabs.FindIndex(t => t.Path.Equals(np, StringComparison.OrdinalIgnoreCase))) : refTabs.Count - 1);
        ContentChanged?.Invoke();
    }

    /// <summary>이 칸의 참고 자료 탭을 PIP로 내보낸다: 문서는 저장하고 닫되 탭 · 칸은 그대로 두고 가운데에 안내 글만 보인다. 이 칸에 그 탭이 있었으면 true.</summary>
    public bool BeginPip(string path)
    {
        int i = refTabs.FindIndex(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (i < 0 || refTabs[i].Doc is not { } m) return false;
        bool wasActive = doc == m;
        if (wasActive) { doc = null; } // 닫는 동안 FormClosed가 칸 전체를 닫지 않게 먼저 비운다
        refTabs[i] = (refTabs[i].Path, null);
        Body.Controls.Remove(m);
        try { m.Close(); } catch { }
        m.Dispose();
        if (wasActive) ActivateRef(i);
        ContentChanged?.Invoke();
        return true;
    }

    /// <summary>PIP 창이 닫히면 그 탭에 문서를 다시 연다.</summary>
    public void EndPip(string path)
    {
        int i = refTabs.FindIndex(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (i < 0 || refTabs[i].Doc != null || !File.Exists(path)) return;
        var m = CreateDoc(path);
        refTabs[i] = (path, m);
        Body.Controls.Add(m);
        m.Show();
        if (string.Equals(DocPath, path, StringComparison.OrdinalIgnoreCase)) ActivateRef(i);
        else m.Visible = false;
        ContentChanged?.Invoke();
    }

    /// <summary>이 경로의 문서가 이 칸에 열려 있는가(참고 자료는 숨은 탭 포함).</summary>
    public bool HasOpen(string path) =>
        string.Equals(DocPath, path, StringComparison.OrdinalIgnoreCase) || refTabs.Any(t => t.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>이 경로(폴더면 그 안 전부)의 참고 자료 탭을 닫는다. 닫은 게 있으면 true.</summary>
    public bool CloseRefsUnder(string path)
    {
        bool any = false;
        for (int i = refTabs.Count - 1; i >= 0; i--)
        {
            string p = refTabs[i].Path;
            if (string.Equals(p, path, StringComparison.OrdinalIgnoreCase) || p.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)) { CloseRefTab(i, closeForm: true); any = true; }
        }
        return any;
    }

    private static WikiDoc? TryLoadWiki(string path) { try { return WikiStore.Load(path); } catch { return null; } }

    /// <summary>열린 문서를 저장하고 닫는다(칸은 그대로).</summary>
    private void OnModeSwitched() { if (wiki != null) wiki.ViewMode = !Mode.Editing; }

    public void CloseContent()
    {
        Mode.Visible = false;
        Mode.EditingChanged -= OnModeSwitched;
        if (refTabs.Count > 0)
        {
            var open = refTabs.ToList();
            refTabs.Clear();
            doc = null;
            foreach (var key in tabStrip.Keys.ToList()) tabStrip.Remove(key);
            tabStrip.Visible = false;
            pipNote.Visible = false;
            foreach (var (_, m0) in open) { if (m0 == null) continue; m0.Close(); Body.Controls.Remove(m0); m0.Dispose(); }
        }
        if (doc != null)
        {
            var m = doc;
            doc = null;
            m.Close();
            Body.Controls.Remove(m);
            m.Dispose();
        }
        if (episode != null)
        {
            var e = episode;
            episode = null; // 닫는 동안 FormClosed가 칸 전체를 닫지 않게 먼저 비운다
            e.Close();      // 닫기 전에 고친 글을 저장한다(FormClosing)
            Body.Controls.Remove(e);
            e.Dispose();
        }
        if (wiki != null)
        {
            wiki.Save();
            Body.Controls.Remove(wiki);
            wiki.Dispose();
            wiki = null;
        }
        ShowBack = false;
        if (groupReload != null) { owner.Tree.WikiReloaded -= groupReload; groupReload = null; }
        if (group != null)
        {
            Body.Controls.Remove(group);
            group.Dispose();
            group = null;
        }
        if (canvas != null)
        {
            canvas.Save();
            Body.Controls.Remove(canvas);
            canvas.Dispose();
            canvas = null;
        }
        DocPath = null;
    }

    /// <summary>비어 있을 때: 작품 화면(제목 · 소개 · [+ 새 편 쓰기] · 에피소드 / 위키 목록).</summary>
    /// <summary>소설 메인 창을 [메모] 탭으로 연다.</summary>
    public void ShowOverviewMemo() { ShowOverview(); overview?.ShowMemoTab(); }

    public void ShowOverview()
    {
        CloseContent();
        if (overview == null)
        {
            overview = new NovelOverview(owner.Tree) { Dock = DockStyle.Fill };
            overview.SettingsRequested += () => owner.RaiseSettings();
            overview.OpenRequested += p => owner.Open(p, split: false);
            overview.WikiOpenRequested += p => owner.Open(p, split: false);
            overview.GroupOpenRequested += (k, key) => owner.OpenGroup(k, key);
            overview.RefOpenRequested += p => owner.Open(p, split: false);
            overview.DeleteRequested += dir =>
            {
                using (var confirm = new NovelDeleteDialog(Path.GetFileName(dir))) // 소설 이름을 그대로 적어야만 지워진다
                    if (confirm.ShowDialogOver(FindForm()) != DialogResult.OK) return;
                try
                {
                    owner.CloseDocsUnder(dir);
                    LibraryShelf.ReturnAll(dir); // 작품의 참고 자료는 모두 휴지통으로 가지 않고 도서관으로 옮겨진다
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch (Exception ex) { MessageBox.Show(FindForm(), $"삭제하지 못했어요: {ex.Message}", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                HomeRequested?.Invoke();
            };
            overview.RenameRequested += (dir, name) =>
            {
                try
                {
                    owner.CloseDocsUnder(dir); // 폴더 이름이 바뀌니 열린 문서는 먼저 닫는다
                    string renamed = NovelStore.RenameNovel(dir, name);
                    owner.LoadNovel(renamed);
                    owner.RefreshTitle(); // 창 제목에 새 이름
                }
                catch (Exception ex)
                {
                    MessageBox.Show(FindForm(), $"이름을 바꾸지 못했어요: {ex.Message}", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    owner.LoadNovel(dir);
                }
            };
            if (palette != null) overview.ApplyTheme(palette);
            Body.Controls.Add(overview);
        }
        overview.Visible = true;
        overview.Sync();
        overview.BringToFront();
        savedDot = null; UpdateDot();
        Glyph = "";
        Title = Path.GetFileName(owner.NovelPath ?? "") is { Length: > 0 } n ? n : "작품";
        ShowMore = false;
    }

    /// <summary>이 칸에 열린 분류 쪽의 분류 이름이 바뀌었으면 새 이름으로 다시 연다(되돌아갈 목록은 그대로).</summary>
    public void GroupRenamed(string oldName, string newName)
    {
        if (group is { Kind: "class" } g && g.Key.Equals(oldName, StringComparison.OrdinalIgnoreCase)) OpenGroup("class", newName, fromBack: true);
        for (int i = 0; i < groupBack.Count; i++) if (groupBack[i].Kind == "class" && groupBack[i].Key.Equals(oldName, StringComparison.OrdinalIgnoreCase)) groupBack[i] = ("class", newName);
    }

    private ContextMenuStrip? groupMenu;

    /// <summary>대분류 · 분류 쪽의 [⋯]: 이 곳에 문서 · 분류 만들기, 분류는 지우기까지.</summary>
    private void ShowGroupMenu(Control anchor, Point at)
    {
        if (group == null) return;
        string kind = group.Kind, key = group.Key;
        var screen = anchor.PointToScreen(at);
        if (kind == "class") { owner.Tree.ShowFolderMenu(key, screen); return; }
        groupMenu?.Dispose();
        var m = groupMenu = new ContextMenuStrip();
        MenuGuard.Attach(m);
        m.Items.Add("이 대분류에 문서 만들기…", null, (_, _) => BeginInvoke(() => owner.Tree.CreateWikiIn(key, null)));
        m.Items.Add("이 대분류에 분류 만들기…", null, (_, _) => BeginInvoke(() => owner.Tree.CreateWikiClass(null, key)));
        m.Show(screen);
    }

    protected override bool HasMoreItems => doc != null || episode != null || wiki?.DocPath != null || (group != null && group.Kind != "class");

    protected override ToolStripItem[]? MoreItems(out Action? restore)
    {
        restore = null;
        FocusRequested?.Invoke(this);
        static ToolStripItem[] Drain(ContextMenuStrip m) { var a = m.Items.Cast<ToolStripItem>().ToArray(); m.Items.Clear(); m.Dispose(); return a; }
        if (doc != null)
        {
            // 에피소드(쓰는 글)는 뷰어에서만 뜻이 있는 항목을 뺀 메뉴, 참고 자료(읽는 글)는 뷰어 메뉴 그대로
            bool writing = DocPath != null && !NovelStore.IsReferencePath(DocPath);
            var items = writing ? doc.TakeWriterMenuItems(out var back) : doc.TakeMainMenuItems(out back);
            restore = back;
            return items;
        }
        if (episode != null)
            return episode.TakeMenuItems().ToArray();

        if (group != null && group.Kind != "class")
        {
            string key = group.Key;
            var gm = new ContextMenuStrip();
            gm.Items.Add("이 대분류에 문서 만들기…", null, (_, _) => BeginInvoke(() => owner.Tree.CreateWikiIn(key, null)));
            gm.Items.Add("이 대분류에 분류 만들기…", null, (_, _) => BeginInvoke(() => owner.Tree.CreateWikiClass(null, key)));
            return Drain(gm);
        }
        return wiki?.TakeMenuItems();
    }

    private void ShowPaneMenu(Control anchor, Point at)
    {
        FocusRequested?.Invoke(this);
        if (doc != null)
        {
            doc.ShowMainMenu(anchor, at); // 문서 메뉴(파일 · 편집 · 보기 · 서식 …)
            return;
        }
        if (episode != null) { episode.ShowMenu(anchor, at); return; } // 회차 편집기의 문서 메뉴

        if (group != null) { ShowGroupMenu(anchor, at); return; } // 대분류 · 분류 쪽: 만들기 · 지우기
        wiki?.ShowMenuAt(anchor, at);
    }

[System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public new bool HeaderVisible { set => base.HeaderVisible = value; }
}

/// <summary>
/// 소설 메인 화면 맨 위 머리 줄(사이드 막대 대신): 왼쪽에 [로고] Cafeum · 부제(서재 사이드바와 같은 모양), 오른쪽에 [도움말] [항상 위] [전체 화면] [설정].
/// 문서 안에 들어가면 이 줄은 사라지고 왼쪽 아이콘 막대(WorkspaceRail)가 나온다.
/// </summary>
internal sealed class MainHeaderBar : Control
{
    private bool pinned;
    private bool fullOn;
    /// <summary>전체 화면 중인가(켜지면 아이콘이 "나가기" 모양으로 바뀐다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool FullOn { get => fullOn; set { if (fullOn == value) return; fullOn = value; Invalidate(); } }
    private readonly MusicButton musicButton = new();
    private readonly GlyphIconButton refreshButton = new("", "새로고침 (F5)", 11f);
    private Bitmap? pinBmp;
    private Color pinColor;
    private bool pinState;
    /// <summary>항상 위가 켜졌는가(켜지면 압정 아이콘이 기울어진 모양으로 바뀐다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Pinned { get => pinned; set { if (pinned == value) return; pinned = value; Invalidate(); } }
    private static readonly (string Key, string Glyph, string Tip)[] Buttons =
    {
        ("full", "", "전체 화면"),
    };

    private static Bitmap? logo;
    private LibraryPalette? palette;
    private int hover = -1; // -2 = 로고
    private readonly ToolTip tip = new();
    public event Action<string>? Clicked;

    public MainHeaderBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        Controls.Add(musicButton);
        Controls.Add(refreshButton);
        refreshButton.Click += (_, _) => Clicked?.Invoke("refresh");
        if (logo == null)
            try { using var s = typeof(MainHeaderBar).Assembly.GetManifestResourceStream("Cafeum.ico"); if (s != null) { using var ic = new Icon(s, 256, 256); logo = ic.ToBitmap(); } } catch { }
    }

    public void SetPalette(LibraryPalette p)
    {
        palette = p; BackColor = p.Main;
        musicButton.BackColor = refreshButton.BackColor = p.Main;
        musicButton.SetPalette(p); refreshButton.SetPalette(p);
        Invalidate();
    }
    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Height = S(76); PlaceButtons(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceButtons(); }

    /// <summary>전체 화면 버튼 왼쪽에 배경음악 음표와 새로고침(서재 · 스케줄러 · 도서관과 같은 순서 · 같은 크기).</summary>
    private void PlaceButtons()
    {
        var full = ButtonRect(Buttons.Length - 1);
        musicButton.SetBounds(full.Left - S(4) - full.Width, full.Top, full.Width, full.Height);
        refreshButton.SetBounds(musicButton.Left - S(4) - full.Width, full.Top, full.Width, full.Height);
    }
    protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }

    private Rectangle LogoRect => new(S(20), (Height - S(56)) / 2, S(56), S(56)); // 서재 사이드바 로고와 같은 크기

    /// <summary>로고와 이름 · 부제를 합친 자리 — 어디를 눌러도 서재로 돌아간다.</summary>
    private Rectangle BrandRect => new(LogoRect.X, LogoRect.Y, LogoRect.Width + S(10) + S(260), LogoRect.Height);

    private Rectangle ButtonRect(int i)
    {
        // 서재 오른쪽 위의 전체 화면 버튼과 같은 자리(서재 ↔ 소설 메인을 오가도 그 자리에 그대로 있게)
        int size = S(40), gap = S(8);
        int x = Width - S(24) - (Buttons.Length - i) * size - (Buttons.Length - 1 - i) * gap;
        return new Rectangle(x, S(14), size, size);
    }

    private int IndexAt(Point pt)
    {
        if (BrandRect.Contains(pt)) return -2;
        for (int i = 0; i < Buttons.Length; i++) if (ButtonRect(i).Contains(pt)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = IndexAt(e.Location);
        if (i == hover) return;
        hover = i;
        Cursor = i != -1 ? Cursors.Hand : Cursors.Default;
        tip.SetToolTip(this, i >= 0 ? Buttons[i].Tip : i == -2 ? "서재로 돌아가기" : null);
        Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        int i = IndexAt(e.Location);
        if (i == -2) Clicked?.Invoke("logo");
        else if (i >= 0) Clicked?.Invoke(Buttons[i].Key);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(palette?.Main ?? BackColor);
        if (palette is not { } p) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        // 서재 사이드바의 로고 줄과 같은 크기 · 같은 이름: [로고] Cafeum(필기체) / 부제
        var lr = LogoRect;
        if (logo != null) g.DrawImage(logo, lr);
        using var tf = SidebarBrand.TitleFont(15f);
        using var sf = new Font(NovelStore.UiFontFamily, 8.5f);
        int tx = lr.Right + S(10);
        int th = tf.Height, sh = sf.Height;
        int ty = lr.Y + (lr.Height - th - sh + S(4)) / 2;
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, AppShared.AppDisplayName, tf, new Rectangle(tx, ty, S(320), th), p.Fore, flags);
        TextRenderer.DrawText(g, AppShared.AppSubtitle, sf, new Rectangle(tx + S(2), ty + th - S(4), S(320), sh), p.Dim, flags);

        using var icon = new Font(MainForm.IconFontName(), 13f);
        for (int i = 0; i < Buttons.Length; i++)
        {
            var r = ButtonRect(i);
            if (hover == i)
            {
                using var hp = LibraryPalette.Rounded(r, S(8));
                using var hb = new SolidBrush(p.CardHover);
                g.FillPath(hb, hp);
            }
            if (Buttons[i].Key == "pin")
            {
                // 압정은 켜졌든 꺼졌든 같은 크기의 그림으로 그려서 모양이 바뀌어도 크기가 같게 한다
                int ps = S(22);
                Color pc = hover == i ? p.Fore : p.Dim;
                if (pinBmp == null || pinColor != pc || pinBmp.Width != ps || pinState != Pinned) { pinBmp?.Dispose(); pinBmp = PinIcon.Make(pc, ps, Pinned); pinColor = pc; pinState = Pinned; }
                g.DrawImage(pinBmp, new Rectangle(r.X + (r.Width - ps) / 2, r.Y + (r.Height - ps) / 2, ps, ps));
                continue;
            }
            TextRenderer.DrawText(g, Buttons[i].Key == "full" && FullOn ? "" : Buttons[i].Glyph, icon, r, hover == i ? p.Fore : p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}

/// <summary>파일 트리에서 문서를 끌 때 놓일 자리를 보여 주는 반투명 상자(윈도우 창 스냅 미리보기처럼). 눌리지도 포커스를 뺏지도 않는다.</summary>
internal sealed class SnapPreview : Form
{
    public SnapPreview()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Opacity = 0.3;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000020; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT(마우스는 밑으로)
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); StickyChrome.RoundCorners(this); }
}