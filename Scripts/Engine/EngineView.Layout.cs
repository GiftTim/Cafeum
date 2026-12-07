#pragma warning disable WFO1000
namespace Cafeum.Engine;

/// <summary>EngineView의 "다시 배치할 일 미루기"와 이름 · 상세 정보 칸 붙이기(앱과 시험 도구가 같이 쓴다).</summary>
internal sealed partial class EngineView
{
    /// <summary>쪽 크기 · 글꼴 · 여백 같은 설정이 바뀌어 글을 다시 배치해야 한다.</summary>
    private bool layoutDirty;

    /// <summary>빈 글일 때 첫 쪽에 흐리게 보일 안내 글 · 오른쪽 단추를 눌렀을 때 보일 메뉴 항목들(앱이 정한다).</summary>
    public string? Placeholder { get; set; }
    public Color PlaceholderColor { get; set; } = Color.Gray;
    public Point PlaceholderAt { get; set; }
    public Func<ToolStripItem[]>? SelectionMenu { get; set; }
    /// <summary>빠른 따옴표(따옴표를 치면 한 쌍을 만든다) · 타입라이터에서 쓰는 문단 밖 흐리게.</summary>
    public bool QuickQuotes { get; set; }
    public bool TypewriterDim { get; set; }
    /// <summary>타입라이터: 커서 줄이 늘 화면 가운데에 오게 스크롤하고 그 줄을 옅은 띠로 보인다.</summary>
    public bool TypewriterMode { get => typewriterOn; set { if (typewriterOn == value) return; typewriterOn = value; if (value) EnsureCaretVisible(true); Invalidate(); } }

    /// <summary>미뤄 둔 다시 배치를 지금 한다(그리기 · 입력 · 위치 계산 전에 부른다).</summary>
    internal void FlushLayout()
    {
        if (!layoutDirty) return;
        layoutDirty = false;
        Doc.Relayout();
        UpdateScroll();
    }

    /// <summary>앱의 이름 · 상세 정보 칸(WriterHeader)을 이름 쪽 위에 올린다. 쪽 놓기(스크롤 · 배율)가 바뀌면 같이 옮긴다.</summary>
    public void Attach(Control head)
    {
        headCtl = head;
        head.Dock = DockStyle.None;
        Controls.Add(head);
        head.SizeChanged += (_, _) => { UpdateScroll(); PlaceHeader(); Invalidate(); };
        PlaceHeader();
    }

    internal void PlaceHeader()
    {
        if (headCtl == null) return;
        var o = HeaderOrigin();
        float scale = Scale;
        int ins = HeadInset;
        int x = (int)Math.Round(o.X * scale - sx) + ins, y = (int)Math.Round(o.Y * scale - sy) + ins, w = Math.Max(10, (int)Math.Round(Doc.PageW * scale) - 2 * ins);
        if (headCtl.Left != x || headCtl.Top != y || headCtl.Width != w) headCtl.SetBounds(x, y, w, headCtl.Height);
        headCtl.Visible = ShowHeader;
    }
}
