using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 도서관 표. 열은 왼쪽부터 [★(즐겨찾기) · 제목 · 종류 · 크기 · 진행 · 수정일] — 머리줄 글자만 가운데이고 머리를 누르면 그 열로 정렬(다시 누르면 위아래).
/// 보이는 것:
///  · 위쪽 작품 동그라미를 고르면 그 작품의 [참고 자료]만(SetNovel),
///  · 고르지 않으면(전체) 도서관 서가의 목록(폴더) · 서가 맨 위 자료 · 모든 작품의 참고 자료. 목록 줄을 누르면 그 안의 자료가 줄 바로 밑에 펼쳐지고, 다시 누르면 접힌다.
/// 소설 · 그림 줄을 꾹 누르면 앞에 체크 표시가 붙어 여러 개를 고를 수 있고(고른 뒤에는 짧게 눌러도 체크가 바뀐다),
/// 끌어서 목록 줄 위에 놓으면 그 목록으로 옮겨지고, 위쪽 작품 동그라미 위에 놓으면 그 작품에 대여(옮겨 줌)된다(LibraryShelf).
/// 줄을 두 번 누르면 열고, 오른쪽 클릭 메뉴에서 PIP로 보기 · 목록으로 옮기기 · 독서상태를 고른다.
/// </summary>
internal sealed class ReferenceLibraryView : Control
{
    /// <summary>끌어 놓기 자료의 이름(끄는 파일 경로들의 string[]). 작품 동그라미(NovelCircleStrip)도 이 이름으로 받는다.</summary>
    internal const string DragFormat = "Cafeum.LibraryItems";

    private enum Row { File, Folder }

    /// <summary>NovelDir이 ""이면 도서관 서가의 자료/목록, 아니면 그 작품의 참고 자료.</summary>
    private sealed record Item(string Path, string NovelDir, string Novel, string Name, string Kind, long Size, string State, bool Fav, double Progress, DateTime Modified, Row Type = Row.File, bool Child = false, bool Loan = false)
    {
        public bool Lib => NovelDir.Length == 0;
    }

    private LibraryPalette? p;
    private string vault = "";
    private Dictionary<string, LibraryProps.Props> props = new(StringComparer.OrdinalIgnoreCase); // 책 속성(표지 · 태그 · 글쓴이 · 상태), 파일 이름으로 찾는다
    private LibraryProps.Props? PropsOf(Item it) => props.TryGetValue(it.Name, out var pr) ? pr : null;
    private List<Item> novelItems = new(), libItems = new(), folders = new();
    private string? novelFilter;      // 고른 작품 폴더(없으면 전체)
    private readonly HashSet<string> expanded = new(StringComparer.OrdinalIgnoreCase); // 펼쳐 둔 목록(폴더)
    private string? addTarget;        // 가장 최근에 펼친 목록(새 자료를 넣을 곳)
    private long lastFolderTick;      // 목록 줄을 연달아 눌러 두 번 접었다 펴지 않게
    private string? lastFolderPath;
    private string query = "";
    private string? selectedPath;
    private readonly HashSet<string> checkedPaths = new(StringComparer.OrdinalIgnoreCase);
    private int offset, hoverRow = -1, hoverPart, dropRow = -1;
    private bool dropRoot;            // 목록 안의 자료를 목록 밖(도서관 맨 위)에 놓으려는 중
    private int sortCol = -1;         // 머리를 눌러 고른 정렬 열(없으면 작품 · 이름 순). 0 ★ · 1 제목 · 2 종류 · 3 크기 · 4 진행 · 5 수정일 · 6 위치 · 7 글쓴이
    private bool sortAsc = true;
    private ContextMenuStrip? menu;

    // 꾹 누르기 · 끌기
    private readonly System.Windows.Forms.Timer holdTimer = new() { Interval = 450 };
    private readonly System.Windows.Forms.Timer edgeTimer = new() { Interval = 50 }; // 끌어 옮기거나 꾹 눌러 쓸어 고르는 동안, 마우스가 표 위 · 아래 가장자리에 있으면 저절로 스크롤
    private bool dragActive;
    private int downRow = -1;
    private Point downPt;
    private bool held;               // 꾹 눌러 체크가 바뀐 직후(그 뒤의 마우스 놓기는 클릭으로 치지 않는다)
    private bool sweeping, sweepValue;   // 꾹 누른 채로 위아래로 끌면 지나가는 줄을 이어서 체크(처음 바뀐 쪽 — 체크 또는 해제 — 으로)
    private int sweepLast;
    private bool libraryOnly;            // 위쪽 [도서관] 동그라미를 골랐다: 도서관 서가의 것만

    private const int PartStar = 3;
    private static readonly string[] States = RefList.StateNames;

    /// <summary>작품 참고 자료 줄을 두 번 눌렀다(그 작품에서 연다).</summary>
    public event Action<string>? OpenRequested;
    /// <summary>작은 창으로 띄운다(도서관 서가의 자료는 두 번 눌러도 이쪽으로 — 작품이 아니라서).</summary>
    public event Action<string>? PipRequested;
    /// <summary>자료를 옮겨서 도서관 · 작품이 바뀌었다(다른 화면이 목록을 새로 읽도록).</summary>
    public event Action? ItemsChanged;

    public ReferenceLibraryView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Font = new Font(NovelStore.UiFontFamily, 10f);
        TabStop = true;
        AllowDrop = true;
        holdTimer.Tick += (_, _) => HoldFired();
        edgeTimer.Tick += (_, _) => EdgeScroll();
        Disposed += (_, _) => edgeTimer.Dispose();
        Disposed += (_, _) => { menu?.Dispose(); holdTimer.Dispose(); };
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public void SetPalette(LibraryPalette pal) { p = pal; BackColor = pal.Main; Invalidate(); }

    /// <summary>새 자료를 넣을 곳: 가장 최근에 펼친 목록(아직 펼쳐 있으면), 아니면 서가 맨 위.</summary>
    public string CurrentShelfDir => addTarget != null && expanded.Contains(addTarget) ? addTarget : LibraryShelf.RootOf(vault);

    // ───────── 자료 ─────────

    public void SetVault(string vaultPath) { vault = vaultPath; Reload(); }

    /// <summary>작품 참고 자료 · 도서관 서가를 다시 읽는다(독서상태 · 즐겨찾기 · 읽은 진행률 포함). 보던 자리는 되도록 그대로 둔다.</summary>
    public void Reload()
    {
        props = vault.Length > 0 ? LibraryProps.LoadAll(vault) : new(StringComparer.OrdinalIgnoreCase);
        bool covered = false; // 아래에서 목록을 다 읽은 뒤, 표지 없는 그림에 400×600 표지를 만든다
        var nov = new List<Item>();
        var lib = new List<Item>();
        var fol = new List<Item>();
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
                    long size = 0; DateTime mod = DateTime.MinValue;
                    try { var fi = new FileInfo(f); size = fi.Length; mod = fi.LastWriteTime; } catch { }
                    double prog = AppShared.Library.Find(f)?.Progress ?? 0;
                    nov.Add(new Item(f, dir, title, name, RefList.Kind(f), size, state, fav, prog, mod, Loan: meta.RefLoans?.ContainsKey(name) == true));
                }
            }
            string root = LibraryShelf.RootOf(vault);
            var favs = LibraryShelf.Favorites(vault);
            void AddLib(string dir)
            {
                foreach (var f in LibraryShelf.FilesIn(dir))
                {
                    long size = 0; DateTime mod = DateTime.MinValue;
                    try { var fi = new FileInfo(f); size = fi.Length; mod = fi.LastWriteTime; } catch { }
                    double prog = AppShared.Library.Find(f)?.Progress ?? 0;
                    lib.Add(new Item(f, "", "도서관", Path.GetFileName(f), RefList.Kind(f), size, States[0], favs.Contains(Path.GetRelativePath(root, f)), prog, mod));
                }
            }
            AddLib(root);
            foreach (var listDir in LibraryShelf.Lists(vault))
            {
                AddLib(listDir);
                DateTime mod = DateTime.MinValue; try { mod = new DirectoryInfo(listDir).LastWriteTime; } catch { }
                fol.Add(new Item(listDir, "", "도서관", Path.GetFileName(listDir), "목록", LibraryShelf.FilesIn(listDir).Count, States[0], false, 0, mod, Row.Folder));
            }
        }
        novelItems = nov; libItems = lib; folders = fol;
        if (vault.Length > 0)
        {
            covered = LibraryShelf.EnsureImageCovers(vault, lib.Concat(nov).Select(i => i.Path));
            if (covered) props = LibraryProps.LoadAll(vault);
        }
        expanded.RemoveWhere(e => !folders.Any(f => SamePath(f.Path, e))); // 없어진 목록은 펼침에서 뺀다
        if (addTarget != null && !expanded.Contains(addTarget)) addTarget = null;
        var all = novelItems.Concat(libItems).Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        checkedPaths.RemoveWhere(c => !all.Contains(c));
        if (selectedPath != null && !all.Contains(selectedPath) && !folders.Any(f => SamePath(f.Path, selectedPath))) selectedPath = null;
        ClampOffset();
        Invalidate();
    }

    private string queryBy = "전체"; // 전체 · 제목 · 내용 · 글쓴이
    private readonly Dictionary<string, string> authorCache = new(), contentCache = new();

    public void SetQuery(string q, string by = "전체") { q = q.Trim(); if (q == query && by == queryBy) return; query = q; queryBy = by; offset = 0; Invalidate(); }

    private string AuthorOf(Item it) => PropsOf(it) is { Author.Length: > 0 } pr ? pr.Author : AuthorOf(it.Path);
    private bool TagHit(Item it) => PropsOf(it) is { } pr && pr.Tags.Any(tg => Has(tg, query));
    private string AuthorOf(string path) { if (!authorCache.TryGetValue(path, out var a)) authorCache[path] = a = Directory.Exists(path) ? "" : LibraryShelf.AuthorOf(path); return a; }
    private string ContentOf(string path) { if (!contentCache.TryGetValue(path, out var c)) contentCache[path] = c = Directory.Exists(path) ? "" : LibraryShelf.ReadText(path); return c; }
    private static bool Has(string s, string q) => s.Contains(q, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>위쪽 동그라미에서 고른 작품(null이면 전체).</summary>
    public void SetNovel(string? novelDir)
    {
        libraryOnly = novelDir == NovelCircleStrip.LibraryKey;
        novelFilter = libraryOnly ? null : novelDir;
        offset = 0; ClampOffset(); Invalidate();
    }

    private static bool SameDir(string? a, string? b) => a != null && b != null && string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    private static bool SamePath(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private bool Matches(Item i) =>
        query.Length == 0
        || (queryBy is "전체" or "제목" && Has(i.Name, query))
        || (queryBy == "전체" && Has(i.Novel, query))
        || (queryBy is "전체" or "글쓴이" && Has(AuthorOf(i), query))
        || (queryBy == "전체" && TagHit(i))
        || (queryBy is "전체" or "내용" && Has(ContentOf(i.Path), query));

    private IEnumerable<Item> Files()
    {
        if (novelFilter != null) return novelItems.Where(i => SameDir(i.NovelDir, novelFilter) && Matches(i));
        if (libraryOnly) return libItems.Where(i => SameDir(Path.GetDirectoryName(i.Path), LibraryShelf.RootOf(vault)) && Matches(i));
        return libItems.Where(i => SameDir(Path.GetDirectoryName(i.Path), LibraryShelf.RootOf(vault)) && Matches(i)).Concat(novelItems.Where(Matches));
    }

    private List<Item> SortItems(IEnumerable<Item> items)
    {
        var q = items.ToList();
        if (sortCol < 0) return q.OrderBy(i => Path.GetFileNameWithoutExtension(i.Name), NaturalStringComparer.Instance).ToList(); // 정렬을 고르지 않으면 이름 순서(도서관 · 작품 구분 없이)
        IOrderedEnumerable<Item> o = sortCol switch
        {
            0 => sortAsc ? q.OrderByDescending(i => i.Fav) : q.OrderBy(i => i.Fav), // ★ 오름차순 = 즐겨찾기가 위로
            1 => sortAsc ? q.OrderBy(i => Path.GetFileNameWithoutExtension(i.Name), NaturalStringComparer.Instance) : q.OrderByDescending(i => Path.GetFileNameWithoutExtension(i.Name), NaturalStringComparer.Instance),
            2 => sortAsc ? q.OrderBy(i => i.Kind, StringComparer.CurrentCulture) : q.OrderByDescending(i => i.Kind, StringComparer.CurrentCulture),
            3 => sortAsc ? q.OrderBy(i => i.Size) : q.OrderByDescending(i => i.Size),
            4 => sortAsc ? q.OrderBy(i => i.Progress) : q.OrderByDescending(i => i.Progress),
            7 => sortAsc ? q.OrderBy(i => AuthorOf(i), NaturalStringComparer.Instance) : q.OrderByDescending(i => AuthorOf(i), NaturalStringComparer.Instance),
            6 => sortAsc ? q.OrderBy(i => i.Novel, NaturalStringComparer.Instance) : q.OrderByDescending(i => i.Novel, NaturalStringComparer.Instance),
            _ => sortAsc ? q.OrderBy(i => i.Modified) : q.OrderByDescending(i => i.Modified),
        };
        return o.ToList();
    }

    /// <summary>표에 보이는 줄들: 목록(폴더) 줄과 — 펼쳐 둔 목록이면 — 그 밑에 안의 자료, 그 다음 서가 맨 위 자료와 작품들의 참고 자료.
    /// 검색 중에는 이름이 맞는 자료가 든 목록이 저절로 펼쳐진다.</summary>
    private List<Item> Rows()
    {
        var rows = new List<Item>();
        if (novelFilter == null)
            foreach (var f in folders)
            {
                var kids = libItems.Where(i => SameDir(Path.GetDirectoryName(i.Path), f.Path) && Matches(i)).ToList();
                bool nameHit = query.Length == 0 || (queryBy is "전체" or "제목" && Has(f.Name, query));
                if (!nameHit && kids.Count == 0) continue;
                rows.Add(f);
                if (expanded.Contains(f.Path) || (query.Length > 0 && kids.Count > 0)) rows.AddRange(SortItems(kids).Select(k => k with { Child = true }));
            }
        rows.AddRange(SortItems(Files()));
        return rows;
    }

    private void Replace(Item old, Item now)
    {
        int at = novelItems.FindIndex(i => SamePath(i.Path, old.Path));
        if (at >= 0) novelItems[at] = now;
        else if ((at = libItems.FindIndex(i => SamePath(i.Path, old.Path))) >= 0) libItems[at] = now;
        Invalidate();
    }

    // ───────── 일 ─────────

    private void SetState(Item it, string state)
    {
        if (it.Lib) return;
        NovelStore.SaveRefState(it.NovelDir, it.Name, state);
        Replace(it, it with { State = state });
    }

    private void ToggleFav(Item it)
    {
        if (it.Lib) { bool on = LibraryShelf.ToggleFavorite(vault, it.Path); Replace(it, it with { Fav = on }); return; }
        NovelStore.ToggleRefFavorite(it.NovelDir, it.Name);
        Replace(it, it with { Fav = !it.Fav });
    }

    /// <summary>목록 줄을 누르면 안의 자료가 줄 밑에 펼쳐지고, 다시 누르면 접힌다.</summary>
    private void ToggleFolder(Item f)
    {
        long now = Environment.TickCount64;
        if (SamePath(lastFolderPath, f.Path) && now - lastFolderTick < SystemInformation.DoubleClickTime) return; // 두 번 누름의 둘째 놓기는 무시(펴자마자 접히지 않게)
        lastFolderPath = f.Path; lastFolderTick = now;
        if (expanded.Remove(f.Path)) { if (SamePath(addTarget, f.Path)) addTarget = null; }
        else { expanded.Add(f.Path); addTarget = f.Path; }
        ClampOffset();
        Invalidate();
    }

    private void Open(Item it)
    {
        if (!File.Exists(it.Path)) { Reload(); return; }
        if (it.Lib) PipRequested?.Invoke(it.Path); // 서가의 자료는 어느 작품 것도 아니라서 작은 창으로 본다
        else OpenRequested?.Invoke(it.Path);
    }

    private void Pip(Item it) { if (File.Exists(it.Path)) PipRequested?.Invoke(it.Path); else Reload(); }

    private static void ShowInExplorer(Item it)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", it.Type == Row.Folder ? $"\"{it.Path}\"" : $"/select,\"{it.Path}\""); }
        catch (Exception ex) { AppLog.Write("탐색기에서 도서관 자료를 보여 주지 못했어요", ex); }
    }

    private void Warn(string msg) => MessageBox.Show(FindForm(), msg, AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>끌어 온(또는 메뉴로 고른) 자료들을 목록 폴더로 옮긴다. 작품이 빌린 자료를 서가로 돌려 놓으면 빌린 기록도 지운다.</summary>
    private void MoveToShelf(IEnumerable<string> paths, string destDir)
    {
        try
        {
            var list = paths.ToList();
            foreach (var f in list)
                if (NovelStore.IsReferencePath(f) && Path.GetDirectoryName(Path.GetDirectoryName(f)) is string novel && NovelStore.LoanOrigin(novel, Path.GetFileName(f)) != null)
                {
                    NovelStore.ClearLoan(novel, Path.GetFileName(f));
                    NovelStore.ReleaseReference(novel, Path.GetFileName(f));
                }
            LibraryShelf.Move(list, destDir);
        }
        catch (Exception ex) { Warn($"옮기지 못했어요: {ex.Message}"); }
        checkedPaths.Clear();
        Reload();
        ItemsChanged?.Invoke();
    }

    // ───────── 삭제(휴지통) ─────────

    /// <summary>도서관 서가의 자료(작품의 참고 자료는 작품 쪽에서 지운다)만 골라 휴지통으로 보낸다. 여러 개이거나 확인이 필요하면 먼저 묻는다.</summary>
    private void DeleteFiles(IEnumerable<string> paths)
    {
        string root = LibraryShelf.RootOf(vault);
        var list = paths.Where(f => File.Exists(f) && LibraryShelf.IsInShelf(vault, f)).ToList();
        if (list.Count == 0) { Warn("도서관에 있는 소설 · 그림만 여기서 지울 수 있어요.\n작품의 참고 자료는 그 작품의 [참고 자료] 탭에서 지워 주세요."); return; }
        string what = list.Count == 1 ? $"'{Path.GetFileNameWithoutExtension(list[0])}'" : $"선택한 {list.Count}개";
        if (MessageBox.Show(FindForm(), $"{what}을(를) 삭제할까요?", AppShared.AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        foreach (var f in list)
        {
            try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); }
            catch (Exception ex) { Warn($"지우지 못했어요: {ex.Message}"); break; }
        }
        checkedPaths.Clear();
        Reload();
        ItemsChanged?.Invoke();
    }

    /// <summary>목록(폴더)을 안의 자료째 휴지통으로 보낸다.</summary>
    private void DeleteList(Item f)
    {
        int n = LibraryShelf.FilesIn(f.Path).Count;
        string msg = n > 0 ? $"'{f.Name}' 목록을 안의 자료 {n}개와 함께 삭제할까요?" : $"'{f.Name}' 목록을 삭제할까요?";
        if (MessageBox.Show(FindForm(), msg, AppShared.AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(f.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); }
        catch (Exception ex) { Warn($"지우지 못했어요: {ex.Message}"); return; }
        expanded.Remove(f.Path);
        Reload();
        ItemsChanged?.Invoke();
    }

    private List<string> DraggedPaths(Item it) => checkedPaths.Contains(it.Path) ? checkedPaths.ToList() : new List<string> { it.Path };

    // ───────── 자리 ─────────

    private int HeaderH => S(40);
    private int RowH => S(56);
    private bool Selecting => checkedPaths.Count > 0;
    private Rectangle TableRect => new(0, 0, Math.Max(S(120), Width), Math.Max(10, Height));

    private sealed record Cols(int Star, int Cover, int Holder, int Mod, int Progress, int Size, int Kind, int TitleW, int TitleX, int Author);

    private const int WStar = 60, WCover = 72, WHolder = 150, WMod = 112, WProg = 70, WSize = 90, WKind = 100, WAuthor = 72; // 글쓴이 열은 표지 열과 같은 길이

    /// <summary>표의 열 자리: ★ · 표지는 맨 왼쪽, 나머지는 오른쪽 끝에서부터. 좁으면 종류 → 크기 → 진행 → 위치 순서로 뺀다(제목은 좁아져도 150은 남긴다).</summary>
    private Cols ColumnsFor(Rectangle tr)
    {
        int star = tr.X, cover = star + S(WStar), authorX = cover + S(WCover);
        int avail = tr.Width - S(WStar) - S(WCover) - S(WMod) - S(150);
        bool author = avail >= S(WAuthor); if (author) avail -= S(WAuthor); // 표지와 제목 사이
        int titleX = authorX + (author ? S(WAuthor) : 0);
        bool holder = avail >= S(WHolder); if (holder) avail -= S(WHolder);
        bool prog = avail >= S(WProg); if (prog) avail -= S(WProg);
        bool size = avail >= S(WSize); if (size) avail -= S(WSize);
        bool kind = avail >= S(WKind);
        int x = tr.Right;
        int mod = x -= S(WMod);
        int progress = prog ? (x -= S(WProg)) : -1;
        int sizeX = size ? (x -= S(WSize)) : -1;
        int kindX = kind ? (x -= S(WKind)) : -1;
        int holderX = holder ? (x -= S(WHolder)) : -1;
        return new Cols(star, cover, holderX, mod, progress, sizeX, kindX, Math.Max(10, x - titleX - S(12)), titleX, author ? authorX : -1);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); ClampOffset(); }

    private void ClampOffset() => offset = Math.Clamp(offset, 0, Math.Max(0, Rows().Count * RowH - (Height - HeaderH)));

    /// <summary>머리줄의 어느 열인가(0 ★ · 1 제목 · 2 종류 · 3 크기 · 4 진행 · 5 수정일, 아니면 -1).</summary>
    private int HeaderAt(Point pt)
    {
        if (pt.Y < 0 || pt.Y >= HeaderH) return -1;
        var c = ColumnsFor(TableRect);
        if (pt.X >= c.Mod) return 5;
        if (c.Progress >= 0 && pt.X >= c.Progress) return 4;
        if (c.Size >= 0 && pt.X >= c.Size) return 3;
        if (c.Kind >= 0 && pt.X >= c.Kind) return 2;
        if (c.Holder >= 0 && pt.X >= c.Holder) return 6;
        if (pt.X < c.Cover) return 0;
        if (c.Author >= 0 && pt.X >= c.Author && pt.X < c.TitleX) return 7;
        return pt.X < c.TitleX ? -1 : 1; // 표지 머리는 정렬 없음
    }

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
        return pt.X < c.Cover ? PartStar : 0;
    }

    // ───────── 입력 ─────────

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (sweeping && e.Button == MouseButtons.Left) { Sweep(e.Location); return; }
        if (e.Button == MouseButtons.Left && downRow >= 0 && !held)
        {
            var d = SystemInformation.DragSize;
            if (Math.Abs(e.X - downPt.X) > d.Width / 2 || Math.Abs(e.Y - downPt.Y) > d.Height / 2)
            {
                holdTimer.Stop();
                var rows = Rows();
                int from = downRow; downRow = -1;
                if (from < rows.Count && rows[from].Type == Row.File)
                {
                    var data = new DataObject();
                    data.SetData(DragFormat, DraggedPaths(rows[from]).ToArray());
                    dragActive = true; edgeTimer.Start();
                    try { DoDragDrop(data, DragDropEffects.Move); } // 목록 줄이나 작품 동그라미 위에서 놓는다
                    finally { dragActive = false; }
                    dropRow = -1; Invalidate();
                }
                return;
            }
        }
        int r = RowAt(e.Location), part = r >= 0 ? PartAt(e.Location) : 0;
        if (r != hoverRow || part != hoverPart) { hoverRow = r; hoverPart = part; Invalidate(); }
        Cursor = r >= 0 || HeaderAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverRow = -1; hoverPart = 0; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        offset -= Math.Sign(e.Delta) * RowH;
        ClampOffset();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        held = false;
        int r = RowAt(e.Location);
        if (e.Button == MouseButtons.Left && r >= 0 && PartAt(e.Location) != PartStar && Rows()[r].Type == Row.File)
        {
            downRow = r; downPt = e.Location;
            holdTimer.Stop(); holdTimer.Start(); // 꾹 누르면 체크 표시
        }
        else downRow = -1;
    }

    private void HoldFired()
    {
        holdTimer.Stop();
        var rows = Rows();
        if (downRow < 0 || downRow >= rows.Count || MouseButtons != MouseButtons.Left) { downRow = -1; return; }
        ToggleCheck(rows[downRow]);
        edgeTimer.Start();
        sweeping = true; sweepValue = checkedPaths.Contains(rows[downRow].Path); sweepLast = downRow; // 누른 채로 위아래로 끌면 이어서
        held = true;
        downRow = -1;
    }

    /// <summary>꾹 눌러 체크한 뒤 누른 채로 끄는 동안: 처음 줄에서 지금 줄까지(중간에 건너뛴 줄 포함) 같은 값(체크 또는 해제)으로 맞춘다. 위 · 아래 끝에 닿으면 표도 같이 스크롤한다.</summary>
    /// <summary>끌어 옮기는 중(또는 쓸어 고르는 중)에 마우스가 표 위쪽 · 아래쪽 가장자리에 가 있으면 그쪽으로 저절로 스크롤한다(가장자리에 가까울수록 빠르게).</summary>
    private void EdgeScroll()
    {
        if (!dragActive && !sweeping) { edgeTimer.Stop(); return; }
        var pt = PointToClient(MousePosition);
        if (pt.X < 0 || pt.X > Width) return;
        if (sweeping) { Sweep(pt); return; } // 쓸어 고르기는 스크롤하면서 고른 줄도 이어 넓힌다
        int zone = S(56), top = HeaderH + zone, bottom = Height - zone;
        int dy = 0;
        if (pt.Y > bottom) dy = Math.Max(S(5), (int)((long)Math.Min(zone, pt.Y - bottom) * RowH / zone));
        else if (pt.Y < top && pt.Y > -S(300)) dy = -Math.Max(S(5), (int)((long)Math.Min(zone, top - pt.Y) * RowH / zone));
        if (dy == 0) return;
        int before = offset;
        offset += dy; ClampOffset();
        if (offset != before) Invalidate();
    }

    private void Sweep(Point pt)
    {
        var rows = Rows();
        if (rows.Count == 0) return;
        if (pt.Y > Height - S(40)) { offset += RowH / 2; ClampOffset(); }
        else if (pt.Y < HeaderH + S(40)) { offset -= RowH / 2; ClampOffset(); }
        int r = Math.Clamp((pt.Y - HeaderH + offset) / RowH, 0, rows.Count - 1);
        if (r == sweepLast) { Invalidate(); return; }
        int from = Math.Min(sweepLast, r), to = Math.Max(sweepLast, r);
        for (int i = from; i <= to; i++)
        {
            if (rows[i].Type != Row.File) continue;
            if (sweepValue) checkedPaths.Add(rows[i].Path); else checkedPaths.Remove(rows[i].Path);
        }
        sweepLast = r;
        Invalidate();
    }

    private void ToggleCheck(Item it)
    {
        if (!checkedPaths.Remove(it.Path)) checkedPaths.Add(it.Path);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        holdTimer.Stop();
        downRow = -1;
        sweeping = false;
        if (held) { held = false; return; } // 꾹 눌러 체크가 바뀐 뒤의 놓기
        if (e.Button == MouseButtons.Left && HeaderAt(e.Location) is int h && h >= 0)
        {
            // 머리를 누르면 그 열로 정렬하고, 같은 열을 다시 누르면 위아래(오름 · 내림)가 바뀐다
            if (sortCol == h) sortAsc = !sortAsc;
            else { sortCol = h; sortAsc = h is 0 or 1 or 2 or 6 or 7; } // 제목 · 종류는 가나다 순부터, ★은 즐겨찾기가 위로, 크기 · 진행 · 수정일은 큰 것(최근)부터
            offset = 0;
            Invalidate();
            return;
        }
        int r = RowAt(e.Location);
        if (r < 0) { if (e.Button == MouseButtons.Left && Selecting) { checkedPaths.Clear(); Invalidate(); } return; }
        var it = Rows()[r];
        selectedPath = it.Path;
        if (e.Button == MouseButtons.Right) { Invalidate(); ShowRowMenu(it); return; }
        if (it.Type == Row.Folder && e.Button == MouseButtons.Left) { ToggleFolder(it); return; }
        if (it.Type != Row.File || e.Button != MouseButtons.Left) { Invalidate(); return; }
        if (PartAt(e.Location) == PartStar) { ToggleFav(it); return; }
        if (Selecting) { ToggleCheck(it); return; } // 체크를 시작한 뒤에는 짧게 눌러도 체크가 바뀐다
        Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || HeaderAt(e.Location) >= 0) return;
        int r = RowAt(e.Location);
        if (r < 0 || PartAt(e.Location) != 0) return;
        var it = Rows()[r];
        if (it.Type != Row.File) return; // 목록 줄은 한 번 누르면 펴고 접는다
        BeginInvoke(() => Open(it));
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.Enter or Keys.Escape or Keys.Delete || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape && Selecting) { checkedPaths.Clear(); e.Handled = true; Invalidate(); return; }
        if (e.KeyCode == Keys.Delete)
        {
            e.Handled = true;
            if (Selecting) { DeleteFiles(checkedPaths.ToList()); return; }
            if (Rows().FirstOrDefault(i => SamePath(i.Path, selectedPath)) is { } sel) { if (sel.Type == Row.Folder) DeleteList(sel); else DeleteFiles(new[] { sel.Path }); }
            return;
        }
        var rows = Rows();
        if (rows.Count == 0) return;
        int at = rows.FindIndex(i => SamePath(i.Path, selectedPath));
        if (e.KeyCode == Keys.Enter && at >= 0)
        {
            var it = rows[at]; e.Handled = true;
            if (it.Type == Row.Folder) ToggleFolder(it);
            else BeginInvoke(() => Open(it));
        }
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

    // ───────── 끌어 놓기(목록 줄 위) ─────────

    /// <summary>끌어 온 자료를 놓을 수 있는 줄(목록 줄, 또는 펼쳐진 목록 안의 자료 줄 — 그 목록으로). 없으면 -1.</summary>
    private int DropTarget(DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DragFormat) != true) return -1;
        var pt = PointToClient(new Point(e.X, e.Y));
        int r = RowAt(pt);
        if (r < 0) return -1;
        var rows = Rows();
        var it = rows[r];
        if (it.Type == Row.Folder) return r;
        if (it.Child) { string dir = Path.GetDirectoryName(it.Path) ?? ""; return rows.FindIndex(x => x.Type == Row.Folder && SameDir(x.Path, dir)); }
        return -1;
    }

    /// <summary>끌어 온 자료 중 목록 안에 있던 것이 있고, 놓은 자리가 목록 줄이 아닐 때: 목록 밖(도서관 맨 위)으로 내보내는 것이다.</summary>
    private bool DropsToRoot(DragEventArgs e)
    {
        if (e.Data?.GetData(DragFormat) is not string[] paths) return false;
        var pt = PointToClient(new Point(e.X, e.Y));
        if (pt.Y < HeaderH) return false;
        return paths.Any(f => LibraryShelf.IsInList(vault, f));
    }

    protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); OnDragOver(e); }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        int r = DropTarget(e);
        bool toRoot = r < 0 && DropsToRoot(e);
        e.Effect = r >= 0 || toRoot ? DragDropEffects.Move : DragDropEffects.None;
        if (r != dropRow || toRoot != dropRoot) { dropRow = r; dropRoot = toRoot; Invalidate(); }
    }

    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropRow = -1; dropRoot = false; Invalidate(); }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        int r = DropTarget(e);
        bool toRoot = r < 0 && DropsToRoot(e);
        dropRow = -1; dropRoot = false;
        if (e.Data?.GetData(DragFormat) is not string[] paths || (r < 0 && !toRoot)) { Invalidate(); return; }
        if (r < 0) { MoveToShelf(paths.Where(f => LibraryShelf.IsInList(vault, f)), LibraryShelf.RootOf(vault)); return; } // 목록 안에 있던 자료만 밖으로
        MoveToShelf(paths, Rows()[r].Path); // 놓은 목록으로
    }

    // ───────── 메뉴 ─────────

    private void ShowRowMenu(Item it)
    {
        menu?.Dispose();
        var cm = menu = new ContextMenuStrip();
        MenuGuard.Attach(cm);
        if (it.Type == Row.Folder)
        {
            cm.Items.Add(expanded.Contains(it.Path) ? "접기" : "펼치기", null, (_, _) => BeginInvoke(() => { lastFolderPath = null; ToggleFolder(it); }));
            cm.Items.Add("이름 바꾸기…", null, (_, _) => BeginInvoke(() => RenameList(it)));
            cm.Items.Add("탐색기에서 보기", null, (_, _) => ShowInExplorer(it));
            cm.Items.Add("삭제", null, (_, _) => BeginInvoke(() => DeleteList(it)));
            cm.Show(Cursor.Position);
            return;
        }
        cm.Items.Add("열기", null, (_, _) => BeginInvoke(() => Open(it)));
        cm.Items.Add("PIP로 보기", null, (_, _) => BeginInvoke(() => Pip(it)));
        cm.Items.Add("탐색기에서 보기", null, (_, _) => ShowInExplorer(it));
        cm.Items.Add("속성…", null, (_, _) => BeginInvoke(() => ShowProperties(it)));
        cm.Items.Add(new ToolStripSeparator());
        var moveTo = new ToolStripMenuItem(checkedPaths.Contains(it.Path) && checkedPaths.Count > 1 ? $"선택한 {checkedPaths.Count}개를 목록으로 옮기기" : "목록으로 옮기기");
        moveTo.DropDownItems.Add("도서관 맨 위로", null, (_, _) => BeginInvoke(() => MoveToShelf(DraggedPaths(it), LibraryShelf.RootOf(vault))));
        foreach (var f in folders) { var dest = f.Path; moveTo.DropDownItems.Add(f.Name, null, (_, _) => BeginInvoke(() => MoveToShelf(DraggedPaths(it), dest))); }
        cm.Items.Add(moveTo);
        if (!it.Lib)
        {
            var state = new ToolStripMenuItem("독서상태");
            foreach (var st in States) { string s = st; state.DropDownItems.Add(new ToolStripMenuItem(s, null, (_, _) => BeginInvoke(() => SetState(it, s))) { Checked = it.State == s }); }
            cm.Items.Add(state);
        }
        cm.Items.Add(it.Fav ? "즐겨찾기 해제" : "즐겨찾기", null, (_, _) => BeginInvoke(() => ToggleFav(it)));
        if (it.Lib)
        {
            cm.Items.Add(new ToolStripSeparator());
            cm.Items.Add(checkedPaths.Contains(it.Path) && checkedPaths.Count > 1 ? $"선택한 {checkedPaths.Count}개 삭제" : "삭제", null, (_, _) => BeginInvoke(() => DeleteFiles(DraggedPaths(it))));
        }
        if (Selecting) cm.Items.Add("선택 해제", null, (_, _) => { checkedPaths.Clear(); Invalidate(); });
        cm.Show(Cursor.Position);
    }

    private void ShowProperties(Item it)
    {
        if (vault.Length == 0) return;
        using var dlg = new BookPropertiesDialog(vault, it.Name, LibraryShelf.AuthorOf(it.Path), PropsOf(it) ?? new LibraryProps.Props(), p);
        if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK) return;
        try
        {
            string key = it.Name;
            if (dlg.NewTitle != Path.GetFileNameWithoutExtension(it.Name))
            {
                string now = LibraryShelf.RenameBook(vault, it.Path, dlg.NewTitle);
                key = Path.GetFileName(now);
                if (selectedPath != null && SamePath(selectedPath, it.Path)) selectedPath = now;
            }
            LibraryProps.Set(vault, key, dlg.Result);
        }
        catch (Exception ex) { Warn(ex.Message); Reload(); return; }
        Reload();
    }

    private void RenameList(Item it)
    {
        using var dlg = new NovelInputDialog("목록 이름 바꾸기", "목록 이름", it.Name);
        if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK || dlg.FirstValue.Length == 0) return;
        try
        {
            string now = LibraryShelf.RenameList(it.Path, dlg.FirstValue);
            if (expanded.Remove(it.Path)) { expanded.Add(now); if (SamePath(addTarget, it.Path)) addTarget = now; } // 펼쳐 둔 채로 이름만 바뀐다
            Reload();
        }
        catch (Exception ex) { Warn(ex.Message); }
    }

    // ───────── 그리기 ─────────

    private static string SizeText(long b) => b >= 1 << 20 ? $"{b / 1048576.0:0.#}MB" : b >= 1 << 10 ? $"{b / 1024.0:0}KB" : $"{b}B";

    /// <summary>표지 칸: 이미지 자료는 작은 그림으로, 그 밖은 종류 아이콘을 담은 둥근 칸.</summary>
    private void DrawCover(Graphics g, Item it, Cols c, Rectangle r, Font icon)
    {
        int w = S(38), h = S(46);
        string? own = PropsOf(it) is { Cover.Length: > 0 } pc ? LibraryProps.CoverPath(vault, pc) : null; // 속성에서 넣은 표지 사진(2:3)
        if (own != null) w = S(31);
        var cr = new Rectangle(c.Cover + (S(WCover) - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        using var cp = LibraryPalette.Rounded(cr, S(6));
        var th = CoverThumbs.Get(own ?? it.Path);
        if (th != null)
        {
            var st = g.Save(); g.SetClip(cp, CombineMode.Intersect);
            g.DrawImage(th, cr); g.Restore(st);
            using var bp = new Pen(p!.Line); g.DrawPath(bp, cp);
        }
        else
        {
            using var tb = new SolidBrush(p!.AccentSoft); g.FillPath(tb, cp);
            TextRenderer.DrawText(g, NovelStore.ReferenceGlyph(it.Path), icon, cr, p.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>제목 밑 줄: 현재 상태(연재중 · 연재 중단 · 완결)와 #태그들을 작은 알약으로. 칸을 넘으면 잘라 낸다.</summary>
    private void DrawTags(Graphics g, LibraryProps.Props pr, int x, int y, int maxW, Font small)
    {
        int h = S(20), right = x + Math.Max(0, maxW);
        void Chip(string text, Color back, Color fore)
        {
            int cw = TextRenderer.MeasureText(text, small, Size.Empty, TextFormatFlags.NoPadding).Width + S(16);
            if (x + cw > right) return;
            var rc = new Rectangle(x, y, cw, h);
            using (var path = LibraryPalette.Rounded(rc, h / 2)) using (var b = new SolidBrush(back)) g.FillPath(b, path);
            TextRenderer.DrawText(g, text, small, rc, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += cw + S(5);
        }
        if (pr.Status.Length > 0)
        {
            Color sc = pr.Status switch { "완결" => Color.FromArgb(0x4C, 0x9A, 0x6A), "연재 중단" => Color.FromArgb(0xC0, 0x6A, 0x5A), _ => p!.Accent };
            Chip(pr.Status, Themes.Blend(p!.Main, sc, p.Dark ? 0.30f : 0.16f), sc);
        }
        foreach (var tg in pr.Tags) Chip("#" + tg, Themes.Blend(p!.Main, p.Fore, 0.07f), p.Dim);
    }

    /// <summary>위치 칸의 알약: 도서관 자료는 "도서관"(강조색), 작품이 가진 참고 자료(빌려 간 것 포함)는 그 작품 이름(옅은 회색). 어느 자료든 결국 도서관 것이라 따로 색을 두지 않는다.</summary>
    private void DrawHolder(Graphics g, Item it, Cols c, Rectangle r, Font small)
    {
        int w = S(WHolder);
        int cw = Math.Min(w - S(14), TextRenderer.MeasureText(it.Novel, small, Size.Empty, TextFormatFlags.NoPadding).Width + S(24));
        var chip = new Rectangle(c.Holder + (w - cw) / 2, r.Y + (r.Height - S(26)) / 2, cw, S(26));
        Color back = it.Lib ? p!.AccentSoft : Themes.Blend(p!.Main, p.Fore, 0.07f);
        Color fore = it.Lib ? p.Accent : p.Dim;
        using (var pp = LibraryPalette.Rounded(chip, chip.Height / 2)) using (var pb = new SolidBrush(back)) g.FillPath(pb, pp);
        TextRenderer.DrawText(g, it.Novel, small, chip, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (p == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const TextFormatFlags F = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        using var icon = new Font(MainForm.IconFontName(), 10.5f);
        using var small = new Font(Font.FontFamily, 9.5f);
        using var bold = new Font(Font, FontStyle.Bold);
        var line = Themes.Blend(p.Main, p.Fore, 0.10f);
        var tr = TableRect;
        var c = ColumnsFor(tr);

        // 표 줄
        var rows = Rows();
        var clip = g.Clip;
        g.SetClip(new Rectangle(tr.X, HeaderH, tr.Width, Math.Max(0, Height - HeaderH)));
        for (int i = 0; i < rows.Count; i++)
        {
            var r = RowRect(i);
            if (r.Bottom < HeaderH || r.Y > Height) continue;
            var it = rows[i];
            bool isChecked = checkedPaths.Contains(it.Path), sel = SamePath(it.Path, selectedPath);
            if (i == dropRow) // 끌어 온 자료를 놓을 수 있는 목록 줄
            {
                using var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.26f : 0.16f)); g.FillRectangle(b, r);
                using var pen = new Pen(p.Accent, Math.Max(1.5f, S(2))); g.DrawRectangle(pen, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
            }
            else if (isChecked) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.20f : 0.12f))) g.FillRectangle(b, r);
            else if (sel) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.16f : 0.09f))) g.FillRectangle(b, r);
            else if (i == hoverRow) using (var b = new SolidBrush(p.CardHover)) g.FillRectangle(b, r);
            using (var pen = new Pen(line)) g.DrawLine(pen, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);

            int tx = c.TitleX + S(6) + (it.Child ? S(26) : 0); // 목록 안의 자료는 한 칸 들여 쓴다
            if (it.Type == Row.File) DrawCover(g, it, c, r, icon); // 표지(이미지는 작은 그림, 그 밖은 종류 아이콘 칸)
            if (it.Type == Row.Folder)
            {
                // 펼침 표시(▾ 펼침 · ▸ 접힘) + 목록 아이콘 + 이름
                float u2 = DeviceDpi / 96f;
                using (var cp = new Pen(p.Dim, Math.Max(1.4f, 1.5f * u2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    Shapes.Chevron(g, cp, c.Star + S(WStar) / 2f, r.Y + r.Height / 2f, 3.5f * u2, 2f * u2, expanded.Contains(it.Path) ? Arrow.Down : Arrow.Right);
                TextRenderer.DrawText(g, "", icon, new Rectangle(tx, r.Y, S(22), r.Height), p.Accent, F | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, it.Name, bold, new Rectangle(tx + S(30), r.Y, Math.Max(10, c.TitleW - S(30)), r.Height), p.Fore, F);
                if (c.Holder >= 0) DrawHolder(g, it, c, r, small); // 목록은 모두 도서관 소속
                if (c.Kind >= 0) TextRenderer.DrawText(g, "목록", small, new Rectangle(c.Kind, r.Y, S(WKind), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
                if (c.Size >= 0) TextRenderer.DrawText(g, $"{it.Size}개", small, new Rectangle(c.Size, r.Y, S(WSize), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, it.Modified == DateTime.MinValue ? "—" : it.Modified.ToString("yyyy-MM-dd"), small, new Rectangle(c.Mod, r.Y, S(WMod), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
                continue;
            }

            // 즐겨찾기 ★
            bool hs = i == hoverRow && hoverPart == PartStar;
            TextRenderer.DrawText(g, it.Fav ? "" : "", icon, new Rectangle(c.Star, r.Y, S(WStar), r.Height),
                it.Fav ? Color.FromArgb(0xF2, 0xB3, 0x3D) : hs ? p.Fore : Themes.Blend(p.Main, p.Dim, 0.7f), F | TextFormatFlags.HorizontalCenter);

            // 체크 표시(꾹 눌러 고르기를 시작하면 모든 줄 앞에 동그라미가 나오고, 고른 줄은 ✓)
            if (Selecting)
            {
                int d = S(20);
                var cb = new Rectangle(tx, r.Y + (r.Height - d) / 2, d, d);
                if (isChecked)
                {
                    using var fb = new SolidBrush(p.Accent); g.FillEllipse(fb, cb);
                    using var ck = new Pen(Color.White, Math.Max(1.6f, S(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawLines(ck, new[] { new PointF(cb.X + d * 0.26f, cb.Y + d * 0.54f), new PointF(cb.X + d * 0.43f, cb.Y + d * 0.71f), new PointF(cb.X + d * 0.76f, cb.Y + d * 0.32f) });
                }
                else using (var rp = new Pen(Themes.Blend(p.Main, p.Dim, 0.6f), Math.Max(1.2f, S(1)))) g.DrawEllipse(rp, cb);
                tx += d + S(10);
            }

            // 제목은 왼쪽 정렬(아이콘 + 이름, 길면 줄임표), 나머지 열은 머리줄처럼 가운데
            var itemProps = PropsOf(it);
            bool hasTags = itemProps != null && (itemProps.Tags.Count > 0 || itemProps.Status.Length > 0);
            int titleY = hasTags ? r.Y + S(5) : r.Y, titleH = hasTags ? S(28) : r.Height; // 태그가 있으면 제목은 위로 올리고 그 밑에 태그를 놓는다
            TextRenderer.DrawText(g, NovelStore.ReferenceGlyph(it.Path), icon, new Rectangle(tx, titleY, S(22), titleH), p.Dim, F | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Path.GetFileNameWithoutExtension(it.Name), Font, new Rectangle(tx + S(30), titleY, Math.Max(10, c.TitleX + c.TitleW - tx - S(30)), titleH), p.Fore, F);
            if (hasTags) DrawTags(g, itemProps!, tx + S(30), r.Y + S(31), c.TitleX + c.TitleW - tx - S(30), small);
            if (c.Author >= 0) TextRenderer.DrawText(g, AuthorOf(it), small, new Rectangle(c.Author + S(4), r.Y, S(WAuthor) - S(8), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            if (c.Holder >= 0) DrawHolder(g, it, c, r, small);
            if (c.Kind >= 0) TextRenderer.DrawText(g, it.Kind, small, new Rectangle(c.Kind, r.Y, S(WKind), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            if (c.Size >= 0) TextRenderer.DrawText(g, SizeText(it.Size), small, new Rectangle(c.Size, r.Y, S(WSize), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            if (c.Progress >= 0) TextRenderer.DrawText(g, it.Progress > 0.001 ? $"{(int)Math.Round(it.Progress * 100)}%" : "—", small, new Rectangle(c.Progress, r.Y, S(WProg), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, it.Modified == DateTime.MinValue ? "—" : it.Modified.ToString("yyyy-MM-dd"), small, new Rectangle(c.Mod, r.Y, S(WMod), r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
        }
        g.Clip = clip;

        // 표 머리는 줄을 다 그린 뒤에 맨 위에: 바탕을 먼저 불투명하게 깔아, 스크롤해 올라간 줄의 글자가 머리 위로 번져 보이지 않게 한다.
        using (var cover = new SolidBrush(BackColor)) g.FillRectangle(cover, 0, 0, Width, HeaderH + S(2));
        using (var path = LibraryPalette.Rounded(new Rectangle(tr.X, 0, tr.Width, HeaderH), S(8)))
        using (var hb = new SolidBrush(Themes.Blend(p.Main, p.Fore, p.Dark ? 0.10f : 0.05f))) g.FillPath(hb, path);

        // 머리 글자는 모두 열의 가운데. 정렬 중인 열은 글자 옆에 위 · 아래 화살표
        void SortArrow(float ax)
        {
            float u = DeviceDpi / 96f;
            using var pen = new Pen(p.Fore, Math.Max(1.4f, 1.5f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            Shapes.Chevron(g, pen, ax, HeaderH / 2f, 3.5f * u, 2f * u, sortAsc ? Arrow.Up : Arrow.Down);
        }
        void Head(int col, string t, int x, int w)
        {
            var rc = new Rectangle(x, 0, w, HeaderH);
            TextRenderer.DrawText(g, t, small, rc, sortCol == col ? p.Fore : p.Dim, F | TextFormatFlags.HorizontalCenter);
            if (sortCol == col)
            {
                int tw = TextRenderer.MeasureText(g, t, small, Size.Empty, TextFormatFlags.NoPadding).Width;
                SortArrow(rc.X + rc.Width / 2f + tw / 2f + S(10));
            }
        }
        using (var starFont = new Font(MainForm.IconFontName(), 10.5f))
        {
            TextRenderer.DrawText(g, "", starFont, new Rectangle(c.Star, 0, S(WStar), HeaderH), sortCol == 0 ? p.Fore : p.Dim, F | TextFormatFlags.HorizontalCenter);
            if (sortCol == 0) SortArrow(c.Star + S(WStar) / 2f + S(18));
        }
        Head(99, "표지", c.Cover, S(WCover));
        if (c.Author >= 0) Head(7, "글쓴이", c.Author, S(WAuthor));
        Head(1, "제목", c.TitleX, c.TitleW);
        if (c.Holder >= 0) Head(6, "위치", c.Holder, S(WHolder));
        if (c.Kind >= 0) Head(2, "종류", c.Kind, S(WKind));
        if (c.Size >= 0) Head(3, "크기", c.Size, S(WSize));
        if (c.Progress >= 0) Head(4, "진행", c.Progress, S(WProg));
        Head(5, "수정일", c.Mod, S(WMod));

        if (dropRoot)
        {
            var area = new Rectangle(S(2), HeaderH + S(4), Width - S(5), Height - HeaderH - S(8));
            using (var pp = LibraryPalette.Rounded(area, S(10))) using (var dp = new Pen(p.Accent, Math.Max(2f, S(2))) { DashStyle = DashStyle.Dash }) g.DrawPath(dp, pp);
            const string hint = "여기에 놓으면 목록 밖(도서관 맨 위)으로 나와요";
            var sz = TextRenderer.MeasureText(g, hint, small, Size.Empty, TextFormatFlags.NoPadding);
            var pill = new Rectangle((Width - sz.Width) / 2 - S(14), Height - S(44), sz.Width + S(28), S(32));
            using (var pp = LibraryPalette.Rounded(pill, pill.Height / 2)) using (var pb = new SolidBrush(p.Accent)) g.FillPath(pb, pp);
            TextRenderer.DrawText(g, hint, small, pill, p.AccentFore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        if (rows.Count == 0)
        {
            string msg = libraryOnly ? "도서관이 비어 있어요.\n[+ 추가하기]에서 소설을 넣거나 목록(폴더)을 만들어 보세요."
                : novelFilter != null ? "이 작품에는 참고 자료가 없어요.\n도서관의 소설 · 그림을 이 작품 동그라미 위로 끌어 놓으면 대여돼요."
                : query.Length > 0 ? $"'{query}'에 맞는 자료가 없어요."
                : "아직 자료가 없어요.\n[+ 추가하기]에서 소설을 넣거나 목록(폴더)을 만들어 보세요.";
            TextRenderer.DrawText(g, msg, Font, new Rectangle(tr.X, HeaderH + S(30), tr.Width, S(70)), p.Dim, (F & ~TextFormatFlags.SingleLine) | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        }
        if (Selecting)
        {
            // 고른 개수 안내(아래쪽 가운데)
            string t = $"{checkedPaths.Count}개 선택 · 목록 줄이나 작품 동그라미로 끌어 놓으세요 · Esc로 해제";
            var size = TextRenderer.MeasureText(g, t, small, Size.Empty, TextFormatFlags.NoPadding);
            var pill = new Rectangle((Width - size.Width) / 2 - S(14), Height - S(44), size.Width + S(28), S(32));
            using (var pp = LibraryPalette.Rounded(pill, pill.Height / 2)) using (var pb = new SolidBrush(p.Accent)) g.FillPath(pb, pp);
            TextRenderer.DrawText(g, t, small, pill, p.AccentFore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
