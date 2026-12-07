using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>
/// 본문 상자(서식 지원): 글자마다 진하게 · 기울임 · 밑줄 · 취소선 · 글자색을 줄 수 있는 RichTextBox를 TextBox처럼 쓰도록 맞춘 것.
/// 페이지 방식에서는 스크롤을 완전히 막는다(터치 패닝은 스크롤 메시지로 오기도 해서 메시지 단계에서 거른다).
/// 휠은 스크롤 대신 WheelTurned로 알려 준다(MainForm이 페이지를 넘긴다).
/// 줄바꿈은 상자 안에서 \n 한 글자라, 파일을 읽고 쓸 때만 \r\n과 바꾼다(MainForm).
/// </summary>
internal sealed class PageLockTextBox : RichTextBox, Cafeum.IEpisodeBox
{
    private const int WM_VSCROLL = 0x0115, WM_HSCROLL = 0x0114, WM_MOUSEWHEEL = 0x020A, WM_MOUSEHWHEEL = 0x020E, WM_PASTE = 0x0302;
    private const int EM_SETRECT = 0x00B3;

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref RECT r);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    public PageLockTextBox()
    {
        DetectUrls = false;       // 주소를 저절로 링크로 바꾸지 않는다
        AutoWordSelection = false;
        HideSelection = false;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ScrollLocked { get; set; }

    /// <summary>집필 화면에서 이 상자를 머리와 함께 스크롤시키는 패널(없으면 상자가 스스로 스크롤한다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Cafeum.TallScroller? TallHost { get; set; }

    /// <summary>쪽 글 상자로 쓸 때: 휠을 돌리거나 커서를 보여야 할 때 쪽을 쌓은 편집기(PagedEditor)에게 맡긴다.</summary>
#pragma warning disable WFO1000
    internal Action<int>? WheelHook { get; set; }
    internal Action? CaretHook { get; set; }
    /// <summary>쪽에 걸친 선택이 있는 동안 true: 빠른 따옴표가 이 쪽 몫만 감싸지 않고 편집기가 선택 전체를 바꾸게 한다.</summary>
    internal Func<bool>? MultiSelecting { get; set; }
#pragma warning restore WFO1000
    /// <summary>쪽 글 상자면 true: 글 칸의 위 · 아래 모서리를 이 상자 안에 그리고, 아래 여백만큼 글 칸을 줄인다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool PageMarks { get; set; }

    public new void ScrollToCaret()
    {
        if (CaretHook != null) CaretHook(); else if (TallHost != null) TallHost.EnsureCaretVisible(); else base.ScrollToCaret();
    }

    /// <summary>TextBox의 ScrollBars처럼 쓰게 해 주는 껍데기(RichTextBox는 종류가 달라서).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public new System.Windows.Forms.ScrollBars ScrollBars
    {
        get => base.ScrollBars switch
        {
            RichTextBoxScrollBars.None => System.Windows.Forms.ScrollBars.None,
            RichTextBoxScrollBars.Horizontal or RichTextBoxScrollBars.ForcedHorizontal => System.Windows.Forms.ScrollBars.Horizontal,
            RichTextBoxScrollBars.Both or RichTextBoxScrollBars.ForcedBoth => System.Windows.Forms.ScrollBars.Both,
            _ => System.Windows.Forms.ScrollBars.Vertical,
        };
        set => base.ScrollBars = value switch
        {
            System.Windows.Forms.ScrollBars.None => RichTextBoxScrollBars.None,
            System.Windows.Forms.ScrollBars.Horizontal => RichTextBoxScrollBars.Horizontal,
            System.Windows.Forms.ScrollBars.Both => RichTextBoxScrollBars.Both,
            _ => RichTextBoxScrollBars.Vertical,
        };
    }

    private HorizontalAlignment align = HorizontalAlignment.Left;

    /// <summary>글 전체의 정렬(TextBox.TextAlign처럼). 선택한 자리는 그대로 둔다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public HorizontalAlignment TextAlign
    {
        get => align;
        set
        {
            bool same = align == value;
            align = value;
            if (!IsHandleCreated) return;
            if (same && value == HorizontalAlignment.Left) return; // 기본(왼쪽)이면 건드릴 필요가 없다
            int s = SelectionStart, l = SelectionLength;
            SelectAll();
            SelectionAlignment = value;
            Select(s, l);
        }
    }

    // ───────── 문단 서식(정렬 · 여백 · 첫 줄 들여쓰기/내어쓰기 · 줄/문단 간격) ─────────
    private const int EM_SETPARAFORMAT = 0x0447, EM_SETSEL = 0x00B1;
    private const uint PFM_STARTINDENT = 0x1, PFM_RIGHTINDENT = 0x2, PFM_OFFSET = 0x4, PFM_ALIGNMENT = 0x8, PFM_SPACEBEFORE = 0x40, PFM_SPACEAFTER = 0x80, PFM_LINESPACING = 0x100;

    [StructLayout(LayoutKind.Sequential)]
    private struct PARAFORMAT2
    {
        public uint cbSize, dwMask;
        public ushort wNumbering, wEffects;
        public int dxStartIndent, dxRightIndent, dxOffset;
        public ushort wAlignment;
        public short cTabCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public int[] rgxTabs;
        public int dySpaceBefore, dySpaceAfter, dyLineSpacing;
        public short sStyle;
        public byte bLineSpacingRule, bOutlineLevel;
        public ushort wShadingWeight, wShadingStyle, wNumberingStart, wNumberingStyle, wNumberingTab, wBorderSpace, wBorderWidth, wBorders;
    }

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref PARAFORMAT2 f);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    private string? lastParaKey;

    /// <summary>문단 서식을 모든 문단에 적용한다(새로 치는 문단은 앞 문단의 서식을 이어받는다). 글을 새로 넣은 뒤에는 force로 다시 건다.</summary>
    /// <summary>0보다 크면 줄 높이를 이 값(twip, 1/1440인치)으로 "정확히" 건다. 화면 배율(ZoomFactor)에서 "글자 높이의 n배"는 글꼴 높이가 배율마다 다르게 반올림돼 줄 높이가 배율에 비례하지 않지만, 정확한 값은 비례한다(쪽에 들어가는 줄 수가 배율마다 달라 보이지 않게).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ExactLineTwips { get; set; }

    public void ApplyParaFormat(Cafeum.ParaFormat p, bool force = false)
    {
        if (!IsHandleCreated) return;
        string key = string.Join("|", Font.SizeInPoints, Font.Name, p.Align, p.Left, p.Right, p.FirstMode, p.FirstPt, p.LineMode, p.LinePercent, p.LinePt, p.Before, p.After, ExactLineTwips);
        if (!force && key == lastParaKey) return;
        lastParaKey = key;
        double first = p.FirstMode == 1 ? p.FirstPt : p.FirstMode == 2 ? -p.FirstPt : 0;
        var f = new PARAFORMAT2
        {
            cbSize = (uint)Marshal.SizeOf<PARAFORMAT2>(),
            dwMask = PFM_STARTINDENT | PFM_RIGHTINDENT | PFM_OFFSET | PFM_ALIGNMENT | PFM_SPACEBEFORE | PFM_SPACEAFTER | PFM_LINESPACING,
            // 들여쓰기(first > 0): 첫 줄만 안으로(시작 = 왼쪽 + X, 나머지 줄은 -X) · 내어쓰기(first < 0): 첫 줄은 그대로, 나머지 줄을 안으로(+X)
            dxStartIndent = (int)((p.Left + (first > 0 ? first : 0)) * 20),
            dxOffset = (int)(-first * 20),
            dxRightIndent = (int)(p.Right * 20),
            wAlignment = (ushort)(p.Align switch { "center" => 3, "right" => 2, "justify" or "distribute" or "divide" => 4, _ => 1 }),
            dySpaceBefore = (int)(p.Before * 20),
            dySpaceAfter = (int)(p.After * 20),
            rgxTabs = new int[32],
        };
        // RichEdit가 줄마다 글자 높이를 재서 계산하게 한다("정확히"로 고정하면 줄 높이가 글자보다 작을 때 글자 위쪽이 앞 줄에 가려 잘린다).
        if (ExactLineTwips > 0) { f.bLineSpacingRule = 4; f.dyLineSpacing = ExactLineTwips; }              // 쪽 글 상자: 줄 높이를 정확한 값(twip)으로. 화면 배율에 정확히 비례한다
        else if (p.LineMode == 1) { f.bLineSpacingRule = 3; f.dyLineSpacing = (int)(p.LinePt * 20); }   // 고정 값(pt) = 최소 줄 높이(pt). 글자가 더 크면 그 줄만 늘어난다
        else
        {
            // 한글처럼 "글자에 따라 160%" = 줄 높이가 글자 크기의 160%. RichEdit의 "n줄"은 글꼴의 한 줄 높이(글자 크기보다 큼)의 n배이니,
            // 글자 크기 기준 퍼센트를 한 줄 높이 기준 줄 수로 바꿔서 건다(줄 수의 단위는 1/20줄). 한 줄보다 좁히지는 않는다.
            double lines = Math.Max(1.0, p.LinePercent / 100.0 * Font.SizeInPoints * 20 / NaturalLineTwips());
            f.bLineSpacingRule = 5;
            f.dyLineSpacing = (int)Math.Round(lines * 20);
        }
        int s = SelectionStart, l = SelectionLength;
        SendMessage(Handle, EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
        SendMessage(Handle, EM_SETPARAFORMAT, IntPtr.Zero, ref f);
        SendMessage(Handle, EM_SETSEL, new IntPtr(s), new IntPtr(s + l));
    }

    /// <summary>지금 글꼴의 한 줄 높이(글자 위 · 아래 여유 포함)를 twips로. 줄 간격이 이보다 좁으면 글자가 잘린다.</summary>
    private int NaturalLineTwips()
    {
        try
        {
            var fam = Font.FontFamily;
            var st = Font.Style;
            double cell = (fam.GetCellAscent(st) + fam.GetCellDescent(st)) / (double)fam.GetEmHeight(st);
            return (int)Math.Ceiling(cell * Font.SizeInPoints * 20);
        }
        catch { return (int)Math.Ceiling(Font.SizeInPoints * 1.3 * 20); }
    }

    // ───────── 좌우 여백 ─────────
    private int sideMargin;
    private int sideMarginRight = -1; // -1이면 왼쪽과 같게
    private int topInset;

    /// <summary>글이 시작하기 전 위쪽 빈 자리(px) — 쪽 윤곽의 위 여백.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int TopInset { get => topInset; set { value = Math.Max(0, value); if (topInset == value) return; topInset = value; ApplySideMargins(); } }
    /// <summary>마지막 쪽 글 칸 아래의 빈 자리(px) — 쪽 윤곽의 아래 여백.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int BottomInset { get => bottomInset; set { value = Math.Max(0, value); if (bottomInset == value) return; bottomInset = value; ApplySideMargins(); } }
    private int bottomInset;

    /// <summary>글이 놓이는 칸의 좌우 안쪽 여백(px). 상자 크기가 바뀌어도 다시 맞춘다.</summary>
    public void SetSideMargins(int m, int right = -1)
    {
        sideMargin = Math.Max(0, m);
        sideMarginRight = right < 0 ? -1 : right;
        ApplySideMargins();
    }

    private void ApplySideMargins()
    {
        if (!IsHandleCreated) return;
        int rm = sideMarginRight < 0 ? sideMargin : sideMarginRight;
        if (PageMarks)
        {
            // 쪽 글 상자: RichEdit는 화면 배율(ZoomFactor)만큼 글 칸의 안쪽 여백도 같이 줄이므로, 배율로 나눠서 지정해야 정한 여백(px)이 그대로 나온다
            float z = Math.Max(0.1f, ZoomFactor);
            int L = (int)Math.Round(sideMargin / z), T = (int)Math.Round(topInset / z), R = (int)Math.Round(rm / z);
            var pr = new RECT { Left = L, Top = T, Right = Math.Max(L + 10, ClientSize.Width - R), Bottom = ClientSize.Height }; // 아래는 막지 않는다: 화면 배율 때문에 줄이 조금 더 길어져도 잘리지 않고 아래 여백으로 비어져 나온다
            SendMessage(Handle, EM_SETRECT, IntPtr.Zero, ref pr);
            return;
        }
        var r = new RECT { Left = sideMargin, Top = topInset, Right = Math.Max(sideMargin + 10, ClientSize.Width - rm), Bottom = ClientSize.Height };
        SendMessage(Handle, EM_SETRECT, IntPtr.Zero, ref r);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplySideMargins(); if (typewriter) TypewriterChanged(); }

    // 글 읽기는 상자에 메시지를 보내 통째로 복사해 오니 느리다(쪽이 많으면 키 하나마다 수십 번). 글이 바뀔 때만 다시 읽도록 한 번 읽은 글을 기억해 둔다.
    private string? textCache;
    protected override void OnTextChanged(EventArgs e) { textCache = null; RtfCache = null; base.OnTextChanged(e); }
    /// <summary>창이 없는 상태에서 글을 바꾸면 "글이 바뀜" 신호가 안 오므로, 글을 넣을 때마다 기억해 둔 글도 비운다.</summary>
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text { get => base.Text; set { textCache = null; RtfCache = null; base.Text = value; textCache = null; RtfCache = null; } }
    internal void InvalidateTextCache() { textCache = null; RtfCache = null; }
    /// <summary>이 쪽의 RTF를 읽어 둔 것(글 · 서식이 바뀌면 지운다).</summary>
    internal string? RtfCache;
    /// <summary>Text와 같은 값. 글이 바뀌지 않았으면 다시 읽지 않는다.</summary>
    public string CachedText => textCache ??= Text;
    public int CachedLength => CachedText.Length;
    /// <summary>쪽 나눔이 마지막으로 맞춘 때의 글자 수(글이 줄었는지 알아보는 데 쓴다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int FitLen { get; set; }
    /// <summary>글꼴 · 배율 · 여백 같은 설정을 아직 안 줬다(화면 근처에 와서 보이게 될 때 한꺼번에 준다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Stale { get; set; } = true;
    /// <summary>이 쪽에 굵게 · 글자색 같은 서식이 있다(서식이 없는 쪽은 글자만 다루는 빠른 길을 쓴다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool HasFormat { get; set; }
    /// <summary>창이 없는 쪽의 서식 있는 글(RTF). 보이게 될 때 입힌다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string? FormatRtf { get; set; }
    protected override void OnClientSizeChanged(EventArgs e) { base.OnClientSizeChanged(e); ApplySideMargins(); }

    // ───────── 글자 서식(선택한 글자 · 커서 이후) ─────────

    /// <summary>진하게 · 기울임 · 밑줄 · 취소선을 켜거나 끈다. 글자를 골랐으면 그 글자들에, 안 골랐으면 커서 이후에 칠 글자에 적용한다.
    /// 골라 놓은 글자가 전부 이미 그 서식이면 해제하고, 아니면 전부 적용한다.</summary>
    public void ToggleStyle(FontStyle style)
    {
        bool on = !SelectionHasStyle(style);
        ApplyStyle(style, on);
    }

    /// <summary>고른 글자가 줄 바꿈(엔터)을 빼고 전부 그 서식인가. 엔터 글자는 서식이 따로 놀아서(진하게를 칠해도 엔터는 그대로인 일이 있다)
    /// 엔터가 낀 선택은 한 번에 읽으면 "섞여 있다"로 나와 해제가 안 되므로, 엔터를 사이에 두고 줄마다 따로 읽는다.
    /// (글자를 하나씩 골라 읽으므로 선택이 잠깐 바뀐다 — 끝나면 원래대로 돌려놓는다.)</summary>
    private bool SelectionHasStyle(FontStyle style)
    {
        if (SelectionLength == 0) return HasStyle(style);
        string sel = SelectedText;
        static bool Break(char c) => c is '\n' or '\r' or '\v' or '\f';
        if (!sel.Any(Break))
        {
            var whole = SelectionFont;
            if (whole != null) return (whole.Style & style) == style;
        }
        int start = SelectionStart, len = SelectionLength;
        bool all = true, any = false;
        SuspendLayout();
        try
        {
            int i = 0;
            while (i < sel.Length && all)
            {
                if (Break(sel[i])) { i++; continue; }
                int j = i;
                while (j < sel.Length && !Break(sel[j])) j++;
                Select(start + i, j - i);
                var seg = SelectionFont;
                if (seg != null) { any = true; if ((seg.Style & style) != style) all = false; }
                else
                {
                    // 한 줄 안에서도 서식이 섞였다: 글자 하나씩
                    for (int k = i; k < j && all; k++)
                    {
                        Select(start + k, 1);
                        var one = SelectionFont;
                        if (one == null) continue;
                        any = true;
                        if ((one.Style & style) != style) all = false;
                    }
                }
                i = j;
            }
        }
        finally { ResumeLayout(); Select(start, len); }
        return any && all;
    }

    /// <summary>지금 선택(또는 커서)의 글자가 그 서식인가(섞여 있으면 false).</summary>
    public bool HasStyle(FontStyle style)
    {
        var f = SelectionFont;
        return f != null && (f.Style & style) == style;
    }

    internal void ApplyStyle(FontStyle style, bool on)
    {
        if (SelectionLength == 0)
        {
            var f = SelectionFont ?? Font;
            SelectionFont = new Font(f, on ? f.Style | style : f.Style & ~style);
            return;
        }
        // 서식이 섞인 선택은 글자 조각(같은 서식이 이어지는 구간)마다 따로 바꾼다(조각마다 글꼴 크기가 달라도 유지)
        int start = SelectionStart, len = SelectionLength;
        var prev = IsHandleCreated;
        SuspendLayout();
        try
        {
            int pos = start, end = start + len;
            while (pos < end)
            {
                Select(pos, 1);
                var f = SelectionFont ?? Font;
                int runEnd = pos + 1;
                while (runEnd < end)
                {
                    Select(runEnd, 1);
                    var g = SelectionFont;
                    if (g == null || g.Style != f.Style || g.FontFamily.Name != f.FontFamily.Name || Math.Abs(g.Size - f.Size) > 0.01f) break;
                    runEnd++;
                }
                Select(pos, runEnd - pos);
                SelectionFont = new Font(f, on ? f.Style | style : f.Style & ~style);
                pos = runEnd;
            }
        }
        finally { ResumeLayout(); }
        Select(start, len);
    }

    /// <summary>글자색을 고른 글자(없으면 커서 이후)에 적용한다.</summary>
    public void ApplyColor(Color c) => SelectionColor = c;

    // ───────── 빠른 따옴표 · 타입라이터 ─────────

    /// <summary>빠른 따옴표: 따옴표를 치면 한 쌍이 생기고 커서가 그 사이에 온다. 닫는 따옴표를 치면 건너뛰고, 따옴표 앞에서 Enter를 치면 따옴표를 넘어 다음 줄로 간다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool QuickQuotes { get; set; }

    /// <summary>타입라이터: 글을 쓰는 줄이 늘 화면 가운데에 오게 한다(집필 화면에서 TallScroller가 따라 움직인다).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool TypewriterMode { get => typewriter; set { if (typewriter == value) return; typewriter = value; TypewriterChanged(); } }
    private bool typewriter;
    private bool twDim = true;
    /// <summary>타입라이터에서 쓰는 문단 밖을 흐리게 할지(끄면 커서 줄 띠만 보인다). 바뀌면 다음 20ms 틱에 다시 그린다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool TypewriterDim { get => twDim; set { if (twDim == value) return; twDim = value; twLast = null; } }

    // ── 타입라이터 하이라이트(커서 줄 띠 · 쓰는 문단 밖 흐리게) ──
    // 글 상자 위에 직접 덧칠하면 상자가 글자를 다시 칠할 때마다(칠 때 · 스크롤 · 한글 조합) 덧칠이 지워져 끊기므로,
    // 클릭이 통과되는 반투명 창(TypewriterOverlay)에 따로 그리고 20ms마다 자리가 바뀌었는지 보고 따라간다.
    private TypewriterOverlay? twOverlay;
    private System.Windows.Forms.Timer? twTimer;
    private (Rectangle Vp, Rectangle Band, Rectangle Para, Color Back, Color Fore)? twLast;
    private int paraKeySel = -1, paraKeyLen = -1, paraKeyW = -1, paraStart, paraEnd;

    private void TypewriterChanged()
    {
        if (typewriter && IsHandleCreated)
        {
            if (twTimer == null) { twTimer = new System.Windows.Forms.Timer { Interval = 20 }; twTimer.Tick += TwTick; }
            twTimer.Start();
        }
        else HideOverlay();
    }

    private void HideOverlay()
    {
        twTimer?.Stop();
        twLast = null;
        if (twOverlay is { IsDisposed: false, Visible: true }) twOverlay.Hide();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        HideOverlay();
        twTimer?.Dispose(); twTimer = null;
        twOverlay?.Close(); twOverlay?.Dispose(); twOverlay = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) { if (twOverlay is { IsDisposed: false, Visible: true }) twOverlay.Hide(); twLast = null; }
        else if (typewriter) twTimer?.Start();
    }

    private void TwTick(object? s, EventArgs e)
    {
        var host = TallHost;
        var top = TopLevelControl as Form;
        bool ok = typewriter && host != null && top != null && IsHandleCreated && Visible && top.Visible && top.WindowState != FormWindowState.Minimized;
        Rectangle vp = Rectangle.Empty;
        if (ok) { vp = host!.RectangleToScreen(host.ViewportClient); ok = vp.Width >= 10 && vp.Height >= 10; }
        var band = ok ? ComputeBand() : null;
        var para = ok ? ComputeParagraph() : null;
        if (band == null || para == null)
        {
            if (twOverlay is { IsDisposed: false, Visible: true }) twOverlay.Hide();
            twLast = null;
            return;
        }
        var origin = PointToScreen(Point.Empty);
        var b = band.Value; b.Offset(origin.X - vp.X, origin.Y - vp.Y);
        var p = para.Value; p.Offset(origin.X - vp.X, origin.Y - vp.Y);
        var cur = (vp, b, p, BackColor, ForeColor);
        if (twLast is { } last && last.Equals(cur) && twOverlay is { IsDisposed: false, Visible: true }) return;
        twLast = cur;
        if (twOverlay == null || twOverlay.IsDisposed) twOverlay = new TypewriterOverlay();
        twOverlay.Dim = twDim;
        twOverlay.Render(top!, vp, b, p, BackColor, ForeColor);
    }

    /// <summary>커서가 있는 줄의 띠 자리(이 상자 안 좌표): 높이는 줄 칸(줄 간격 포함), 폭은 옆으로 쭉 전체.</summary>
    private Rectangle? ComputeBand()
    {
        if (!typewriter || !IsHandleCreated) return null;
        Point pt;
        try { pt = GetPositionFromCharIndex(Math.Min(SelectionStart, TextLength)); } catch { return null; }
        return new Rectangle(0, pt.Y, ClientSize.Width, LinePitch(Math.Min(SelectionStart, TextLength), pt));
    }

    /// <summary>한 줄이 차지하는 높이(줄 간격 포함). 줄 간격을 170% 같이 넓게 주면 한 줄 칸이 글자 크기보다 훨씬 커서, 이웃한 두 줄의 위치 차이로 잰다
    /// (앞 줄 · 뒷 줄 중 작은 값 — 문단 사이 간격이 낀 쪽은 더 크게 나온다). 앞 줄이 빈 줄이면 그 간격은 쓰지 않는다
    /// (빈 줄은 글꼴이 달라 높이가 얇은 경우가 있어서, 그 간격을 이 줄의 높이로 삼으면 띠가 짧아진다). 이웃이 없으면(글이 한 줄뿐) 글자 크기의 약 1.7배.</summary>
    internal int LinePitch(int sel, Point pt)
    {
        int best = int.MaxValue;
        try
        {
            int line = GetLineFromCharIndex(sel);
            int cur = GetFirstCharIndexFromLine(line);
            int next = GetFirstCharIndexFromLine(line + 1);
            if (next > 0 && next <= TextLength) { int d = GetPositionFromCharIndex(next).Y - pt.Y; if (d > 0) best = Math.Min(best, d); }
            if (line > 0)
            {
                int prev = GetFirstCharIndexFromLine(line - 1);
                if (prev >= 0 && cur - prev > 1) { int d = pt.Y - GetPositionFromCharIndex(prev).Y; if (d > 0) best = Math.Min(best, d); } // 앞 줄이 빈 줄(글자 없이 줄바꿈 하나)이면 건너뛴다
            }
        }
        catch { }
        int fontH = (int)Math.Ceiling(Font.Height * ZoomFactor);
        return best == int.MaxValue || best > fontH * 6 ? (int)Math.Ceiling(fontH * 1.7) : best;
    }

    /// <summary>커서가 있는 문단의 자리(이 상자 안 좌표). 이 문단은 또렷하게 두고 나머지 글은 흐리게 한다.
    /// 문단의 처음 · 끝 글자 번호는 커서 · 글 길이 · 폭이 바뀔 때만 다시 센다(글 전체를 읽는 일이라 20ms마다 하지 않게).</summary>
    private Rectangle? ComputeParagraph()
    {
        if (!typewriter || !IsHandleCreated) return null;
        int sel = Math.Min(SelectionStart, TextLength), len = TextLength, w = ClientSize.Width;
        if (sel != paraKeySel || len != paraKeyLen || w != paraKeyW)
        {
            string t = Text;
            int cs = Math.Min(sel, t.Length);
            paraStart = cs <= 0 ? 0 : t.LastIndexOf('\n', cs - 1) + 1;
            int pe = t.IndexOf('\n', cs);
            paraEnd = pe < 0 ? t.Length : pe;
            paraKeySel = sel; paraKeyLen = len; paraKeyW = w;
        }
        Point a, b;
        try { a = GetPositionFromCharIndex(paraStart); b = GetPositionFromCharIndex(Math.Max(paraStart, paraEnd)); } catch { return null; }
        int lh = LinePitch(sel, GetPositionFromCharIndex(sel));
        return new Rectangle(0, a.Y, w, Math.Max(0, b.Y - a.Y) + lh);
    }

    private static char CloseOf(char c) => c switch { '"' => '"', '\'' => '\'', '“' => '”', '‘' => '’', _ => '\0' };
    private static bool IsCloseQuote(char c) => c is '"' or '\'' or '”' or '’';

    /// <summary>idx 앞, 같은 문단에서 이 따옴표 글자가 몇 번 나왔는가(곧은 따옴표가 여는 쪽인지 닫는 쪽인지 홀짝으로 가린다).</summary>
    private static int CountBefore(string t, int idx, char c)
    {
        int ls = idx <= 0 ? 0 : t.LastIndexOf('\n', idx - 1) + 1, n = 0;
        for (int k = ls; k < idx; k++) if (t[k] == c) n++;
        return n;
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (QuickQuotes && !ReadOnly && MultiSelecting?.Invoke() != true && (CloseOf(e.KeyChar) != '\0' || IsCloseQuote(e.KeyChar)) && HandleQuote(e)) return;
        base.OnKeyPress(e);
    }

    /// <summary>따옴표를 처리했으면 true(글자를 직접 넣었으니 기본 입력은 막는다).</summary>
    private bool HandleQuote(KeyPressEventArgs e)
    {
        char c = e.KeyChar, close = CloseOf(c);
        string t = Text;
        int i = SelectionStart, len = SelectionLength;
        if (len == 0 && i < t.Length && t[i] == c && IsCloseQuote(c) && (c is '”' or '’' || CountBefore(t, i, c) % 2 == 1))
        {
            // 닫는 따옴표를 치는데 바로 뒤에 같은 따옴표가 있다: 새로 넣지 않고 건너뛴다
            e.Handled = true;
            Select(i + 1, 0);
            return true;
        }
        if (close == '\0') return false; // ” ’ 처럼 닫는 쪽만 있는 글자: 건너뛸 게 없으면 그냥 입력
        if (len > 0)
        {
            // 글자를 골라 둔 채 따옴표를 치면 그 글자를 따옴표로 감싼다
            e.Handled = true;
            string sel = SelectedText;
            SelectedText = c + sel + close;
            Select(i + 1, sel.Length);
            return true;
        }
        char next = i < t.Length ? t[i] : '\0', prev = i > 0 ? t[i - 1] : '\0';
        bool nextOk = next == '\0' || char.IsWhiteSpace(next) || ")]}”’」』.,!?…".Contains(next);
        bool straight = c is '"' or '\'';
        bool opening = !straight || CountBefore(t, i, c) % 2 == 0;                // 곧은 따옴표는 앞에 짝이 안 맞는 게 없을 때만 여는 쪽
        bool apostrophe = c is '\'' or '‘' && char.IsLetterOrDigit(prev);          // 글자 바로 뒤의 작은따옴표는 아포스트로피로 본다
        if (!nextOk || !opening || apostrophe) return false;
        e.Handled = true;
        SelectedText = c.ToString() + close;
        Select(i + 1, 0);
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.ProcessKey) lastImeKey = Environment.TickCount64; // 입력기가 처리한 키 → 조합 중
        if (QuickQuotes && !ReadOnly && MultiSelecting?.Invoke() != true && e.KeyCode == Keys.Enter && !e.Control && !e.Alt && SelectionLength == 0)
        {
            // 닫는 따옴표 바로 앞에서 Enter: 따옴표를 넘어서 다음 줄로(따옴표가 줄 끝일 때)
            string t = Text;
            int i = SelectionStart;
            if (i < t.Length && IsCloseQuote(t[i]) && (t[i] is '”' or '’' || CountBefore(t, i, t[i]) % 2 == 1) && (i + 1 >= t.Length || t[i + 1] == '\n'))
            {
                e.SuppressKeyPress = e.Handled = true;
                Select(i + 1, 0);
                SelectedText = "\n";
                return;
            }
        }
        base.OnKeyDown(e);
    }

    // ───────── 스크롤 · 붙여넣기 ─────────

    /// <summary>집필 화면에서 이 상자를 머리와 함께 스크롤시키는 패널에서 휠을 건네받는다.</summary>
    public event Action<int>? WheelTurned;

    private const int WM_IME_STARTCOMPOSITION = 0x010D, WM_IME_ENDCOMPOSITION = 0x010E;

    /// <summary>한글 · 일본어 등을 조합하는 중인가(글자가 아직 확정되지 않았다). 이때 글 내용을 읽거나(Rtf · Text) 서식을 바꾸면 조합이 끊겨
    /// "해결"이 "핵ㅕㄹ"처럼 쪼개진다 — 자동 저장 같은 일은 조합이 끝난 뒤로 미룬다.</summary>
    public bool IsComposing => imeMsg || Environment.TickCount64 - lastImeKey < 500; // 조합 신호가 안 오는 입력기도 있어서, 방금 입력기가 처리한 키(ProcessKey)도 조합 중으로 본다
    private bool imeMsg;
    private long lastImeKey;
    /// <summary>입력기가 마지막으로 키를 처리한 뒤 흐른 시간(ms).</summary>
    internal long ImeIdleMs => Environment.TickCount64 - lastImeKey;
    internal bool ImeMsgComposing => imeMsg;

    [DllImport("imm32.dll")] private static extern IntPtr ImmGetContext(IntPtr hwnd);
    [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(IntPtr hwnd, IntPtr himc);
    [DllImport("imm32.dll")] private static extern bool ImmNotifyIME(IntPtr himc, int action, int index, int value);
    /// <summary>조합 중인 글자를 그대로 확정한다(입력이 멈춘 채 조합이 남아 쪽 나눔이 막힐 때).</summary>
    internal void CommitComposition()
    {
        if (!IsHandleCreated) return;
        IntPtr himc = ImmGetContext(Handle);
        if (himc == IntPtr.Zero) return;
        try { ImmNotifyIME(himc, 0x15, 1, 0); } finally { ImmReleaseContext(Handle, himc); } // NI_COMPSTR · CPS_COMPLETE
    }


    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_IME_STARTCOMPOSITION) imeMsg = true;
        else if (m.Msg == WM_IME_ENDCOMPOSITION) imeMsg = false;
        if (WheelHook != null && m.Msg == WM_MOUSEWHEEL && (ModifierKeys & Keys.Control) == 0)
        {
            WheelHook((short)((long)m.WParam >> 16));
            return;
        }
        if (TallHost != null && m.Msg == WM_MOUSEWHEEL && (ModifierKeys & Keys.Control) == 0)
        {
            TallHost.WheelScroll((short)((long)m.WParam >> 16));
            return;
        }
        if (m.Msg == WM_PASTE && !ReadOnly)
        {
            // 붙여넣기는 글자만(다른 곳의 글꼴 · 색 · 그림은 가져오지 않는다)
            try { if (Clipboard.ContainsText()) SelectedText = Clipboard.GetText().Replace("\r\n", "\n"); } catch { }
            return;
        }
        if (ScrollLocked)
        {
            switch (m.Msg)
            {
                case WM_MOUSEWHEEL:
                    if ((ModifierKeys & Keys.Control) != 0) break; // Ctrl+휠은 글자 크기 조절(MouseWheel 이벤트)
                    WheelTurned?.Invoke((short)((long)m.WParam >> 16));
                    return;
                case WM_MOUSEHWHEEL:
                case WM_VSCROLL:
                case WM_HSCROLL:
                    return;
            }
        }
        base.WndProc(ref m);
        if (m.Msg == WM_PAINT && Placeholder != null && TextLength == 0) DrawPlaceholder();
        if (m.Msg == WM_PAINT && PageMarks && ShowMarkLines) DrawPageLines();
    }

    // ───────── 쪽 모서리 표시 ─────────

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color PageLineColor { get; set; } = SystemColors.GrayText;
    /// <summary>조판 부호(ㄱ자 표시)를 보일지. 끄면 글 칸 크기는 그대로고 표시만 안 그린다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowMarkLines { get; set; } = true;

    /// <summary>쪽 글 칸의 네 모서리에 "ㄱ" 모양 표시(위 두 곳 · 아래 두 곳)를 겹쳐 그린다. 입력 · 저장과는 무관.</summary>
    private void DrawPageLines()
    {
        bool hid = Focused && HideCaret(Handle);
        try
        {
            using var g = Graphics.FromHwnd(Handle);
            float u = DeviceDpi / 96f;
            int rm = sideMarginRight < 0 ? sideMargin : sideMarginRight;
            int xl = sideMargin - (int)(2 * u), xr = ClientSize.Width - rm + (int)(2 * u); // 글 칸의 왼쪽 · 오른쪽 가장자리(글자에 닿지 않게 살짝 바깥)
            int arm = (int)(14 * u), tall = (int)(9 * u);
            using var pen = new Pen(PageLineColor, Math.Max(1f, u));
            int top = topInset, bottom = ClientSize.Height - bottomInset;
            // 쪽 맨 위: 왼쪽 ┘, 오른쪽 └ (모서리에서 바깥 · 위로)
            g.DrawLines(pen, new[] { new Point(xl - arm, top), new Point(xl, top), new Point(xl, top - tall) });
            g.DrawLines(pen, new[] { new Point(xr + arm, top), new Point(xr, top), new Point(xr, top - tall) });
            // 쪽 맨 아래: 왼쪽 ┐, 오른쪽 ┌ (모서리에서 바깥 · 아래로)
            g.DrawLines(pen, new[] { new Point(xl - arm, bottom), new Point(xl, bottom), new Point(xl, bottom + tall) });
            g.DrawLines(pen, new[] { new Point(xr + arm, bottom), new Point(xr, bottom), new Point(xr, bottom + tall) });
        }
        finally { if (hid) ShowCaret(Handle); }
    }

    // ───────── 빈 글 안내 ─────────

    private const int WM_PAINT = 0x000F;
    [DllImport("user32.dll")] private static extern bool HideCaret(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowCaret(IntPtr h);

    /// <summary>글이 비어 있을 때 흐리게 그리는 안내 글(null이면 안 그린다). 따로 얹은 Label은 깜빡이는 커서를 가려 조각이 남아서, 상자가 직접 그린다.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Placeholder { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color PlaceholderColor { get; set; } = SystemColors.GrayText;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Point PlaceholderAt { get; set; }

    private void DrawPlaceholder()
    {
        bool hid = Focused && HideCaret(Handle); // 그리는 동안 커서를 잠깐 숨겨야 커서 자국이 안 남는다
        try
        {
            using var g = Graphics.FromHwnd(Handle);
            TextRenderer.DrawText(g, Placeholder, Font, PlaceholderAt, PlaceholderColor, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
        finally { if (hid) ShowCaret(Handle); }
    }
}
