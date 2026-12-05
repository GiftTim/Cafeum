namespace Cafeum;

/// <summary>
/// 소설 메인의 소개 상자: 소개 글을 그대로(엔터는 줄 바꿈으로) 보여 주고, 글이 상자보다 길면 마우스 휠로 넘겨 볼 수 있다(오른쪽에 가는 막대).
/// 눌러도 되고(Click → 기본 정보 창), 길어서 스크롤 중인 동안에는 이 상자 위의 휠을 쪽 전체 스크롤이 가로채지 않는다.
/// </summary>
internal sealed class DescBox : Control
{
    private int scroll;
    private int contentH;
    private Rectangle thumb;
    private int dragFromY = -1, dragFromScroll;
    private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;

    public DescBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        Cursor = Cursors.Hand;
        Padding = new Padding(18, 16, 18, 12);
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    private Rectangle TextRect => new(Padding.Left, Padding.Top, Math.Max(10, Width - Padding.Left - Padding.Right - S(8)), Math.Max(10, Height - Padding.Top - Padding.Bottom));
    private int MaxScroll => Math.Max(0, contentH - TextRect.Height);

    private void Measure() => contentH = TextRenderer.MeasureText(Text, Font, new Size(TextRect.Width, int.MaxValue / 4), Flags).Height;

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); scroll = 0; Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Measure(); scroll = Math.Clamp(scroll, 0, MaxScroll); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Measure(); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        Measure();
        scroll = Math.Clamp(scroll, 0, MaxScroll);
        var tr = TextRect;
        var prev = g.Clip;
        g.SetClip(new Rectangle(0, Padding.Top, Width, tr.Height));
        TextRenderer.DrawText(g, Text, Font, new Rectangle(tr.X, tr.Y - scroll, tr.Width, contentH + Font.Height), ForeColor, Flags);
        g.Clip = prev;
        thumb = Rectangle.Empty;
        if (MaxScroll > 0) // 넘치는 글: 오른쪽에 가는 막대
        {
            int th = Math.Max(S(24), tr.Height * tr.Height / contentH);
            int ty = tr.Y + (int)((long)(tr.Height - th) * scroll / MaxScroll);
            thumb = new Rectangle(Width - S(10), ty, S(4), th);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = LibraryPalette.Rounded(thumb, S(2));
            using var b = new SolidBrush(Color.FromArgb(120, ForeColor));
            g.FillPath(b, path);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (MaxScroll <= 0) { base.OnMouseWheel(e); return; } // 넘치지 않으면 쪽 스크롤에 맡긴다
        int old = scroll;
        scroll = Math.Clamp(scroll - Math.Sign(e.Delta) * Font.Height * 3, 0, MaxScroll);
        if (e is HandledMouseEventArgs h) h.Handled = true; // 이 상자가 쓴 휠은 쪽 전체가 또 받지 않게
        if (scroll != old) Invalidate();
        // 끝까지 갔는데 더 돌리면 쪽이 넘어가도록 두지 않는다(상자 안에서만 움직인다)
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && !thumb.IsEmpty && new Rectangle(thumb.X - S(6), TextRect.Y, thumb.Width + S(12), TextRect.Height).Contains(e.Location))
        { dragFromY = e.Y; dragFromScroll = scroll; Capture = true; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragFromY < 0) return;
        int track = Math.Max(1, TextRect.Height - thumb.Height);
        scroll = Math.Clamp(dragFromScroll + (int)((long)(e.Y - dragFromY) * MaxScroll / track), 0, MaxScroll);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool dragged = dragFromY >= 0;
        dragFromY = -1; Capture = false;
        base.OnMouseUp(e);
        if (dragged) return;
    }

    protected override void OnClick(EventArgs e)
    {
        // 막대를 끌고 놓은 것은 클릭이 아니다
        if (dragFromY >= 0) return;
        if (!thumb.IsEmpty && thumb.Contains(PointToClient(MousePosition))) return;
        base.OnClick(e);
    }
}
