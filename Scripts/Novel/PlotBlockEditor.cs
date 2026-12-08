using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 블록 편집 칸(플롯 보드 오른쪽에 위아래 끝까지 떠 있다). 맨 위 줄은 고정: 왼쪽 »(닫기) · 오른쪽 ⋯(삭제하기 · 복제하기).
/// 그 아래(파트 이름 · 제목 · 내용 · 위키 문서 · 에피소드)는 칸 크기는 그대로 두고 안에서만 위아래로 움직인다(휠 · 얇은 스크롤 막대).
/// </summary>
internal sealed class PlotBlockEditor : Panel
{
    private readonly string novelDir;
    private LibraryPalette palette = LibraryPalette.From(Themes.All[0]);
    private PlotBlock? block;
    private bool loading;

    private readonly Panel viewport = new();          // 움직이는 내용을 잘라 보이는 창
    private readonly ThinScrollBar bar = new();
    private int scrollY;
    private int contentH;

    private readonly Label partLabel = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TextBox title = new() { BorderStyle = BorderStyle.None };
    private readonly Label contentLabel = new() { Text = "내용", AutoSize = false, TextAlign = ContentAlignment.BottomLeft };
    private readonly Panel contentHost = new();
    private readonly TextBox content = new() { BorderStyle = BorderStyle.None, Multiline = true, WordWrap = true, ScrollBars = ScrollBars.None, PlaceholderText = "내용을 입력하세요..." };
    private readonly Label wikiLabel = new() { Text = "위키 문서", AutoSize = false, TextAlign = ContentAlignment.BottomLeft };
    private readonly Label epLabel = new() { Text = "에피소드", AutoSize = false, TextAlign = ContentAlignment.BottomLeft };
    private readonly PlotLinkField wikiField, epField;
    private Rectangle closeRect, moreRect;  // 왼쪽 위 »(닫기) · 오른쪽 위 ⋯
    private int hot;                        // 1 = », 2 = ⋯
    private readonly Dictionary<string, Bitmap?> photos = new(StringComparer.OrdinalIgnoreCase);

    public event Action? BlockChanged;
    public event Action? CloseRequested;
    /// <summary>⋯을 눌렀다(블록, 메뉴를 띄울 화면 좌표).</summary>
    public event Action<PlotBlock, Point>? MenuRequested;
    /// <summary>위키 문서의 대분류 이름을 알려 준다(위키 칸에서 이름 옆에 보인다).</summary>
    public Func<string, string>? CategoryOf;

    public PlotBlockEditor(string novelDir)
    {
        this.novelDir = novelDir;
        DoubleBuffered = true;
        string ff = NovelStore.UiFontFamily;
        partLabel.Font = new Font(ff, 8.5f);
        title.Font = new Font(ff, 13f, FontStyle.Bold);
        title.PlaceholderText = "제목";
        foreach (var l in new[] { contentLabel, wikiLabel, epLabel }) l.Font = new Font(ff, 8.5f, FontStyle.Bold);
        content.Font = new Font(ff, 9.5f);
        wikiField = new PlotLinkField(this, true);
        epField = new PlotLinkField(this, false);
        contentHost.Controls.Add(content);
        contentHost.Paint += (_, e) => DrawFieldBox(e.Graphics, contentHost.ClientRectangle);
        contentHost.Resize += (_, _) => { content.SetBounds(S(10), S(8), Math.Max(10, contentHost.Width - S(20)), Math.Max(10, contentHost.Height - S(16))); contentHost.Invalidate(); };
        contentHost.Click += (_, _) => content.Focus();
        viewport.Controls.AddRange(new Control[] { partLabel, title, contentLabel, contentHost, wikiLabel, wikiField, epLabel, epField });
        viewport.Paint += (_, e) => DrawPartArrow(e.Graphics);
        Controls.Add(viewport);
        Controls.Add(bar);
        bar.Scrolled += v => { scrollY = v; PerformLayout(); };
        title.TextChanged += (_, _) => { if (!loading && block != null) { block.Title = title.Text; BlockChanged?.Invoke(); } };
        content.TextChanged += (_, _) => { if (!loading && block != null) { block.Content = content.Text.Replace("\r\n", "\n"); BlockChanged?.Invoke(); } PerformLayout(); };
        title.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; content.Focus(); } else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseRequested?.Invoke(); } };
        content.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseRequested?.Invoke(); } };
        // 휠: 어디 위에서 굴려도 편집 칸 안이 움직인다(내용 칸이 제 스크롤을 가졌을 때만 내용 칸이 먼저)
        foreach (var c in new Control[] { viewport, partLabel, title, contentLabel, contentHost, wikiLabel, epLabel, bar }) c.MouseWheel += (_, e) => Wheel(e.Delta);
        content.MouseWheel += (_, e) => { if (content.ScrollBars == ScrollBars.None) Wheel(e.Delta); };
        Disposed += (_, _) => { foreach (var b in photos.Values) b?.Dispose(); };
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    internal string NovelDir => novelDir;
    internal LibraryPalette Palette => palette;
    internal Color FieldBack => Themes.Blend(palette.Main, palette.Fore, 0.03f);

    public void ApplyTheme(LibraryPalette p)
    {
        palette = p;
        BackColor = viewport.BackColor = p.Main;
        partLabel.BackColor = contentLabel.BackColor = wikiLabel.BackColor = epLabel.BackColor = p.Main;
        partLabel.ForeColor = p.Dim;
        contentLabel.ForeColor = wikiLabel.ForeColor = epLabel.ForeColor = p.Fore;
        title.BackColor = p.Main; title.ForeColor = p.Fore;
        contentHost.BackColor = p.Main;
        content.BackColor = FieldBack; content.ForeColor = p.Fore;
        bar.SetPalette(p);
        wikiField.ApplyTheme(); epField.ApplyTheme();
        Invalidate(true);
    }

    internal void DrawFieldBox(Graphics g, Rectangle r)
    {
        g.Clear(palette.Main);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = LibraryPalette.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1.5f, r.Height - 1.5f), S(6));
        using (var b = new SolidBrush(FieldBack)) g.FillPath(b, path);
        using (var pen = new Pen(palette.Line)) g.DrawPath(pen, path);
    }

    /// <summary>위키 문서 사진(동그라미) · 없으면 첫 글자. 에피소드는 문서 아이콘.</summary>
    internal void DrawDocIcon(Graphics g, Rectangle r, string full, bool wiki)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (!wiki)
        {
            using var icon = PurpleIcons.Document(Math.Min(r.Width, S(16)), palette.Dim);
            g.DrawImage(icon, r.X + (r.Width - icon.Width) / 2, r.Y + (r.Height - icon.Height) / 2);
            return;
        }
        if (!photos.TryGetValue(full, out var bmp)) photos[full] = bmp = File.Exists(full) ? WikiStore.LoadPhoto(full) : null;
        if (bmp != null)
        {
            using var gp = new GraphicsPath();
            gp.AddEllipse(r);
            var old = g.Clip;
            g.SetClip(gp, CombineMode.Intersect);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(bmp, r);
            g.Clip = old;
            return;
        }
        using (var b = new SolidBrush(Themes.Blend(palette.Main, palette.Accent, 0.3f))) g.FillEllipse(b, r);
        string label = Path.GetFileNameWithoutExtension(full);
        using var f = new Font(NovelStore.UiFontFamily, 7.5f, FontStyle.Bold);
        TextRenderer.DrawText(g, label.Length > 0 ? label[..1] : "?", f, r, palette.Fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    public void Show(PlotPart part, PlotBlock b)
    {
        bool same = block == b;
        block = b;
        loading = true;
        partLabel.Text = part.Name.Length > 0 ? part.Name : "이름 없음"; // 앞의 꺾인 화살표는 viewport가 그린다
        if (!same) { title.Text = b.Title; content.Text = b.Content.Replace("\n", "\r\n"); scrollY = 0; }
        loading = false;
        wikiField.SetItems(b.Wiki);
        epField.SetItems(b.Episodes);
        Visible = true;
        PerformLayout();
        viewport.Invalidate();
        if (!same && b.Title == "새 블록" && b.Content.Length == 0) { title.Focus(); title.SelectAll(); } // 새로 만든 블록: 제목부터 바로 고치게
    }

    public void Reset() { block = null; wikiField.Collapse(); epField.Collapse(); Visible = false; }

    internal void LinksChanged() { PerformLayout(); BlockChanged?.Invoke(); }
    internal void FieldResized(Control field) { PerformLayout(); ScrollIntoView(field); }
    internal void Wheel(int delta) => ScrollTo(scrollY - Math.Sign(delta) * S(60));

    private void ScrollTo(int y)
    {
        int max = Math.Max(0, contentH - viewport.Height);
        y = Math.Clamp(y, 0, max);
        if (y == scrollY) return;
        scrollY = y;
        PerformLayout();
    }

    /// <summary>펼친 칸의 아래쪽이 잘리면 보이게 내린다.</summary>
    private void ScrollIntoView(Control c)
    {
        int bottom = c.Bottom + scrollY + S(12);
        if (bottom > scrollY + viewport.Height) ScrollTo(bottom - viewport.Height);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        // 네 귀퉁이를 모두 둥글게: 칸 모양 자체를 둥근 네모로 자른다
        if (Width > 0 && Height > 0)
        {
            using var path = LibraryPalette.Rounded(new RectangleF(0, 0, Width, Height), S(8));
            Region = new Region(path);
        }
        Invalidate();
    }

    private int HeadH => S(44);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (wikiField == null || epField == null) return; // 만드는 중(글꼴을 정할 때도 불린다)
        closeRect = new Rectangle(S(10), S(10), S(26), S(26));
        moreRect = new Rectangle(Width - S(36), S(10), S(26), S(26));
        int barW = S(8);
        viewport.SetBounds(1, HeadH, Math.Max(10, Width - 2 - S(14)), Math.Max(10, Height - HeadH - S(10)));
        bar.SetBounds(Width - S(4) - barW - S(2), HeadH, barW, viewport.Height);

        int pad = S(15), w = Math.Max(S(100), viewport.Width - pad - S(2));
        int th = TextHeight(content.Text) + S(18);
        int ch = Math.Clamp(th, S(90), S(260)); // 내용 칸은 글에 맞춰 늘다가, 넘치면 제 스크롤
        var bars = th > S(260) ? ScrollBars.Vertical : ScrollBars.None;
        if (content.ScrollBars != bars) content.ScrollBars = bars;

        // 높이를 먼저 재고(내용 전체 높이), 내린 만큼 위로 놓는다
        int Measure()
        {
            int y = 0;
            y += S(22); y += title.Font.Height + S(4) + S(16);
            y += S(24) + ch + S(16);
            y += S(24) + wikiField.WantHeight + S(16);
            y += S(24) + epField.WantHeight + S(20);
            return y;
        }
        contentH = Measure();
        scrollY = Math.Clamp(scrollY, 0, Math.Max(0, contentH - viewport.Height));
        int yy = -scrollY;
        partLabel.SetBounds(pad + S(18), yy, w - S(18), S(20)); yy += S(22);
        title.SetBounds(pad, yy, w, title.Font.Height + S(4)); yy += title.Height + S(16);
        contentLabel.SetBounds(pad, yy, w, S(20)); yy += S(24);
        contentHost.SetBounds(pad, yy, w, ch); yy += contentHost.Height + S(16);
        wikiLabel.SetBounds(pad, yy, w, S(20)); yy += S(24);
        wikiField.SetBounds(pad, yy, w, wikiField.WantHeight); yy += wikiField.Height + S(16);
        epLabel.SetBounds(pad, yy, w, S(20)); yy += S(24);
        epField.SetBounds(pad, yy, w, epField.WantHeight);
        bar.Set(contentH, viewport.Height, scrollY);
        viewport.Invalidate();
    }

    /// <summary>내용 칸에 글이 차지하는 높이(내용 칸 높이를 글에 맞춰 늘린다).</summary>
    private int TextHeight(string s) => TextRenderer.MeasureText(s.Length > 0 ? s : " ", content.Font, new Size(Math.Max(10, content.Width > 10 ? content.Width : Width - S(60)), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Wheel(e.Delta); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var border = new Pen(palette.Line)) using (var path = LibraryPalette.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(8))) g.DrawPath(border, path);
        foreach (var (r, n) in new[] { (closeRect, 1), (moreRect, 2) })
            if (hot == n) using (var hb = new SolidBrush(Themes.Blend(palette.Main, palette.Fore, 0.08f))) using (var hp = LibraryPalette.Rounded(r, S(5))) g.FillPath(hb, hp);
        float px = Math.Max(1.2f, DeviceDpi / 96f * 1.3f);
        using var pen = new Pen(palette.Dim, px) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        // » : 편집 칸 닫기(오른쪽으로 접기)
        float cx = closeRect.X + closeRect.Width / 2f, cy = closeRect.Y + closeRect.Height / 2f, a = S(3);
        foreach (float dx in new[] { -a, a })
            g.DrawLines(pen, new[] { new PointF(cx + dx - a / 1.4f, cy - a * 1.3f), new PointF(cx + dx + a / 1.4f, cy), new PointF(cx + dx - a / 1.4f, cy + a * 1.3f) });
        // ⋯ : 삭제하기 · 복제하기
        float mx = moreRect.X + moreRect.Width / 2f, my = moreRect.Y + moreRect.Height / 2f, d = Math.Max(2.4f, S(3)), step = S(5);
        using (var db = new SolidBrush(palette.Dim)) for (int i = -1; i <= 1; i++) g.FillEllipse(db, mx + i * step - d / 2, my - d / 2, d, d);
    }

    /// <summary>파트 이름 앞의 꺾인 화살표(오른쪽 아래에서 왼쪽으로 와 위로 꺾인다): 이 블록이 들어 있는 파트.</summary>
    private void DrawPartArrow(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(palette.Dim, Math.Max(1.2f, DeviceDpi / 96f * 1.3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var pl = partLabel.Bounds;
        float ax = pl.X - S(12), top = pl.Y + pl.Height / 2f - S(5), bottom = pl.Y + pl.Height / 2f + S(4), right = ax + S(7), h = S(3);
        g.DrawLines(pen, new[] { new PointF(right, bottom), new PointF(ax, bottom), new PointF(ax, top) });
        g.DrawLines(pen, new[] { new PointF(ax - h, top + h), new PointF(ax, top), new PointF(ax + h, top + h) });
    }

    private int HotAt(Point pt) => closeRect.Contains(pt) ? 1 : moreRect.Contains(pt) ? 2 : 0;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = HotAt(e.Location);
        if (h != hot) { hot = h; Cursor = h != 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hot != 0) { hot = 0; Invalidate(); } }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        int h = HotAt(e.Location);
        if (h == 1) CloseRequested?.Invoke();
        else if (h == 2 && block != null) MenuRequested?.Invoke(block, PointToScreen(new Point(moreRect.Right, moreRect.Bottom)));
    }
}

/// <summary>편집 칸의 얇은 세로 스크롤 막대: 바탕 없이 둥근 손잡이만(마우스를 올리면 진해진다). 끌거나 빈 곳을 누르면 움직인다.</summary>
internal sealed class ThinScrollBar : Control
{
    private LibraryPalette palette = LibraryPalette.From(Themes.All[0]);
    private int total, page, value;
    private bool hover, drag;
    private int dragFrom, dragValue;
    public event Action<int>? Scrolled;

    public ThinScrollBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    public void SetPalette(LibraryPalette p) { palette = p; BackColor = p.Main; Invalidate(); }

    public void Set(int total, int page, int value)
    {
        this.total = total; this.page = page; this.value = value;
        Visible = total > page;
        Invalidate();
    }

    private Rectangle Thumb()
    {
        if (total <= page || total <= 0) return Rectangle.Empty;
        int h = Math.Max(Width * 3, Height * page / total);
        int y = (int)((Height - h) * (value / (double)Math.Max(1, total - page)));
        return new Rectangle(0, y, Width, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(palette.Main);
        var t = Thumb();
        if (t.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float w = hover || drag ? Width : Width * 0.7f;
        var r = new RectangleF(t.X + (Width - w) / 2f, t.Y, w, t.Height);
        using var b = new SolidBrush(Themes.Blend(palette.Main, palette.Fore, hover || drag ? 0.35f : 0.2f));
        using var path = LibraryPalette.Rounded(r, w / 2f);
        g.FillPath(b, path);
    }

    private void ScrollTo(int v)
    {
        v = Math.Clamp(v, 0, Math.Max(0, total - page));
        if (v == value) return;
        value = v;
        Invalidate();
        Scrolled?.Invoke(v);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var t = Thumb();
        if (t.Contains(e.Location)) { drag = true; dragFrom = e.Y; dragValue = value; Capture = true; }
        else ScrollTo(value + (e.Y < t.Y ? -page : page));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (drag)
        {
            var t = Thumb();
            int room = Math.Max(1, Height - t.Height);
            ScrollTo(dragValue + (int)((e.Y - dragFrom) * (total - page) / (double)room));
        }
        if (!hover) { hover = true; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; Capture = false; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
}

/// <summary>
/// 편집 칸의 위키 문서 · 에피소드 칸. 이어 둔 문서들이 줄로 보이고(오른쪽 ×로 뺀다 — 눌러도 문서로 가지는 않는다),
/// 칸을 누르면 그 자리에서 아래로 펼쳐져 검색칸과 고를 수 있는 문서 목록이 나온다(창을 따로 띄우지 않는다).
/// </summary>
internal sealed class PlotLinkField : Control
{
    private readonly PlotBlockEditor owner;
    private readonly bool wiki;
    private List<string> items = new();
    private bool expanded;
    private readonly TextBox search = new() { BorderStyle = BorderStyle.None };
    private List<(string Name, string Full, string Cat)> all = new(), shown = new();
    private int hoverItem = -1, hoverCand = -1, sel = 0;
    private bool hoverX, hoverAdd;
    private const int MaxShown = 60;

    public PlotLinkField(PlotBlockEditor owner, bool wiki)
    {
        this.owner = owner;
        this.wiki = wiki;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false); // 눌러도 검색칸의 포커스를 뺏지 않게
        Font = new Font(NovelStore.UiFontFamily, 9.5f);
        search.Font = Font;
        search.PlaceholderText = wiki ? "위키 문서 검색..." : "에피소드 검색...";
        search.Visible = false;
        Controls.Add(search);
        search.TextChanged += (_, _) => { Filter(); sel = 0; Resized(); };
        search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Down) { sel = Math.Min(shown.Count - 1, sel + 1); e.SuppressKeyPress = true; Invalidate(); }
            else if (e.KeyCode == Keys.Up) { sel = Math.Max(0, sel - 1); e.SuppressKeyPress = true; Invalidate(); }
            else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (sel >= 0 && sel < shown.Count) Pick(sel); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Collapse(); }
        };
        search.LostFocus += (_, _) => BeginInvoke(() => { if (!search.Focused) Collapse(); });
        search.MouseWheel += (_, e) => owner.Wheel(e.Delta);
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    private int RowH => S(30);
    private int ItemsH => items.Count * RowH;
    private int SearchTop => S(4) + ItemsH;
    private int CandTop => SearchTop + S(40);

    public int WantHeight =>
        expanded ? CandTop + Math.Max(1, shown.Count) * RowH + S(6)
        : items.Count == 0 ? S(38) : S(4) + ItemsH + S(30);

    public void ApplyTheme()
    {
        search.BackColor = owner.FieldBack;
        search.ForeColor = owner.Palette.Fore;
        Invalidate();
    }

    public void SetItems(List<string> list) { items = list; if (expanded) { Load(); Filter(); } LayoutSearch(); Invalidate(); }

    private void Resized() { LayoutSearch(); owner.FieldResized(this); Invalidate(); } // 이은 문서가 늘고 줄면 검색칸 자리도 따라 옮긴다

    private void Expand()
    {
        if (expanded) return;
        expanded = true;
        Load();
        search.Text = "";
        Filter();
        sel = 0;
        search.Visible = true;
        LayoutSearch();
        Resized();
        search.Focus();
    }

    public void Collapse()
    {
        if (!expanded) return;
        expanded = false;
        search.Visible = false;
        hoverCand = -1;
        Resized();
    }

    /// <summary>고를 수 있는 문서(이미 이은 것은 뺀다).</summary>
    private void Load()
    {
        string dir = owner.NovelDir;
        all = new();
        try
        {
            if (wiki) foreach (var w in WikiStore.List(dir)) all.Add((w.Title, Path.GetFullPath(w.Path), WikiCategory.Find(w.Category).Label));
            else foreach (var ep in NovelStore.Episodes(dir)) all.Add((Path.GetFileNameWithoutExtension(ep), Path.GetFullPath(ep), ""));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var have = new HashSet<string>(items, StringComparer.OrdinalIgnoreCase);
        all = all.Where(a => !have.Contains(PlotBoardStore.ToRel(dir, a.Full))).ToList();
    }

    private void Filter()
    {
        string q = search.Text.Trim();
        shown = all.Where(a => q.Length == 0 || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || a.Cat.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(MaxShown).ToList();
        if (sel >= shown.Count) sel = Math.Max(0, shown.Count - 1);
    }

    private void Pick(int i)
    {
        items.Add(PlotBoardStore.ToRel(owner.NovelDir, shown[i].Full));
        Load();
        Filter();
        owner.LinksChanged();
        Resized();
        search.Focus();
    }

    private void LayoutSearch() => search.SetBounds(S(14), SearchTop + (S(36) - search.Height) / 2 + S(2), Math.Max(10, Width - S(28)), search.Height);

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutSearch(); }

    private Rectangle ItemRow(int i) => new(S(4), S(4) + i * RowH, Width - S(8), RowH);
    private Rectangle XRect(int i) { var r = ItemRow(i); return new Rectangle(r.Right - S(26), r.Y + (r.Height - S(22)) / 2, S(22), S(22)); }
    private Rectangle AddRow => new(S(4), S(4) + ItemsH, Width - S(8), S(26));
    private Rectangle CandRow(int i) => new(S(4), CandTop + i * RowH, Width - S(8), RowH);

    private const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    /// <summary>한 줄: 아이콘(위키는 사진 동그라미, 에피소드는 문서) · 이름 · (위키면) 흐린 대분류.</summary>
    private void DrawDocRow(Graphics g, Rectangle r, string full, string name, string cat, bool exists, int rightPad)
    {
        var p = owner.Palette;
        var icon = new Rectangle(r.X + S(8), r.Y + (r.Height - S(20)) / 2, S(20), S(20));
        owner.DrawDocIcon(g, icon, full, wiki);
        var nr = new Rectangle(icon.Right + S(8), r.Y, Math.Max(0, r.Right - rightPad - icon.Right - S(8)), r.Height);
        using var f = exists ? null : new Font(Font, FontStyle.Strikeout);
        int nw = Math.Min(nr.Width, TextRenderer.MeasureText(name, f ?? Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + S(2));
        TextRenderer.DrawText(g, name, f ?? Font, new Rectangle(nr.X, nr.Y, nw, nr.Height), exists ? p.Fore : p.Dim, Flags);
        if (cat.Length > 0 && nr.Width - nw > S(30))
        {
            using var cf = new Font(Font.FontFamily, Font.SizeInPoints * 0.88f);
            TextRenderer.DrawText(g, cat, cf, new Rectangle(nr.X + nw + S(6), nr.Y, nr.Width - nw - S(6), nr.Height), p.Dim, Flags);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var p = owner.Palette;
        owner.DrawFieldBox(g, ClientRectangle);
        if (!expanded && items.Count == 0) { TextRenderer.DrawText(g, "비어 있음", Font, new Rectangle(S(14), 0, Width - S(28), Height), p.Dim, Flags); return; }
        for (int i = 0; i < items.Count; i++)
        {
            var r = ItemRow(i);
            string full = PlotBoardStore.ToFull(owner.NovelDir, items[i]);
            string cat = wiki ? owner.CategoryOf?.Invoke(full) ?? "" : "";
            DrawDocRow(g, r, full, Path.GetFileNameWithoutExtension(full), cat, File.Exists(full), S(30));
            if (hoverItem == i)
            {
                var xr = XRect(i);
                if (hoverX) using (var hb = new SolidBrush(Themes.Blend(owner.FieldBack, p.Fore, 0.1f))) using (var hp = LibraryPalette.Rounded(xr, S(5))) g.FillPath(hb, hp);
                using var xp = new Pen(p.Dim, Math.Max(1.2f, DeviceDpi / 96f * 1.2f));
                Shapes.Cross(g, xp, xr.X + xr.Width / 2f, xr.Y + xr.Height / 2f, S(4));
            }
        }
        if (!expanded)
        {
            var ar = AddRow;
            TextRenderer.DrawText(g, wiki ? "+  위키 문서 잇기" : "+  에피소드 잇기", Font, new Rectangle(ar.X + S(10), ar.Y, ar.Width - S(20), ar.Height), hoverAdd ? p.Fore : p.Dim, Flags);
            return;
        }
        // 펼친 모양: 검색칸(TextBox) 아래 구분선, 그 아래 고를 수 있는 문서들
        using (var lp = new Pen(p.Line))
        {
            if (items.Count > 0) g.DrawLine(lp, S(10), SearchTop, Width - S(10), SearchTop);
            g.DrawLine(lp, 0, CandTop - S(4), Width, CandTop - S(4));
        }
        if (shown.Count == 0)
        {
            TextRenderer.DrawText(g, all.Count == 0 ? (wiki ? "이을 위키 문서가 없어요" : "이을 에피소드가 없어요") : "맞는 문서가 없어요", Font, new Rectangle(S(14), CandTop, Width - S(28), RowH), p.Dim, Flags);
            return;
        }
        for (int i = 0; i < shown.Count; i++)
        {
            var r = CandRow(i);
            if (i == hoverCand || (hoverCand < 0 && i == sel))
                using (var hb = new SolidBrush(Themes.Blend(owner.FieldBack, p.Fore, 0.06f))) using (var hp = LibraryPalette.Rounded(r, S(5))) g.FillPath(hb, hp);
            DrawDocRow(g, r, shown[i].Full, shown[i].Name, shown[i].Cat, true, S(8));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hi = -1, hc = -1; bool hx = false, ha = false;
        for (int i = 0; i < items.Count; i++) if (ItemRow(i).Contains(e.Location)) { hi = i; hx = XRect(i).Contains(e.Location); }
        if (expanded) { for (int i = 0; i < shown.Count; i++) if (CandRow(i).Contains(e.Location)) hc = i; }
        else ha = hi < 0;
        if (hi != hoverItem || hx != hoverX || hc != hoverCand || ha != hoverAdd) { hoverItem = hi; hoverX = hx; hoverCand = hc; hoverAdd = ha; Invalidate(); }
        Cursor = hx || hc >= 0 || (!expanded && hi < 0) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverItem = hoverCand = -1; hoverX = hoverAdd = false; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); owner.Wheel(e.Delta); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        for (int i = 0; i < items.Count; i++)
        {
            if (!ItemRow(i).Contains(e.Location)) continue;
            if (XRect(i).Contains(e.Location)) { items.RemoveAt(i); hoverItem = -1; if (expanded) { Load(); Filter(); } owner.LinksChanged(); Resized(); }
            return; // 이어 둔 문서를 눌러도 그 문서로 가지 않는다
        }
        if (expanded)
        {
            for (int i = 0; i < shown.Count; i++) if (CandRow(i).Contains(e.Location)) { Pick(i); return; }
            search.Focus();
            return;
        }
        Expand();
    }
}
