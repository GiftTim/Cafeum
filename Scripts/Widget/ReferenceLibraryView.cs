using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 도서관(참고 자료의 확장판): 볼트에 있는 모든 작품의 [참고 자료]를 작품별로 모아 보여 준다.
/// 왼쪽은 [전체 · 즐겨찾기 · 안 읽음 · 읽는 중 · 완독 | 작품들], 오른쪽은 표 [제목 · 작품 · 종류 · 진행 · 독서상태 · PIP · ★].
/// 줄을 두 번 누르면(또는 Enter) 그 작품에서 열고(OpenRequested), PIP 단추는 작은 창으로 띄운다(PipRequested).
/// 독서상태 뱃지를 누르면 안 읽음 → 읽는 중 → 완독, ★은 즐겨찾기 켜고 끄기. 둘 다 그 작품의 [참고 자료] 탭과 같은 기록(작품 폴더의 .cafeum.json)이다.
/// </summary>
internal sealed class ReferenceLibraryView : Control
{
    private sealed record Item(string Path, string NovelDir, string Novel, string Name, string Kind, long Size, string State, bool Fav, double Progress);

    private LibraryPalette? p;
    private string vault = "";
    private List<Item> items = new();
    private List<(string Dir, string Title, int Count)> novels = new();
    private string filter = "all", query = "";
    private string? selectedPath;
    private int offset, sideOff, hoverRow = -1, hoverSide = -1, hoverPart;
    private ContextMenuStrip? menu;

    private const int PartState = 1, PartPip = 2, PartStar = 3;
    private static readonly string[] States = RefList.StateNames;

    public event Action<string>? OpenRequested, PipRequested;

    public ReferenceLibraryView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Font = new Font(NovelStore.UiFontFamily, 10f);
        TabStop = true;
        Disposed += (_, _) => menu?.Dispose();
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public void SetPalette(LibraryPalette pal) { p = pal; BackColor = pal.Main; Invalidate(); }

    // ───────── 자료 ─────────

    public void SetVault(string vaultPath) { vault = vaultPath; Reload(); }

    /// <summary>모든 작품의 [참고 자료]를 다시 읽는다(독서상태 · 즐겨찾기 · 읽은 진행률 포함). 보던 항목과 자리는 되도록 그대로 둔다.</summary>
    public void Reload()
    {
        var list = new List<Item>();
        var nv = new List<(string, string, int)>();
        if (vault.Length > 0)
        {
            foreach (var dir in NovelStore.ListNovels(vault).OrderBy(d => Path.GetFileName(d), NaturalStringComparer.Instance))
            {
                var refs = NovelStore.References(dir);
                if (refs.Count == 0) continue;
                var meta = NovelStore.LoadMeta(dir);
                string title = Path.GetFileName(dir.TrimEnd('\\', '/'));
                foreach (var f in refs)
                {
                    string name = Path.GetFileName(f);
                    string state = meta.RefStatus != null && meta.RefStatus.TryGetValue(name, out var s) && States.Contains(s) ? s : States[0];
                    bool fav = meta.RefFavorites?.Contains(name) == true;
                    long size = 0; try { size = new FileInfo(f).Length; } catch { }
                    double prog = AppShared.Library.Find(f)?.Progress ?? 0;
                    list.Add(new Item(f, dir, title, name, RefList.Kind(f), size, state, fav, prog));
                }
                nv.Add((dir, title, refs.Count));
            }
        }
        items = list;
        novels = nv;
        if (filter.StartsWith("n:", StringComparison.Ordinal) && !novels.Any(n => SameDir(n.Dir, filter[2..]))) filter = "all"; // 참고 자료가 없어진 작품이면 전체로
        if (selectedPath != null && !items.Any(i => SamePath(i.Path, selectedPath))) selectedPath = null;
        ClampOffset();
        Invalidate();
    }

    public void SetQuery(string q) { q = q.Trim(); if (q == query) return; query = q; offset = 0; Invalidate(); }

    private static bool SameDir(string? a, string? b) => a != null && b != null && string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    private static bool SamePath(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private List<(string Key, string Label, string Glyph, bool Gap)> Side()
    {
        var l = new List<(string, string, string, bool)>
        {
            ("all", "전체", "", false), ("fav", "즐겨찾기", "", false),
            ("unread", States[0], "", false), ("reading", States[1], "", false), ("done", States[2], "", false),
        };
        bool first = true;
        foreach (var n in novels) { l.Add(("n:" + n.Dir, n.Title, "", first)); first = false; }
        return l;
    }

    private bool InFilter(Item i, string f) => f switch
    {
        "fav" => i.Fav,
        "unread" => i.State == States[0],
        "reading" => i.State == States[1],
        "done" => i.State == States[2],
        _ when f.StartsWith("n:", StringComparison.Ordinal) => SameDir(i.NovelDir, f[2..]),
        _ => true,
    };

    private int CountOf(string f) => items.Count(i => InFilter(i, f));

    private List<Item> Rows() => items.Where(i => InFilter(i, filter) &&
        (query.Length == 0 || i.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || i.Novel.Contains(query, StringComparison.CurrentCultureIgnoreCase))).ToList();

    private void Replace(Item old, Item now)
    {
        int at = items.FindIndex(i => SamePath(i.Path, old.Path));
        if (at >= 0) items[at] = now;
        Invalidate();
    }

    // ───────── 일 ─────────

    private void CycleState(Item it)
    {
        string next = States[(Array.IndexOf(States, it.State) + 1) % States.Length];
        SetState(it, next);
    }

    private void SetState(Item it, string state)
    {
        NovelStore.SaveRefState(it.NovelDir, it.Name, state);
        Replace(it, it with { State = state });
    }

    private void ToggleFav(Item it)
    {
        NovelStore.ToggleRefFavorite(it.NovelDir, it.Name);
        Replace(it, it with { Fav = !it.Fav });
    }

    private void Open(Item it) { if (File.Exists(it.Path)) OpenRequested?.Invoke(it.Path); else Reload(); }
    private void Pip(Item it) { if (File.Exists(it.Path)) PipRequested?.Invoke(it.Path); else Reload(); }

    private static void ShowInExplorer(Item it)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{it.Path}\""); }
        catch (Exception ex) { AppLog.Write("탐색기에서 참고 자료를 보여 주지 못했어요", ex); }
    }

    // ───────── 자리 ─────────

    private int SideW => S(210);
    private int Gap => S(16);
    private int HeaderH => S(40);
    private int RowH => S(46);
    private Rectangle TableRect => new(SideW + Gap, 0, Math.Max(S(120), Width - SideW - Gap - S(16)), Math.Max(10, Height));

    private sealed record Cols(int Star, int Pip, int State, int Progress, int Kind, int Novel, int TitleW, int TitleX);

    /// <summary>표의 열 자리(오른쪽 끝에서부터). 좁으면 종류 → 진행 → 작품 순서로 뺀다.</summary>
    private Cols ColumnsFor(Rectangle tr)
    {
        int wStar = S(46), wPip = S(46), wState = S(96), wProg = S(64), wKind = S(84), wNovel = S(150), titleMin = S(180);
        int fixedW = wStar + wPip + wState;
        bool kind = tr.Width - fixedW - wProg - wKind - wNovel >= titleMin, prog = kind || tr.Width - fixedW - wProg - wNovel >= titleMin, novel = prog || tr.Width - fixedW - wNovel >= titleMin;
        int x = tr.Right;
        int star = x -= wStar, pip = x -= wPip, state = x -= wState;
        int progress = prog ? (x -= wProg) : -1;
        int kindX = kind ? (x -= wKind) : -1;
        int novelX = novel ? (x -= wNovel) : -1;
        int titleX = tr.X + S(16);
        return new Cols(star, pip, state, progress, kindX, novelX, Math.Max(10, x - titleX - S(12)), titleX);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); ClampOffset(); }

    private void ClampOffset()
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, Rows().Count * RowH - (Height - HeaderH)));
        sideOff = Math.Clamp(sideOff, 0, SideMax);
    }

    private int SideMax => Math.Max(0, SideItemRaw(Side().Count - 1).Bottom + S(16) - Height);
    private Rectangle SideItemRaw(int i)
    {
        var side = Side();
        int gaps = 0;
        for (int k = 0; k <= i && k < side.Count; k++) if (side[k].Gap) gaps++;
        return new Rectangle(S(6), S(8) + i * S(38) + gaps * S(14), SideW - S(12), S(34));
    }
    private Rectangle SideItem(int i) { var r = SideItemRaw(i); r.Y -= sideOff; return r; }
    private int SideAt(Point pt) { int n = Side().Count; for (int i = 0; i < n; i++) if (SideItem(i).Contains(pt)) return i; return -1; }

    private Rectangle RowRect(int i) => new(TableRect.X, HeaderH + i * RowH - offset, TableRect.Width, RowH);

    private int RowAt(Point pt)
    {
        if (!TableRect.Contains(pt) || pt.Y < HeaderH) return -1;
        int i = (pt.Y - HeaderH + offset) / RowH;
        return i >= 0 && i < Rows().Count ? i : -1;
    }

    private int PartAt(Point pt)
    {
        var c = ColumnsFor(TableRect);
        if (pt.X >= c.Star) return PartStar;
        if (pt.X >= c.Pip) return PartPip;
        if (pt.X >= c.State) return PartState;
        return 0;
    }

    // ───────── 입력 ─────────

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int r = RowAt(e.Location), s = SideAt(e.Location), part = r >= 0 ? PartAt(e.Location) : 0;
        if (r != hoverRow || s != hoverSide || part != hoverPart) { hoverRow = r; hoverSide = s; hoverPart = part; Invalidate(); }
        Cursor = r >= 0 || s >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverRow = hoverSide = -1; hoverPart = 0; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.X < SideW) { sideOff -= Math.Sign(e.Delta) * S(38); ClampOffset(); Invalidate(); return; }
        offset -= Math.Sign(e.Delta) * RowH;
        ClampOffset();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int s = SideAt(e.Location);
        if (s >= 0 && e.Button == MouseButtons.Left) { filter = Side()[s].Key; offset = 0; Invalidate(); return; }
        int r = RowAt(e.Location);
        if (r < 0) return;
        var it = Rows()[r];
        selectedPath = it.Path;
        if (e.Button == MouseButtons.Right) { Invalidate(); ShowRowMenu(it); return; }
        if (e.Button != MouseButtons.Left) return;
        switch (PartAt(e.Location))
        {
            case PartState: CycleState(it); break;
            case PartStar: ToggleFav(it); break;
            case PartPip: Pip(it); break;
            default: Invalidate(); break;
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        int r = RowAt(e.Location);
        if (r < 0 || PartAt(e.Location) != 0) return;
        var it = Rows()[r];
        BeginInvoke(() => Open(it));
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var rows = Rows();
        if (rows.Count == 0) return;
        int at = rows.FindIndex(i => SamePath(i.Path, selectedPath));
        if (e.KeyCode == Keys.Enter && at >= 0) { var it = rows[at]; e.Handled = true; BeginInvoke(() => Open(it)); }
        else if (e.KeyCode is Keys.Down or Keys.Up)
        {
            at = Math.Clamp(at + (e.KeyCode == Keys.Down ? 1 : -1), 0, rows.Count - 1);
            selectedPath = rows[at].Path;
            int top = at * RowH, view = Height - HeaderH;
            if (top < offset) offset = top; else if (top + RowH > offset + view) offset = top + RowH - view;
            ClampOffset();
            e.Handled = true;
            Invalidate();
        }
    }

    private void ShowRowMenu(Item it)
    {
        menu?.Dispose();
        var cm = menu = new ContextMenuStrip();
        MenuGuard.Attach(cm);
        cm.Items.Add("열기", null, (_, _) => BeginInvoke(() => Open(it)));
        cm.Items.Add("PIP로 보기", null, (_, _) => BeginInvoke(() => Pip(it)));
        cm.Items.Add("탐색기에서 보기", null, (_, _) => ShowInExplorer(it));
        cm.Items.Add(new ToolStripSeparator());
        var state = new ToolStripMenuItem("독서상태");
        foreach (var st in States) { string s = st; state.DropDownItems.Add(new ToolStripMenuItem(s, null, (_, _) => BeginInvoke(() => SetState(it, s))) { Checked = it.State == s }); }
        cm.Items.Add(state);
        cm.Items.Add(it.Fav ? "즐겨찾기 해제" : "즐겨찾기", null, (_, _) => BeginInvoke(() => ToggleFav(it)));
        cm.Show(Cursor.Position);
    }

    // ───────── 그리기 ─────────

    private static string SizeText(long b) => b >= 1 << 20 ? $"{b / 1048576.0:0.#}MB" : b >= 1 << 10 ? $"{b / 1024.0:0}KB" : $"{b}B";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (p == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const TextFormatFlags F = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        using var icon = new Font(MainForm.IconFontName(), 10.5f);
        using var small = new Font(Font.FontFamily, 9.5f);
        var line = Themes.Blend(p.Main, p.Fore, 0.10f);

        // 왼쪽 목록
        var side = Side();
        g.SetClip(new Rectangle(0, 0, SideW, Height));
        for (int i = 0; i < side.Count; i++)
        {
            var r = SideItem(i);
            bool sel = side[i].Key == filter;
            if (side[i].Gap) using (var pen = new Pen(line)) g.DrawLine(pen, S(14), r.Y - S(8), SideW - S(14), r.Y - S(8));
            if (sel) using (var path = LibraryPalette.Rounded(r, S(8))) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.22f : 0.14f))) g.FillPath(b, path);
            else if (i == hoverSide) using (var path = LibraryPalette.Rounded(r, S(8))) using (var b = new SolidBrush(p.CardHover)) g.FillPath(b, path);
            TextRenderer.DrawText(g, side[i].Glyph, icon, new Rectangle(r.X + S(10), r.Y, S(22), r.Height), sel ? p.Accent : p.Dim, F | TextFormatFlags.HorizontalCenter);
            string cnt = $"({CountOf(side[i].Key)})"; int cw = TextRenderer.MeasureText(g, cnt, Font, Size.Empty, TextFormatFlags.NoPadding).Width + S(4);
            TextRenderer.DrawText(g, side[i].Label, Font, new Rectangle(r.X + S(40), r.Y, Math.Max(10, r.Width - S(46) - cw), r.Height), sel ? p.Accent : p.Fore, F);
            TextRenderer.DrawText(g, cnt, Font, new Rectangle(r.Right - S(6) - cw, r.Y, cw, r.Height), sel ? p.Accent : p.Dim, F | TextFormatFlags.Right);
        }
        if (SideMax > 0)
        {
            int total = SideItemRaw(side.Count - 1).Bottom + S(16);
            int th = Math.Max(S(24), (int)((long)Height * Height / total)), ty = (int)((long)(Height - th) * sideOff / SideMax);
            using var sp = LibraryPalette.Rounded(new Rectangle(SideW - S(6), ty, S(4), th), S(2)); using var sb = new SolidBrush(Themes.Blend(p.Main, p.Fore, 0.22f)); g.FillPath(sb, sp);
        }
        g.ResetClip();

        // 표 머리
        var tr = TableRect;
        var c = ColumnsFor(tr);
        using (var path = LibraryPalette.Rounded(new Rectangle(tr.X, 0, tr.Width, HeaderH), S(8)))
        using (var b = new SolidBrush(Themes.Blend(p.Main, p.Fore, p.Dark ? 0.10f : 0.05f))) g.FillPath(b, path);
        void Head(string t, int x, int w, bool left = false) => TextRenderer.DrawText(g, t, small, new Rectangle(x, 0, w, HeaderH), p.Dim, F | (left ? 0 : TextFormatFlags.HorizontalCenter));
        Head("제목", c.TitleX, c.TitleW, left: true);
        if (c.Novel >= 0) Head("작품", c.Novel, S(150));
        if (c.Kind >= 0) Head("종류", c.Kind, S(84));
        if (c.Progress >= 0) Head("진행", c.Progress, S(64));
        Head("독서상태", c.State, S(96)); Head("PIP", c.Pip, S(46)); Head("★", c.Star, S(46));

        // 표 줄
        var rows = Rows();
        var clip = g.Clip;
        g.SetClip(new Rectangle(tr.X, HeaderH, tr.Width, Math.Max(0, Height - HeaderH)));
        using var stateFont = new Font(Font.FontFamily, 9f);
        for (int i = 0; i < rows.Count; i++)
        {
            var r = RowRect(i);
            if (r.Bottom < HeaderH || r.Y > Height) continue;
            var it = rows[i];
            bool sel = SamePath(it.Path, selectedPath);
            if (sel) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.16f : 0.09f))) g.FillRectangle(b, r);
            else if (i == hoverRow) using (var b = new SolidBrush(p.CardHover)) g.FillRectangle(b, r);
            using (var pen = new Pen(line)) g.DrawLine(pen, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);

            TextRenderer.DrawText(g, NovelStore.ReferenceGlyph(it.Path), icon, new Rectangle(c.TitleX, r.Y, S(22), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Path.GetFileNameWithoutExtension(it.Name), Font, new Rectangle(c.TitleX + S(30), r.Y, Math.Max(10, c.TitleW - S(30)), r.Height), p.Fore, F);
            if (c.Novel >= 0) TextRenderer.DrawText(g, it.Novel, small, new Rectangle(c.Novel, r.Y, S(150) - S(8), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            if (c.Kind >= 0) TextRenderer.DrawText(g, it.Kind + " · " + SizeText(it.Size), small, new Rectangle(c.Kind - S(14), r.Y, S(84) + S(28), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            if (c.Progress >= 0) TextRenderer.DrawText(g, it.Progress > 0.001 ? $"{(int)Math.Round(it.Progress * 100)}%" : "—", small, new Rectangle(c.Progress, r.Y, S(64), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);

            // 독서상태 뱃지(누르면 다음 상태로)
            bool done = it.State == States[2], reading = it.State == States[1];
            int bw = TextRenderer.MeasureText(it.State, stateFont, Size.Empty, TextFormatFlags.NoPadding).Width + S(18), bh = stateFont.Height + S(8);
            var br = new Rectangle(c.State + (S(96) - bw) / 2, r.Y + (r.Height - bh) / 2, bw, bh);
            Color fill = done ? p.AccentSoft : reading ? Themes.Blend(p.Main, p.Accent, p.Dark ? 0.16f : 0.09f) : Themes.Blend(p.Main, p.Fore, 0.06f);
            using (var bp = LibraryPalette.Rounded(br, S(5)))
            {
                using (var bb = new SolidBrush(i == hoverRow && hoverPart == PartState ? Themes.Blend(fill, p.Fore, 0.08f) : fill)) g.FillPath(bb, bp);
                using (var bpen = new Pen(done || reading ? Themes.Blend(p.AccentSoft, p.Accent, 0.5f) : p.Line)) g.DrawPath(bpen, bp);
            }
            TextRenderer.DrawText(g, it.State, stateFont, br, done || reading ? p.Accent : p.Dim, F | TextFormatFlags.HorizontalCenter);

            // PIP · ★
            bool hp = i == hoverRow && hoverPart == PartPip, hs = i == hoverRow && hoverPart == PartStar;
            TextRenderer.DrawText(g, "", icon, new Rectangle(c.Pip, r.Y, S(46), r.Height), hp ? p.Fore : Themes.Blend(p.Main, p.Dim, 0.8f), F | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, it.Fav ? "" : "", icon, new Rectangle(c.Star, r.Y, S(46), r.Height),
                it.Fav ? Color.FromArgb(0xF2, 0xB3, 0x3D) : hs ? p.Fore : Themes.Blend(p.Main, p.Dim, 0.7f), F | TextFormatFlags.HorizontalCenter);
        }
        g.Clip = clip;
        if (rows.Count == 0)
        {
            string msg = items.Count == 0 ? "참고 자료가 아직 없어요.\n작품의 [참고 자료]에 파일을 넣으면 여기에 모여요."
                : query.Length > 0 ? $"'{query}'에 맞는 참고 자료가 없어요." : "이 분류에는 참고 자료가 없어요.";
            TextRenderer.DrawText(g, msg, Font, new Rectangle(tr.X, HeaderH + S(30), tr.Width, S(70)), p.Dim, F & ~TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        }
    }
}
