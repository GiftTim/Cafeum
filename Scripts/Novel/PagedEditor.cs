#pragma warning disable WFO1000 // 디자이너 직렬화: 이 컨트롤은 코드로만 만든다
using System.Runtime.InteropServices;

namespace Cafeum;

/// <summary>
/// 쪽 나눠 쓰기(새 방식): 쪽 하나에 글 상자(PageLockTextBox) 하나. 위에 머리(이름 · 상세 정보) 종이, 아래로 쪽 종이가 틈을 두고 쌓인다.
/// 글을 치다 쪽이 넘치면 넘친 줄을 다음 쪽 맨 앞으로 옮기고, 쪽에 여유가 생기면 다음 쪽 첫 줄을 당겨 온다(Reflow).
/// 쪽 글을 순서대로 이은 것이 곧 글 전체이고, 쪽 경계는 글자로 남지 않는다 → 파일(.txt)은 지금과 똑같다.
/// 위젯 · 자동 저장은 글 상자 하나처럼 보이는 겉모습(IEpisodeBox)으로 쓴다. 글 위치는 모두 "쪽 글을 이은 글에서의 번호".
///
/// 여러 파일로 나뉘어 있다: 이 파일은 쪽 배치 · 스크롤 · 쪽 나눔(Reflow) · 되돌리기 · 글 상자 겉모습, PagedEditor.Select.cs는 쪽에 걸친 선택,
/// PagedEditor.Format.cs는 글자 서식(쪽 사이 옮기기 · 저장 · 되돌리기). 쪽 나눔은 배율 100%인 숨은 기준 상자에서 재서 배율과 상관없이 한 쪽에 같은 글이 들어가게 하고,
/// 쪽 하나가 넘치면 뒤 쪽까지 밀리는 연쇄는 화면 밖이면 글을 치는 동안 미뤘다가 쉬면 이어서 한다. 되돌리기는 쪽마다가 아니라 글 전체(글 + 커서 + 서식)를 쌓는다.
/// </summary>
internal sealed partial class PagedEditor : Control, IEpisodeSurface
{
    private const int EM_GETFIRSTVISIBLELINE = 0x00CE, EM_LINESCROLL = 0x00B6;
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    private readonly List<PageLockTextBox> pages = new();
    private readonly VScrollBar vbar = new() { Visible = false };
    private readonly HScrollBar hbar = new() { Visible = false };
    private int hpos;
    private int ViewW => Math.Max(10, Width - (vbar.Visible ? vbar.Width : 0));
    private int ViewH => Math.Max(10, Height - (hbar.Visible ? hbar.Height : 0));
    private readonly System.Windows.Forms.Timer retry = new() { Interval = 150 };
    // 전체 되돌리기: 쪽마다 따로 쌓이던 기록 대신 글 전체(글 + 커서)의 모습을 쌓는다. 잠깐 쉬지 않고 이어 친 글은 한 단계로 묶는다.
    // 글 전체 모습을 단계마다 들고 있으면 긴 글에서 메모리를 많이 쓴다 → 단계마다 "바뀐 부분만"(자리 · 지운 글 · 넣은 글) 들고, 서식은 쪽마다의 RTF를 서로 나눠 쓴다(FmtState).
    private sealed class Edit { public int At; public string Old = "", New = ""; public int CaretBefore, CaretAfter; public FmtState? FmtBefore, FmtAfter; }
    private FmtState? committedFmt; // 마지막으로 확정한 글의 서식(쪽마다의 RTF). 서식이 없으면 null
    private string groupBase = "";   // 지금 묶음(단계)을 시작하기 직전의 글
    private Edit? openEdit;          // 지금 묶음의 기록
    private readonly System.Windows.Forms.Timer rtfTimer = new() { Interval = 300 };
    private readonly List<Edit> undo = new(), redo = new();
    private string committedText = "";
    private int committedCaret;
    private long lastEdit;
    private bool restoring;
    /// <summary>이어 친 글을 한 단계로 묶는 시간(ms).</summary>
    public int UndoGroupMs = 800;
    private readonly HashSet<PageLockTextBox> moved = new(); // 글이 옮겨진 쪽: 글 칸 밖(아래 여백)에 남은 옛 그림을 지우려고 다시 그린다
    private Control? header;
    private PageLockTextBox? active;
    private bool reflowing, pendingFull;
    private int retryFrom;
    private int pos, sheetX;

    // 종이 · 색 · 글 설정(새로 만드는 쪽에도 똑같이 준다)
    // 쪽 크기 · 여백은 배율 100% 기준의 정확한 값(…100)으로 들고, 화면에 쓰는 값은 배율을 곱해서 얻는다 — 배율을 바꿔도 쪽 나눔(100% 기준)이 반올림 오차로 달라지지 않게
    private int pageW100 = 600, pageH100 = 800, padTop100, padBottom100, sideL100, sideR100 = -1;
    private int Zm(int v) => (int)Math.Round(v * zoom);
    private int pageW => Zm(pageW100);
    private int pageH => Zm(pageH100);
    private int padTop => Zm(padTop100);
    private int padBottom => Zm(padBottom100);
    private int sideL => Zm(sideL100);
    private int sideR => sideR100 < 0 ? -1 : Zm(sideR100);
    private Color desk = Color.Gray, edge = Color.Gray, pageBack = Color.White, pageFore = Color.Black, lineColor = Color.Gray;
    private Font? font;
    private float zoom = 1f;
    private ParaFormat? para;
    private bool readOnly, quick;
    private string? placeholder;
    private Color phColor = Color.Gray;
    private Point phAt;

    public new event EventHandler? TextChanged;
    public event EventHandler? SelectionChanged;
    public new event MouseEventHandler? MouseWheel;
    public new event KeyEventHandler? KeyUp;
    event EventHandler IEpisodeBox.TextChanged { add => TextChanged += value; remove => TextChanged -= value; }
    event EventHandler IEpisodeBox.SelectionChanged { add => SelectionChanged += value; remove => SelectionChanged -= value; }
    event MouseEventHandler IEpisodeBox.MouseWheel { add => MouseWheel += value; remove => MouseWheel -= value; }
    event KeyEventHandler IEpisodeBox.KeyUp { add => KeyUp += value; remove => KeyUp -= value; }

    public PagedEditor()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        vbar.Scroll += (_, _) => { pos = vbar.Value; PlaceAll(); };
        hbar.Scroll += (_, _) => { hpos = hbar.Value; PlaceAll(); };
        Controls.Add(hbar);
        Controls.Add(vbar);
        retry.Tick += (_, _) => { retry.Stop(); Reflow(retryFrom); };
        zoomTimer.Tick += (_, _) => { zoomTimer.Stop(); if (!zoomDirty) return; zoomDirty = false; Repaginate(); };
        rtfTimer.Tick += (_, _) => { rtfTimer.Stop(); committedFmt = CaptureFmt(); }; // 글 치기를 잠깐 멈추면 되돌리기용 서식을 합쳐 둔다
        contTimer.Tick += (_, _) =>
        {
            contTimer.Stop();
            // 글을 치는 중에는 화면 밖 쪽의 밀기 연쇄를 미룬다(키 사이마다 10ms+ 조각이 끼어 입력이 느려진다). 잠깐 멈추면 이어서 한다
            if (contFrom >= 0 && Environment.TickCount64 - lastEdit < TypingIdleMs) { contTimer.Interval = TypingIdleMs / 3; contTimer.Start(); return; }
            contTimer.Interval = 1;
            sliceBudgetMs = IdleSliceMs; // 쉬는 동안은 조각을 길게(타이머 대기를 줄인다). 키보드 · 마우스 입력이 들어오면 InputPending으로 바로 멈춘다
            try { FlushPending(-1); } finally { sliceBudgetMs = 10; }
        };
        Disposed += (_, _) => retry.Dispose();
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    private int GapTop => S(24);
    private int GapMid => S(6);
    private int GapBottom => S(24);
    private int PageGap => S(14);

    /// <summary>머리(이름 · 상세 정보)를 맨 위 종이로 붙이고 첫 쪽을 만든다.</summary>
    Control IEpisodeSurface.AsControl => this;
    public void Attach(Control head)
    {
        header = head;
        refBox = new PageLockTextBox { BorderStyle = BorderStyle.None, PageMarks = true, TabStop = false, Location = new Point(-30000, 0) }; // 쪽 나눔을 재는 숨은 상자(화면 밖)
        Controls.Add(refBox);
        head.Dock = DockStyle.None;
        Controls.Add(head);
        head.SizeChanged += (_, _) => { if (!reflowing) LayoutAll(); };
        AddPage();
    }

    // ───────── 글자를 고르고 오른쪽 단추 ─────────

    /// <summary>오른쪽 단추를 눌렀을 때 보일 항목들(없으면 메뉴를 열지 않는다). 열릴 때마다 새로 만든다.</summary>
    public Func<ToolStripItem[]>? SelectionMenu { get; set; }

    private ContextMenuStrip? selMenu;
    private ContextMenuStrip SelMenu
    {
        get
        {
            if (selMenu != null) return selMenu;
            var m = selMenu = new ContextMenuStrip { Font = new Font(Font.FontFamily, 10f) };
            m.Opening += (_, e) =>
            {
                m.Items.Clear();
                if (SelectionMenu == null || readOnly) { e.Cancel = true; return; } // 글자를 고르지 않아도 오른쪽 단추면 연다
                m.Items.AddRange(SelectionMenu());
            };
            return m;
        }
    }

    // ───────── 쪽 만들기 · 지우기 ─────────

    private PageLockTextBox AddPage(int at = -1)
    {
        // 쪽은 숨겨서(창을 만들지 않고) 글만 들고 있는다. 화면 근처에 오면 UpdateLive가 설정을 주고 보인다.
        var b = new PageLockTextBox { BorderStyle = BorderStyle.None, PageMarks = true, WheelHook = WheelScroll, CaretHook = () => EnsureCaretVisible(false), MultiSelecting = () => multi, Visible = false };
        b.ScrollBars = ScrollBars.None;
        Controls.Add(b);
        if (at < 0 || at >= pages.Count) pages.Add(b); else pages.Insert(at, b);
        b.TextChanged += (_, _) => OnPageTextChanged(b);
        b.GotFocus += (_, _) => active = b;
        b.SelectionChanged += (_, _) => { if (!reflowing && !applyingSel && !multi) { FixTrailingCaret(b); SelectionChanged?.Invoke(this, EventArgs.Empty); } };
        b.MouseWheel += (_, e) => MouseWheel?.Invoke(this, e);
        b.KeyUp += (_, e) => { if (e.Control && e.KeyCode is Keys.B or Keys.I or Keys.U) { b.HasFormat = true; b.RtfCache = null; FormatChanged(); } if (typewriter) EnsureCaretVisible(true); KeyUp?.Invoke(this, e); }; // 글 상자가 직접 처리하는 Ctrl+B/I/U도 서식
        b.MouseUp += (_, _) => EnsureCaretVisible(false);
        b.ContextMenuStrip = SelMenu;
        b.KeyDown += OnPageKeyDown;
        HookSelection(b);
        if (!batch) LayoutAll();
        return b;
    }

    // ───────── 보이는 쪽만 실제 편집 창으로 (한글처럼) ─────────
    // 쪽마다 RichEdit 창을 다 만들고 배율 · 서식을 전부에 주면 쪽이 많을수록 열기 · 배율 바꾸기가 느려진다(360쪽에서 배율 바꾸기 26초).
    // 화면 근처의 쪽만 보이게(= 창을 만들게) 하고, 나머지는 글자만 들고 있다가 가까이 오면 설정을 주고 보인다.

    private void ApplyConfig(PageLockTextBox p)
    {
        bool was = reflowing; reflowing = true;
        try
        {
            if (font != null) p.Font = font;
            p.BackColor = pageBack; p.ForeColor = pageFore;
            try { p.ZoomFactor = Math.Clamp(zoom, 0.2f, 5f); } catch { }
            p.ReadOnly = readOnly; p.QuickQuotes = quick;
            p.PageLineColor = lineColor;
            p.ShowMarkLines = showMarks;
            p.SetSideMargins(sideL, sideR);
            p.TopInset = padTop; p.BottomInset = padBottom;
            if (para != null) { p.ExactLineTwips = lineTwips; p.ApplyParaFormat(para, force: true); }
            bool first = pages.Count > 0 && ReferenceEquals(p, pages[0]);
            p.Placeholder = first ? placeholder : null; p.PlaceholderColor = phColor; p.PlaceholderAt = phAt;
            p.Stale = false;
        }
        finally { reflowing = was; }
    }

    private void ShowLive(PageLockTextBox p)
    {
        if (p.Visible) return;
        bool was = reflowing; reflowing = true;
        try
        {
            if (p.Stale) ApplyConfig(p);
            p.Visible = true;
            if (p.HasFormat && p.FormatRtf != null && p.IsHandleCreated) { var r = p.FormatRtf; p.FormatRtf = null; if (!ApplyPageRtf(p, r, p.CachedText)) p.HasFormat = false; } // 창이 없던 동안 들고 있던 서식을 입힌다
            if (para != null && p.IsHandleCreated) { p.ExactLineTwips = lineTwips; p.ApplyParaFormat(para, force: true); }
        }
        finally { reflowing = was; }
        ApplyMultiTo(p);
    }

    /// <summary>이 쪽의 상자를 직접 써야 할 때(커서 · 선택 · 키 이동): 아직 안 보이는 쪽이면 보이게 한다.</summary>
    private void EnsureLive(PageLockTextBox p) { if (!p.Visible) ShowLive(p); }

    /// <summary>화면 근처(위아래 반 화면)의 쪽만 보이게 하고, 한참 멀어진 쪽은 숨긴다. 글을 치고 있는 쪽은 숨기지 않는다.</summary>
    private void UpdateLive()
    {
        if (header == null) return;
        int vh = ViewH, ex = Math.Max(pageH / 2, vh / 2);
        if (contFrom >= 0 && reflowDepth == 0 && !flushing) { int through = PendingFrontInView(vh, ex); if (through >= 0) FlushPending(through); } // 글이 넘친 맨 앞 쪽이 화면 근처에 오면 그 근처까지만 먼저 맞춘다
        foreach (var p in pages.ToList())
        {
            int top = p.Top, bottom = p.Bottom;
            bool near = bottom >= -ex && top <= vh + ex;
            if (near) { if (!p.Visible) ShowLive(p); }
            else if (p.Visible && !ReferenceEquals(p, active) && (bottom < -2 * ex || top > vh + 2 * ex)) p.Visible = false;
        }
    }

    /// <summary>보이는 쪽에만 설정을 주고, 안 보이는 쪽은 "아직 설정 안 줌"으로 표시한다(보일 때 한꺼번에 준다). 서식을 바꾸면 글 상자가 "글이 바뀜" 신호를 내서 쪽 나눔이 쪽 목록을 건드리므로 그동안 신호를 막고 쪽 목록은 복사본으로 돈다.</summary>
    private void ForLive(Action<PageLockTextBox> apply)
    {
        bool was = reflowing;
        reflowing = true;
        try
        {
            foreach (var p in pages.ToList())
            {
                if (p.Visible) apply(p); else p.Stale = true;
            }
        }
        finally { reflowing = was; }
    }

    private static void RemoveRange(PageLockTextBox p, int at, int len)
    {
        if (len <= 0) return;
        if (p.IsHandleCreated) { p.Select(at, len); p.SelectedText = ""; p.InvalidateTextCache(); }
        else p.Text = p.CachedText.Remove(at, len);   // 창이 없는 쪽은 글만 바꾼다
    }

    private static void InsertAt(PageLockTextBox p, int at, string s)
    {
        if (s.Length == 0) return;
        if (p.IsHandleCreated) { p.Select(at, 0); p.SelectedText = s; p.InvalidateTextCache(); }
        else p.Text = p.CachedText.Insert(at, s);
    }

    private void RemovePage(int i)
    {
        var b = pages[i];
        if (active == b) active = null;
        pages.RemoveAt(i);
        Controls.Remove(b);
        b.Dispose();
    }

    // ───────── 쪽 배치 · 스크롤 ─────────

    /// <summary>종이(쪽) 크기와 위 · 아래 여백, 책상 · 종이 가장자리 색을 정한다. 값은 모두 배율 100% 기준의 px(화면 배율은 ZoomFactor로 따로 준다).</summary>
    public void SetPaper(int pw, int ph, int top, int bottom, Color deskColor, Color edgeColor)
    {
        pageW100 = Math.Max(50, pw); pageH100 = Math.Max(50, ph); padTop100 = Math.Max(0, top); padBottom100 = Math.Max(0, bottom);
        desk = deskColor; edge = edgeColor;
        ForLive(p => { p.TopInset = padTop; p.BottomInset = padBottom; });
        SyncRef();
        LayoutAll();
    }


    public Rectangle ViewportClient => new(0, 0, ViewW, ViewH);

    private int cols = 1;
    /// <summary>쪽을 가로로 나란히 놓는 수(1~4).</summary>
    public int Columns { get => cols; set { value = Math.Clamp(value, 1, 4); if (cols == value) return; cols = value; LayoutAll(); } }
    private int ColGap => S(14);
    /// <summary>나란히 볼 때(2열 이상)는 이름 · 상세 정보 쪽이 격자의 첫 칸이 된다. 1열이면 본문 쪽들 맨 위에 따로 놓는다. 어느 쪽이든 머리 쪽은 따로 한 쪽이다.</summary>
    private bool HeaderInGrid => cols > 1;
    private int HeadCells => HeaderInGrid ? 1 : 0;
    private int Rows => (pages.Count + HeadCells + cols - 1) / cols;

    // 머리 쪽(이름 · 상세 정보)은 본문 쪽과 같은 크기의 따로 한 쪽이다(편집 용지를 따라간다).
    private int HeadW100 => pageW100;
    private int HeadH100 => pageH100;
    private int HeadW => Zm(HeadW100);
    /// <summary>머리 쪽의 높이: 본문 쪽 높이, 상세 정보를 펼쳐 더 길어지면 그만큼.</summary>
    private int HeadSheetH => Math.Max(Zm(HeadH100), header?.Height ?? 0);
    /// <summary>격자 한 칸의 폭(머리 쪽과 본문 쪽은 같은 크기).</summary>
    private int CellW => Math.Max(pageW, HeadW);
    /// <summary>배율 100% 기준 한 칸의 폭(배율을 정할 때 쓴다).</summary>
    public int CellWidth100 => Math.Max(pageW100, HeadW100);
    private int Row0H => HeaderInGrid ? Math.Max(HeadSheetH, pages.Count > 0 ? pageH : 0) : HeadSheetH;
    /// <summary>쪽을 나란히 놓은 격자 전체의 폭.</summary>
    public int GridWidth => cols * CellW + (cols - 1) * ColGap;
    private int TotalHeight() => HeaderInGrid
        ? GapTop + Row0H + Math.Max(0, Rows - 1) * (PageGap + pageH) + GapBottom
        : GapTop + HeadSheetH + GapMid + Rows * pageH + Math.Max(0, Rows - 1) * PageGap + GapBottom;

    private void LayoutAll()
    {
        if (header == null || Width <= 0 || Height <= 0) return;
        int total = TotalHeight(), grid = GridWidth;
        // 세로 · 가로 스크롤바가 서로의 자리를 줄이니, 안정될 때까지 몇 번 맞춰 본다
        bool needV = vbar.Visible, needH = hbar.Visible;
        for (int pass = 0; pass < 3; pass++)
        {
            int vw = Width - (needV ? vbar.Width : 0), vh = Height - (needH ? hbar.Height : 0);
            bool nh = grid > vw, nv = total > vh;
            if (nh == needH && nv == needV) break;
            needH = nh; needV = nv;
        }
        if (vbar.Visible != needV) vbar.Visible = needV;
        if (hbar.Visible != needH) hbar.Visible = needH;
        int viewW = Math.Max(10, Width - (needV ? vbar.Width : 0)), viewH = Math.Max(10, Height - (needH ? hbar.Height : 0));
        vbar.SetBounds(Width - vbar.Width, 0, vbar.Width, viewH);
        hbar.SetBounds(0, Height - hbar.Height, viewW, hbar.Height);
        int hw = HeadW;
        if (header.Width != hw) header.Width = hw;
        if (needV)
        {
            vbar.Minimum = 0;
            vbar.LargeChange = Math.Max(1, viewH);
            vbar.SmallChange = Math.Max(1, S(60));
            vbar.Maximum = Math.Max(vbar.LargeChange, total - 1);
            pos = Math.Clamp(pos, 0, Math.Max(0, vbar.Maximum - vbar.LargeChange + 1));
            vbar.Value = pos;
        }
        else pos = 0;
        if (needH)
        {
            // 쪽이 창보다 넓으면 가로로 민다(양쪽에 약간의 바깥 여백)
            int content = grid + S(24) * 2;
            hbar.Minimum = 0;
            hbar.LargeChange = Math.Max(1, viewW);
            hbar.SmallChange = Math.Max(1, S(60));
            hbar.Maximum = Math.Max(hbar.LargeChange, content - 1);
            hpos = Math.Clamp(hpos, 0, Math.Max(0, hbar.Maximum - hbar.LargeChange + 1));
            hbar.Value = hpos;
            sheetX = S(24) - hpos;
        }
        else { hpos = 0; sheetX = Math.Max(0, (viewW - grid) / 2); }
        PlaceAll();
    }

    private void PlaceAll()
    {
        if (header == null) return;
        int y0 = GapTop - pos;
        if (hbar.Visible) sheetX = S(24) - hpos; // 가로로 밀면 쪽들의 자리도 같이 움직인다(LayoutAll에서만 정하면 스크롤해도 화면이 안 움직인다)
        int CellX(int col) => sheetX + col * (CellW + ColGap);
        header.Location = new Point(CellX(0) + (CellW - HeadW) / 2, y0);
        int px = (CellW - pageW) / 2;
        if (HeaderInGrid)
        {
            // 머리 쪽이 첫 칸. 첫 줄 높이는 머리 쪽과 본문 쪽 중 큰 쪽, 그 아래 줄들은 본문 쪽 높이.
            for (int i = 0; i < pages.Count; i++)
            {
                int cell = i + 1, row = cell / cols, col = cell % cols;
                int top = row == 0 ? y0 : y0 + Row0H + PageGap + (row - 1) * (pageH + PageGap);
                pages[i].SetBounds(CellX(col) + px, top, pageW, pageH);
            }
        }
        else
        {
            int y = y0 + HeadSheetH + GapMid;
            for (int i = 0; i < pages.Count; i++)
            {
                int row = i / cols, col = i % cols;
                pages[i].SetBounds(CellX(col) + px, y + row * (pageH + PageGap), pageW, pageH);
            }
        }
        UpdateLive();
        Invalidate();
    }

    private void ScrollTo(int value)
    {
        if (!vbar.Visible) return;
        int max = Math.Max(0, vbar.Maximum - vbar.LargeChange + 1);
        pos = vbar.Value = Math.Clamp(value, 0, max);
        PlaceAll();
    }

    private void ScrollH(int value)
    {
        if (!hbar.Visible) return;
        int max = Math.Max(0, hbar.Maximum - hbar.LargeChange + 1);
        hpos = hbar.Value = Math.Clamp(value, 0, max);
        PlaceAll();
    }

    public void WheelScroll(int delta)
    {
        int step = (int)((font?.Height ?? 20) * zoom) * 3;
        if ((ModifierKeys & Keys.Shift) != 0) ScrollH(hpos - delta / 120 * step); // Shift+휠: 가로로
        else ScrollTo(pos - delta / 120 * step);
    }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); WheelScroll(e.Delta); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutAll(); }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LayoutAll();
        if (pendingFull) { pendingFull = false; BeginInvoke(() => LoadPaginated(Text)); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(desk);
        using var pen = new Pen(edge);
        if (header != null)
        {
            // 머리 쪽: 본문 쪽과 같은 크기의 종이 한 장(이름 · 상세 정보는 맨 위에, 나머지는 빈 종이)
            var sheet = new Rectangle(header.Left, header.Top, HeadW, HeadSheetH);
            using (var b = new SolidBrush(pageBack)) g.FillRectangle(b, sheet);
            g.DrawRectangle(pen, sheet.X - 1, sheet.Y - 1, sheet.Width + 1, sheet.Height + 1);
        }
        using var paper = new SolidBrush(pageBack);
        foreach (var p in pages)
        {
            if (p.Bottom < 0 || p.Top > Height) continue; // 화면 밖은 그리지 않는다
            if (!p.Visible) g.FillRectangle(paper, p.Bounds); // 아직 창이 없는 쪽은 빈 종이로
            g.DrawRectangle(pen, p.Left - 1, p.Top - 1, p.Width + 1, p.Height + 1);
        }
    }

    /// <summary>쪽 나눔에 영향을 주는 값(쪽 크기 · 여백 · 글꼴 · 문단 서식)이 바뀌었을 때: 글 전체를 처음 열 때처럼 한 번에 다시 나눈다.
    /// (쪽마다 첫 줄을 하나씩 당겨 오는 방식은 쪽이 많으면 몇 초씩 걸린다.) 나눔이 그대로면 아무것도 바꾸지 않는다.</summary>
    private void Repaginate()
    {
        if (reflowing || !IsHandleCreated || refBox == null || pages.Count == 0) return;
        if (pages.Any(p => p.IsComposing)) { retry.Stop(); retry.Start(); return; }
        int caret = GlobalCaret(), caretLen = SelectionLengthInActive();
        bool hadFocus = pages.Any(p => p.ContainsFocus); 
        string t = Text;
        var chunks = Paginate(t);
        bool same = chunks.Count == pages.Count;
        for (int i = 0; same && i < chunks.Count; i++) if (!string.Equals(chunks[i], pages[i].CachedText)) same = false;
        if (same) return;
        string? rtfAll = AnyFormat ? AssembleRtf() : null; // 서식이 있으면 합쳐 두었다가 다시 나눈 쪽에 입힌다
        bool keep = !string.IsNullOrEmpty(rtfAll);
        reflowing = true; batch = true;
        try
        {
            while (pages.Count > chunks.Count) RemovePage(pages.Count - 1);
            while (pages.Count < chunks.Count) AddPage();
            for (int i = 0; i < chunks.Count; i++)
            {
                if (keep || !string.Equals(pages[i].CachedText, chunks[i])) { pages[i].Text = chunks[i]; if (pages[i].IsHandleCreated) pages[i].ClearUndo(); } // 서식을 다시 입힐 때는 낡은 서식을 먼저 지운다
                pages[i].FitLen = chunks[i].Length;
                pages[i].HasFormat = false; pages[i].FormatRtf = null; // 새로 넣은 글에는 서식이 없다(서식 파일은 LoadFormatSidecar가 입힌다)
            }
        }
        finally { batch = false; reflowing = false; }
        LayoutAll();
        if (keep) ApplyGlobalRtf(rtfAll!);
        ApplyParaToLive();
        SetGlobalCaret(caret, caretLen, hadFocus); 
        EnsureCaretVisible(typewriter);
    }

    /// <summary>글자판이 바뀌었을 때(화면 배율 · 용지 · 글꼴): 배치를 다시 하고 처음부터 쪽을 다시 나눈다.</summary>
    public void Relayout(bool typing = false)
    {
        LayoutAll();
        if (!typing && refDirty) { refDirty = false; zoomDirty = false; zoomTimer.Stop(); Repaginate(); }
        else if (!typing && zoomDirty) { zoomTimer.Stop(); zoomTimer.Start(); } // 배율이 바뀌면 화면과 같은 조건으로 쪽을 다시 나눈다(배율을 조절하는 중에는 멈춘 뒤 한 번)
        if (pendingFontRtf is { } fr) { pendingFontRtf = null; ApplyGlobalRtf(fr); ApplyParaToLive(); } // 글꼴을 바꾸며 잠시 지워진 글자 서식을 새 글꼴로 다시 입힌다
    }

    public void EnsureCaretVisible(bool recenter = true)
    {
        var p = active;
        if (p == null || !p.IsHandleCreated || (!vbar.Visible && !hbar.Visible)) return;
        Point pt;
        try { pt = p.GetPositionFromCharIndex(p.SelectionStart); } catch { return; }
        int lh = (int)Math.Ceiling(p.Font.Height * p.ZoomFactor);
        int y = p.Top + pt.Y, x = p.Left + pt.X, vh = ViewH, vw = ViewW;
        if (typewriter && recenter && vbar.Visible) { ScrollTo(pos + y + lh / 2 - vh / 2); y = p.Top + pt.Y; }
        if (vbar.Visible)
        {
            if (y < S(40)) ScrollTo(pos + y - S(80));
            else if (y + lh > vh - S(40)) ScrollTo(pos + (y + lh - vh) + S(100));
        }
        if (hbar.Visible)
        {
            if (x < S(40)) ScrollH(hpos + x - S(80));
            else if (x > vw - S(40)) ScrollH(hpos + (x - vw) + S(80));
        }
    }

    // ───────── 쪽 넘침 · 당김 (Reflow) ─────────

    private static void Normalize(PageLockTextBox p)
    {
        // 상자가 스스로 스크롤해 버렸으면(줄이 넘칠 때) 맨 위로 돌려 놓는다: 아래 계산은 모두 맨 위가 기준이다
        if (!p.IsHandleCreated) return;
        int first = (int)SendMessage(p.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
        if (first != 0) SendMessage(p.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-first));
    }

    private static bool EndsWithNewline(PageLockTextBox p) { var t = p.CachedText; return t.Length > 0 && t[^1] == '\n'; }
    private static int LineCount(PageLockTextBox p) => p.GetLineFromCharIndex(p.TextLength) + 1;
    private static int LineTop(PageLockTextBox p, int k) => p.GetPositionFromCharIndex(Math.Max(0, p.GetFirstCharIndexFromLine(k))).Y;
    private static int LineH(PageLockTextBox p, int k, int count) => k + 1 < count ? LineTop(p, k + 1) - LineTop(p, k) : k > 0 ? LineTop(p, k) - LineTop(p, k - 1) : Math.Max(1, (int)Math.Ceiling(p.Font.Height * p.ZoomFactor));
    private static int LineBottom(PageLockTextBox p, int k, int count) => LineTop(p, k) + LineH(p, k, count);
    private static int Limit(PageLockTextBox p) => p.ClientSize.Height - p.BottomInset; // 글이 닿을 수 있는 맨 아래

    // ───────── 100% 기준으로 쪽 나누기 ─────────
    // 글 상자의 화면 배율(ZoomFactor)은 선형이 아니다(줄 높이 · 글자 폭이 배율마다 다르게 반올림된다). 그래서 쪽에 몇 줄이 들어가는지를 화면 배율로 재면
    // 배율을 바꿀 때마다 쪽이 다르게 끊긴다. 쪽 나눔은 늘 배율 100%인 숨은 글 상자(refBox)에서 재서, 배율과 상관없이 한 쪽에 같은 글이 들어가게 한다.

    private PageLockTextBox? refBox;
    private string lastRefSig = "";
    private bool refDirty = true; // 쪽 나눔에 영향을 주는 값(쪽 크기 · 여백 · 글꼴 · 문단 서식)이 바뀌었다

    private const int EM_SETUNDOLIMIT = 0x0452;
    private bool refTuned;

    private PageLockTextBox Ref()
    {
        if (!refBox!.IsHandleCreated) _ = refBox.Handle;
        if (!refTuned)
        {
            // 숨은 기준 상자는 글을 재기만 한다: 되돌리기 기록을 끄고(글을 바꿀 때마다 기록을 쌓지 않게) 그리기도 끈다(화면 밖이라 그릴 필요가 없다)
            refTuned = true;
            SendMessage(refBox.Handle, EM_SETUNDOLIMIT, IntPtr.Zero, IntPtr.Zero);
            SendMessage(refBox.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        }
        return refBox;
    }

    private const int RefSlack = 0; // 기준 상자가 화면과 같은 배율 · 크기라서 여유를 둘 필요가 없다
    private int lineTwips;           // 쪽 글 상자의 줄 높이(twip). 100% 기준 상자에서 잰 한 줄 높이를 그대로 "정확히"로 건다
    private string lastLineSig = "";

    /// <summary>숨은 기준 글 상자를 화면의 쪽 글 상자와 같은 배율 · 쪽 크기 · 여백 · 글꼴 · 문단 서식에 맞춘다. 줄 높이가 바뀌었으면 true(쪽 글 상자에도 다시 걸어야 한다).</summary>
    private bool SyncRef()
    {
        if (refBox == null) return false;
        if (font != null && !ReferenceEquals(refBox.Font, font)) refBox.Font = font;
        // 기준 상자는 화면의 쪽 글 상자와 똑같은 크기 · 배율 · 여백으로 둔다. 화면 배율에서는 글자 폭 · 줄 위치가 반올림돼 100%에서 잰 것과 한 줄씩 어긋나므로
        // (쪽 끝 줄이 ㄱ자 아래로 걸쳤다), 쪽 나눔을 화면과 같은 조건에서 재서 "ㄱ자 안에 들어가는 만큼"만 한 쪽에 담는다.
        refBox.Width = Math.Max(20, pageW); refBox.Height = Math.Max(20, pageH);
        string paraSig = para == null ? "" : $"{para.Align}{para.Left}{para.Right}{para.FirstMode}{para.FirstPt}{para.LineMode}{para.LinePercent}{para.LinePt}{para.Before}{para.After}{para.UseGrid}{para.KoUnit}{para.EnUnit}{para.MinSpace}";
        bool lineChanged = false;
        if (para != null)
        {
            // 줄 높이: 글자 높이의 n배("160%")는 화면 배율에서 글꼴 높이가 배율마다 다르게 반올림돼 줄 높이가 배율에 비례하지 않는다.
            // 100%에서 한 줄 높이를 한 번 재서 그 값을 정확한 높이로 고정하면 어느 배율에서도 정확히 비례한다.
            string lineSig = $"{font?.Name}{font?.SizeInPoints}|{paraSig}";
            if (lineSig != lastLineSig)
            {
                lastLineSig = lineSig;
                try { refBox.ZoomFactor = 1f; } catch { }
                refBox.SetSideMargins(sideL100, sideR100);
                refBox.TopInset = padTop100; refBox.BottomInset = padBottom100;
                refBox.ExactLineTwips = 0;
                refBox.ApplyParaFormat(para, force: true);
                int t = MeasureLineTwips(refBox);
                if (t != lineTwips) { lineTwips = t; lineChanged = true; }
            }
        }
        try { refBox.ZoomFactor = Math.Clamp(zoom, 0.2f, 5f); } catch { }
        refBox.SetSideMargins(sideL, sideR);
        refBox.TopInset = padTop; refBox.BottomInset = padBottom + RefSlack;
        if (para != null) { refBox.ExactLineTwips = lineTwips; refBox.ApplyParaFormat(para, force: true); }
        string sig = $"{pageW100}x{pageH100}|{sideL100}|{sideR100}|{padTop100}|{padBottom100}|{font?.Name}{font?.SizeInPoints}|{paraSig}"; // 배율에 상관없는 값
        string zsig = zoom.ToString("0.####");
        if (sig != lastRefSig) { lastRefSig = sig; lastZoomSig = zsig; refDirty = true; }
        else if (zsig != lastZoomSig) { lastZoomSig = zsig; zoomDirty = true; } // 배율만 바뀐 때: 배율을 조절하는 동안은 기다렸다가 한 번만 다시 나눈다
        return lineChanged;
    }

    private string lastZoomSig = "";
    private bool zoomDirty;
    private readonly System.Windows.Forms.Timer zoomTimer = new() { Interval = 250 };


    /// <summary>글자 400개짜리 한 문단이 여러 줄로 나뉜 것의 첫 두 줄 사이 거리 = 한 줄 높이(twip). 못 쟀으면 0(고정하지 않는다).</summary>
    private static int MeasureLineTwips(PageLockTextBox r)
    {
        if (!r.IsHandleCreated) _ = r.Handle;
        r.Text = new string('가', 400);
        Normalize(r);
        if (LineCount(r) < 2) return 0;
        int px = LineTop(r, 1) - LineTop(r, 0);
        return px > 0 ? (int)Math.Round(px * 1440.0 / r.DeviceDpi) : 0;
    }

    /// <summary>보이는 쪽 글 상자에 문단 서식(줄 높이 포함)을 다시 건다.</summary>
    private void ApplyParaToLive()
    {
        if (para == null) return;
        ForLive(b => { b.ExactLineTwips = lineTwips; b.ApplyParaFormat(para, force: true); });
    }

    /// <summary>text(offset부터)를 한 쪽에 넣었을 때 쪽 아래로 넘치는 첫 글자의 번호(offset 기준, 없으면 −1). 글이 길면 앞부분만 재서(첫 줄들이 같다) 빠르게 한다.</summary>
    private int OverflowOfText(string text, int offset = 0, int firstLen = 3000)
    {
        int n = text.Length - offset;
        if (n <= 0) return -1;
        var r = Ref();
        int len = Math.Min(n, Math.Max(200, firstLen));
        while (true)
        {
            SetRefText(r, len < n || offset > 0 ? text.Substring(offset, len) : text);
            int k = OverflowStart(r); 
            if (k >= 0 || len >= n) return k;
            len = Math.Min(n, len * 2);
        }
    }

    /// <summary>기준 상자에 글을 넣고 문단 서식(들여쓰기 · 문단 간격)을 모든 문단에 다시 건다. 글을 통째로 바꾸면 첫 문단 밖의 문단은 서식을 잃어, 실제 쪽보다 많은 줄이 들어가는 것으로 재게 된다.</summary>
    private int refSets;
    private void SetRefText(PageLockTextBox r, string text)
    {
        if (para != null && r.IsHandleCreated)
        {
            // 문단 서식은 숨은 상자의 첫 문단에 이미 걸려 있다(SyncRef). 글을 통째로 새로 넣지 않고 선택 영역 바꾸기로 넣으면 새 문단이 그 서식을 이어받아서 문단마다 다시 걸지 않아도 된다
            r.Select(0, r.TextLength);
            r.SelectedText = text;
            if ((++refSets & 63) == 0) r.ClearUndo(); // 되돌리기 기록이 쌓이지 않게
            return;
        }
        r.Text = text;
        if (para != null && text.Length > 0) r.ApplyParaFormat(para, force: true);
    }

    private bool TrailingUnfit(PageLockTextBox p) => TrailingUnfitOfText(p.CachedText) || TrailingUnfitDisplay(p);

    /// <summary>실제 그려진 쪽에서 끝의 빈 줄이 본문 경계(ㄱ자) 아래로 걸치는가. 기준(100%)으로는 들어가도 배율 반올림 때문에 조금 넘칠 수 있다.</summary>
    private bool TrailingUnfitDisplay(PageLockTextBox p)
    {
        if (!p.IsHandleCreated || !p.Visible || !EndsWithNewline(p)) return false;
        Normalize(p);
        int count = LineCount(p);
        return LineBottom(p, count - 1, count) > Limit(p);
    }

    /// <summary>커서가 쪽 맨 아래 빈 줄(줄바꿈 뒤)에 섰는데 그 줄이 본문 경계 밖에 걸치면, 다음 쪽 맨 위로 옮긴다(경계 밖에 커서가 서지 않게).</summary>
    private void FixTrailingCaret(PageLockTextBox b)
    {
        if (b.SelectionLength != 0 || b.SelectionStart != b.TextLength || !EndsWithNewline(b) || !TrailingUnfit(b)) return;
        int i = pages.IndexOf(b);
        if (i < 0) return;
        if (i + 1 == pages.Count) AddPage();
        BeginInvoke(() => { if (i + 1 < pages.Count) GoTo(i + 1, 0); });
    }

    /// <summary>끝의 빈 줄(글이 줄바꿈으로 끝날 때 커서가 서는 줄)이 쪽 안에 안 들어가는가.</summary>
    private bool TrailingUnfitOfText(string text)
    {
        if (text.Length == 0 || text[^1] != '\n') return false;
        var r = Ref();
        SetRefText(r, text);
        Normalize(r);
        int count = LineCount(r);
        return LineBottom(r, count - 1, count) > Limit(r);
    }

    /// <summary>쪽 아래로 넘친 첫 글자의 번호(없으면 −1). 끝의 빈 줄은 넘침으로 치지 않는다(다음 쪽에 커서 자리만 만든다).</summary>
    private static int OverflowStart(PageLockTextBox p)
    {
        int n = p.TextLength;
        if (n == 0) return -1;
        Normalize(p); 
        int count = LineCount(p); 
        int eff = EndsWithNewline(p) ? count - 1 : count;
        if (eff < 1) return -1;
        int limit = Limit(p);
        bool fits = LineBottom(p, eff - 1, count) <= limit; if (fits) return -1;
        int lo = 0, hi = eff - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (LineBottom(p, mid, count) > limit) hi = mid; else lo = mid + 1;
        }
        int k = lo;
        if (k == 0) { if (eff == 1) return -1; k = 1; } // 한 줄도 안 들어가는 좁은 쪽이라도 한 줄은 남긴다
        int start = p.GetFirstCharIndexFromLine(k);
        return start > 0 && start < n ? start : -1;
    }

    private List<string> Snapshot() => pages.Select(p => p.CachedText).ToList();

    private void Restore(List<string> snap)
    {
        reflowing = true;
        try
        {
            while (pages.Count > snap.Count) RemovePage(pages.Count - 1);
            while (pages.Count < snap.Count) AddPage();
            for (int i = 0; i < snap.Count; i++) pages[i].Text = snap[i];
        }
        finally { reflowing = false; }
        ApplyParaToLive();
    }

    private void OnPageTextChanged(PageLockTextBox b)
    {
        BumpFmt(); // 글이 바뀌었으니 합쳐 둔 서식 RTF는 낡았다
        if (reflowing) return;
        int i = pages.IndexOf(b);
        if (i >= 0) Reflow(i); 
        if (!restoring) RecordEdit(); 
        TextChanged?.Invoke(this, EventArgs.Empty);
    }
    /// <summary>from쪽부터 넘침 · 당김을 맞춘다. 한글을 조합하는 중이면 끝난 뒤로 미룬다.
    /// 당김은 그 쪽의 글이 줄었을 때(또는 pullAll)만 시험한다 — 글자를 칠 때마다 다음 쪽 첫 줄이 들어가는지 재 보면 느리다.</summary>
    private int reflowDepth; // Reflow 안(뒷정리 포함)에서는 미뤄 둔 연쇄를 다시 끌어오지 않는다
    private void Reflow(int from, bool pullAll = false, int through = -1)
    {
        reflowDepth++;
        try { ReflowCore(from, pullAll, through); }
        finally { reflowDepth--; }
    }

    private void ReflowCore(int from, bool pullAll, int through)
    {
        if (reflowing || pages.Count == 0) return;
        if (!IsHandleCreated) { pendingFull = true; return; }
        var composing = pages.FirstOrDefault(p => p.IsComposing);
        if (composing != null)
        {
            // 조합이 남은 채 한참 입력이 없으면(쪽 끝에서 멈춤) 조합 중인 글자를 확정해 쪽 나눔이 영영 미뤄지지 않게 한다
            if (composing.ImeMsgComposing && composing.ImeIdleMs > 1200) composing.CommitComposition();
            retryFrom = Math.Min(retry.Enabled ? retryFrom : from, from); retry.Stop(); retry.Start(); return;
        }
        reflowing = true;
        int countBefore = pages.Count;
        var before = Snapshot();
        string beforeText = string.Concat(before);
        int caret = GlobalCaret();
        int caretLen = SelectionLengthInActive();
        bool hadFocus = pages.Any(p => p.ContainsFocus);
        bool pull = pullAll || (from >= 0 && from < pages.Count && pages[from].CachedLength < pages[from].FitLen);
        bool ok = true, liveTouched = false;
        int deferFrom = -1;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            for (int i = Math.Clamp(from, 0, pages.Count - 1); i < pages.Count; i++)
            {
                bool touchedNext = false;
                int k = OverflowOfText(pages[i].CachedText); // 넘친 첫 글자(없으면 −1). 그 앞까지는 들어가니 한 번 옮기면 끝이다
                if (k >= 0)
                {
                    // 넘친 꼬리가 여러 쪽 분량이면(큰 붙여넣기) 쪽마다 한 쪽씩 떠넘기지 않고 한 번에 나눠 새 쪽으로 끼워 넣는다
                    if (pages[i].CachedLength - k > BulkTail && !pages[i].HasFormat) i += BulkSplit(i, k);
                    else MoveTail(i, k);
                    touchedNext = true;
                }
                if (EndsWithNewline(pages[i]) && i + 1 == pages.Count && TrailingUnfit(pages[i])) { AddPage(); touchedNext = true; }
                if (pull)
                {
                    if (PullUp(i)) touchedNext = true;
                    else if (!pullAll) pull = false; // 더 당길 게 없으면 뒤 쪽은 시험하지 않는다
                }
                if (!pullAll && !touchedNext && i > from) break;
                // 줄이 하나 늘어 뒤 쪽까지 밀려 내려가는 연쇄: 시간이 걸렸고 글이 넘친 다음 쪽이 화면 밖이면 나머지는 틈틈이 이어서 한다(키 입력이 막히지 않게). 그 뒤 쪽들은 아직 안 건드린 멀쩡한 쪽이라 화면에 보여도 된다
                if (!pullAll && touchedNext && through >= 0 && i >= through && i + 1 < pages.Count) { deferFrom = i + 1; break; }
                if (!pullAll && touchedNext && through < 0 && (sw.ElapsedMilliseconds > sliceBudgetMs || (sliceBudgetMs > 10 && InputPending())) && i + 1 < pages.Count && !pages[i + 1].Visible) { deferFrom = i + 1; break; }
            }
            // 끝의 빈 쪽 정리(커서 자리로 필요한 빈 쪽은 남긴다)
            if (deferFrom < 0)
                while (pages.Count > 1 && pages[^1].CachedLength == 0 && !(EndsWithNewline(pages[^2]) && TrailingUnfit(pages[^2]))) RemovePage(pages.Count - 1);
            ok = string.Concat(pages.Select(p => p.CachedText)) == beforeText;
        }
        catch (Exception ex)
        {
            AppLog.Write("쪽 나눔 중 오류", ex);
            ok = false;
        }
        finally { reflowing = false; liveTouched = frozen.Count > 0; ThawAll(); }
        if (!ok)
        {
            AppLog.Write("쪽 나눔 뒤 글이 달라져 이전 상태로 되돌렸어요.");
            Restore(before);
            deferFrom = -1;
        }
        foreach (var p in pages) p.FitLen = p.CachedLength;
        if (fmtDirtyPara) { fmtDirtyPara = false; ApplyParaToLive(); } // 서식을 입힌 쪽은 문단 서식(줄 높이)이 풀리니 다시 건다
        if (pages.Count != countBefore) LayoutAll(); // 쪽이 늘거나 줄었을 때만 자리를 다시 잡는다
        // 화면에 보이는 쪽을 하나도 안 건드린 조각(안 보이는 쪽끼리만 글이 오간 뒤에서 이어 한 연쇄)은 커서 · 스크롤을 다시 맞출 일이 없다
        bool quiet = ok && !liveTouched && pages.Count == countBefore;
        if (!quiet) SetGlobalCaret(caret, caretLen, hadFocus);
        foreach (var p in moved) if (!p.IsDisposed) p.Invalidate();
        moved.Clear();
        if (!quiet) EnsureCaretVisible(typewriter); // 타입라이터면 쪽이 밀린 뒤에도 커서 줄을 가운데에
        if (deferFrom >= 0)
        {
            contFrom = contFrom < 0 ? deferFrom : Math.Min(contFrom, deferFrom);
            contTimer.Stop(); contTimer.Start();
        }
    }

    private readonly System.Windows.Forms.Timer contTimer = new() { Interval = 1 };
    private int contFrom = -1;
    private bool flushing;
    private int sliceBudgetMs = 10;
    private const int IdleSliceMs = 100; // 쉬는 동안 한 조각이 쓰는 시간(ms)
    [DllImport("user32.dll")] private static extern uint GetQueueStatus(uint flags);
    /// <summary>키보드 · 마우스 입력이 기다리고 있는가(미뤄 둔 쪽 나눔 조각이 입력을 막지 않게).</summary>
    private static bool InputPending() => (GetQueueStatus(0x0407) >> 16) != 0; // QS_INPUT
    private const int TypingIdleMs = 300; // 마지막 글자를 친 뒤 이만큼 쉬어야 미뤄 둔 쪽 나눔을 이어서 한다

    /// <summary>미뤄 둔 쪽 나눔을 지금 이어서 한다. through가 있으면 그 쪽까지만 맞추고 나머지는 다시 미룬다(−1이면 끝까지).</summary>
    private void FlushPending(int through)
    {
        if (flushing) return;
        flushing = true;
        try
        {
            contTimer.Stop();
            int f = contFrom; contFrom = -1;
            if (f >= 0 && pages.Count > 0) Reflow(Math.Min(f, pages.Count - 1), false, through);
        }
        finally { flushing = false; }
    }

    /// <summary>미뤄 둔 연쇄에서 글이 넘쳐 있는 쪽은 맨 앞 한 쪽(contFrom)뿐이고, 그 뒤 쪽들은 아직 안 건드린 멀쩡한 쪽이다.
    /// 그러니 contFrom 쪽이 화면 근처에 왔을 때만 손보면 된다(멀리 떨어진 쪽으로 이동할 때 연쇄를 억지로 돌릴 필요가 없다).
    /// 화면 근처에 걸친 마지막 쪽 번호를 돌려준다(손볼 게 없으면 −1).</summary>
    private int PendingFrontInView(int vh, int ex)
    {
        if (contFrom < 0 || contFrom >= pages.Count) return -1;
        var front = pages[contFrom];
        if (front.Bottom < -ex || front.Top > vh + ex) return -1;
        int last = contFrom;
        while (last + 1 < pages.Count && pages[last + 1].Top <= vh + ex) last++;
        return last;
    }

    private const int BulkTail = 4000; // 이보다 긴 꼬리는 한꺼번에 나눈다(글자 수)

    /// <summary>i쪽의 k번째 글자부터 끝까지(여러 쪽 분량)를 Paginate로 한 번에 나눠, 꽉 찬 쪽은 i쪽 바로 뒤에 새 쪽으로 끼우고 마지막 조각은 원래 다음 쪽 맨 앞에 붙인다.
    /// 쪽마다 한 쪽씩 떠넘기면(MoveTail) 글이 쪽 수만큼 되풀이해서 옮겨져 3만 자 붙여넣기에 40초가 걸렸다. 돌려주는 값은 끼운 새 쪽의 수(호출한 쪽의 번호를 그만큼 건너뛰면 마지막 조각을 받은 쪽이다).</summary>
    private int BulkSplit(int i, int k)
    {
        var src = pages[i];
        Freeze(src);
        string tail = src.CachedText.Substring(k);
        RemoveRange(src, k, tail.Length);
        if (src.IsHandleCreated) src.ClearUndo();
        var chunks = Paginate(tail);
        int full = chunks.Count - 1;
        bool was = batch; batch = true; // 쪽을 끼울 때마다 자리를 다시 잡지 않는다(끝에서 한 번)
        try
        {
            for (int c = 0; c < full; c++)
            {
                var b = AddPage(i + 1 + c);
                b.Text = chunks[c];
                b.FitLen = chunks[c].Length;
                moved.Add(b);
            }
            int at = i + 1 + full;
            if (at == pages.Count) AddPage();
            Freeze(pages[at]);
            PasteAt(pages[at], 0, chunks[^1], null);
            var dst = pages[at];
            if (dst.IsHandleCreated) dst.ClearUndo();
            moved.Add(src); moved.Add(dst);
        }
        finally { batch = was; }
        return full;
    }

    // 쪽 사이로 글을 옮기는 동안은 글이 오가는(그리고 지금 화면에 보이는) 쪽의 그리기를 잠깐 끈다. 옮길 때마다 선택 · 스크롤이 RichEdit를 다시 그리게 해서 엔터 한 번에 100ms 넘게 걸렸다.
    private const int WM_SETREDRAW = 0x000B;
    private readonly HashSet<PageLockTextBox> frozen = new();

    private void Freeze(PageLockTextBox p)
    {
        if (!p.IsHandleCreated || !p.Visible || !frozen.Add(p)) return; // 창이 없는 쪽은 글만 바뀌니 그대로 둔다
        SendMessage(p.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
    }

    private void ThawAll()
    {
        foreach (var p in frozen) if (!p.IsDisposed && p.IsHandleCreated) { SendMessage(p.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero); p.Invalidate(); }
        frozen.Clear();
    }

    /// <summary>i쪽의 k번째 글자부터 끝까지를 i+1쪽 맨 앞으로 옮긴다(없으면 쪽을 만든다).</summary>
    private void MoveTail(int i, int k)
    {
        var src = pages[i];
        if (i + 1 == pages.Count) AddPage();
        var dst = pages[i + 1];
        Freeze(src); Freeze(dst);
        string tail = src.CachedText.Substring(k);
        string? tailRtf = CutRange(src, k, src.CachedLength - k);
        PasteAt(dst, 0, tail, tailRtf);
        moved.Add(src); moved.Add(dst);
        if (src.IsHandleCreated) src.ClearUndo();   // 쪽 사이로 글이 옮겨지면 두 쪽의 되돌리기 기록은 맞지 않는다
        if (dst.IsHandleCreated) dst.ClearUndo();
        Normalize(src); Normalize(dst);
    }

    /// <summary>i쪽에 여유가 있으면 다음 쪽 첫 줄을 당겨 온다(들어가는지는 100% 기준 글 상자에서 시험한다). 다음 쪽이 바뀌었으면 true.</summary>
    private bool PullUp(int i)
    {
        bool touched = false;
        int guard = 0;
        while (i + 1 < pages.Count && guard++ < 5000)
        {
            var p = pages[i];
            var nx = pages[i + 1];
            if (nx.CachedLength == 0)
            {
                if (i + 2 < pages.Count) { RemovePage(i + 1); touched = true; continue; }
                break; // 마지막 빈 쪽은 정리 단계가 정한다
            }
            string nt = nx.CachedText;
            var r = Ref();
            SetRefText(r, nt.Length > 3000 ? nt[..3000] : nt);
            int len = LineCount(r) > 1 ? r.GetFirstCharIndexFromLine(1) : r.TextLength;
            if (len <= 0) break;
            if (OverflowOfText(p.CachedText + nt[..len]) >= 0) break; // 첫 줄을 붙이면 넘친다
            Freeze(p); Freeze(nx);
            string? lineRtf = CutRange(nx, 0, len);
            PasteAt(p, p.CachedLength, nt[..len], lineRtf);
            moved.Add(p); moved.Add(nx);
            if (p.IsHandleCreated) p.ClearUndo();
            if (nx.IsHandleCreated) nx.ClearUndo();
            Normalize(p); Normalize(nx);
            touched = true;
        }
        return touched;
    }

    // ───────── 글 위치 (쪽 글을 이은 글에서의 번호) ─────────

    private int PageStart(int i) { int off = 0; for (int k = 0; k < i; k++) off += pages[k].CachedLength; return off; }

    private (int Page, int Local) Locate(int g)
    {
        int off = 0, last = pages.Count - 1;
        for (int i = 0; i <= last; i++)
        {
            int len = pages[i].CachedLength;
            if (g < off + len) return (i, Math.Max(0, g - off));
            if (g == off + len)
            {
                if (i == last) return (i, len);
                var p = pages[i];
                bool toNext = !EndsWithNewline(p) || TrailingUnfit(p); // 줄 중간에서 갈린 자리는 다음 쪽 맨 앞, 빈 줄이 안 들어가면 다음 쪽
                return toNext ? (i + 1, 0) : (i, len);
            }
            off += len;
        }
        return (last, pages[last].TextLength);
    }

    private int GlobalCaret()
    {
        var p = active ?? pages.FirstOrDefault(x => x.ContainsFocus) ?? pages[0];
        int i = pages.IndexOf(p);
        return PageStart(i) + p.SelectionStart;
    }

    private int SelectionLengthInActive() => (active ?? pages[0]).SelectionLength;

    private void SetGlobalCaret(int g, int len, bool focus)
    {
        var (i, loc) = Locate(Math.Clamp(g, 0, TextLength));
        var p = pages[i];
        int l = Math.Min(len, p.TextLength - loc);
        bool was = reflowing; reflowing = true;
        EnsureLive(p);
        try { p.Select(loc, Math.Max(0, l)); } finally { reflowing = was; }
        active = p;
        if (focus && !p.ContainsFocus) p.Focus();
    }

    // ───────── 키 ─────────

    private void OnPageKeyDown(object? sender, KeyEventArgs e)
    {
        var b = (PageLockTextBox)sender!;
        int i = pages.IndexOf(b);
        if (i < 0) return;
        // 쪽에 걸친 선택에서 한글을 치기 시작하면(조합 중에는 글 상자가 자기 쪽 선택만 지운다) 걸친 선택을 먼저 지워 커서 하나로 만든다
        if (multi && !readOnly && e.KeyCode == Keys.ProcessKey) { DeleteMulti(record: false); return; }
        if (multi && HandleMultiKey(e)) return;
        bool plain = !e.Control && !e.Alt && !e.Shift;
        int ss = b.SelectionStart, sl = b.SelectionLength, n = b.TextLength;
        void Done() { e.Handled = true; e.SuppressKeyPress = true; }
        switch (e.KeyCode)
        {
            case Keys.Back when plain && sl == 0 && ss == 0 && i > 0 && !b.ReadOnly:
                { var pv = pages[i - 1]; if (pv.CachedLength > 0) CutRange(pv, pv.CachedLength - TailCharLen(pv.CachedText), TailCharLen(pv.CachedText)); Done(); return; }
            case Keys.Delete when plain && sl == 0 && ss == n && i < pages.Count - 1 && !b.ReadOnly:
                { var nx = pages[i + 1]; if (nx.CachedLength > 0) CutRange(nx, 0, HeadCharLen(nx.CachedText)); Done(); return; }
            // Ctrl+낱말 이동 · 지우기도 쪽 경계를 넘는다(글 상자는 자기 쪽 안에서만 움직인다)
            case Keys.Back when e.Control && !e.Alt && !e.Shift && sl == 0 && ss == 0 && i > 0 && !b.ReadOnly:
                { var pv = pages[i - 1]; string pt = pv.CachedText; int w = WordLeft(pt, pt.Length); if (pt.Length > w) CutRange(pv, w, pt.Length - w); Done(); return; }
            case Keys.Delete when e.Control && !e.Alt && !e.Shift && sl == 0 && ss == n && i < pages.Count - 1 && !b.ReadOnly:
                { var nx = pages[i + 1]; int w = WordRight(nx.CachedText, 0); if (w > 0) CutRange(nx, 0, w); Done(); return; }
            case Keys.Left when e.Control && !e.Alt && !e.Shift && sl == 0 && ss == 0 && i > 0:
                { string pt = pages[i - 1].CachedText; GoTo(i - 1, WordLeft(pt, pt.Length)); Done(); return; }
            case Keys.Right when e.Control && !e.Alt && !e.Shift && sl == 0 && ss == n && i < pages.Count - 1:
                GoTo(i + 1, WordRight(pages[i + 1].CachedText, 0)); Done(); return;
            case Keys.Left when e.Control && e.Shift && !e.Alt && sl == 0 && ss == 0 && i > 0:
                { string pt = pages[i - 1].CachedText; SetMulti(PageStart(i), PageStart(i - 1) + WordLeft(pt, pt.Length)); Done(); return; }
            case Keys.Right when e.Control && e.Shift && !e.Alt && sl == 0 && ss == n && i < pages.Count - 1:
                { int g = PageStart(i) + n; SetMulti(g, g + WordRight(pages[i + 1].CachedText, 0)); Done(); return; }
            case Keys.A when e.Control && !e.Alt && !e.Shift: SetMulti(0, TextLength); Done(); return;
            case Keys.Z when e.Control && !e.Alt && !e.Shift: Undo(); Done(); return;
            case Keys.Y when e.Control && !e.Alt && !e.Shift: Redo(); Done(); return;
            case Keys.Z when e.Control && !e.Alt && e.Shift: Redo(); Done(); return;
            case Keys.Left when e.Shift && !e.Control && !e.Alt && sl == 0 && ss == 0 && i > 0:
                { int g = PageStart(i); SetMulti(g, g - 1); Done(); return; }
            case Keys.Right when e.Shift && !e.Control && !e.Alt && sl == 0 && ss == n && i < pages.Count - 1:
                { int g = PageStart(i) + n; SetMulti(g, g + 1); Done(); return; }
            case Keys.Up when e.Shift && !e.Control && !e.Alt && sl == 0 && i > 0 && b.GetLineFromCharIndex(ss) == 0:
                { int g = PageStart(i) + ss; SetMulti(g, LineStep(g, -1)); Done(); return; }
            case Keys.Down when e.Shift && !e.Control && !e.Alt && sl == 0 && i < pages.Count - 1 && IsLastVisibleLine(b, b.GetLineFromCharIndex(ss)):
                { int g = PageStart(i) + ss; SetMulti(g, LineStep(g, +1)); Done(); return; }
            case Keys.Left when plain && sl == 0 && ss == 0 && i > 0:
                GoTo(i - 1, Math.Max(0, pages[i - 1].TextLength - TailCharLen(pages[i - 1].CachedText))); Done(); return;
            case Keys.Right when plain && sl == 0 && ss == n && i < pages.Count - 1:
                GoTo(i + 1, Math.Min(HeadCharLen(pages[i + 1].CachedText), pages[i + 1].TextLength)); Done(); return;
            case Keys.Up when plain && i > 0 && b.GetLineFromCharIndex(ss) == 0:
                { int x = b.GetPositionFromCharIndex(ss).X; var pv = pages[i - 1]; EnsureLive(pv); int c = LineCount(pv); int line = Math.Max(0, (EndsWithNewline(pv) && TrailingUnfit(pv) ? c - 2 : c - 1)); GoTo(i - 1, pv.GetCharIndexFromPosition(new Point(x, LineTop(pv, line) + 1))); Done(); return; }
            case Keys.Down when plain && i < pages.Count - 1 && IsLastVisibleLine(b, b.GetLineFromCharIndex(ss)):
                { int x = b.GetPositionFromCharIndex(ss).X; var nx = pages[i + 1]; EnsureLive(nx); GoTo(i + 1, nx.GetCharIndexFromPosition(new Point(x, nx.GetPositionFromCharIndex(0).Y + 1))); Done(); return; }
            case Keys.PageUp when plain && i > 0:
                { var pt = b.GetPositionFromCharIndex(ss); var pv = pages[i - 1]; EnsureLive(pv); GoTo(i - 1, pv.GetCharIndexFromPosition(pt)); Done(); return; }
            case Keys.PageDown when plain && i < pages.Count - 1:
                { var pt = b.GetPositionFromCharIndex(ss); var nx = pages[i + 1]; EnsureLive(nx); GoTo(i + 1, nx.GetCharIndexFromPosition(pt)); Done(); return; }
            case Keys.Home when e.Control && !e.Shift && !e.Alt && i > 0:
                GoTo(0, 0); Done(); return;
            case Keys.End when e.Control && !e.Shift && !e.Alt && i < pages.Count - 1:
                GoTo(pages.Count - 1, pages[^1].TextLength); Done(); return;
        }
    }

    /// <summary>글 끝 · 글 머리의 글자 한 개가 UTF-16으로 몇 칸인가(이모지처럼 두 칸짜리를 반으로 자르지 않게).</summary>
    private static int TailCharLen(string t) => t.Length >= 2 && char.IsLowSurrogate(t[^1]) && char.IsHighSurrogate(t[^2]) ? 2 : 1;
    private static int HeadCharLen(string t) => t.Length >= 2 && char.IsHighSurrogate(t[0]) && char.IsLowSurrogate(t[1]) ? 2 : 1;

    /// <summary>Ctrl+←: pos 앞쪽의 낱말 시작(공백을 건너뛰고, 글자·숫자 덩어리 또는 기호 덩어리 하나).</summary>
    private static int WordLeft(string t, int pos)
    {
        int i = Math.Min(pos, t.Length);
        while (i > 0 && char.IsWhiteSpace(t[i - 1])) i--;
        if (i > 0) { bool w = char.IsLetterOrDigit(t[i - 1]); while (i > 0 && !char.IsWhiteSpace(t[i - 1]) && char.IsLetterOrDigit(t[i - 1]) == w) i--; }
        return i;
    }

    /// <summary>Ctrl+→: pos 뒤쪽의 다음 낱말 시작(지금 덩어리를 건너뛰고 뒤따르는 공백도 건너뛴다).</summary>
    private static int WordRight(string t, int pos)
    {
        int i = Math.Max(0, pos), n = t.Length;
        if (i < n) { bool w = char.IsLetterOrDigit(t[i]); while (i < n && !char.IsWhiteSpace(t[i]) && char.IsLetterOrDigit(t[i]) == w) i++; }
        while (i < n && char.IsWhiteSpace(t[i])) i++;
        return i;
    }

    private bool IsLastVisibleLine(PageLockTextBox p, int line)
    {
        int count = LineCount(p); 
        if (line >= count - 1) return true;
        return line >= count - 2 && EndsWithNewline(p) && TrailingUnfit(p);
    }

    private void GoTo(int page, int local)
    {
        var p = pages[Math.Clamp(page, 0, pages.Count - 1)];
        EnsureLive(p);
        p.Select(Math.Clamp(local, 0, p.TextLength), 0);
        active = p;
        p.Focus();
        EnsureCaretVisible(false);
    }

    // ───────── 글 상자처럼 보이는 겉모습 (IEpisodeBox) ─────────

    private PageLockTextBox Cur { get { var p = active ?? pages[0]; EnsureLive(p); return p; } }


    public override string Text
    {
        get => string.Concat(pages.Select(p => p.CachedText));
        set => SetText(value ?? "");
    }

    private void SetText(string t)
    {
        if (pages.Count == 0) return;
        multi = false; dragging = false;
        if (IsHandleCreated && refBox != null) LoadPaginated(t);
        else
        {
            reflowing = true;
            try
            {
                while (pages.Count > 1) RemovePage(pages.Count - 1);
                pages[0].Text = t;
                pages[0].ClearUndo();
                active = pages[0];
            }
            finally { reflowing = false; }
            pendingFull = true;
        }
        if (!restoring) { undo.Clear(); redo.Clear(); lastEdit = 0; committedText = t; groupBase = t; openEdit = null; committedCaret = 0; committedFmt = null; BumpFmt(); }
    }

    private bool batch; // 쪽을 한꺼번에 만드는 동안은 쪽마다 자리를 다시 잡지 않는다

    /// <summary>글 전체를 쪽으로 나눠 한 번에 넣는다. 큰 글을 첫 쪽에 다 넣고 쪽마다 뒷부분을 떼어 옮기면(글 전체를 쪽 수만큼 다시 배치한다) 오래 걸려서,
    /// 글은 문자열로 둔 채 100% 기준 상자에서 쪽 끝만 재고 쪽마다 필요한 만큼만 넣는다.</summary>
    private void LoadPaginated(string t)
    {
        var chunks = Paginate(t);
        reflowing = true; batch = true;
        try
        {
            while (pages.Count > chunks.Count) RemovePage(pages.Count - 1);
            while (pages.Count < chunks.Count) AddPage();
            for (int i = 0; i < chunks.Count; i++)
            {
                pages[i].Text = chunks[i]; // 창이 없는 쪽은 글만 담는다
                if (pages[i].IsHandleCreated) pages[i].ClearUndo();
                pages[i].FitLen = chunks[i].Length;
                pages[i].HasFormat = false; pages[i].FormatRtf = null; // 새로 넣은 글에는 서식이 없다(서식 파일은 LoadFormatSidecar가 입힌다)
            }
            active = pages[0];
        }
        finally { batch = false; reflowing = false; }
        LayoutAll(); // 화면 근처의 쪽만 보이게 된다
        ApplyParaToLive(); // 글을 새로 넣으면 문단 서식이 풀리니 보이는 쪽에 다시 건다
        bool was = reflowing; reflowing = true;
        try { EnsureLive(pages[0]); pages[0].Select(0, 0); } finally { reflowing = was; }
    }

    private List<string> Paginate(string t)
    {
        var list = new List<string>();
        if (t.Length == 0) { list.Add(""); return list; }
        int off = 0, guess = 2000;
        for (int guard = 0; off < t.Length && guard < 200000; guard++)
        {
            int k = OverflowOfText(t, off, guess);
            if (k <= 0) { list.Add(t.Substring(off)); off = t.Length; break; }
            list.Add(t.Substring(off, k));
            off += k;
            guess = Math.Max(600, k * 5 / 4); // 다음 쪽도 비슷하게 들어간다
        }
        if (TrailingUnfitOfText(list[^1])) list.Add(""); // 끝의 빈 줄이 안 들어가면 커서 자리로 빈 쪽 하나
        return list;
    }

    public int TextLength { get { int n = 0; foreach (var p in pages) n += p.CachedLength; return n; } }

    public new bool Focus() => Cur.Focus();

    public bool ReadOnly { get => readOnly; set { readOnly = value; ForLive(p => p.ReadOnly = value); } }
    public override Color ForeColor { get => pageFore; set { pageFore = value; ForLive(p => p.ForeColor = value); } }
    public override Color BackColor { get => pageBack; set { pageBack = value; ForLive(p => p.BackColor = value); Invalidate(); } }
    public override Font Font
    {
        get => font ?? base.Font;
        set
        {
            // 글 상자의 글꼴을 다시 정하면 글자 서식(굵게 · 기울임 · 색)이 지워진다 → 합쳐 두었다가 새 글꼴로 바꿔 Relayout에서 다시 입힌다
            string? keep = font != null && AnyFormat && !ReferenceEquals(font, value) ? AssembleRtf() : null;
            font = value; ForLive(p => p.Font = value); if (SyncRef()) ApplyParaToLive();
            if (!string.IsNullOrEmpty(keep)) pendingFontRtf = RetargetFont(keep, value);
        }
    }
    public float ZoomFactor { get => zoom; set { zoom = value; ForLive(p => { try { p.ZoomFactor = value; p.SetSideMargins(sideL, sideR); p.TopInset = padTop; p.BottomInset = padBottom; } catch { } }); SyncRef(); LayoutAll(); } }
    /// <summary>모든 쪽의 서식을 합친 RTF(서식이 없으면 "", 합치지 못했으면 null). 설정은 지원하지 않는다(서식 파일은 LoadFormatSidecar로 입힌다).</summary>
    public string? Rtf { get => AssembleRtf(); set { } }


    public Color SelectionColor { get => Cur.SelectionColor; set { MarkFormat(Cur); Cur.SelectionColor = value; } }
    public Font? SelectionFont { get => Cur.SelectionFont; set { MarkFormat(Cur); Cur.SelectionFont = value; } }

    public void Undo()
    {
        if (undo.Count == 0 || readOnly) return;
        var e = undo[^1];
        string cur = Text;
        if (!EditMatches(cur, e.At, e.New)) { undo.Clear(); redo.Clear(); return; } // 기록이 지금 글과 안 맞으면(예상 밖) 되돌리기를 포기한다
        undo.RemoveAt(undo.Count - 1);
        e.FmtAfter = CaptureFmt(); // 되돌리기 전(다시 실행하면 돌아올) 서식
        string t = string.Concat(cur.AsSpan(0, e.At), e.Old, cur.AsSpan(e.At + e.New.Length));
        redo.Add(e);
        RestoreState(t, e.CaretBefore, e.FmtBefore, (e.At, e.New.Length, e.Old));
    }

    public void Redo()
    {
        if (redo.Count == 0 || readOnly) return;
        var e = redo[^1];
        string cur = Text;
        if (!EditMatches(cur, e.At, e.Old)) { undo.Clear(); redo.Clear(); return; }
        redo.RemoveAt(redo.Count - 1);
        e.FmtBefore = CaptureFmt();
        string t = string.Concat(cur.AsSpan(0, e.At), e.New, cur.AsSpan(e.At + e.Old.Length));
        undo.Add(e);
        RestoreState(t, e.CaretAfter, e.FmtAfter, (e.At, e.Old.Length, e.New));
    }

    private static bool EditMatches(string cur, int at, string part) =>
        at >= 0 && at + part.Length <= cur.Length && string.CompareOrdinal(cur, at, part, 0, part.Length) == 0;

    /// <summary>지금 쪽들 중 글 구간 [at, at+len]에 닿는 쪽에 서식이 하나도 없는가.</summary>
    private bool CurrentRegionPlain(int at, int len)
    {
        int off = 0;
        foreach (var p in pages)
        {
            int n = p.CachedLength;
            if (off + n >= at && off <= at + len && p.HasFormat) return false;
            off += n;
        }
        return true;
    }

    /// <summary>되돌려 갈 모습(fmt)에서 글 구간 [at, at+len]에 닿는 쪽에 서식이 하나도 없는가(서식이 없는 모습이면 true).</summary>
    private static bool TargetRegionPlain(FmtState? fmt, int at, int len)
    {
        if (fmt == null) return true;
        int off = 0;
        for (int i = 0; i < fmt.Len.Length; i++)
        {
            if (off + fmt.Len[i] >= at && off <= at + len && fmt.Rtf[i] != null) return false;
            off += fmt.Len[i];
        }
        return true;
    }

    /// <summary>바뀐 자리만 고친다: 글의 [at, at+removeLen)을 지우고 그 자리에 insert를 넣은 뒤 쪽 나눔을 맞춘다. 서식이 없을 때만 쓴다(글 전체를 다시 나눠 넣지 않아 빠르다).
    /// 결과가 expect와 다르면 false(이때는 글 전체를 다시 넣는 길로 간다).</summary>
    private bool TryApplyLocal(string expect, int at, int removeLen, string insert)
    {
        if (!IsHandleCreated || refBox == null || pages.Any(p => p.IsComposing)) return false;
        if (AnyFormat && !CurrentRegionPlain(at, removeLen)) return false; // 서식이 있는 쪽을 건드리면 글 전체를 서식째 다시 넣는다
        if (multi) ClearMulti();
        int first = -1;
        reflowing = true;
        try
        {
            if (removeLen > 0)
            {
                var spans = new List<(int Page, int At, int Len)>();
                int off = 0, lo = at, hi = at + removeLen;
                for (int i = 0; i < pages.Count; i++)
                {
                    int len = pages[i].CachedLength, s = Math.Max(lo, off), e = Math.Min(hi, off + len);
                    if (e > s) spans.Add((i, s - off, e - s));
                    off += len;
                }
                if (spans.Count > 0) first = spans[0].Page;
                for (int k = spans.Count - 1; k >= 0; k--) CutRange(pages[spans[k].Page], spans[k].At, spans[k].Len);
            }
            if (insert.Length > 0)
            {
                var (pi, loc) = Locate(Math.Clamp(at, 0, TextLength));
                PasteAt(pages[pi], loc, insert, null);
                first = first < 0 ? pi : Math.Min(first, pi);
            }
        }
        catch (Exception ex) { AppLog.Write("되돌리기를 그 자리만 고치지 못했어요.", ex); return false; }
        finally { reflowing = false; }
        if (first >= 0) Reflow(first);
        return Text == expect;
    }

    /// <summary>되돌리기 · 다시 실행: 글 전체와 커서, 서식을 그 때의 모습으로 되돌린다.</summary>
    private void RestoreState(string text, int caret, FmtState? fmt, (int At, int RemoveLen, string Insert)? local = null)
    {
        restoring = true;
        try
        {
            // 바뀐 자리의 쪽들에 서식이 없으면 그 자리만 고치고, 아니면(또는 결과가 다르면) 글 전체를 서식째 다시 나눠 넣는다
            bool localDone = local is { } lc && TargetRegionPlain(fmt, lc.At, lc.Insert.Length) && TryApplyLocal(text, lc.At, lc.RemoveLen, lc.Insert);
            if (!localDone) SetText(text);
            SetGlobalCaret(caret, 0, true);
            if (!localDone && fmt != null && AssembleFrom(fmt, text) is { Length: > 0 } rtf) ApplyGlobalRtf(rtf); // 그 때의 서식도 되돌린다
            committedText = text; groupBase = text; committedCaret = caret; committedFmt = fmt; openEdit = null;
            lastEdit = 0; // 되돌린 뒤에 치는 글은 새 단계로
            BumpFmt();
            EnsureCaretVisible(false);
        }
        finally { restoring = false; }
        TextChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>두 글 사이에서 달라진 가운데 부분(앞 · 뒤의 같은 부분은 빼고)을 e에 적는다.</summary>
    private static void Diff(string a, string b, Edit e)
    {
        int p = a.AsSpan().CommonPrefixLength(b.AsSpan());
        int max = Math.Min(a.Length, b.Length) - p, s = 0;
        while (s < max && a[a.Length - 1 - s] == b[b.Length - 1 - s]) s++;
        e.At = p; e.Old = a.Substring(p, a.Length - p - s); e.New = b.Substring(p, b.Length - p - s);
    }

    private void RecordEdit()
    {
        long now = Environment.TickCount64;
        if (openEdit == null || now - lastEdit > UndoGroupMs)
        {
            groupBase = committedText; // 이 글을 치기 직전의 글
            openEdit = new Edit { CaretBefore = committedCaret, FmtBefore = committedFmt };
            undo.Add(openEdit);
            if (undo.Count > 100) undo.RemoveAt(0);
            redo.Clear();
        }
        lastEdit = now;
        string text = Text;
        Diff(groupBase, text, openEdit);
        committedText = text; committedCaret = GlobalCaret(); openEdit.CaretAfter = committedCaret;
        BumpFmt();
        if (AnyFormat) { rtfTimer.Stop(); rtfTimer.Start(); } else committedFmt = null;
    }
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public void ClearUndo() { undo.Clear(); redo.Clear(); lastEdit = 0; committedText = Text; groupBase = committedText; openEdit = null; committedCaret = 0; }

    public void ApplyColor(Color c) { ApplyToSelection(p => p.ApplyColor(c)); FormatChanged(); }
    public void ToggleStyle(FontStyle style)
    {
        if (!multi) { var c = Cur; MarkFormat(c); c.ToggleStyle(style); FormatChanged(); return; }
        bool? on = null; // 걸친 선택: 첫 쪽 몫을 보고 켤지 끌지 정해 모든 쪽에 같게 준다
        ApplyToSelection(p => { var sf = p.SelectionFont; on ??= !(sf != null && (sf.Style & style) == style); p.ApplyStyle(style, on.Value); });
        FormatChanged();
    }
    public bool HasStyle(FontStyle style) => Cur.HasStyle(style);
    public void ApplyParaFormat(ParaFormat p, bool force = false)
    {
        para = p.Clone();
        SyncRef();
        ApplyParaToLive();
    }

    public bool QuickQuotes { get => quick; set { quick = value; ForLive(p => p.QuickQuotes = value); } }
    private bool typewriter;
    /// <summary>타입라이터: 글을 치는(커서가 있는) 줄이 늘 화면 가운데에 오게 글 전체를 민다. 주변 글을 흐리게 하는 효과(TypewriterDim)는 아직 없다.</summary>
    public bool TypewriterMode
    {
        get => typewriter;
        set
        {
            if (typewriter == value) return;
            typewriter = value;
            if (value) { EnsureCaretVisible(true); twTimer ??= MakeTwTimer(); twTimer.Start(); }
            else HideTwBand();
        }
    }
    public bool TypewriterDim { get; set; }

    // ── 타입라이터 줄(커서가 있는 줄의 띠) ──
    // 쪽 글 상자는 자식 창이라 이 컨트롤에 덧칠하면 가려진다. 클릭이 통과되는 반투명 창(TypewriterOverlay)에 따로 그리고 20ms마다 자리를 따라간다.
    private TypewriterOverlay? twOverlay;
    private System.Windows.Forms.Timer? twTimer;
    private (Rectangle Vp, Rectangle Band, Color Fore)? twLast;

    private System.Windows.Forms.Timer MakeTwTimer()
    {
        var t = new System.Windows.Forms.Timer { Interval = 20 };
        t.Tick += (_, _) => TwTick();
        return t;
    }

    private void HideTwBand()
    {
        twTimer?.Stop();
        twLast = null;
        if (twOverlay is { IsDisposed: false, Visible: true }) twOverlay.Hide();
    }

    private void TwTick()
    {
        var top = TopLevelControl as Form;
        var p = active;
        bool ok = typewriter && top != null && IsHandleCreated && Visible && top.Visible && top.WindowState != FormWindowState.Minimized
            && p != null && p.IsHandleCreated && p.Visible && !multi;
        Rectangle vp = Rectangle.Empty, band = Rectangle.Empty;
        if (ok)
        {
            vp = RectangleToScreen(ViewportClient);
            try
            {
                int sel = Math.Min(p!.SelectionStart, p.TextLength);
                var pt = p.GetPositionFromCharIndex(sel);
                var origin = p.PointToScreen(Point.Empty);
                band = new Rectangle(origin.X - vp.X, origin.Y + pt.Y - vp.Y, p.Width, p.LinePitch(sel, pt));
            }
            catch { ok = false; }
            ok = ok && vp.Width >= 10 && vp.Height >= 10;
        }
        if (!ok)
        {
            if (twOverlay is { IsDisposed: false, Visible: true }) twOverlay.Hide();
            twLast = null;
            return;
        }
        var cur = (vp, band, pageFore);
        if (twLast is { } last && last.Equals(cur) && twOverlay is { IsDisposed: false, Visible: true }) return;
        twLast = cur;
        if (twOverlay == null || twOverlay.IsDisposed) twOverlay = new TypewriterOverlay();
        twOverlay.Dim = false; // 쓰는 문단 밖 흐리게는 아직 없다
        twOverlay.BandAlpha = 46;
        twOverlay.Render(top!, vp, band, band, pageBack, pageFore);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) { if (twOverlay is { IsDisposed: false, Visible: true }) twOverlay.Hide(); twLast = null; }
        else if (typewriter) twTimer?.Start();
    }

    public string? Placeholder { get => placeholder; set { placeholder = value; if (pages.Count > 0) pages[0].Placeholder = value; } }
    public Color PlaceholderColor { get => phColor; set { phColor = value; if (pages.Count > 0) pages[0].PlaceholderColor = value; } }
    public Point PlaceholderAt { get => phAt; set { phAt = value; if (pages.Count > 0) pages[0].PlaceholderAt = value; } }

    public void SetSideMargins(int m, int right = -1)
    {
        sideL100 = m; sideR100 = right;
        ForLive(p => p.SetSideMargins(sideL, sideR)); // 배율을 곱한 값으로(m, right는 100% 기준)
        SyncRef();
    }

    public int TopInset { get => padTop100; set { padTop100 = value; ForLive(p => p.TopInset = padTop); } }
    public int BottomInset { get => padBottom100; set { padBottom100 = value; ForLive(p => p.BottomInset = padBottom); } }
    public Color PageLineColor { get => lineColor; set { lineColor = value; ForLive(p => p.PageLineColor = value); } }
    private bool showMarks = true;
    public bool ShowMarks { get => showMarks; set { showMarks = value; ForLive(p => { p.ShowMarkLines = value; p.Invalidate(); }); } }
    public bool IsComposing => pages.Any(p => p.IsComposing);

    protected override void Dispose(bool disposing)
    {
        if (disposing) { retry.Dispose(); zoomTimer.Dispose(); contTimer.Dispose(); rtfTimer.Dispose(); twTimer?.Dispose(); twOverlay?.Close(); twOverlay?.Dispose(); }
        base.Dispose(disposing);
    }
}
