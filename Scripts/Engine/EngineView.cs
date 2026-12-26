using System.Numerics;
using Vortice;
using Vortice.Direct2D1;
using Vortice.DCommon;
using Vortice.Mathematics;
using Color = System.Drawing.Color;

#pragma warning disable WFO1000
namespace Cafeum.Engine;

/// <summary>
/// 새 편집 엔진의 화면(1단계): 모든 쪽을 컨트롤 하나가 Direct2D로 그린다. 글 배치는 EngineText가 논리 크기로 하고, 배율은 그릴 때 변환으로만 곱한다.
/// 이 단계는 읽기 전용: 커서 · 클릭 · 끌어 선택 · 방향키 · Home/End · PageUp/Down · Ctrl+낱말 이동 · Shift 선택 · 전체 선택 · 복사 · 스크롤 · 배율.
/// </summary>
internal sealed partial class EngineView : Control
{
    public readonly EngineText Doc = new();
    private ID2D1Factory? factory;
    private ID2D1HwndRenderTarget? rt;
    private readonly VScrollBar vbar = new() { Visible = false };
    private readonly HScrollBar hbar = new() { Visible = false };
    private readonly System.Windows.Forms.Timer blink = new() { Interval = 530 };
    private bool caretOn = true;

    private float zoom = 1f;
    private float sx, sy;                 // 스크롤(화면 픽셀)
    private int caret, anchor;            // 커서 번호, 선택 기준점
    private bool preferPrev;              // 줄이 이어진 곳에서 앞 줄 끝에 커서를 둔다
    private float preferredX = -1;        // 위 · 아래 이동에서 지킬 가로 자리(쪽 안 x)
    private bool dragging, mouseSel, typewriterOn;
    private const float Pad = 24f, Gap = 16f;

    public Color DeskColor = Color.FromArgb(222, 221, 217);
    public Color PaperColor = Color.FromArgb(253, 252, 250);
    public Color InkColor = Color.FromArgb(40, 40, 40);
    public Color MarkColor = Color.FromArgb(150, 150, 150);
    public Color EdgeColor = Color.FromArgb(185, 185, 180);
    public bool ShowMarks { get; set; } = true;

    // ── 맞춤법: 틀린 곳 밑에 빨간 물결 줄(자리는 앱이 검사해서 넘긴다) ──
    private List<(int Start, int Length)> spellMarks = new();
    /// <summary>빨간 물결 줄을 그을 곳들(글 안의 자리 · 길이). 빈 목록이면 줄을 모두 지운다.</summary>
    public void SetSpellMarks(IEnumerable<(int Start, int Length)> marks) { spellMarks = marks.ToList(); Invalidate(); }
    /// <summary>마지막으로 오른쪽 단추를 누른 곳의 글자 자리(오른쪽 클릭 메뉴가 그 자리의 틀린 말을 찾을 때 쓴다). 없으면 -1.</summary>
    public int ContextIndex { get; private set; } = -1;

    public event EventHandler? SelectionChanged;

    public EngineView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.Selectable, true);
        TabStop = true;
        Controls.Add(vbar); Controls.Add(hbar);
        vbar.Scroll += (_, _) => { sy = vbar.Value; PlaceHeader(); Invalidate(); };
        hbar.Scroll += (_, _) => { sx = hbar.Value; PlaceHeader(); Invalidate(); };
        blink.Tick += (_, _) => { caretOn = !caretOn; Invalidate(); };
        blink.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { blink.Dispose(); rt?.Dispose(); factory?.Dispose(); Doc.Dispose(); }
        base.Dispose(disposing);
    }

    // ───────── 글 · 선택 ─────────

    public string DocText { get => Doc.Text; set { Doc.SetText(value); caret = anchor = 0; preferPrev = false; preferredX = -1; sx = sy = 0; ResetUndo(); UpdateScroll(); Invalidate(); } }
    public float Zoom { get => zoom; set { if (!settingZoom) autoFit = false; zoom = Math.Clamp(value, 0.1f, 5f); UpdateScroll(); PlaceHeader(); Invalidate(); } }
    public int Caret => caret;
    public int SelStart => Math.Min(anchor, caret);
    public int SelLength => Math.Abs(caret - anchor);
    public string SelectedText { get => Doc.Text.Substring(SelStart, SelLength); set => InsertText(value ?? ""); }
    public bool PreferPrev => preferPrev;

    /// <summary>선택을 정한다(anchor에서 caret까지).</summary>
    public void Select(int a, int b, bool prev = false)
    {
        anchor = Math.Clamp(a, 0, Doc.Length); caret = Math.Clamp(b, 0, Doc.Length); preferPrev = prev; typingAttr = null;
        caretOn = true; blink.Stop(); blink.Start();
        EnsureCaretVisible(!mouseSel);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    public void SelectAll() => Select(0, Doc.Length);

    private new float Scale => zoom * DeviceDpi / 96f;

    // ───────── 쪽 놓기 (나란히 보기 · 이름 · 상세 정보 쪽) ─────────
    // 쪽은 격자(1~4칸)에 놓는다. 나란히 볼 때(2칸 이상)는 이름 · 상세 정보 쪽이 격자의 첫 칸이고, 1칸이면 본문 쪽들 맨 위에 따로 놓는다.
    // 이름 · 상세 정보 쪽은 본문 쪽과 같은 크기의 한 쪽이다.

    private int cols = 1;
    /// <summary>쪽을 가로로 나란히 놓는 수(1~4).</summary>
    public int Columns { get => cols; set { value = Math.Clamp(value, 1, 4); if (cols == value) return; cols = value; AfterGeometry(); } }
    /// <summary>이름 · 상세 정보 쪽에 보일 글(읽기 전용 그림).</summary>
    public string HeaderTitle { get; set; } = "";
    public string HeaderInfo { get; set; } = "";
    public bool ShowHeader { get; set; } = true;
    private const float ColGap = 14f;

    private bool HeaderInGrid => cols > 1 && ShowHeader;
    private int Cells => Doc.PageCount + (HeaderInGrid ? 1 : 0);
    private int Rows => (Cells + cols - 1) / cols;
    // 이름 · 상세 정보 쪽의 높이: 한 쪽 높이, 붙여 둔 칸(WriterHeader)이 그보다 길면(상세 정보를 펼침) 그만큼
    private Control? headCtl;
    private float HeaderH => Math.Max(Doc.PageH, headCtl != null ? (headCtl.Height + 2 * HeadInset) / Math.Max(0.1f, Scale) : 0f);
    private int HeadInset => Math.Max(2, (int)Math.Round(2 * DeviceDpi / 96f)); // 이름 · 상세 정보 칸을 쪽 테두리 안쪽으로 들이는 폭(px): 칸이 테두리를 덮지 않게
    private float HeaderBlockH => ShowHeader && cols == 1 ? HeaderH + Gap : 0f;      // 1칸일 때 맨 위에 따로 놓는 이름 · 상세 정보 쪽
    private float Row0H => HeaderInGrid ? HeaderH : Doc.PageH;                       // 격자 첫 줄의 높이(이름 쪽이 첫 칸이면 이름 쪽이 더 높을 수 있다)
    /// <summary>격자 row번째 줄의 위쪽(세계 좌표).</summary>
    private float RowTop(int row) => Pad + HeaderBlockH + (row == 0 ? 0f : Row0H + Gap + (row - 1) * (Doc.PageH + Gap));
    private float GridW => cols * Doc.PageW + (cols - 1) * ColGap;
    private float WorldW => GridW + 2 * Pad;
    private float WorldH => Pad * 2 + HeaderBlockH + Row0H + Math.Max(0, Rows - 1) * (Doc.PageH + Gap);
    // 세로 스크롤 막대 자리는 늘 비워 둔다: 막대가 생기고 없어져도 보이는 폭 · 쪽 자리 · 배율이 흔들리지 않게(막대는 쓸 일이 있을 때만 그 자리에 나타난다)
    private int ViewW => Math.Max(10, Width - vbar.Width);
    private int ViewH => Math.Max(10, Height - (hbar.Visible ? hbar.Height : 0));

    private float GridX0 => ViewW / Scale > WorldW ? (ViewW / Scale - GridW) / 2f : Pad;

    /// <summary>격자 칸 cell(왼쪽 위부터 가로로)의 왼쪽 위(논리 크기, 세계 좌표).</summary>
    private Vector2 CellOrigin(int cell)
    {
        int row = cell / cols, col = cell % cols;
        return new Vector2(GridX0 + col * (Doc.PageW + ColGap), RowTop(row));
    }

    /// <summary>쪽 page의 왼쪽 위(논리 크기, 세계 좌표).</summary>
    private Vector2 PageOrigin(int page) => CellOrigin(page + (HeaderInGrid ? 1 : 0));

    /// <summary>이름 · 상세 정보 쪽의 왼쪽 위.</summary>
    private Vector2 HeaderOrigin() => HeaderInGrid ? CellOrigin(0) : new Vector2(GridX0 + (GridW - Doc.PageW) / 2f, Pad);

    private void AfterGeometry() { UpdateScroll(); PlaceHeader(); Invalidate(); }

    // ───────── 쪽 맞춤 · 폭 맞춤 ─────────

    /// <summary>창에 맞춰 배율을 자동으로 정한다(창 크기가 바뀌면 다시). 직접 배율을 바꾸면 풀린다.</summary>
    public bool AutoFit { get => autoFit; set { autoFit = value; if (value) ApplyAutoFit(); } }
    private bool autoFit;
    private bool settingZoom;


    /// <summary>쪽 격자 전체의 폭이 창에 딱 맞는 배율(스크롤 막대가 생기는 폭은 미리 뺀다).</summary>
    public float FitWidthValue() => (Math.Max(50, Width - vbar.Width) - 1f) / Math.Max(1f, WorldW * DeviceDpi / 96f);

    /// <summary>한 줄(쪽 격자의 한 행) 전체가 창 안에 들어가는 배율.</summary>
    public float FitPageValue() => Math.Min(FitWidthValue(), (Math.Max(50, Height) - 1f) / Math.Max(1f, (Doc.PageH + 2 * Pad) * DeviceDpi / 96f));

    private void SetZoomInternal(float z) { settingZoom = true; try { zoom = Math.Clamp(z, 0.1f, 5f); UpdateScroll(); PlaceHeader(); Invalidate(); } finally { settingZoom = false; } }

    public void FitWidth() { autoFit = false; SetZoomInternal(FitWidthValue()); }
    public void FitPage() { autoFit = false; SetZoomInternal(FitPageValue()); }

    /// <summary>자동 맞춤: 격자 폭이 창에 들어가게 25~100%로 맞춘다(100%보다 키우지는 않는다).</summary>
    public void ApplyAutoFit()
    {
        if (!autoFit || Width < 60) return;
        float z = Math.Clamp(FitWidthValue(), 0.25f, 1f);
        if (Math.Abs(z - zoom) > 0.002f) SetZoomInternal(z);
    }

    private void UpdateScroll()
    {
        if (Width <= 0 || Height <= 0 || !IsHandleCreated) return;
        float scale = Scale;
        bool needV = false, needH = false;
        for (int pass = 0; pass < 3; pass++)
        {
            int vw = Width - vbar.Width, vh = Height - (needH ? hbar.Height : 0); // 세로 막대 자리는 늘 뺀다(ViewW와 같게)
            bool nh = WorldW * scale > vw, nv = WorldH * scale > vh;
            if (nh == needH && nv == needV) break;
            needH = nh; needV = nv;
        }
        vbar.Visible = needV; hbar.Visible = needH;
        int viewW = ViewW, viewH = ViewH;
        vbar.SetBounds(Width - vbar.Width, 0, vbar.Width, viewH);
        hbar.SetBounds(0, Height - hbar.Height, viewW, hbar.Height);
        if (needV)
        {
            vbar.Minimum = 0; vbar.LargeChange = Math.Max(1, viewH); vbar.SmallChange = Math.Max(1, (int)(Doc.LineDip * scale));
            vbar.Maximum = Math.Max(vbar.LargeChange, (int)(WorldH * scale));
            sy = Math.Clamp(sy, 0, Math.Max(0, vbar.Maximum - vbar.LargeChange + 1)); vbar.Value = (int)sy;
        }
        else sy = 0;
        if (needH)
        {
            hbar.Minimum = 0; hbar.LargeChange = Math.Max(1, viewW); hbar.SmallChange = Math.Max(1, (int)(60 * scale));
            hbar.Maximum = Math.Max(hbar.LargeChange, (int)(WorldW * scale));
            sx = Math.Clamp(sx, 0, Math.Max(0, hbar.Maximum - hbar.LargeChange + 1)); hbar.Value = (int)sx;
        }
        else sx = 0;
    }

    private void ScrollBy(float dx, float dy)
    {
        if (vbar.Visible) { sy = Math.Clamp(sy + dy, 0, Math.Max(0, vbar.Maximum - vbar.LargeChange + 1)); vbar.Value = (int)sy; }
        if (hbar.Visible) { sx = Math.Clamp(sx + dx, 0, Math.Max(0, hbar.Maximum - hbar.LargeChange + 1)); hbar.Value = (int)sx; }
        PlaceHeader();
        Invalidate();
    }

    /// <summary>커서가 화면에 보이게 스크롤한다. 타입라이터가 켜져 있고 recenter이면 커서 줄을 화면 가운데에 둔다.</summary>
    public void EnsureCaretVisible(bool recenter = true)
    {
        FlushLayout();
        if (!IsHandleCreated || Doc.Lines.Count == 0) return;
        var c = Doc.CaretPos(caret, preferPrev);
        var o = PageOrigin(c.Page);
        float scale = Scale;
        float top = (o.Y + c.Y) * scale, bottom = (o.Y + c.Y + c.H) * scale, left = (o.X + c.X) * scale;
        int vh = ViewH, vw = ViewW;
        if (vbar.Visible)
        {
            if (typewriterOn && recenter) sy = (top + bottom) / 2f - vh / 2f;                     // 타입라이터: 커서 줄이 늘 화면 가운데
            else if (top < sy) sy = top - 8; else if (bottom > sy + vh) sy = bottom - vh + 8;
            sy = Math.Clamp(sy, 0, Math.Max(0, vbar.Maximum - vbar.LargeChange + 1)); vbar.Value = (int)sy;
        }
        if (hbar.Visible)
        {
            if (left < sx) sx = left - 24; else if (left > sx + vw - 8) sx = left - vw + 40;
            sx = Math.Clamp(sx, 0, Math.Max(0, hbar.Maximum - hbar.LargeChange + 1)); hbar.Value = (int)sx;
        }
        PlaceHeader();
    }

    // ───────── 그리기 ─────────

    private void EnsureTarget()
    {
        if (rt != null) return;
        factory ??= D2D1.D2D1CreateFactory<ID2D1Factory>();
        var rp = new RenderTargetProperties { DpiX = 96f, DpiY = 96f };
        var hp = new HwndRenderTargetProperties { Hwnd = Handle, PixelSize = new SizeI(Math.Max(1, Width), Math.Max(1, Height)), PresentOptions = PresentOptions.None };
        rt = factory.CreateHwndRenderTarget(rp, hp);
        rt.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        FlushLayout();
        if (Width <= 0 || Height <= 0) return;
        try
        {
            EnsureTarget();
            rt!.BeginDraw();
            Draw(rt, ViewW, ViewH, sx, sy);
            var r = rt.EndDraw();
            if (r.Failure) { rt.Dispose(); rt = null; Invalidate(); } // 장치가 바뀌었다 → 다음에 다시 만든다
        }
        catch (Exception ex) { EngineLog.Write("새 편집 엔진 그리기 오류", ex); rt?.Dispose(); rt = null; }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        try { rt?.Resize(new SizeI(Math.Max(1, Width), Math.Max(1, Height))); } catch { rt?.Dispose(); rt = null; }
        ApplyAutoFit();
        UpdateScroll();
        PlaceHeader();
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UpdateScroll(); }

    /// <summary>그림 한 장을 그린다(창 · 시험 그림 둘 다 이 함수를 쓴다). rt는 BeginDraw가 불린 상태.</summary>
    public void Draw(ID2D1RenderTarget target, int viewW, int viewH, float scrollX, float scrollY)
    {
        float scale = Scale;
        target.Transform = Matrix3x2.Identity;
        target.Clear(ToC4(DeskColor));
        target.Transform = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(-scrollX, -scrollY);
        using var paper = target.CreateSolidColorBrush(ToC4(PaperColor));
        using var edge = target.CreateSolidColorBrush(ToC4(EdgeColor));
        using var ink = target.CreateSolidColorBrush(ToC4(InkColor));
        using var mark = target.CreateSolidColorBrush(ToC4(MarkColor));
        using var sel = target.CreateSolidColorBrush(new Color4(0.30f, 0.52f, 0.90f, 0.35f));
        using var cur = target.CreateSolidColorBrush(ToC4(Color.Black));
        using var bandBrush = target.CreateSolidColorBrush(new Color4(InkColor.R / 255f, InkColor.G / 255f, InkColor.B / 255f, 0.07f));
        using var dimBrush = target.CreateSolidColorBrush(new Color4(PaperColor.R / 255f, PaperColor.G / 255f, PaperColor.B / 255f, 0.62f));
        var colorBrushes = new Dictionary<int, ID2D1SolidColorBrush>();
        int lo = SelStart, hi = SelStart + SelLength;
        var selRects = hi > lo ? Doc.SelectionRects(lo, hi) : null;
        if (ShowHeader) DrawHeader(target, scale, scrollY, viewH, paper, edge, ink, mark);
        for (int pg = 0; pg < Doc.PageCount; pg++)
        {
            var o = PageOrigin(pg);
            float top = o.Y * scale - scrollY, bottom = (o.Y + Doc.PageH) * scale - scrollY;
            if (bottom < 0 || top > viewH) continue;
            var pr = new RawRectF(o.X, o.Y, o.X + Doc.PageW, o.Y + Doc.PageH);
            target.FillRectangle(pr, paper);
            target.DrawRectangle(pr, edge, 1f / scale);
            if (ShowMarks) DrawMarks(target, mark, o, scale);
            // 선택(글 아래에 깔린다)
            if (selRects != null)
                foreach (var r in selRects) if (r.Page == pg) target.FillRectangle(new RawRectF(o.X + r.X, o.Y + r.Y, o.X + r.X + r.W, o.Y + r.Y + r.H), sel);
            // 타입라이터: 커서가 있는 줄을 옅은 띠로 표시한다(쓰는 줄이 늘 화면 가운데에 있다)
            if (typewriterOn && Doc.Lines.Count > 0)
            {
                var bc = Doc.CaretPos(caret, preferPrev);
                if (bc.Page == pg) target.FillRectangle(new RawRectF(o.X + Doc.MLeft, o.Y + bc.Y, o.X + Doc.PageW - Doc.MRight, o.Y + bc.Y + bc.H), bandBrush);
            }
            // 글: 쪽에 놓인 줄들을 문단 단위로 묶어 그린다(문단이 쪽에 걸치면 쪽마다 그 쪽 몫의 줄만 보이게 자른다)
            var (first, last) = Doc.PageLines(pg);
            for (int i = first; i >= 0 && i <= last;)
            {
                var g0 = Doc.Lines[i];
                int j = i;
                while (j + 1 <= last && Doc.Lines[j + 1].Para == g0.Para) j++;
                var lay = Doc.Para(g0.Para);
                float yTop = Doc.Lines[i].Y, yBot = Doc.Lines[j].Y + Doc.Lines[j].Height;
                float originY = o.Y + yTop - lay.Lines[g0.Line].Top;
                // 자르기는 문단이 쪽에 걸친 쪽 끝에서만: 줄 간격이 좁으면(예: 100%) 글자가 줄 높이보다 커서, 줄 상자대로 자르면 글자 위 · 아래가 잘려 보인다
                bool paraStartsHere = g0.Line == 0, paraEndsHere = Doc.Lines[j].Line >= lay.Lines.Length - 1;
                var clip = new RawRectF(o.X, paraStartsHere ? o.Y : o.Y + yTop, o.X + Doc.PageW, paraEndsHere ? o.Y + Doc.PageH : o.Y + yBot);
                foreach (var (cs, cl, col) in lay.ColorRuns)
                {
                    if (!colorBrushes.TryGetValue(col, out var cbr)) colorBrushes[col] = cbr = target.CreateSolidColorBrush(ToC4(Color.FromArgb(col)));
                    lay.Layout.SetDrawingEffect(cbr, new Vortice.DirectWrite.TextRange((uint)cs, (uint)cl)); // 글자색은 그릴 때 이 붓으로
                }
                target.PushAxisAlignedClip(clip, Vortice.Direct2D1.AntialiasMode.Aliased);
                target.DrawTextLayout(new Vector2(o.X + Doc.MLeft + Doc.Fmt.Left, originY), lay.Layout, ink, DrawTextOptions.None);
                target.PopAxisAlignedClip();
                i = j + 1;
            }
            // 타입라이터 "쓰는 문단 밖 흐리게": 커서가 있는 문단이 아닌 줄은 종이색을 옅게 덮는다
            if (typewriterOn && TypewriterDim && Doc.Lines.Count > 0)
            {
                int cpara = Doc.ParaOf(caret);
                var (df, dl) = Doc.PageLines(pg);
                for (int li = df; li >= 0 && li <= dl; li++)
                {
                    var gl = Doc.Lines[li];
                    if (gl.Para != cpara) target.FillRectangle(new RawRectF(o.X, o.Y + gl.Y, o.X + Doc.PageW, o.Y + gl.Y + gl.Height), dimBrush);
                }
            }
            // 빈 글 안내(첫 쪽)
            if (pg == 0 && Doc.Length == 0 && !string.IsNullOrEmpty(Placeholder))
            {
                var f = EngineLayout.DWriteFactory;
                using var pf = f.CreateTextFormat(Doc.Font, null!, Vortice.DirectWrite.FontWeight.Normal, Vortice.DirectWrite.FontStyle.Normal, Vortice.DirectWrite.FontStretch.Normal, Doc.SizePt * 96f / 72f, "ko-KR");
                using var pl = f.CreateTextLayout(Placeholder, pf, Doc.BodyW, 200f);
                using var pbr = target.CreateSolidColorBrush(ToC4(PlaceholderColor));
                target.DrawTextLayout(new Vector2(o.X + Doc.MLeft + Doc.Fmt.Left + Doc.Fmt.First, o.Y + Doc.MTop), pl, pbr, DrawTextOptions.None);
            }
            // 맞춤법: 틀린 곳 밑에 빨간 물결 줄
            if (spellMarks.Count > 0) DrawSpellMarks(target, o, pg, scale);
            // 조합 중인 글자: 밑줄
            if (composing && compLen > 0)
                foreach (var r in Doc.SelectionRects(compAt, compAt + compLen))
                    if (r.Page == pg) target.FillRectangle(new RawRectF(o.X + r.X, o.Y + r.Y + r.H * 0.88f, o.X + r.X + r.W, o.Y + r.Y + r.H * 0.88f + Math.Max(1f, 1.2f / scale)), ink);
            // 커서
            if (caretOn && Doc.Lines.Count > 0 && SelLength == 0 || (caretOn && Doc.Lines.Count > 0 && Focused))
            {
                var c = Doc.CaretPos(caret, preferPrev);
                if (c.Page == pg)
                {
                    float w = Math.Max(1.2f, 1.4f / scale);
                    target.FillRectangle(new RawRectF(o.X + c.X, o.Y + c.Y + c.H * 0.08f, o.X + c.X + w, o.Y + c.Y + c.H * 0.92f), cur);
                }
            }
        }
        foreach (var cb in colorBrushes.Values) cb.Dispose();
    }

    /// <summary>이름 · 상세 정보 쪽(본문 쪽과 같은 크기의 한 쪽): 제목과 한 줄 정보를 그린다(시험 창에서는 읽기 전용 그림).</summary>
    /// <summary>이 쪽에 걸친 틀린 곳마다 글자 밑에 빨간 물결 줄을 긋는다(줄이 바뀌면 줄마다).</summary>
    private void DrawSpellMarks(ID2D1RenderTarget t, Vector2 o, int pg, float scale)
    {
        using var red = t.CreateSolidColorBrush(new Vortice.Mathematics.Color4(0.86f, 0.16f, 0.14f, 1f));
        float a = 1.3f / scale, step = 2.4f / scale, w = 1.1f / scale; // 화면에서 늘 같은 굵기 · 물결 크기
        int len = Doc.Length;
        foreach (var (s0, l0) in spellMarks)
        {
            int s = Math.Clamp(s0, 0, len), e = Math.Clamp(s0 + l0, 0, len); // 글을 고치는 사이 자리가 밀려도 글 밖으로 나가지 않게
            if (e <= s) continue;
            foreach (var r in Doc.SelectionRects(s, e))
            {
                if (r.Page != pg) continue;
                float y = o.Y + r.Y + r.H * 0.94f, x = o.X + r.X, x1 = o.X + r.X + r.W;
                bool up = true;
                for (; x < x1; x += step, up = !up)
                {
                    float nx = Math.Min(x + step, x1);
                    t.DrawLine(new Vector2(x, up ? y + a : y - a), new Vector2(nx, up ? y - a : y + a), red, w);
                }
            }
        }
    }

    private void DrawHeader(ID2D1RenderTarget t, float scale, float scrollY, int viewH, ID2D1SolidColorBrush paper, ID2D1SolidColorBrush edge, ID2D1SolidColorBrush ink, ID2D1SolidColorBrush mark)
    {
        var o = HeaderOrigin();
        float top = o.Y * scale - scrollY, bottom = (o.Y + HeaderH) * scale - scrollY;
        if (bottom < 0 || top > viewH) return;
        var pr = new RawRectF(o.X, o.Y, o.X + Doc.PageW, o.Y + HeaderH);
        t.FillRectangle(pr, paper);
        t.DrawRectangle(pr, edge, 1f / scale);
        if (ShowMarks) DrawMarks(t, mark, o, scale);
        if (headCtl != null) return; // 앱의 이름 · 상세 정보 칸이 이 쪽 위에 올라가 있다
        if (HeaderTitle.Length == 0 && HeaderInfo.Length == 0) return;
        var f = EngineLayout.DWriteFactory;
        float w = Doc.BodyW, y = o.Y + Doc.MTop + 8f;
        using (var tf = f.CreateTextFormat(Doc.Font, null!, Vortice.DirectWrite.FontWeight.Bold, Vortice.DirectWrite.FontStyle.Normal, Vortice.DirectWrite.FontStretch.Normal, 22f * 96f / 72f, "ko-KR"))
        {
            tf.WordWrapping = Vortice.DirectWrite.WordWrapping.Wrap;
            using var tl = f.CreateTextLayout(HeaderTitle, tf, w, 400f);
            t.DrawTextLayout(new Vector2(o.X + Doc.MLeft, y), tl, ink, DrawTextOptions.None);
            y += tl.Metrics.Height + 8f;
        }
        if (HeaderInfo.Length > 0)
        {
            using var inf = f.CreateTextFormat(Doc.Font, null!, Vortice.DirectWrite.FontWeight.Normal, Vortice.DirectWrite.FontStyle.Normal, Vortice.DirectWrite.FontStretch.Normal, 10f * 96f / 72f, "ko-KR");
            using var il = f.CreateTextLayout(HeaderInfo, inf, w, 200f);
            t.DrawTextLayout(new Vector2(o.X + Doc.MLeft, y), il, mark, DrawTextOptions.None);
        }
    }

    private void DrawMarks(ID2D1RenderTarget t, ID2D1SolidColorBrush b, Vector2 o, float scale)
    {
        float xl = Doc.MLeft - 2f, xr = Doc.PageW - Doc.MRight + 2f, top = Doc.MTop, bot = Doc.PageH - Doc.MBottom, arm = 14f, tall = 9f, w = 1f / Math.Max(1f, scale) * 1.2f;
        void L(float x1, float y1, float x2, float y2) => t.DrawLine(new Vector2(o.X + x1, o.Y + y1), new Vector2(o.X + x2, o.Y + y2), b, Math.Max(w, 0.8f / scale));
        L(xl - arm, top, xl, top); L(xl, top, xl, top - tall);
        L(xr + arm, top, xr, top); L(xr, top, xr, top - tall);
        L(xl - arm, bot, xl, bot); L(xl, bot, xl, bot + tall);
        L(xr + arm, bot, xr, bot); L(xr, bot, xr, bot + tall);
    }

    private static Color4 ToC4(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);

    // ───────── 마우스 ─────────

    /// <summary>창 안 점(화면 픽셀) → 쪽 번호와 쪽 왼쪽 위 기준 좌표.</summary>
    private (int Page, float X, float Y) ToPage(Point p)
    {
        float scale = Scale;
        float wx = (p.X + sx) / scale, wy = (p.Y + sy) / scale;
        // 점이 놓인 격자 칸(행 · 열)을 구하고, 칸 밖(쪽 사이 틈 · 바깥)이면 가장 가까운 칸으로 본다
        int row = wy < RowTop(1) - Gap / 2f ? 0 : 1 + (int)Math.Floor((wy - RowTop(1) + Gap / 2f) / (Doc.PageH + Gap));
        int col = (int)Math.Floor((wx - GridX0 + ColGap / 2f) / (Doc.PageW + ColGap));
        row = Math.Clamp(row, 0, Rows - 1); col = Math.Clamp(col, 0, cols - 1);
        int cell = Math.Min(row * cols + col, Cells - 1);
        int pg = Math.Clamp(cell - (HeaderInGrid ? 1 : 0), 0, Doc.PageCount - 1);
        var o = PageOrigin(pg);
        return (pg, wx - o.X, wy - o.Y);
    }

    private int IndexAt(Point p) { var (pg, x, y) = ToPage(p); return Doc.HitTest(pg, x, y); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        FlushLayout();
        base.OnMouseDown(e);
        Focus();
        CommitComposition();
        if (e.Button != MouseButtons.Left) return;
        mouseSel = true; // 클릭으로 커서를 옮길 때는 타입라이터 가운데 맞춤으로 튀지 않게
        int idx = IndexAt(e.Location);
        preferredX = -1;
        if (e.Clicks >= 3) { int p = Doc.ParaOf(idx); Select(Doc.ParaStart(p), Doc.ParaEnd(p) + (Doc.ParaEnd(p) < Doc.Length ? 1 : 0)); return; }
        if (e.Clicks == 2) { var (s, en) = Doc.WordAt(idx); Select(s, en); return; }
        bool shift = (ModifierKeys & Keys.Shift) != 0;
        Select(shift ? anchor : idx, idx);
        dragging = true;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        // 창 밖으로 끌면 그쪽으로 스크롤
        if (e.Y < 20) ScrollBy(0, -20); else if (e.Y > ViewH - 20) ScrollBy(0, 20);
        if (e.X < 20) ScrollBy(-20, 0); else if (e.X > ViewW - 20) ScrollBy(20, 0);
        int idx = IndexAt(e.Location);
        if (idx != caret) { caret = idx; preferPrev = false; caretOn = true; SelectionChanged?.Invoke(this, EventArgs.Empty); Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e); dragging = false; Capture = false; mouseSel = false;
        if (e.Button == MouseButtons.Right) ContextIndex = IndexAt(e.Location);
        if (e.Button == MouseButtons.Right && SelectionMenu != null && !ReadOnly)
        {
            var menu = new ContextMenuStrip { Font = new Font(Font.FontFamily, 10f) };
            menu.Items.AddRange(SelectionMenu());
            menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(this, e.Location);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs { Handled: true }) return; // 앱이 이미 처리했다(Ctrl+휠 배율 등)
        if ((ModifierKeys & Keys.Control) != 0) { Zoom = zoom * (e.Delta > 0 ? 1.1f : 1 / 1.1f); return; }
        float step = Doc.LineDip * Scale * 3 * (e.Delta / 120f);
        if ((ModifierKeys & Keys.Shift) != 0) ScrollBy(-step, 0); else ScrollBy(0, -step);
    }

    // ───────── 키 ─────────

    protected override bool IsInputKey(Keys keyData)
    {
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown: case Keys.Tab: case Keys.Enter: return true;
        }
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        FlushLayout();
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.ProcessKey) return; // 입력기가 처리하는 키(한글 조합 중)
        if (EditKey(e)) { e.Handled = true; e.SuppressKeyPress = true; return; }
        bool ctrl = e.Control, shift = e.Shift;
        switch (e.KeyCode) { case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown: CommitComposition(); break; }
        int target = caret; bool prev = false, vertical = false, handled = true;
        switch (e.KeyCode)
        {
            case Keys.Left:
                if (!shift && SelLength > 0) { target = SelStart; break; }
                target = ctrl ? Doc.Word(caret, -1) : Doc.Left(caret); break;
            case Keys.Right:
                if (!shift && SelLength > 0) { target = SelStart + SelLength; break; }
                target = ctrl ? Doc.Word(caret, +1) : Doc.Right(caret); break;
            case Keys.Up: case Keys.Down:
                {
                    vertical = true;
                    int dir = e.KeyCode == Keys.Up ? -1 : 1;
                    if (preferredX < 0) preferredX = Doc.CaretPos(caret, preferPrev).X;
                    target = Doc.LineMove(caret, dir, preferredX, preferPrev);
                    break;
                }
            case Keys.Home: target = ctrl ? 0 : Doc.LineStart(caret, preferPrev); break;
            case Keys.End: if (ctrl) target = Doc.Length; else { target = Doc.LineEnd(caret, preferPrev); prev = true; } break;
            case Keys.PageUp: case Keys.PageDown:
                {
                    vertical = true;
                    if (preferredX < 0) preferredX = Doc.CaretPos(caret, preferPrev).X;
                    int lines = Math.Max(1, (int)(ViewH / Scale / Doc.LineDip) - 2) * (e.KeyCode == Keys.PageUp ? -1 : 1);
                    int li = Math.Clamp(Doc.LineOf(caret, preferPrev) + lines, 0, Doc.Lines.Count - 1);
                    var gl = Doc.Lines[li];
                    target = Doc.HitTest(gl.Page, preferredX, gl.Y + gl.Height * 0.5f);
                    break;
                }
            case Keys.A when ctrl: SelectAll(); e.SuppressKeyPress = true; return;
            case Keys.C when ctrl: if (SelLength > 0) { try { Clipboard.SetText(SelectedText.Replace("\n", "\r\n")); } catch { } } e.SuppressKeyPress = true; return;
            default: handled = false; break;
        }
        if (!handled) return;
        e.Handled = true; e.SuppressKeyPress = true;
        if (!vertical) preferredX = -1;
        Select(shift ? anchor : target, target, prev);
    }

    // ───────── 시험용: 선택 · 위치를 바로 읽고 정한다 ─────────

    /// <summary>글 번호 index의 커서가 있는 창 안 점(화면 픽셀). 시험용.</summary>
    internal Point CaretClientPoint(int index)
    {
        var c = Doc.CaretPos(index); var o = PageOrigin(c.Page);
        return new Point((int)Math.Round((o.X + c.X + 0.4f) * Scale - sx), (int)Math.Round((o.Y + c.Y + c.H / 2) * Scale - sy));
    }
    internal int IndexAtPoint(Point p) => IndexAt(p);
    internal void SetScrollForTest(float x, float y) { sx = x; sy = y; }
    internal Vector2 PageOriginForTest(int page) => PageOrigin(page);
    internal Vector2 HeaderOriginForTest() => HeaderOrigin();
    internal (float W, float H) WorldSizeForTest() => (WorldW * Scale, WorldH * Scale);

    public (int Page, float X, float Y, float H) CaretRect() => Doc.CaretPos(caret, preferPrev);
}
