using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 배경음악 플레이어 창(음표를 두 번 누르면 뜬다): 검색 · 지금 곡 · 이전/재생/다음 · 반복(한 곡) · 랜덤 · 소리 · 재생 위치 막대 · 재생목록(체크) · ▲▼ 추가 삭제 · 전체 재생시간.
/// 창을 열어 둔 채로 다른 화면을 쓸 수 있고, 바꾼 것은 바로 적용된다.
/// </summary>
internal sealed class BgmDialog : Form
{
    private static BgmDialog? current;

    /// <summary>플레이어 창을 연다(이미 열려 있으면 앞으로 가져온다).</summary>
    public static void ShowPlayer(Form? owner, LibraryPalette? palette)
    {
        if (current is { IsDisposed: false }) { current.Activate(); return; }
        current = new BgmDialog(palette);
        current.FormClosed += (_, _) => current = null;
        if (owner != null) current.Show(owner); else current.Show();
    }

    private readonly BgmPlayerView view;

    public BgmDialog(LibraryPalette? palette)
    {
        Text = "배경음악";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font(NovelStore.UiFontFamily, 10f);
        double k = DeviceDpi / 96.0;
        ClientSize = new Size((int)(380 * k), (int)(560 * k));
        view = new BgmPlayerView(palette ?? LibraryPalette.From(Themes.All[0])) { Dock = DockStyle.Fill };
        Controls.Add(view);
        BackColor = view.BackColor;
    }
}

/// <summary>플레이어 창의 본체: 글씨 · 버튼 · 막대를 모두 직접 그린다.</summary>
internal sealed class BgmPlayerView : Control
{
    private readonly LibraryPalette p;
    private readonly TextBox search = new() { BorderStyle = BorderStyle.None, PlaceholderText = "재생목록에서 찾기" };
    private readonly System.Windows.Forms.Timer tick = new() { Interval = 400 };
    private int scroll, selected = -1, hoverRow = -1;
    private readonly HashSet<int> checkedRows = new();
    private int dragWhat; // 1 재생 위치 · 2 소리
    private int savedVolume = 60;

    // 그린 자리(눌림 판정용)
    private Rectangle rSearch, rArt, rPrev, rPlay, rNext, rRepeat, rShuffle, rSpeaker, rVolume, rSeek, rTab, rList, rAll, rUp, rDown, rAdd, rDel;

    public BgmPlayerView(LibraryPalette pal)
    {
        p = pal;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = pal.Main;
        Font = new Font(NovelStore.UiFontFamily, 10f);
        search.Font = new Font(NovelStore.UiFontFamily, 10f);
        search.BackColor = pal.Card; search.ForeColor = pal.Fore;
        search.TextChanged += (_, _) => { scroll = 0; Invalidate(); };
        Controls.Add(search);
        BgmPlayer.Changed += OnPlayerChanged;
        BgmPlayer.DurationsChanged += OnPlayerChanged;
        tick.Tick += (_, _) => { if (BgmPlayer.Active) Invalidate(); };
        tick.Start();
        Disposed += (_, _) => { BgmPlayer.Changed -= OnPlayerChanged; BgmPlayer.DurationsChanged -= OnPlayerChanged; tick.Dispose(); };
        LayoutParts();
    }

    private void OnPlayerChanged()
    {
        if (IsDisposed) return;
        checkedRows.RemoveWhere(i => i >= BgmPlayer.Playlist.Count);
        if (selected >= BgmPlayer.Playlist.Count) selected = -1;
        Invalidate();
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutParts(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); LayoutParts(); }

    private void LayoutParts()
    {
        int pad = S(16), w = Width;
        rSearch = new Rectangle(pad, S(14), w - pad * 2, S(36));
        search.SetBounds(rSearch.X + S(40), rSearch.Y + (rSearch.Height - search.PreferredHeight) / 2, rSearch.Width - S(40) - S(16), search.PreferredHeight);
        rArt = new Rectangle(pad, S(64), S(96), S(96));
        int d = S(36), y = S(176);
        rPrev = new Rectangle(pad, y, d, d);
        rPlay = new Rectangle(pad + d + S(10), y - S(2), S(40), S(40));
        rNext = new Rectangle(rPlay.Right + S(10), y, d, d);
        rRepeat = new Rectangle(rNext.Right + S(22), y, S(32), d);
        rShuffle = new Rectangle(rRepeat.Right + S(2), y, S(32), d);
        rSpeaker = new Rectangle(rShuffle.Right + S(14), y, S(28), d);
        rVolume = new Rectangle(rSpeaker.Right, y, Math.Max(S(40), w - pad - rSpeaker.Right), d);
        int timeW = S(96);
        rSeek = new Rectangle(pad, S(228), w - pad * 2 - timeW, S(22));
        rTab = new Rectangle(pad, S(262), w - pad * 2, S(36));
        int bottomH = S(52);
        rList = new Rectangle(0, rTab.Bottom + S(2), w, Math.Max(S(40), Height - rTab.Bottom - S(2) - bottomH));
        int by = Height - bottomH + (bottomH - S(30)) / 2;
        rAll = new Rectangle(pad, by + S(5), S(20), S(20));
        rUp = new Rectangle(rAll.Right + S(14), by, S(30), S(30));
        rDown = new Rectangle(rUp.Right + S(6), by, S(30), S(30));
        rAdd = new Rectangle(rDown.Right + S(14), by, S(54), S(30));
        rDel = new Rectangle(rAdd.Right + S(6), by, S(54), S(30));
    }

    // ───────── 곡 이름 나누기(가수 - 제목) ─────────

    private static (string Title, string Artist) Names(string path)
    {
        string n = Path.GetFileNameWithoutExtension(path);
        int i = n.IndexOf(" - ", StringComparison.Ordinal);
        return i > 0 ? (n[(i + 3)..].Trim(), n[..i].Trim()) : (n, "");
    }

    private List<int> Visible()
    {
        string q = search.Text.Trim();
        var list = new List<int>();
        for (int i = 0; i < BgmPlayer.Playlist.Count; i++)
            if (q.Length == 0 || Path.GetFileNameWithoutExtension(BgmPlayer.Playlist[i]).Contains(q, StringComparison.CurrentCultureIgnoreCase)) list.Add(i);
        return list;
    }

    private const int RowHBase = 34;
    private int RowH => S(RowHBase);
    private int MaxScroll(int count) => Math.Max(0, count * RowH - rList.Height);

    private static string Time(int ms) { int s = Math.Max(0, ms / 1000); return $"{s / 60:00}:{s % 60:00}"; }

    // ───────── 그리기 ─────────

    private void RoundRect(Graphics g, Rectangle r, Color fill, Color? border = null, int radius = -1)
    {
        using var path = LibraryPalette.Rounded(r, radius < 0 ? r.Height / 2 : radius);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (border is { } c) using (var pen = new Pen(c)) g.DrawPath(pen, path);
    }

    private void DrawCheck(Graphics g, Rectangle r, bool on)
    {
        using var path = LibraryPalette.Rounded(r, S(4));
        if (on)
        {
            using var b = new SolidBrush(p.Accent); g.FillPath(b, path);
            using var ck = new Pen(Color.White, Math.Max(1.5f, S(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(ck, new[] { new PointF(r.X + r.Width * 0.24f, r.Y + r.Height * 0.54f), new PointF(r.X + r.Width * 0.43f, r.Y + r.Height * 0.72f), new PointF(r.X + r.Width * 0.77f, r.Y + r.Height * 0.30f) });
        }
        else using (var pen = new Pen(Themes.Blend(p.Main, p.Dim, 0.7f), Math.Max(1.2f, S(1)))) g.DrawPath(pen, path);
    }

    private void CircleButton(Graphics g, Rectangle r, Action<Graphics, PointF, float, Color> glyph, bool hot = false)
    {
        using (var pen = new Pen(Themes.Blend(p.Main, p.Fore, 0.32f), Math.Max(1.2f, S(1)))) g.DrawEllipse(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
        glyph(g, new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f), r.Width / 36f, p.Fore);
    }

    private static void Tri(Graphics g, float cx, float cy, float h, Color c, bool right = true)
    {
        using var b = new SolidBrush(c);
        float s = right ? 1 : -1;
        g.FillPolygon(b, new[] { new PointF(cx - s * h * 0.45f, cy - h * 0.55f), new PointF(cx - s * h * 0.45f, cy + h * 0.55f), new PointF(cx + s * h * 0.6f, cy) });
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const TextFormatFlags F = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        using var small = new Font(Font.FontFamily, 9f);
        using var title = new Font(Font.FontFamily, 15f, FontStyle.Bold);
        using var mid = new Font(Font.FontFamily, 10.5f);
        using var icon = new Font(MainForm.IconFontName(), 12f);
        var pl = BgmPlayer.Playlist;
        int pad = S(16);
        // 재생목록을 맨 먼저 그리고, 목록 칸 위 · 아래 띠는 바탕색으로 덮은 뒤 나머지(탭 · 버튼 · 아래 줄)를 그린다 — 스크롤한 곡 제목이 칸 밖으로 삐져나와 보이지 않게
        // 재생목록
        var vis = Visible();
        scroll = Math.Clamp(scroll, 0, MaxScroll(vis.Count));
        var clip = g.Clip;
        g.SetClip(rList);
        for (int n = 0; n < vis.Count; n++)
        {
            int idx = vis[n];
            var row = new Rectangle(0, rList.Y + n * RowH - scroll, Width, RowH);
            if (row.Bottom < rList.Y || row.Y > rList.Bottom) continue;
            bool isCur = BgmPlayer.Active && idx == BgmPlayer.Index;
            if (idx == selected) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.18f : 0.10f))) g.FillRectangle(b, row);
            else if (n == hoverRow) using (var b = new SolidBrush(p.CardHover)) g.FillRectangle(b, row);
            DrawCheck(g, new Rectangle(pad, row.Y + (row.Height - S(18)) / 2, S(18), S(18)), checkedRows.Contains(idx));
            var (t, a) = Names(pl[idx]);
            Color col = isCur ? p.Accent : p.Fore;
            int x = pad + S(18) + S(12), avail = Width - x - pad - S(8);
            int tW = TextRenderer.MeasureText(t, mid, Size.Empty, TextFormatFlags.NoPadding).Width;
            if (a.Length == 0 || tW > avail * 0.7) TextRenderer.DrawText(g, t, mid, new Rectangle(x, row.Y, avail, row.Height), col, F);
            else
            {
                TextRenderer.DrawText(g, t, mid, new Rectangle(x, row.Y, tW + S(2), row.Height), col, F);
                int sx2 = x + tW + S(10);
                using (var pen = new Pen(p.Line)) g.DrawLine(pen, sx2, row.Y + S(10), sx2, row.Bottom - S(10));
                TextRenderer.DrawText(g, a, mid, new Rectangle(sx2 + S(10), row.Y, Math.Max(10, x + avail - sx2 - S(10)), row.Height), isCur ? p.Accent : p.Dim, F);
            }
        }
        g.Clip = clip;
        if (vis.Count == 0)
            TextRenderer.DrawText(g, pl.Count == 0 ? "재생목록이 비어 있어요.\n[추가]로 음악 파일을 넣어 주세요." : "찾는 곡이 없어요.", Font, new Rectangle(0, rList.Y + S(40), Width, S(70)), p.Dim, (F & ~TextFormatFlags.SingleLine) | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        else if (MaxScroll(vis.Count) > 0) // 가는 스크롤 막대
        {
            int th = Math.Max(S(24), rList.Height * rList.Height / (vis.Count * RowH));
            int ty = rList.Y + (int)((long)(rList.Height - th) * scroll / MaxScroll(vis.Count));
            RoundRect(g, new Rectangle(Width - S(7), ty, S(4), th), Themes.Blend(p.Main, p.Fore, 0.28f));
        }

        using (var bg = new SolidBrush(BackColor)) { g.FillRectangle(bg, 0, 0, Width, rList.Y); g.FillRectangle(bg, 0, rList.Bottom, Width, Math.Max(0, Height - rList.Bottom)); }

        // 찾기 칸
        RoundRect(g, rSearch, p.Card, p.Line);
        using (var f = new Font(MainForm.IconFontName(), 11f)) TextRenderer.DrawText(g, "", f, new Rectangle(rSearch.X + S(10), rSearch.Y, S(26), rSearch.Height), p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        // 지금 곡: 앨범 자리 · 제목 · 가수
        RoundRect(g, rArt, p.AccentSoft, null, S(10));
        using (var nf = new Font(Font.FontFamily, 34f)) TextRenderer.DrawText(g, "♪", nf, rArt, p.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        string cur = BgmPlayer.CurrentPath ?? (pl.Count > 0 ? pl[Math.Clamp(BgmPlayer.Index >= 0 ? BgmPlayer.Index : BgmPlayer.ResumeIndex, 0, pl.Count - 1)] : "");
        var (ct, ca) = cur.Length > 0 ? Names(cur) : ("재생할 곡이 없어요", "");
        int tx = rArt.Right + S(14), tw = Width - tx - pad;
        TextRenderer.DrawText(g, ct, title, new Rectangle(tx, rArt.Y + S(2), tw, S(32)), p.Fore, F);
        if (ca.Length > 0) TextRenderer.DrawText(g, ca, mid, new Rectangle(tx, rArt.Y + S(36), tw, S(24)), p.Fore, F);
        string state = !BgmPlayer.Active ? "꺼져 있어요" : BgmPlayer.Paused ? "일시 정지" : "재생 중";
        TextRenderer.DrawText(g, state + (pl.Count > 0 ? $" · {Math.Clamp(BgmPlayer.Index >= 0 ? BgmPlayer.Index : BgmPlayer.ResumeIndex, 0, pl.Count - 1) + 1}/{pl.Count}" : ""), small, new Rectangle(tx, rArt.Y + S(62), tw, S(22)), p.Dim, F);

        // 이전 · 재생/정지 · 다음
        CircleButton(g, rPrev, (gg, c, u, col) =>
        {
            using var b = new SolidBrush(col); float h = 6.5f * u;
            gg.FillRectangle(b, c.X - 6.5f * u, c.Y - h, 1.8f * u, h * 2);
            Tri(gg, c.X + 0.5f * u, c.Y, h * 1.9f, col, false);
        });
        CircleButton(g, rPlay, (gg, c, u, col) =>
        {
            using var b = new SolidBrush(col);
            if (BgmPlayer.Playing) { float h = 7.5f * u; gg.FillRectangle(b, c.X - 5f * u * 1.1f, c.Y - h, 3.2f * u, h * 2); gg.FillRectangle(b, c.X + 1.2f * u * 1.1f, c.Y - h, 3.2f * u, h * 2); }
            else Tri(gg, c.X + 1f * u, c.Y, 14f * u, col);
        });
        CircleButton(g, rNext, (gg, c, u, col) =>
        {
            using var b = new SolidBrush(col); float h = 6.5f * u;
            gg.FillRectangle(b, c.X + 4.7f * u, c.Y - h, 1.8f * u, h * 2);
            Tri(gg, c.X - 1.2f * u, c.Y, h * 1.9f, col);
        });

        // 반복(한 곡) · 랜덤
        void Toggle(Rectangle r, string glyph, bool on)
        {
            using var f = new Font(MainForm.IconFontName(), 13f);
            TextRenderer.DrawText(g, glyph, f, r, on ? p.Accent : p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        Toggle(rRepeat, BgmPlayer.Mode == BgmMode.Single ? "" : "", BgmPlayer.Mode == BgmMode.Single); // 반복(한 곡 = 1이 붙은 모양)
        Toggle(rShuffle, "", BgmPlayer.Mode == BgmMode.Shuffle);
        Toggle(rSpeaker, BgmPlayer.Volume == 0 ? "" : "", false);
        // 소리 막대
        {
            int vx = rVolume.X + S(4), vw = rVolume.Width - S(10), vy = rVolume.Y + rVolume.Height / 2;
            using (var pen = new Pen(Themes.Blend(p.Main, p.Fore, 0.18f), Math.Max(2f, S(3))) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, vx, vy, vx + vw, vy);
            int fx = vx + vw * BgmPlayer.Volume / 100;
            using (var pen = new Pen(p.Accent, Math.Max(2f, S(3))) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, vx, vy, fx, vy);
            using (var b = new SolidBrush(p.Accent)) g.FillEllipse(b, fx - S(6), vy - S(6), S(12), S(12));
        }

        // 재생 위치 막대 + 시간
        {
            int len = BgmPlayer.LengthMs, pos = BgmPlayer.Active ? BgmPlayer.PositionMs : 0;
            int sx = rSeek.X + S(4), sw = rSeek.Width - S(8), sy = rSeek.Y + rSeek.Height / 2;
            using (var pen = new Pen(Themes.Blend(p.Main, p.Fore, 0.18f), Math.Max(2f, S(3))) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, sx, sy, sx + sw, sy);
            int fx = sx + (len > 0 ? (int)((long)sw * Math.Min(pos, len) / len) : 0);
            using (var pen = new Pen(p.Accent, Math.Max(2f, S(3))) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, sx, sy, fx, sy);
            using (var b = new SolidBrush(p.Accent)) g.FillEllipse(b, fx - S(7), sy - S(7), S(14), S(14));
            TextRenderer.DrawText(g, Time(pos) + "   " + Time(len), small, new Rectangle(rSeek.Right + S(8), rSeek.Y, S(96), rSeek.Height), p.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        // 탭: 재생목록 (n)
        {
            string tab = $"재생목록 ({pl.Count})";
            int tw2 = TextRenderer.MeasureText(tab, mid, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, tab, mid, new Rectangle(rTab.X, rTab.Y, tw2 + S(8), rTab.Height), p.Fore, F);
            using (var pen = new Pen(p.Line)) g.DrawLine(pen, 0, rTab.Bottom, Width, rTab.Bottom);
            using (var pen = new Pen(p.Accent, Math.Max(2f, S(2)))) g.DrawLine(pen, rTab.X, rTab.Bottom, rTab.X + tw2 + S(8), rTab.Bottom);
        }

        // 아래 줄: 모두 선택 · ▲ ▼ · 추가 · 삭제 · 전체 재생시간
        using (var pen = new Pen(p.Line)) g.DrawLine(pen, 0, rList.Bottom, Width, rList.Bottom);
        DrawCheck(g, rAll, vis.Count > 0 && vis.All(checkedRows.Contains));
        void Mini(Rectangle r, string text)
        {
            RoundRect(g, r, p.Card, p.Line, S(6));
            TextRenderer.DrawText(g, text, small, r, p.Fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        Mini(rUp, "▲"); Mini(rDown, "▼"); Mini(rAdd, "추가"); Mini(rDel, "삭제");
        {
            int total = 0; bool all = true;
            foreach (var path in pl) { int d = BgmPlayer.DurationOf(path); if (d < 0) all = false; else total += d; }
            string tt = pl.Count == 0 ? "" : all ? "전체 재생시간 " + TotalText(total) : "재생시간 계산 중…";
            TextRenderer.DrawText(g, tt, small, new Rectangle(rDel.Right + S(10), rDel.Y, Width - rDel.Right - S(10) - pad, rDel.Height), p.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    private static string TotalText(int ms) { int s = ms / 1000; return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}"; }

    // ───────── 입력 ─────────

    private int RowAtPoint(Point pt)
    {
        if (!rList.Contains(pt)) return -1;
        int n = (pt.Y - rList.Y + scroll) / RowH;
        var vis = Visible();
        return n >= 0 && n < vis.Count ? vis[n] : -1;
    }

    private void SeekAt(int x)
    {
        int len = BgmPlayer.LengthMs;
        if (len <= 0 || !BgmPlayer.Active) return;
        int sx = rSeek.X + S(4), sw = rSeek.Width - S(8);
        BgmPlayer.SeekMs((int)((long)len * Math.Clamp(x - sx, 0, sw) / sw));
        Invalidate();
    }

    private void VolumeAt(int x)
    {
        int vx = rVolume.X + S(4), vw = rVolume.Width - S(10);
        BgmPlayer.Volume = Math.Clamp((x - vx) * 100 / Math.Max(1, vw), 0, 100);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left) return;
        var pt = e.Location;
        if (rSeek.Contains(pt) || new Rectangle(rSeek.X, rSeek.Y - S(6), rSeek.Width, rSeek.Height + S(12)).Contains(pt)) { dragWhat = 1; SeekAt(pt.X); return; }
        if (rVolume.Contains(pt)) { dragWhat = 2; VolumeAt(pt.X); return; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragWhat == 1 && e.Button == MouseButtons.Left) { SeekAt(e.X); return; }
        if (dragWhat == 2 && e.Button == MouseButtons.Left) { VolumeAt(e.X); return; }
        int r = RowAtPoint(e.Location);
        int hn = r < 0 ? -1 : Visible().IndexOf(r);
        if (hn != hoverRow) { hoverRow = hn; Invalidate(); }
        bool hand = r >= 0 || new[] { rPrev, rPlay, rNext, rRepeat, rShuffle, rSpeaker, rVolume, rSeek, rAll, rUp, rDown, rAdd, rDel }.Any(x => x.Contains(e.Location));
        Cursor = hand ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverRow = -1; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!rList.Contains(e.Location)) return;
        scroll = Math.Clamp(scroll - Math.Sign(e.Delta) * RowH, 0, MaxScroll(Visible().Count));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragWhat != 0) { dragWhat = 0; return; }
        if (e.Button != MouseButtons.Left) return;
        var pt = e.Location;
        var pl = BgmPlayer.Playlist;
        if (rPrev.Contains(pt)) { if (!BgmPlayer.Active) { if (pl.Count > 0) BgmPlayer.Start(BgmPlayer.ResumeIndex); } BgmPlayer.Previous(); }
        else if (rPlay.Contains(pt)) { if (!BgmPlayer.Toggle()) AddSongs(); }
        else if (rNext.Contains(pt)) { if (!BgmPlayer.Active) { if (pl.Count > 0) BgmPlayer.Start(BgmPlayer.ResumeIndex); } else BgmPlayer.Next(); }
        else if (rRepeat.Contains(pt)) BgmPlayer.Mode = BgmPlayer.Mode == BgmMode.Single ? BgmMode.Sequential : BgmMode.Single;
        else if (rShuffle.Contains(pt)) BgmPlayer.Mode = BgmPlayer.Mode == BgmMode.Shuffle ? BgmMode.Sequential : BgmMode.Shuffle;
        else if (rSpeaker.Contains(pt)) { if (BgmPlayer.Volume > 0) { savedVolume = BgmPlayer.Volume; BgmPlayer.Volume = 0; } else BgmPlayer.Volume = Math.Max(10, savedVolume); }
        else if (rAll.Contains(pt)) { var vis = Visible(); if (vis.All(checkedRows.Contains)) foreach (var i in vis) checkedRows.Remove(i); else foreach (var i in vis) checkedRows.Add(i); }
        else if (rUp.Contains(pt)) MoveSelected(-1);
        else if (rDown.Contains(pt)) MoveSelected(1);
        else if (rAdd.Contains(pt)) AddSongs();
        else if (rDel.Contains(pt)) DeleteSongs();
        else
        {
            int r = RowAtPoint(pt);
            if (r >= 0)
            {
                int n = Visible().IndexOf(r);
                var box = new Rectangle(S(16) - S(6), rList.Y + n * RowH - scroll, S(18) + S(12), RowH);
                if (box.Contains(pt)) { if (!checkedRows.Remove(r)) checkedRows.Add(r); }
                else selected = r;
            }
        }
        Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        int r = RowAtPoint(e.Location);
        if (r >= 0 && e.X > S(16) + S(18) + S(8)) { selected = r; BgmPlayer.PlayIndex(r); }
    }

    private void MoveSelected(int delta)
    {
        if (selected < 0) return;
        int to = selected + delta;
        if (to < 0 || to >= BgmPlayer.Playlist.Count) return;
        bool a = checkedRows.Contains(selected), b = checkedRows.Contains(to);
        BgmPlayer.Move(selected, delta);
        checkedRows.Remove(selected); checkedRows.Remove(to);
        if (a) checkedRows.Add(to); if (b) checkedRows.Add(selected);
        selected = to;
    }

    private void AddSongs()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "배경음악 곡 추가", Multiselect = true,
            Filter = "음악 (" + string.Join(";", BgmPlayer.Extensions.Select(x => "*" + x)) + ")|" + string.Join(";", BgmPlayer.Extensions.Select(x => "*" + x)) + "|모든 파일|*.*",
        };
        if (dlg.ShowDialogOver(FindForm()) == DialogResult.OK) BgmPlayer.Add(dlg.FileNames);
    }

    private void DeleteSongs()
    {
        var targets = checkedRows.Count > 0 ? checkedRows.OrderByDescending(i => i).ToList() : selected >= 0 ? new List<int> { selected } : new List<int>();
        if (targets.Count == 0) return;
        foreach (int i in targets) BgmPlayer.RemoveAt(i);
        checkedRows.Clear(); selected = -1;
    }
}
