using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 도서관 화면: 메인 창 왼쪽 메뉴의 [도서관]을 누르면 [내 서재] · [스케줄러]처럼 오른쪽 화면에 바로 나온다(따로 뜨는 창이 아니다).
/// 맨 위 왼쪽에 내 서재의 작품들이 동그라미(표지)로 줄지어 있고(NovelCircleStrip) 오른쪽에 검색칸, 그 밑에 참고 자료 표(ReferenceLibraryView).
/// 동그라미를 누르면 표시가 붙고 그 작품의 참고 자료만, 같은 동그라미를 다시 누르면 표시가 지워지고 전체가 보인다.
/// 표에서 끌어 온 소설 · 그림을 작품 동그라미 위에 놓으면 그 작품에 대여되고(파일이 그 작품의 [참고 자료]로 옮겨지고, 작품에서 지우면 도서관으로 돌아온다),
/// 맨 왼쪽 [도서관](신전) 동그라미 위에 놓으면 반납된다. 그 동그라미를 누르면 도서관 서가만 보인다.
/// </summary>
internal sealed class ReferenceLibraryPage : Panel
{
    private readonly ReferenceLibraryView view = new() { Dock = DockStyle.Fill };
    private readonly NovelCircleStrip strip = new();
    private readonly Panel head = new() { Dock = DockStyle.Top };
    private readonly Panel body = new() { Dock = DockStyle.Fill };
    private readonly Panel searchBox = new();
    private readonly TextBox search = new();
    private readonly PillButton addButton = new("+  추가하기") { Primary = true };
    private LibraryPalette? p;
    private string vault = "";

    /// <summary>줄을 두 번 눌렀다(그 작품에서 연다) / 오른쪽 클릭 메뉴의 [PIP로 보기](작은 창으로 띄운다). 경로는 참고 자료 파일.</summary>
    public event Action<string>? OpenRequested, PipRequested;

    public ReferenceLibraryPage()
    {
        Dock = DockStyle.Fill;
        string ff = NovelStore.UiFontFamily;
        double k = DeviceDpi / 96.0;

        head.Height = (int)(124 * k);
        strip.Location = new Point((int)(24 * k), (int)(12 * k));
        strip.Height = (int)(84 * k);
        searchBox.Height = (int)(40 * k);
        searchBox.Width = (int)(330 * k);
        searchBox.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        search.BorderStyle = BorderStyle.None;
        search.PlaceholderText = "제목 · 작품 검색";
        search.Font = new Font(ff, 10.5f);
        search.SetBounds((int)(38 * k), (int)(11 * k), searchBox.Width - (int)(38 * k) - (int)(14 * k), search.PreferredHeight);
        searchBox.Controls.Add(search);
        searchBox.Paint += PaintSearch;
        searchBox.MouseDown += (_, _) => search.Focus();
        search.GotFocus += (_, _) => searchBox.Invalidate();
        search.LostFocus += (_, _) => searchBox.Invalidate();
        search.TextChanged += (_, _) => view.SetQuery(search.Text);
        addButton.Font = new Font(ff, 10f, FontStyle.Bold);
        var ts = TextRenderer.MeasureText(addButton.Text, addButton.Font, Size.Empty, TextFormatFlags.NoPadding);
        addButton.Size = new Size(ts.Width + (int)(32 * k), ts.Height + (int)(14 * k)); // 글자 크기에 맞춘다
        addButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        addButton.Click += (_, _) => ShowAddMenu();
        head.Controls.Add(strip);
        head.Controls.Add(searchBox);
        head.Controls.Add(addButton);
        head.Resize += (_, _) => LayoutHead();

        body.Padding = new Padding((int)(24 * k), (int)(4 * k), (int)(24 * k), (int)(12 * k));
        body.Controls.Add(view);
        Controls.Add(body);
        Controls.Add(head);
        LayoutHead();

        strip.SelectionChanged += dir => view.SetNovel(dir);
        strip.ItemsDropped += Lend;
        view.OpenRequested += path => OpenRequested?.Invoke(path);
        view.PipRequested += path => PipRequested?.Invoke(path);
    }

    private void LayoutHead()
    {
        double k = DeviceDpi / 96.0;
        searchBox.Location = new Point(head.Width - searchBox.Width - (int)(24 * k), (int)(18 * k));
        addButton.Location = new Point(head.Width - addButton.Width - (int)(24 * k), searchBox.Bottom + (int)(10 * k)); // 검색칸 바로 밑, 오른쪽 끝에 맞춤
        strip.Width = Math.Max(0, searchBox.Left - strip.Left - (int)(16 * k));
    }

    // ───────── 추가하기: 소설 넣기 · 목록 넣기 ─────────

    private void ShowAddMenu()
    {
        var m = new ContextMenuStrip();
        MenuGuard.Attach(m);
        m.Items.Add("소설 넣기 (파일 고르기)", null, (_, _) => BeginInvoke(AddBooks));
        m.Items.Add("목록 넣기 (새 목록 만들기)", null, (_, _) => BeginInvoke(AddList));
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(addButton, new Point(0, addButton.Height + 2));
    }

    /// <summary>소설 · 그림 넣기: 위에서 작품 동그라미를 골랐으면 그 작품의 [참고 자료]에, 아니면 도서관(들어가 있는 목록 · 맨 위)에 복사해 넣는다.</summary>
    private void AddBooks()
    {
        if (vault.Length == 0) return;
        string? novel = strip.Selected == NovelCircleStrip.LibraryKey ? null : strip.Selected;
        using var dlg = new OpenFileDialog
        {
            Title = novel != null ? "소설 넣기 — " + Path.GetFileName(novel.TrimEnd('\\', '/')) : "소설 넣기 — 도서관",
            Multiselect = true,
            Filter = "소설 · 그림 (" + string.Join(";", NovelStore.ReferenceExtensions.Select(e => "*" + e)) + ")|" + string.Join(";", NovelStore.ReferenceExtensions.Select(e => "*" + e)) +
                     "|소설 (*.txt;*.md;*.epub;*.hwp;*.hwpx)|*.txt;*.md;*.markdown;*.epub;*.hwp;*.hwpx|만화 (*.zip;*.cbz)|*.zip;*.cbz|PDF (*.pdf)|*.pdf|이미지|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.webp",
        };
        if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK) return;
        try
        {
            var files = dlg.FileNames.Where(f => NovelStore.ReferenceExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
            if (novel != null) NovelStore.AddReferences(novel, files);
            else LibraryShelf.AddFiles(view.CurrentShelfDir, files);
        }
        catch (Exception ex) { MessageBox.Show(FindForm(), $"넣지 못했어요: {ex.Message}", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        view.Reload();
    }

    /// <summary>목록 넣기: 도서관에 새 목록(폴더)을 만든다. 그 안에 소설 · 그림을 나눠 담는다.</summary>
    private void AddList()
    {
        if (vault.Length == 0) return;
        using var dlg = new NovelInputDialog("새 목록 만들기", "목록 이름", "");
        if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK || dlg.FirstValue.Length == 0) return;
        try { LibraryShelf.CreateList(vault, dlg.FirstValue); }
        catch (Exception ex) { MessageBox.Show(FindForm(), ex.Message, AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        strip.Deselect(); // 목록은 도서관 쪽에 보이니 작품 고름은 풀고 전체를 보여 준다
        view.SetNovel(null);
        view.Reload();
    }

    /// <summary>끌어 온 자료를 작품에 대여한다(파일이 그 작품의 [참고 자료]로 옮겨진다).</summary>
    private void Lend(string novelDir, string[] paths)
    {
        try
        {
            if (novelDir == NovelCircleStrip.LibraryKey) LibraryShelf.ReturnToLibrary(vault, paths); // 도서관 동그라미: 반납
            else LibraryShelf.Lend(novelDir, paths);
        }
        catch (Exception ex) { MessageBox.Show(FindForm(), $"대여 · 반납하지 못했어요: {ex.Message}", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        view.Reload();
    }

    public void SetVault(string vaultPath) { vault = vaultPath; view.SetVault(vaultPath); }

    /// <summary>작품이나 참고 자료가 바뀌었을 수 있어, 화면이 보일 때마다 동그라미와 표를 새로 읽는다.</summary>
    public void Reload()
    {
        strip.SetNovels(vault.Length == 0 ? new List<string>() : NovelStore.ListNovels(vault).OrderBy(d => Path.GetFileName(d), NaturalStringComparer.Instance).ToList());
        view.SetNovel(strip.Selected); // 고른 작품이 없어졌으면 전체로
        view.Reload();
    }

    public void SetPalette(LibraryPalette pal)
    {
        p = pal;
        BackColor = head.BackColor = body.BackColor = searchBox.BackColor = pal.Main;
        search.BackColor = pal.Card;
        search.ForeColor = pal.Fore;
        strip.SetPalette(pal);
        addButton.SetPalette(pal);
        view.SetPalette(pal);
        searchBox.Invalidate();
    }

    private void PaintSearch(object? s, PaintEventArgs e)
    {
        if (p == null) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, searchBox.Width - 1.5f, searchBox.Height - 1.5f);
        using (var path = LibraryPalette.Rounded(r, searchBox.Height / 2f))
        using (var fill = new SolidBrush(p.Card))
        using (var pen = new Pen(search.Focused ? p.Accent : p.Line, search.Focused ? 1.6f : 1f)) { g.FillPath(fill, path); g.DrawPath(pen, path); }
        using var icon = new Font(MainForm.IconFontName(), 11f);
        TextRenderer.DrawText(g, "", icon, new Rectangle((int)(10 * DeviceDpi / 96.0), 0, (int)(26 * DeviceDpi / 96.0), searchBox.Height), p.Dim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>
/// 작품 동그라미 줄: 내 서재의 작품마다 표지를 동그랗게 잘라 왼쪽부터 늘어놓는다(표지가 없으면 이름 첫 글자).
/// 누르면 그 동그라미에 고른 표시(강조색 테두리 + 오른쪽 아래 ✓)가 붙고 SelectionChanged(작품 폴더)가 일어난다.
/// 고른 동그라미를 다시 누르면 표시가 지워지고 SelectionChanged(null) = 전체. 넘치면 마우스 휠로 옆으로 민다.
/// </summary>
internal sealed class NovelCircleStrip : Control
{
    /// <summary>맨 왼쪽 [도서관] 동그라미의 키(작품 폴더가 아니다). 고르면 도서관 서가만 보이고, 자료를 끌어 놓으면 반납된다.</summary>
    public const string LibraryKey = "*도서관*";

    private sealed class Circle { public string Dir = ""; public string Title = ""; public Bitmap? Cover; public bool IsLibrary => Dir == LibraryKey; }

    private readonly List<Circle> circles = new();
    private LibraryPalette? p;
    private string? selected;
    private int hover = -1, scroll, dropHover = -1;
    private readonly ToolTip tip = new();

    public event Action<string?>? SelectionChanged;
    /// <summary>표에서 끌어 온 자료를 이 작품 동그라미 위에 놓았다(작품 폴더, 파일 경로들).</summary>
    public event Action<string, string[]>? ItemsDropped;

    /// <summary>지금 고른 작품 폴더(없으면 null = 전체).</summary>
    public string? Selected => selected;

    public NovelCircleStrip()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        TabStop = false;
        Cursor = Cursors.Hand;
        AllowDrop = true;
        Disposed += (_, _) => { tip.Dispose(); foreach (var c in circles) c.Cover?.Dispose(); };
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    private int D => S(64);
    private int Step => D + S(18);
    private int Pad => S(14); // 동그라미 줄 안쪽 여백: 고른 동그라미의 테두리 · ✓ 표시가 가장자리에서 잘리지 않게

    public void SetPalette(LibraryPalette pal) { p = pal; BackColor = pal.Main; Invalidate(); }

    public void SetNovels(List<string> dirs)
    {
        foreach (var c in circles) c.Cover?.Dispose();
        circles.Clear();
        circles.Add(new Circle { Dir = LibraryKey, Title = "도서관 (여기에 끌어 놓으면 반납)" });
        foreach (var d in dirs)
        {
            Bitmap? cover = null;
            try { cover = NovelStore.LoadCover(d); } catch { }
            circles.Add(new Circle { Dir = d, Title = Path.GetFileName(d.TrimEnd('\\', '/')), Cover = cover });
        }
        if (selected != null && !circles.Any(c => SameDir(c.Dir, selected))) selected = null; // 고른 작품이 없어졌다
        scroll = Math.Clamp(scroll, 0, MaxScroll);
        Invalidate();
    }

    private static bool SameDir(string? a, string? b) => a != null && b != null && string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>고른 표시를 지운다(전체).</summary>
    public void Deselect() { if (selected == null) return; selected = null; Invalidate(); SelectionChanged?.Invoke(null); }

    // ───────── 끌어 놓기(대여) ─────────

    private int DropAt(DragEventArgs e) => e.Data?.GetDataPresent(ReferenceLibraryView.DragFormat) == true ? At(PointToClient(new Point(e.X, e.Y))) : -1;

    protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); OnDragOver(e); }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        int i = DropAt(e);
        e.Effect = i >= 0 ? DragDropEffects.Move : DragDropEffects.None;
        if (i != dropHover) { dropHover = i; Invalidate(); }
    }

    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropHover = -1; Invalidate(); }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        int i = DropAt(e);
        dropHover = -1; Invalidate();
        if (i >= 0 && e.Data?.GetData(ReferenceLibraryView.DragFormat) is string[] paths) ItemsDropped?.Invoke(circles[i].Dir, paths);
    }

    private int MaxScroll => Math.Max(0, Pad + circles.Count * Step - S(18) + Pad - Width);
    private Rectangle CircleRect(int i) => new(Pad + i * Step - scroll, (Height - D) / 2, D, D);
    private int At(Point pt) { for (int i = 0; i < circles.Count; i++) if (CircleRect(i).Contains(pt)) return i; return -1; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = At(e.Location);
        if (h != hover) { hover = h; Invalidate(); tip.SetToolTip(this, h >= 0 ? circles[h].Title : ""); }
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        scroll = Math.Clamp(scroll - Math.Sign(e.Delta) * Step, 0, MaxScroll);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        int i = At(e.Location);
        if (i < 0) return;
        selected = SameDir(selected, circles[i].Dir) ? null : circles[i].Dir; // 같은 동그라미를 다시 누르면 표시를 지우고 전체로
        Invalidate();
        SelectionChanged?.Invoke(selected);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        if (p == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        for (int i = 0; i < circles.Count; i++)
        {
            var r = CircleRect(i);
            if (r.Right < 0 || r.Left > Width) continue;
            var c = circles[i];
            bool sel = SameDir(selected, c.Dir);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(r);
                var state = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                if (c.IsLibrary)
                {
                    using var b = new SolidBrush(p.AccentSoft); g.FillEllipse(b, r);
                    Icons.Temple(g, r, p.Accent, DeviceDpi / 96f * 1.35f);
                }
                else if (c.Cover != null)
                {
                    int side = Math.Min(c.Cover!.Width, c.Cover.Height);
                    g.DrawImage(c.Cover, r, new Rectangle((c.Cover.Width - side) / 2, 0, side, side), GraphicsUnit.Pixel); // 위쪽 기준 정사각형으로 잘라 동그랗게
                }
                else
                {
                    using var b = new SolidBrush(ColorFor(c.Title, p.Dark));
                    g.FillEllipse(b, r);
                    using var f = new Font(NovelStore.UiFontFamily, 18f, FontStyle.Bold);
                    string ch = c.Title.Length > 0 ? c.Title[..1] : "";
                    TextRenderer.DrawText(g, ch, f, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                if (!sel && hover != i && selected != null) using (var dim = new SolidBrush(Color.FromArgb(110, p.Main))) g.FillEllipse(dim, r); // 다른 작품을 골랐으면 나머지는 살짝 흐리게
                g.Restore(state);
            }
            if (sel)
            {
                using var ring = new Pen(p.Accent, S(3));
                g.DrawEllipse(ring, Rectangle.Inflate(r, S(3), S(3)));
                // 고른 표시: 오른쪽 아래의 ✓ 배지
                int bd = S(22);
                var br = new Rectangle(r.Right - bd + S(4), r.Bottom - bd + S(4), bd, bd);
                using (var bb = new SolidBrush(p.Accent)) g.FillEllipse(bb, br);
                using (var bp = new Pen(p.Main, S(2))) g.DrawEllipse(bp, br);
                using var ck = new Pen(Color.White, Math.Max(1.8f, S(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(ck, new[] { new PointF(br.X + bd * 0.27f, br.Y + bd * 0.53f), new PointF(br.X + bd * 0.44f, br.Y + bd * 0.70f), new PointF(br.X + bd * 0.75f, br.Y + bd * 0.32f) });
            }
            else if (dropHover == i)
            {
                using var ring = new Pen(p.Accent, S(3)) { DashStyle = DashStyle.Dash };
                g.DrawEllipse(ring, Rectangle.Inflate(r, S(5), S(5)));
            }
            else if (hover == i)
            {
                using var ring = new Pen(Themes.Blend(p.Main, p.Fore, 0.35f), S(2));
                g.DrawEllipse(ring, Rectangle.Inflate(r, S(3), S(3)));
            }
        }
        if (circles.Count == 0)
            TextRenderer.DrawText(g, "아직 작품이 없어요", Font, ClientRectangle, p.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    /// <summary>표지가 없는 작품의 동그라미 색(이름에서 정한다 — 같은 이름은 늘 같은 색).</summary>
    private static Color ColorFor(string s, bool dark)
    {
        int h = 17;
        foreach (char ch in s) h = unchecked(h * 31 + ch);
        float hue = (h & 0x7fffffff) % 360;
        return FromHsl(hue, dark ? 0.35f : 0.40f, dark ? 0.40f : 0.55f);
    }

    private static Color FromHsl(float h, float s, float l)
    {
        float c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60f % 2 - 1)), m = l - c / 2;
        (float r, float g, float b) = h < 60 ? (c, x, 0f) : h < 120 ? (x, c, 0f) : h < 180 ? (0f, c, x) : h < 240 ? (0f, x, c) : h < 300 ? (x, 0f, c) : (c, 0f, x);
        return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
    }
}
