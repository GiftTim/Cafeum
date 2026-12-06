using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 글자 수 세기 위젯(알약 모양, 두 가지 크기):
///  · (단추 없는 알약) [현재] [진행 막대] [목표 + 단위]. 끄기 · 설정은 사이드바의 위젯 패널에서 한다.
///  · 넓은 모양(› 를 누르면): [현재] [진행 막대] [목표 + 단위] [‹] [압정] [설정] [닫기]
/// 사이드바의 글자 수 세기 아이콘을 누르면 나타나고, 압정을 켜지 않았을 때는 배경을 끌어서 옮길 수 있다.
/// </summary>
internal sealed class CharGoalWidget : Control
{
    private long count;
    private int goal = 3000;
    private string unit = "자";
    private Color back = Color.White, fore = Color.Black, accent = Color.SteelBlue;
    private int hot = -1;
    private bool pinned, expanded = true, showBar = true; // 단추를 없앤 뒤로는 늘 넓은 모양
    private Point dragFrom;
    private bool dragging;

    public event Action? SettingsRequested;
    public event Action? CloseRequested;
    /// <summary>끌어서 옮겨 놓았다(그 뒤로는 창 크기가 바뀌어도 그 자리를 지킨다).</summary>
    public event Action? Moved;
    /// <summary>작은 모양 ↔ 넓은 모양이 바뀌었다(위젯 폭은 놓은 쪽이 다시 정한다).</summary>
    public event Action? ExpandedChanged;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Pinned { get => pinned; set { if (pinned == value) return; pinned = value; Invalidate(); } }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Expanded { get => expanded; set { if (expanded == value) return; expanded = value; Invalidate(); ExpandedChanged?.Invoke(); } }
    /// <summary>진행 막대를 보일지(꺼지면 "현재 / 목표"만).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowBar { get => showBar; set { if (showBar == value) return; showBar = value; Invalidate(); } }

    public CharGoalWidget()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        TabStop = false;
        Font = new Font(NovelStore.UiFontFamily, 10f);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // 알약 모양 밖은 창 자체를 잘라 내서, 뒤에 있는 칸이 그대로 보이게(네모 모서리 잔상 방지)
        if (Width > 2 && Height > 2)
        {
            using var path = new GraphicsPath();
            float d = Height;
            path.AddArc(0, 0, d, d, 90, 180);
            path.AddArc(Width - d, 0, d, d, 270, 180);
            path.CloseFigure();
            Region?.Dispose();
            Region = new Region(path);
        }
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public void SetCount(long c, int g, string unitText) { if (c == count && g == goal && unitText == unit) return; count = c; goal = g; unit = unitText; Invalidate(); }
    public void SetColors(Color b, Color f, Color a) { if (b == back && f == fore && a == accent) return; back = b; fore = f; accent = a; Invalidate(); }

    private int HitAt(Point p) => -1; // 단추가 없다: 배경 어디를 눌러도 끌어서 옮긴다

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging && Parent != null)
        {
            var np = new Point(Left + e.X - dragFrom.X, Top + e.Y - dragFrom.Y);
            np.X = Math.Clamp(np.X, 0, Math.Max(0, Parent.ClientSize.Width - Width));
            np.Y = Math.Clamp(np.Y, 0, Math.Max(0, Parent.ClientSize.Height - Height));
            var oldBounds = Bounds;
            Location = np;
            // 지나간 자리와 새 자리 밑의 다른 칸이 바로 다시 그려지게(안 그러면 잠깐 잔상이 남는다)
            Parent.Invalidate(oldBounds, true);
            Parent.Update();
            return;
        }
        int h = HitAt(e.Location);
        if (h != hot) { hot = h; Invalidate(); }
        Cursor = h >= 0 ? Cursors.Hand : pinned ? Cursors.Default : Cursors.SizeAll;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && HitAt(e.Location) < 0 && !pinned) { dragging = true; dragFrom = e.Location; Capture = true; }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragging)
        {
            bool moved = Math.Abs(e.X - dragFrom.X) + Math.Abs(e.Y - dragFrom.Y) > S(2);
            dragging = false; Capture = false;
            if (moved) Moved?.Invoke();
            return;
        }
        if (e.Button == MouseButtons.Right) { SettingsRequested?.Invoke(); return; }
        if (e.Button != MouseButtons.Left) return;
        switch (HitAt(e.Location))
        {
            case 0: Expanded = !expanded; break;   // › 넓게 · ‹ 작게
            case 1: Pinned = !pinned; break;       // 압정: 켜면 그 자리에 고정
            case 2: SettingsRequested?.Invoke(); break;
            case 3: CloseRequested?.Invoke(); break;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool dark = back.GetBrightness() < 0.4f;
        Color card = dark ? Themes.Blend(back, Color.White, 0.06f) : Color.White;
        Color dim = Themes.Blend(back, fore, 0.50f);
        Color ink = Themes.Blend(back, fore, 0.82f);

        // 알약: 양끝이 완전히 둥글고 얇은 테두리
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = LibraryPalette.Rounded(r, r.Height / 2f))
        {
            using (var b = new SolidBrush(card)) g.FillPath(b, path);
            using (var p = new Pen(Themes.Blend(back, fore, 0.55f), Math.Max(1f, DeviceDpi / 96f))) g.DrawPath(p, path);
        }

        int pad = S(12), rightEdge = Width - pad - S(4); // 오른쪽에는 단추가 없다(끄기 · 설정은 사이드바의 위젯 패널에서)

        var center = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter;
        var left = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        Color tc = count >= goal ? Color.FromArgb(0x3C, 0xA0, 0x6B) : dim;

        if (!expanded || !showBar)
        {
            // 작은 모양: 왼쪽 끝과 › 사이의 가운데에 "현재 / 목표"
            TextRenderer.DrawText(g, $"{count:N0} / {goal:N0}{unit}", Font, new Rectangle(pad, 0, Math.Max(0, rightEdge - pad), Height), tc, center);
        }
        else
        {
            // 넓은 모양: [현재 / 목표 + 단위] ─────── [퍼센트]
            string head = $"{count:N0} / {goal:N0}{unit}";
            string pct = $"{(int)Math.Min(9999, Math.Floor(count * 100.0 / Math.Max(1, goal)))}%";
            int hw = TextRenderer.MeasureText(head, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            int pw = TextRenderer.MeasureText("100%", Font, Size.Empty, TextFormatFlags.NoPadding).Width; // 퍼센트 자리는 100% 폭으로 고정(숫자가 바뀌어도 막대가 흔들리지 않게)
            TextRenderer.DrawText(g, head, Font, new Rectangle(pad + S(4), 0, hw + S(4), Height), tc, left);
            int px = rightEdge - pw;
            TextRenderer.DrawText(g, pct, Font, new Rectangle(px, 0, pw + S(2), Height), dim, left | TextFormatFlags.Right);
            int bx = pad + S(4) + hw + S(16), bw = Math.Max(S(30), px - S(14) - bx), bh = S(3);
            var bar = new RectangleF(bx, (Height - bh) / 2f, bw, bh);
            using (var bb = new SolidBrush(Themes.Blend(card, fore, 0.10f))) using (var bp = LibraryPalette.Rounded(bar, bh / 2f)) g.FillPath(bb, bp);
            float fw = bar.Width * Math.Min(1f, count / (float)Math.Max(1, goal));
            if (fw >= 1)
                using (var fb = new SolidBrush(count >= goal ? Color.FromArgb(0x3C, 0xA0, 0x6B) : accent))
                using (var fp = LibraryPalette.Rounded(new RectangleF(bar.X, bar.Y, Math.Max(fw, bh), bh), bh / 2f)) g.FillPath(fb, fp);
        }

    }
}
