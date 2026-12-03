namespace Cafeum;

/// <summary>
/// 파일과 폴더를 함께 고르는 창: [파일 추가…] · [폴더 추가…]를 여러 번 눌러 목록에 쌓고 [넣기]로 한꺼번에 돌려준다
/// (윈도 열기 창은 파일과 폴더를 한 번에 못 고르므로 나누지 않고 한 창에서 둘 다 고르게 한다).
/// 도서관의 [+ 추가하기 > 넣기]와 [도서관에서 고르기]의 [도서관에 새로 넣기]가 같이 쓴다.
/// </summary>
internal sealed class AddSourcesDialog : Form
{
    private readonly ListBox list = new() { IntegralHeight = false, SelectionMode = SelectionMode.MultiExtended, HorizontalScrollbar = true };
    private readonly Button ok;

    /// <summary>고른 파일 · 폴더의 경로들.</summary>
    public List<string> Paths { get; } = new();

    private int D(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public AddSourcesDialog(string title, string hint)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None; // 자리와 크기는 아래에서 화면 배율(DeviceDpi)에 맞춰 직접 곱한다
        Font = new Font(NovelStore.UiFontFamily, 10f);
        ClientSize = new Size(D(660), D(420));

        var info = new Label { Text = hint, AutoSize = false, Location = new Point(D(16), D(12)), Size = new Size(D(628), D(56)) };
        var addFiles = new Button { Text = "파일 추가…", Location = new Point(D(16), D(74)), Size = new Size(D(140), D(34)) };
        var addFolder = new Button { Text = "폴더 추가…", Location = new Point(D(164), D(74)), Size = new Size(D(140), D(34)) };
        var remove = new Button { Text = "선택 빼기", Location = new Point(D(504), D(74)), Size = new Size(D(140), D(34)) };
        list.Location = new Point(D(16), D(118)); list.Size = new Size(D(628), D(242));
        ok = new Button { Text = "추가하기", DialogResult = DialogResult.OK, Location = new Point(D(436), D(372)), Size = new Size(D(100), D(36)), Enabled = false };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Location = new Point(D(544), D(372)), Size = new Size(D(100), D(36)) };
        Controls.AddRange(new Control[] { info, addFiles, addFolder, remove, list, ok, cancel });
        AcceptButton = ok; CancelButton = cancel;

        addFiles.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = "파일 추가", Multiselect = true,
                Filter = "소설 · 그림 (" + string.Join(";", NovelStore.ReferenceExtensions.Select(e => "*" + e)) + ")|" + string.Join(";", NovelStore.ReferenceExtensions.Select(e => "*" + e)) + "|모든 파일|*.*",
            };
            if (dlg.ShowDialogOver(this) == DialogResult.OK) foreach (var f in dlg.FileNames) Add(f);
        };
        addFolder.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "넣을 폴더를 고르세요. 폴더는 같은 이름의 목록이 되고, 그 안(하위 폴더 포함)의 소설 · 그림이 들어가요.", UseDescriptionForTitle = true };
            if (dlg.ShowDialogOver(this) == DialogResult.OK) Add(dlg.SelectedPath);
        };
        remove.Click += (_, _) =>
        {
            foreach (var item in list.SelectedItems.Cast<string>().ToList()) { list.Items.Remove(item); Paths.RemoveAll(p => Label(p) == item); }
            ok.Enabled = Paths.Count > 0;
        };
        FormClosing += (_, _) => { if (DialogResult != DialogResult.OK) Paths.Clear(); };
    }

    private static string Label(string path) => (Directory.Exists(path) ? "[폴더]  " : "[파일]  ") + path;

    private void Add(string path)
    {
        if (Paths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))) return;
        Paths.Add(path);
        list.Items.Add(Label(path));
        ok.Enabled = true;
    }
}

/// <summary>
/// 도서관에서 고르기: 작품의 [참고 자료 넣기]가 도서관 서가를 도서관 대출 화면처럼 보여 준다 — 맨 위에 [분류(전체 · 맨 위 · 목록들)] [검색칸] [검색],
/// 그 밑에 [체크 · 번호 · 표지 · 제목 · 종류 · 크기 · 목록 · 등록일] 표(이미지는 작은 표지로), 맨 아래에 쪽 이동(처음 · 이전 · 1 2 3 · 다음 · 맨끝).
/// 체크한 자료는 [빌려 오기]로 이 작품에 옮겨진다(대여). 쪽을 넘겨도 체크는 남는다.
/// </summary>
internal sealed class LibraryPickerDialog : Form
{
    private readonly string vault;
    private readonly LibraryPalette p = LibraryPalette.From(AppShared.LibraryTheme);
    private readonly ComboBox field = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat }; // 무엇으로 찾을지: 전체 · 제목 · 내용 · 글쓴이
    private readonly TextBox search = new() { BorderStyle = BorderStyle.None };
    private readonly Panel searchBox = new();
    private readonly PillButton searchButton = new("검색") { Primary = true };
    private readonly PickerGrid grid = new();
    private readonly PickerPager pager = new();
    private readonly Label status = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
    private readonly PillButton import = new("추가하기");
    private readonly PillButton ok = new("빌려오기") { Primary = true };
    private string? location;   // 머리의 [위치]에서 고른 곳(도서관 · 작품 이름). 없으면 전체
    private List<PickerGrid.Item> all = new();
    private readonly Dictionary<string, string> contents = new(StringComparer.OrdinalIgnoreCase); // 내용 검색용(처음 쓸 때 읽어 둔다)

    /// <summary>체크한 자료 파일들(전체 경로).</summary>
    public List<string> SelectedFiles { get; } = new();

    private int D(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public LibraryPickerDialog(string vault, string novelName)
    {
        this.vault = vault;
        Text = $"도서관에서 참고 자료 빌리기 — {novelName}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None; // 자리와 크기는 아래에서 화면 배율(DeviceDpi)에 맞춰 직접 곱한다
        Font = new Font(NovelStore.UiFontFamily, 10f);
        BackColor = p.Main; ForeColor = p.Fore;
        ClientSize = new Size(D(900), D(568));

        field.Location = new Point(D(20), D(18)); field.Size = new Size(D(120), D(32));
        field.Items.AddRange(new object[] { "전체", "제목", "내용", "글쓴이" }); field.SelectedIndex = 1; // 처음에는 [제목]으로 찾는다(전체는 파일 내용까지 읽어서 오래 걸린다)
        searchBox.Location = new Point(D(150), D(16)); searchBox.Size = new Size(D(610), D(38)); searchBox.BackColor = p.Main;
        search.Font = new Font(NovelStore.UiFontFamily, 10.5f); search.PlaceholderText = "제목 · 내용 · 글쓴이로 찾기";
        search.BackColor = p.Card; search.ForeColor = p.Fore;
        search.SetBounds(D(16), D(9), D(578), search.PreferredHeight);
        searchBox.Controls.Add(search);
        searchBox.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, searchBox.Width - 1.5f, searchBox.Height - 1.5f);
            using var path = LibraryPalette.Rounded(r, 10);
            using var fill = new SolidBrush(p.Card); using var pen = new Pen(search.Focused ? p.Accent : p.Line, search.Focused ? 1.6f : 1f);
            e.Graphics.FillPath(fill, path); e.Graphics.DrawPath(pen, path);
        };
        searchBox.MouseDown += (_, _) => search.Focus();
        search.GotFocus += (_, _) => searchBox.Invalidate(); search.LostFocus += (_, _) => searchBox.Invalidate();
        searchButton.SetPalette(p); searchButton.Location = new Point(D(772), D(16));
        searchButton.Size = new Size(D(108), D(38)); searchButton.AutoSize = false;

        grid.Location = new Point(D(20), D(68)); grid.Size = new Size(D(860), D(384));
        pager.Location = new Point(D(20), D(456)); pager.Size = new Size(D(860), D(40));
        status.Location = new Point(D(20), D(516)); status.Size = new Size(D(330), D(36)); status.ForeColor = p.Dim;
        import.SetPalette(p); ok.SetPalette(p);
        ok.AutoSize = false; import.AutoSize = false; // 크기를 직접 정한다(자리 계산이 글자 크기 재기보다 먼저라서)
        ok.Size = new Size(D(120), D(40)); import.Size = new Size(D(120), D(40)); // 두 버튼 크기를 같게
        // 아래 줄: 왼쪽에 빌릴 자료 안내, 오른쪽 끝에 [도서관에 책 추가하기…] [빌려 오기]를 붙여서
        ok.Location = new Point(D(880) - ok.Width, D(514));
        import.Location = new Point(ok.Left - D(8) - import.Width, D(514));
        grid.SetPalette(p); pager.SetPalette(p);
        Controls.AddRange(new Control[] { field, searchBox, searchButton, grid, pager, status, import, ok });
        AcceptButton = null; CancelButton = null;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); e.Handled = true; } };

        field.SelectedIndexChanged += (_, _) => Refilter();
        search.TextChanged += (_, _) => Refilter();
        searchButton.Click += (_, _) => Refilter();
        search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Refilter(); e.SuppressKeyPress = true; } };
        grid.PageChanged += () => pager.Set(grid.Page, grid.PageCount);
        grid.LocationClicked += ShowLocationMenu;
        grid.CheckedChanged += () => status.Text = grid.Checked.Count == 0 ? "빌릴 자료를 체크하세요" : $"{grid.Checked.Count}개 선택";
        pager.PageRequested += pg => grid.GoPage(pg);
        import.Click += (_, _) => ImportIntoLibrary();
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        FormClosing += (_, _) =>
        {
            SelectedFiles.Clear();
            if (DialogResult == DialogResult.OK) SelectedFiles.AddRange(all.Where(i => grid.Checked.Contains(i.Path)).Select(i => i.Path));
        };
        Shown += (_, _) => search.Focus();
        status.Text = "빌릴 자료를 체크하세요";
        Load_();
    }

    /// <summary>도서관의 자료와 다른 작품에 대여 중인 자료를 읽어 표를 채운다(대여 중인 것은 어느 작품이 가졌는지 함께 보이고 고를 수 없다).</summary>
    private void Load_()
    {
        var items = new List<PickerGrid.Item>();
        var props = LibraryProps.LoadAll(vault);
        void Add(string path, string holder, bool lent)
        {
            long size = 0; DateTime mod = DateTime.MinValue;
            try { var fi = new FileInfo(path); size = fi.Length; mod = fi.LastWriteTime; } catch { }
            props.TryGetValue(Path.GetFileName(path), out var pr);
            string author = pr is { Author.Length: > 0 } ? pr.Author : LibraryShelf.AuthorOf(path);
            string? own = pr is { Cover.Length: > 0 } ? LibraryProps.CoverPath(vault, pr) : null; // 책 속성에서 넣은 표지 사진
            items.Add(new PickerGrid.Item(path, Path.GetFileNameWithoutExtension(path), RefList.Kind(path), size, holder, mod, lent, author, pr?.Tags, pr?.Status ?? "", own));
        }
        string root = LibraryShelf.RootOf(vault);
        foreach (var f in LibraryShelf.FilesIn(root)) Add(f, "도서관", false);
        foreach (var l in LibraryShelf.Lists(vault)) foreach (var f in LibraryShelf.FilesIn(l)) Add(f, "도서관", false);
        foreach (var novel in NovelStore.ListNovels(vault).OrderBy(d => Path.GetFileName(d), NaturalStringComparer.Instance))
        {
            var loans = NovelStore.LoadMeta(novel).RefLoans;
            if (loans == null) continue;
            string title = Path.GetFileName(novel.TrimEnd('\\', '/'));
            foreach (var name in loans.Keys.OrderBy(n => n, NaturalStringComparer.Instance))
            {
                string path = Path.Combine(NovelStore.ReferenceDir(novel), name);
                if (File.Exists(path)) Add(path, title, true);
            }
        }
        items.Sort((a, b) => NaturalStringComparer.Instance.Compare(a.Title, b.Title)); // 도서관 · 대여 중 구분 없이 이름 순서
        all = items;
        grid.Checked.RemoveWhere(c => !items.Any(i => !i.Lent && string.Equals(i.Path, c, StringComparison.OrdinalIgnoreCase)));
        Refilter();
    }

    /// <summary>[위치] 머리를 눌렀을 때: 전체 · 도서관 · 내 서재의 소설들 가운데 어디에 있는 자료만 볼지 고른다(자료 수 함께).</summary>
    private void ShowLocationMenu()
    {
        var m = new ContextMenuStrip();
        MenuGuard.Attach(m);
        void Add(string label, string? value, int count)
        {
            var it = new ToolStripMenuItem(value == null ? label : $"{label}  ({count})") { Checked = location == value };
            it.Click += (_, _) => { location = value; Refilter(); };
            m.Items.Add(it);
        }
        Add("전체 위치", null, all.Count);
        m.Items.Add(new ToolStripSeparator());
        Add("도서관", "도서관", all.Count(i => i.Holder == "도서관"));
        foreach (var novel in NovelStore.ListNovels(vault).OrderBy(d => Path.GetFileName(d), NaturalStringComparer.Instance))
        {
            string name = Path.GetFileName(novel.TrimEnd('\\', '/'));
            Add(name, name, all.Count(i => i.Holder == name));
        }
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(Cursor.Position);
    }

    private string ContentOf(string path)
    {
        if (!contents.TryGetValue(path, out var c)) contents[path] = c = LibraryShelf.ReadText(path);
        return c;
    }

    private void Refilter()
    {
        string by = field.SelectedItem as string ?? "전체", q = search.Text.Trim();
        search.PlaceholderText = by switch { "제목" => "제목으로 찾기", "내용" => "내용으로 찾기", "글쓴이" => "글쓴이로 찾기", _ => "제목 · 내용 · 글쓴이로 찾기" };
        bool Hit(PickerGrid.Item i) =>
            q.Length == 0
            || (by is "전체" or "제목" && i.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            || (by is "전체" or "글쓴이" && i.Author.Contains(q, StringComparison.CurrentCultureIgnoreCase))
            || (by == "전체" && i.Tags != null && i.Tags.Any(tg => tg.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            || (by is "전체" or "내용" && ContentOf(i.Path).Contains(q, StringComparison.CurrentCultureIgnoreCase));
        grid.LocationFilter = location;
        var shown = all.Where(i => (location == null || i.Holder == location) && Hit(i)).ToList();
        grid.SetItems(shown, all.Count == 0 ? "도서관이 비어 있어요.\n[도서관에 책 추가하기…]로 소설 · 그림 · 폴더를 먼저 넣어 주세요." : "맞는 자료가 없어요.");
        pager.Set(grid.Page, grid.PageCount);
    }

    private void ImportIntoLibrary()
    {
        using var dlg = new AddSourcesDialog("도서관에 책 추가하기", "파일과 폴더를 함께 골라 도서관에 넣어요. 파일은 도서관 맨 위로, 폴더는 같은 이름의 목록이 되어 들어가요.");
        if (dlg.ShowDialogOver(this) != DialogResult.OK || dlg.Paths.Count == 0) return;
        try { LibraryShelf.ImportExternal(vault, LibraryShelf.RootOf(vault), dlg.Paths); }
        catch (Exception ex) { MessageBox.Show(this, $"넣지 못했어요: {ex.Message}", AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        Load_();
    }
}

/// <summary>자료의 작은 표지 그림(이미지 파일만). 도서관 표와 고르기 창이 같이 쓰며, 한 번 만든 그림은 기억해 둔다(너무 쌓이면 비운다).</summary>
internal static class CoverThumbs
{
    private static readonly Dictionary<string, Image?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

    /// <summary>이미지 자료는 작은 표지(88×112)로, 그 밖의 자료나 너무 큰 파일은 null — 부르는 쪽이 종류 아이콘 칸으로 그린다.</summary>
    public static Image? Get(string path)
    {
        if (Cache.TryGetValue(path, out var cached)) return cached;
        if (Cache.Count > 300) { foreach (var v in Cache.Values) v?.Dispose(); Cache.Clear(); }
        Image? t = null;
        try
        {
            if (ImageExt.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant()) && new FileInfo(path).Length < 8L * 1024 * 1024)
            {
                using var src = ImageLoader.Decode(File.ReadAllBytes(path), path);
                var bmp = new Bitmap(88, 112);
                using var g = Graphics.FromImage(bmp);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                float k = Math.Max(88f / src.Width, 112f / src.Height);
                float w = src.Width * k, h = src.Height * k;
                g.DrawImage(src, (88 - w) / 2, (112 - h) / 2, w, h);
                t = bmp;
            }
        }
        catch { t = null; }
        Cache[path] = t;
        return t;
    }
}

/// <summary>도서관 대출 화면처럼 보이는 표: 체크 · 번호 · 표지 · 제목 · 종류 · 크기 · 목록(칩) · 등록일. 한 쪽에 보이는 줄 수는 높이에 맞춘다.</summary>
internal sealed class PickerGrid : Control
{
    /// <summary>Holder: 지금 자료가 있는 곳("도서관" 또는 빌려 간 작품 이름). Lent: 다른 작품에 대여 중(고를 수 없다).</summary>
    internal sealed record Item(string Path, string Title, string Kind, long Size, string Holder, DateTime Modified, bool Lent, string Author, List<string>? Tags = null, string Status = "", string? CoverPath = null);

    private LibraryPalette? p;
    private List<Item> source = new(), items = new();
    private int sortCol = 1;          // 정렬 열: 1 제목(처음 · 이름 순서) · 2 종류 · 3 크기 · 4 등록일. 머리를 누르면 그 열로, 같은 열을 다시 누르면 위아래가 바뀐다
    private bool sortAsc = true;
    private string emptyText = "";
    private int page, hover = -1;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? LocationFilter { get; set; }   // 머리의 [위치]에서 고른 곳(도서관 · 작품 이름). 없으면 전체
    public event Action? LocationClicked;         // 머리의 [위치]를 눌렀다(고르는 메뉴를 띄운다)

    public HashSet<string> Checked { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int Page => page;
    public int PageCount => Math.Max(1, (int)Math.Ceiling(items.Count / (double)PerPage));
    public event Action? PageChanged, CheckedChanged;

    public PickerGrid()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = new Font(NovelStore.UiFontFamily, 10f);
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    private int HeaderH => S(44);
    private int RowH => S(56);
    private int PerPage => Math.Max(3, (Height - HeaderH) / RowH);

    public void SetPalette(LibraryPalette pal) { p = pal; BackColor = pal.Main; Invalidate(); }

    public void SetItems(List<Item> list, string empty)
    {
        source = list; emptyText = empty; page = 0;
        Resort();
        Invalidate();
        PageChanged?.Invoke();
    }

    /// <summary>고른 열대로 정렬한다(제목은 이름 순서, 크기 · 등록일은 처음 누르면 큰 것 · 최신부터). 같은 값이면 이름 순서.</summary>
    private void Resort()
    {
        IOrderedEnumerable<Item> o = sortCol switch
        {
            5 => sortAsc ? source.OrderBy(i => i.Author, NaturalStringComparer.Instance) : source.OrderByDescending(i => i.Author, NaturalStringComparer.Instance),
            2 => sortAsc ? source.OrderBy(i => i.Kind, StringComparer.CurrentCulture) : source.OrderByDescending(i => i.Kind, StringComparer.CurrentCulture),
            3 => sortAsc ? source.OrderBy(i => i.Size) : source.OrderByDescending(i => i.Size),
            4 => sortAsc ? source.OrderBy(i => i.Modified) : source.OrderByDescending(i => i.Modified),
            _ => sortAsc ? source.OrderBy(i => i.Title, NaturalStringComparer.Instance) : source.OrderByDescending(i => i.Title, NaturalStringComparer.Instance),
        };
        items = (sortCol == 1 ? o : o.ThenBy(i => i.Title, NaturalStringComparer.Instance)).ToList();
    }

    public void GoPage(int pg) { page = Math.Clamp(pg, 0, PageCount - 1); Invalidate(); PageChanged?.Invoke(); }

    protected override void OnResize(EventArgs e) { base.OnResize(e); page = Math.Clamp(page, 0, PageCount - 1); PageChanged?.Invoke(); }

    // 열 자리: [체크][표지][글쓴이] 제목(남는 폭) [종류][크기][위치][등록일]
    private sealed record Cols(int Check, int Cover, int Author, int Title, int TitleW, int Kind, int Size, int List, int Date);
    private Cols C()
    {
        int w = Width, wCheck = S(56), wCover = S(84), wAuthor = S(100), wKind = S(86), wSize = S(86), wList = S(150), wDate = S(112);
        int x = wCheck + wCover + wAuthor;
        int tw = Math.Max(S(120), w - (wCheck + wCover + wAuthor + wKind + wSize + wList + wDate));
        return new Cols(0, wCheck, wCheck + wCover, x, tw, x + tw, x + tw + wKind, x + tw + wKind + wSize, x + tw + wKind + wSize + wList);
    }

    private IEnumerable<Item> PageItems() => items.Skip(page * PerPage).Take(PerPage);
    private Rectangle RowRect(int i) => new(0, HeaderH + i * RowH, Width, RowH);
    private int RowAt(Point pt) { if (pt.Y < HeaderH) return -1; int i = (pt.Y - HeaderH) / RowH; return i >= 0 && i < PageItems().Count() ? i : -1; }

    private bool AllChecked => items.Any(i => !i.Lent) && items.Where(i => !i.Lent).All(i => Checked.Contains(i.Path));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int r = RowAt(e.Location);
        if (r != hover) { hover = r; Invalidate(); }
        Cursor = r >= 0 || e.Y < HeaderH && e.X < C().Cover ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (e.Y < HeaderH)
        {
            var cc = C();
            if (e.X >= cc.List && e.X < cc.Date) { LocationClicked?.Invoke(); return; } // [위치]: 어느 곳(도서관 · 작품)의 자료만 볼지 고른다
            // 머리 글자를 누르면 그 열로 정렬, 같은 열을 다시 누르면 위아래 바뀜(등록일: 최신순 ↔ 오래된 순)
            int col = e.X >= cc.Date ? 4 : e.X >= cc.Size && e.X < cc.List ? 3 : e.X >= cc.Kind && e.X < cc.Size ? 2 : e.X >= cc.Title && e.X < cc.Kind ? 1 : e.X >= cc.Author && e.X < cc.Title ? 5 : -1;
            if (col > 0)
            {
                if (sortCol == col) sortAsc = !sortAsc; else { sortCol = col; sortAsc = col is 1 or 2 or 5; }
                Resort(); page = 0; Invalidate(); PageChanged?.Invoke();
                return;
            }
            if (e.X < cc.Cover && items.Count > 0)
            {
                if (AllChecked) foreach (var i in items) Checked.Remove(i.Path); else foreach (var i in items.Where(i => !i.Lent)) Checked.Add(i.Path); // 머리의 체크: 찾은 자료 중 빌릴 수 있는 것 전체
                Invalidate(); CheckedChanged?.Invoke();
            }
            return;
        }
        int r = RowAt(e.Location);
        if (r < 0) return;
        var it = PageItems().ElementAt(r);
        if (it.Lent) return; // 다른 작품에 대여 중
        if (!Checked.Remove(it.Path)) Checked.Add(it.Path);
        Invalidate(); CheckedChanged?.Invoke();
    }

    private static string SizeText(long b) => b >= 1 << 20 ? $"{b / 1048576.0:0.#}MB" : b >= 1 << 10 ? $"{b / 1024.0:0}KB" : $"{b}B";

    private void DrawCheck(Graphics g, Rectangle r, bool on)
    {
        using var path = LibraryPalette.Rounded(r, S(5));
        if (on)
        {
            using var b = new SolidBrush(p!.Accent); g.FillPath(b, path);
            using var ck = new Pen(Color.White, Math.Max(1.6f, S(2))) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            g.DrawLines(ck, new[] { new PointF(r.X + r.Width * 0.24f, r.Y + r.Height * 0.54f), new PointF(r.X + r.Width * 0.43f, r.Y + r.Height * 0.72f), new PointF(r.X + r.Width * 0.77f, r.Y + r.Height * 0.30f) });
        }
        else { using var b = new SolidBrush(p!.Card); g.FillPath(b, path); using var pen = new Pen(Themes.Blend(p.Main, p.Dim, 0.6f), Math.Max(1.2f, S(1))); g.DrawPath(pen, path); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (p == null) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        const TextFormatFlags F = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        const TextFormatFlags Mid = F | TextFormatFlags.HorizontalCenter;
        using var icon = new Font(MainForm.IconFontName(), 14f);
        using var small = new Font(Font.FontFamily, 9.5f);
        using var head = new Font(Font.FontFamily, 9.5f, FontStyle.Bold);
        using var bold = new Font(Font.FontFamily, 10.5f, FontStyle.Bold);
        var c = C();
        var line = Themes.Blend(p.Main, p.Fore, 0.10f);

        // 표 머리(둥근 띠): [☐] 도서 · 표지 · 제목 …
        using (var hp = LibraryPalette.Rounded(new Rectangle(0, 0, Width - 1, HeaderH), S(10))) using (var hb = new SolidBrush(Themes.Blend(p.Main, p.Fore, p.Dark ? 0.10f : 0.05f))) g.FillPath(hb, hp);
        int cb = S(20);
        DrawCheck(g, new Rectangle(c.Check + (c.Cover - cb) / 2, (HeaderH - cb) / 2, cb, cb), AllChecked);
        void Head(string t, int x, int w, bool left = false, int col = -1)
        {
            bool on = col == sortCol;
            var rc = new Rectangle(x + (left ? S(8) : 0), 0, w - (left ? S(8) : 0), HeaderH);
            TextRenderer.DrawText(g, t, head, rc, on ? p!.Fore : p!.Dim, F | (left ? 0 : TextFormatFlags.HorizontalCenter));
            if (!on) return;
            int tw = TextRenderer.MeasureText(g, t, head, Size.Empty, TextFormatFlags.NoPadding).Width;
            float ax = (left ? rc.X + tw : rc.X + rc.Width / 2f + tw / 2f) + S(10), u = DeviceDpi / 96f;
            using var pen = new Pen(p.Fore, Math.Max(1.4f, 1.5f * u)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            Shapes.Chevron(g, pen, ax, HeaderH / 2f, 3.5f * u, 2f * u, sortAsc ? Arrow.Up : Arrow.Down);
        }
        void HeadLoc(int x, int w)
        {
            // [위치]는 눌러서 곳을 고른다 — 글자 옆 ▾, 곳을 골라 두었으면 강조색
            Color col = LocationFilter != null ? p!.Accent : p!.Dim;
            var rc = new Rectangle(x, 0, w, HeaderH);
            TextRenderer.DrawText(g, "위치", head, rc, col, F | TextFormatFlags.HorizontalCenter);
            int tw = TextRenderer.MeasureText(g, "위치", head, Size.Empty, TextFormatFlags.NoPadding).Width;
            float u = DeviceDpi / 96f;
            using var pen = new Pen(col, Math.Max(1.4f, 1.5f * u)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            Shapes.Chevron(g, pen, rc.X + rc.Width / 2f + tw / 2f + S(10), HeaderH / 2f, 3.5f * u, 2f * u, Arrow.Down);
        }
        Head("표지", c.Cover, c.Author - c.Cover); Head("글쓴이", c.Author, c.Title - c.Author, col: 5); Head("제목", c.Title, c.TitleW, col: 1);
        Head("종류", c.Kind, c.Size - c.Kind, col: 2); Head("크기", c.Size, c.List - c.Size, col: 3); HeadLoc(c.List, c.Date - c.List); Head("등록일", c.Date, Width - c.Date, col: 4);

        // 줄
        int n = 0;
        foreach (var it in PageItems())
        {
            var r = RowRect(n);
            bool on = Checked.Contains(it.Path);
            if (on) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.20f : 0.12f))) g.FillRectangle(b, r);
            else if (n == hover) using (var b = new SolidBrush(p.CardHover)) g.FillRectangle(b, r);
            using (var pen = new Pen(line)) g.DrawLine(pen, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);

            if (it.Lent) { using var dim = new SolidBrush(Color.FromArgb(120, p.Main)); g.FillRectangle(dim, r); } // 대여 중인 자료는 흐리게(고를 수 없다)
            else DrawCheck(g, new Rectangle(c.Check + (c.Cover - cb) / 2, r.Y + (r.Height - cb) / 2, cb, cb), on);

            // 표지: 이미지는 작은 그림, 그 밖은 종류 아이콘 칸
            var cr = new Rectangle(c.Cover + (c.Author - c.Cover - S(40)) / 2, r.Y + (r.Height - S(48)) / 2, S(40), S(48));
            using (var cp = LibraryPalette.Rounded(cr, S(6)))
            {
                var th = CoverThumbs.Get(it.CoverPath ?? it.Path);
                if (th != null)
                {
                    var st = g.Save(); g.SetClip(cp, System.Drawing.Drawing2D.CombineMode.Intersect);
                    g.DrawImage(th, cr); g.Restore(st);
                    using var bp = new Pen(p.Line); g.DrawPath(bp, cp);
                }
                else
                {
                    using var tb = new SolidBrush(p.AccentSoft); g.FillPath(tb, cp);
                    TextRenderer.DrawText(g, NovelStore.ReferenceGlyph(it.Path), icon, cr, p.Accent, Mid);
                }
            }
            TextRenderer.DrawText(g, it.Author, small, new Rectangle(c.Author + S(4), r.Y, c.Title - c.Author - S(8), r.Height), p.Dim, Mid);
            var titleR = new Rectangle(c.Title + S(8), r.Y, c.TitleW - S(16), r.Height);
            bool tagged = it.Status.Length > 0 || (it.Tags?.Count ?? 0) > 0;
            if (tagged)
            {
                // 제목은 가운데, 그 밑에 상태 · 태그 알약(가운데)
                TextRenderer.DrawText(g, it.Title, bold, new Rectangle(titleR.X, r.Y + S(5), titleR.Width, S(26)), it.Lent ? p.Dim : p.Fore, Mid);
                TagChips.Draw(g, p, it.Status, it.Tags, new Rectangle(titleR.X, r.Y + S(31), titleR.Width, S(20)), small, DeviceDpi);
            }
            else TextRenderer.DrawText(g, it.Title, bold, titleR, it.Lent ? p.Dim : p.Fore, Mid);
            TextRenderer.DrawText(g, it.Kind, small, new Rectangle(c.Kind, r.Y, c.Size - c.Kind, r.Height), p.Dim, Mid);
            TextRenderer.DrawText(g, SizeText(it.Size), small, new Rectangle(c.Size, r.Y, c.List - c.Size, r.Height), p.Dim, Mid);

            // 위치: 알약 모양 칩 — 도서관은 강조색, 다른 작품에 빌려 간 것은 그 작품 이름(붉은빛: 지금은 고를 수 없다는 표시)
            int cw = Math.Min(c.Date - c.List - S(12), TextRenderer.MeasureText(it.Holder, small, Size.Empty, TextFormatFlags.NoPadding).Width + S(24));
            var chip = new Rectangle(c.List + (c.Date - c.List - cw) / 2, r.Y + (r.Height - S(26)) / 2, cw, S(26));
            Color lentRed = Color.FromArgb(0xD6, 0x45, 0x45);
            using (var pp = LibraryPalette.Rounded(chip, chip.Height / 2)) using (var pb = new SolidBrush(it.Lent ? Color.FromArgb(p.Dark ? 60 : 36, lentRed) : p.AccentSoft)) g.FillPath(pb, pp);
            TextRenderer.DrawText(g, it.Holder, small, chip, it.Lent ? lentRed : p.Accent, Mid | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, it.Modified == DateTime.MinValue ? "—" : it.Modified.ToString("yyyy-MM-dd"), small, new Rectangle(c.Date, r.Y, Width - c.Date, r.Height), p.Dim, Mid);
            n++;
        }
        if (items.Count == 0)
            TextRenderer.DrawText(g, emptyText, Font, new Rectangle(0, HeaderH + S(40), Width, S(80)), p.Dim, (F & ~TextFormatFlags.SingleLine) | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
    }
}

/// <summary>제목 밑의 상태 · 태그 알약을 그린다(가운데 모음).</summary>
internal static class TagChips
{
    public static void Draw(Graphics g, LibraryPalette p, string status, List<string>? tags, Rectangle area, Font small, int dpi)
    {
        int S(int v) => (int)Math.Round(v * dpi / 96.0);
        var chips = new List<(string Text, Color Back, Color Fore)>();
        if (status.Length > 0)
        {
            Color sc = status switch { "완결" => Color.FromArgb(0x4C, 0x9A, 0x6A), "연재 중단" => Color.FromArgb(0xC0, 0x6A, 0x5A), _ => p.Accent };
            chips.Add((status, Themes.Blend(p.Main, sc, p.Dark ? 0.30f : 0.16f), sc));
        }
        if (tags != null) foreach (var tg in tags) chips.Add(("#" + tg, Themes.Blend(p.Main, p.Fore, 0.07f), p.Dim));
        var widths = chips.Select(c => TextRenderer.MeasureText(c.Text, small, Size.Empty, TextFormatFlags.NoPadding).Width + S(16)).ToList();
        int gap = S(5), fit = 0, total = 0;
        for (; fit < chips.Count; fit++) { int add = widths[fit] + (fit > 0 ? gap : 0); if (total + add > area.Width) break; total += add; }
        int x = area.X + (area.Width - total) / 2;
        for (int i = 0; i < fit; i++)
        {
            var rc = new Rectangle(x, area.Y, widths[i], area.Height);
            using (var path = LibraryPalette.Rounded(rc, rc.Height / 2)) using (var b = new SolidBrush(chips[i].Back)) g.FillPath(b, path);
            TextRenderer.DrawText(g, chips[i].Text, small, rc, chips[i].Fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += widths[i] + gap;
        }
    }
}

/// <summary>표 아래의 쪽 이동줄: 처음 · 이전 · 1 2 3 4 5 · 다음 · 맨끝. 지금 쪽은 강조색으로 채운다.</summary>
internal sealed class PickerPager : Control
{
    private LibraryPalette? p;
    private int page, count = 1, hot = -1;
    private readonly List<(Rectangle R, int Page, string Text)> buttons = new();

    public event Action<int>? PageRequested;

    public PickerPager()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = new Font(NovelStore.UiFontFamily, 10f);
        Cursor = Cursors.Hand;
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    public void SetPalette(LibraryPalette pal) { p = pal; BackColor = pal.Main; Invalidate(); }
    public void Set(int pg, int cnt) { page = pg; count = Math.Max(1, cnt); Invalidate(); }

    private void Layout()
    {
        buttons.Clear();
        var items = new List<(string Text, int Page)> { ("처음", 0), ("이전", Math.Max(0, page - 1)) };
        int first = Math.Max(0, Math.Min(page - 2, count - 5)), last = Math.Min(count - 1, first + 4);
        for (int i = first; i <= last; i++) items.Add(((i + 1).ToString(), i));
        items.Add(("다음", Math.Min(count - 1, page + 1))); items.Add(("맨끝", count - 1));
        int h = S(32), gap = S(6), total = 0;
        var widths = items.Select(t => Math.Max(S(38), TextRenderer.MeasureText(t.Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + S(22))).ToList();
        total = widths.Sum() + gap * (items.Count - 1);
        int x = (Width - total) / 2, y = (Height - h) / 2;
        for (int i = 0; i < items.Count; i++) { buttons.Add((new Rectangle(x, y, widths[i], h), items[i].Page, items[i].Text)); x += widths[i] + gap; }
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Layout(); int h = buttons.FindIndex(b => b.R.Contains(e.Location)); if (h != hot) { hot = h; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Layout(); if (e.Button == MouseButtons.Left && buttons.FirstOrDefault(b => b.R.Contains(e.Location)) is { R.Width: > 0 } b) PageRequested?.Invoke(b.Page); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (p == null) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Layout();
        for (int i = 0; i < buttons.Count; i++)
        {
            var (r, pg, text) = buttons[i];
            bool nav = !char.IsDigit(text[0]), current = !nav && pg == page;
            using var path = LibraryPalette.Rounded(r, S(8));
            using (var b = new SolidBrush(current ? p.Accent : i == hot ? p.CardHover : nav ? Themes.Blend(p.Main, p.Fore, 0.05f) : p.Card)) g.FillPath(b, path);
            if (!current) using (var pen = new Pen(p.Line)) g.DrawPath(pen, path);
            TextRenderer.DrawText(g, text, Font, r, current ? p.AccentFore : p.Fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
