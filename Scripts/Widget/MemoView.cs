using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cafeum;

/// <summary>휴지통에 버린 메모 하나(버린 때와 함께). 작품 폴더의 .cafeum-memo-trash.json에 담는다.</summary>
public sealed class MemoTrashEntry
{
    public MemoNote Note { get; set; } = new();
    public DateTime Deleted { get; set; } = DateTime.Now;
}

/// <summary>메모 휴지통. 메모 목록(MemoStore)과 따로 두어서, 휴지통에 있는 메모가 사이드바 목록이나 메모 창에 섞여 보이지 않게 한다.</summary>
internal static class MemoTrash
{
    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    private static string FileOf(string dir) => NovelFiles.PathOf(dir, NovelFiles.MemoTrashFileName);

    public static List<MemoTrashEntry> Load(string dir) => JsonFile.Load<List<MemoTrashEntry>>(FileOf(dir), Opt) ?? new();
    public static void Save(string dir, List<MemoTrashEntry> list) => JsonFile.Save(FileOf(dir), list, Opt, hidden: true);
}

/// <summary>
/// 소설 메인의 [메모] 탭: 왼쪽에 [전체 · 기본그룹(· 만든 그룹들) | 오늘 · 최근 7일 · 최근 30일 · 휴지통], 가운데 표(제목 · 그룹 · 수정일 · 생성일 · 삭제), 오른쪽에 고른 메모의 미리보기.
/// 사이드바의 메모 목록과 같은 메모들이다(같은 파일). 줄을 두 번 누르면 메모 창이 열린다. 검색은 작품 화면 맨 위의 검색칸이 SetQuery로 넘겨 준다.
/// </summary>
internal sealed class MemoView : Control
{
    private LibraryPalette? p;
    private string? dir;
    private string filter = "all";
    private string query = "";
    private string? selectedId;
    private int offset, sideOff, hoverRow = -1, hoverSide = -1;
    private bool hoverTrash;
    private readonly HashSet<string> selIds = new(); // 표에서 고른 메모들(모두 선택 · Ctrl로 여러 개 · 꾹 눌러 고르기)
    // 꾹 눌러 고르기 · 끌어서 그룹에 놓기
    internal const string DragFormat = "Cafeum.MemoIds";
    private readonly System.Windows.Forms.Timer holdTimer = new() { Interval = 450 };
    private bool holdMode;                 // 꾹 눌러 고르기를 시작했다(그 뒤에는 짧게 눌러도 선택이 바뀌고 줄 앞에 체크 동그라미가 보인다)
    private int downRow = -1, sweepLast, dropSide = -1;
    private Point downPt;
    private bool held, sweeping, sweepValue; // held: 꾹 눌러 바뀐 직후의 놓기는 클릭이 아니다 · sweeping: 누른 채 끌면 지나가는 줄도 같은 값으로
    // 메인 창의 [메모 목록]이면(mainMode) dir은 볼트 폴더(메인에서 만든 메모)이고, novelDirs의 작품들 메모도 같이 모아 보인다.
    // 작품 안에서 쓰면(SetNovel) dir 하나뿐이다. 메모를 고치거나 지우는 일은 그 메모가 저장된 폴더(OwnerDir)에 한다.
    private bool mainMode;
    private List<string> novelDirs = new();
    private readonly Dictionary<string, List<MemoTrashEntry>> trashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<MemoNote, string> owners = new(); // 메모 → 그 메모가 저장된 폴더(가장 최근에 모은 것)
    private readonly RichTextBox preview;
    private readonly StickyScrollBar previewBar; // 메모 창과 같은, 글을 가리지 않는 가는 스크롤 막대(기본 스크롤바는 화면 밖으로 밀어 낸다)
    private ContextMenuStrip? menu;

    public MemoView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Font = new Font(NovelStore.UiFontFamily, 10f);
        preview = new RichTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, Visible = false, DetectUrls = false, TabStop = false, Font = new Font(NovelStore.UiFontFamily, 10.5f) };
        Controls.Add(preview);
        previewBar = new StickyScrollBar(preview) { Visible = false };
        Controls.Add(previewBar);
        previewBar.BringToFront();
        AllowDrop = true;
        holdTimer.Tick += (_, _) => HoldFired();
        MemoStore.Changed += OnStoreChanged;
        Disposed += (_, _) => { MemoStore.Changed -= OnStoreChanged; menu?.Dispose(); holdTimer.Dispose(); };
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public void SetPalette(LibraryPalette pal) { p = pal; BackColor = pal.Main; Invalidate(); }

    // ───────── 자료 ─────────

    /// <summary>지금 모아 보는 폴더들: 메인 모드면 볼트 폴더 + 작품들, 아니면 작품 하나.</summary>
    private IEnumerable<string> AllDirs()
    {
        if (dir == null) yield break;
        yield return dir;
        if (mainMode) foreach (var d in novelDirs) yield return d;
    }

    private static bool SameDir(string? a, string? b) => a != null && b != null && string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>지금 보이는 모든 메모(메인 모드면 여러 폴더의 것). 어느 폴더 것인지도 owners에 적어 둔다.</summary>
    private List<MemoNote> Notes
    {
        get
        {
            owners.Clear();
            var all = new List<MemoNote>();
            foreach (var d in AllDirs()) foreach (var n in MemoStore.Get(d)) { all.Add(n); owners[n] = d; }
            return all;
        }
    }

    /// <summary>이 폴더의 휴지통(처음 쓸 때 읽고, 한 달 넘게 있던 메모는 지운다).</summary>
    private List<MemoTrashEntry> TrashOf(string d)
    {
        if (trashes.TryGetValue(d, out var list)) return list;
        list = MemoTrash.Load(d);
        if (list.RemoveAll(t => DateTime.Now - t.Deleted > TimeSpan.FromDays(30)) > 0) MemoTrash.Save(d, list); // 휴지통에 한 달 넘게 있던 메모는 지운다
        trashes[d] = list;
        return list;
    }

    /// <summary>모든 폴더의 휴지통 메모들.</summary>
    private List<MemoTrashEntry> AllTrash()
    {
        var all = new List<MemoTrashEntry>();
        foreach (var d in AllDirs()) foreach (var t in TrashOf(d)) { all.Add(t); owners[t.Note] = d; }
        return all;
    }

    /// <summary>이 메모가 저장된 폴더(메모 목록이든 휴지통이든).</summary>
    private string OwnerDir(MemoNote m)
    {
        if (owners.TryGetValue(m, out var d)) return d;
        foreach (var x in AllDirs()) if (MemoStore.Get(x).Any(n => n.Id == m.Id) || TrashOf(x).Any(t => t.Note.Id == m.Id)) return x;
        return dir ?? "";
    }

    /// <summary>메인 창의 메모 목록이 아닌 이 작품 하나의 메모를 보여 준다(작품 화면의 [메모]). 예전 [메모] 탭의 메모(작품 파일의 Memo)가 남아 있으면 첫 메모로 옮겨 온다.</summary>
    public void SetNovel(string novelDir)
    {
        if (!mainMode && string.Equals(dir, novelDir, StringComparison.OrdinalIgnoreCase)) return;
        mainMode = false; novelDirs = new();
        dir = novelDir;
        MigrateOldMemo(novelDir);
        trashes.Clear();
        _ = TrashOf(novelDir);
        selectedId = null; offset = 0; filter = "all";
        ShowSelected();
        Invalidate();
    }

    /// <summary>메인 창의 [메모 목록]: 볼트 폴더에 저장한 메인 메모와 모든 작품의 메모를 모아 보여 준다(작품 메모는 "소설메모N" 그룹).
    /// 다시 부르면 작품 목록을 새로 읽는다(보던 그룹은 그대로 둔다).</summary>
    public void SetMain(string vaultDir)
    {
        bool first = !mainMode || !SameDir(dir, vaultDir);
        mainMode = true;
        dir = vaultDir;
        MemoNumbers.RegisterMain(vaultDir);
        MemoNumbers.AssignAll(vaultDir);
        novelDirs = NovelStore.ListNovels(vaultDir).OrderBy(MemoNumbers.NumberOf).ThenBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var d in novelDirs) MigrateOldMemo(d);
        trashes.Clear();
        if (first) { selectedId = null; offset = 0; filter = "all"; selIds.Clear(); }
        else if (filter.StartsWith("n:", StringComparison.Ordinal) && !novelDirs.Any(d => SameDir(d, filter[2..]))) filter = "all"; // 없어진 작품이면 전체로
        if (Selected == null && selectedId != null) selectedId = null;
        ShowSelected();
        Invalidate();
    }

    /// <summary>작품 폴더의 이름: 메인 목록의 "소설메모N" 옆에 붙여 어느 작품인지 알려 준다.</summary>
    private static string NovelTitle(string novelDir) => Path.GetFileName(novelDir.TrimEnd('\\', '/'));

    private static void MigrateOldMemo(string novelDir)
    {
        try
        {
            string? old = NovelStore.LoadMeta(novelDir).Memo;
            if (string.IsNullOrWhiteSpace(old)) return;
            using var rtb = new RichTextBox { Text = old };
            var n = MemoNote.Create(0);
            n.Text = old; n.Rtf = rtb.Rtf;
            MemoStore.Get(novelDir).Insert(0, n);
            if (!MemoStore.Save(novelDir)) return; // 새 메모 파일에 못 썼으면 옛 메모를 지우지 않는다(다음에 다시 시도)
            NovelStore.SaveMemo(novelDir, null); // 내용은 새 메모로 옮겼으니 옛 자리는 비운다
        }
        catch (Exception ex) { AppLog.Write("예전 메모를 옮기지 못했어요", ex); }
    }

    private void OnStoreChanged(string novelDir)
    {
        if (dir == null || IsDisposed || !AllDirs().Any(d => SameDir(d, novelDir))) return;
        if (InvokeRequired) { BeginInvoke(() => OnStoreChanged(novelDir)); return; }
        if (Selected == null && selectedId != null) selectedId = null;
        ShowSelected();
        ClampOffset();
        Invalidate();
    }

    public void SetQuery(string q) { if (q == query) return; query = q; offset = 0; Invalidate(); }

    private MemoNote? Selected => selectedId == null ? null : Notes.FirstOrDefault(n => n.Id == selectedId) ?? AllTrash().FirstOrDefault(t => t.Note.Id == selectedId)?.Note;

    private static string TitleOf(MemoNote n)
    {
        if (!string.IsNullOrWhiteSpace(n.Title)) return n.Title!.Trim();
        foreach (var line in n.Text.Split('\n')) { var t = line.Trim(); if (t.Length > 0) return t; }
        return "(제목 없음)";
    }

    /// <summary>표의 [그룹] 칸에 보일 이름: 작품 메모는 "소설메모N"(작품 안에서 만든 그룹이 있으면 "소설메모N · 그룹"), 메인 메모는 그룹 이름(없으면 "기본그룹").</summary>
    private string GroupOf(MemoNote n)
    {
        string d = OwnerDir(n);
        string def = MemoStore.DefaultLabel(d);
        if (mainMode && !SameDir(d, dir)) return string.IsNullOrEmpty(n.Group) ? def : def + " · " + n.Group;
        return string.IsNullOrEmpty(n.Group) ? def : n.Group!;
    }

    /// <summary>왼쪽 목록의 항목들: (키, 이름, 아이콘, 구분선 위에 둘지). 메인 모드면 [그룹 추가하기] 밑에 작품마다 "소설메모N · 제목" 항목이 붙는다.</summary>
    private List<(string Key, string Label, string Glyph, bool Gap)> Side()
    {
        var l = new List<(string, string, string, bool)> { ("all", "전체", "", false), ("grp", dir == null ? "기본그룹" : MemoStore.DefaultLabel(dir), "", false) };
        if (dir != null) foreach (var g in MemoStore.Groups(dir)) l.Add(("g:" + g, g, "", false));
        l.Add(("add", "그룹 추가하기", "", false));
        if (mainMode)
        {
            bool firstNovel = true;
            foreach (var d in novelDirs) { l.Add(("n:" + d, MemoStore.DefaultLabel(d) + " · " + NovelTitle(d), "", firstNovel)); firstNovel = false; }
        }
        l.Add(("today", "오늘", "", true));
        l.Add(("w7", "최근 7일", "", false));
        l.Add(("m30", "최근 30일", "", false));
        l.Add(("trash", "휴지통", "", false));
        return l;
    }

    private bool InFilter(MemoNote m, string f) => f switch
    {
        "grp" => SameDir(OwnerDir(m), dir) && (string.IsNullOrEmpty(m.Group) || !MemoStore.Groups(dir ?? "").Contains(m.Group)),
        "today" => m.Modified.Date == DateTime.Today,
        "w7" => m.Modified >= DateTime.Today.AddDays(-6),
        "m30" => m.Modified >= DateTime.Today.AddDays(-29),
        _ when f.StartsWith("g:", StringComparison.Ordinal) => SameDir(OwnerDir(m), dir) && m.Group == f[2..],
        _ when f.StartsWith("n:", StringComparison.Ordinal) => SameDir(OwnerDir(m), f[2..]),
        _ => true,
    };

    private int CountOf(string f) => f == "trash" ? AllTrash().Count : Notes.Count(m => InFilter(m, f));

    private bool Matches(MemoNote m) =>
        query.Length == 0 || TitleOf(m).Contains(query, StringComparison.CurrentCultureIgnoreCase) || m.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private List<MemoNote> Rows() =>
        (filter == "trash" ? AllTrash().Select(t => t.Note) : Notes.Where(m => InFilter(m, filter))).Where(Matches).OrderByDescending(m => m.Modified).ToList();

    // ───────── 일 ─────────

    /// <summary>새 메모: 메모 창이 열려 이름 칸부터 쓴다(사이드바의 [새 메모]와 같다). 지금 보는 그룹에 넣는다.
    /// 메인 모드에서 작품(소설메모N) 항목을 보고 있으면 그 작품에, 아니면 메인에 만든다.</summary>
    public void NewMemo()
    {
        if (dir == null) return;
        string target = dir;
        string? group = null;
        if (filter.StartsWith("n:", StringComparison.Ordinal)) target = filter[2..];
        else if (filter.StartsWith("g:", StringComparison.Ordinal)) group = filter[2..];
        StickyNotes.NewNote(target, null, group);
        if (filter == "trash") { filter = "all"; Invalidate(); }
    }

    private void MoveToTrash(MemoNote m)
    {
        if (dir == null) return;
        string d = OwnerDir(m);
        var list = TrashOf(d);
        list.Insert(0, new MemoTrashEntry { Note = m, Deleted = DateTime.Now });
        MemoTrash.Save(d, list);             // 휴지통에 먼저 적어 둔 뒤에
        StickyNotes.Delete((IWin32Window?)FindForm() ?? this, d, m, ask: false); // 목록에서 빼고(열린 메모 창도 닫는다)
        if (selectedId == m.Id) selectedId = null;
        ShowSelected();
        Invalidate();
    }

    private void Restore(MemoNote m)
    {
        if (dir == null) return;
        string d = OwnerDir(m);
        var list = TrashOf(d);
        list.RemoveAll(t => t.Note.Id == m.Id);
        m.Open = false;
        MemoStore.Get(d).Insert(0, m);
        MemoStore.Save(d);
        MemoTrash.Save(d, list);
        if (selectedId == m.Id) selectedId = null;
        ShowSelected();
        Invalidate();
    }

    private void DeleteForever(MemoNote m)
    {
        if (dir == null) return;
        if (MessageBox.Show(FindForm(), "이 메모를 완전히 지울까요? 되돌릴 수 없어요.", AppShared.AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        string d = OwnerDir(m);
        var list = TrashOf(d);
        list.RemoveAll(t => t.Note.Id == m.Id);
        MemoTrash.Save(d, list);
        if (selectedId == m.Id) selectedId = null;
        ShowSelected();
        Invalidate();
    }

    private void OpenWindow(MemoNote m)
    {
        if (dir == null || filter == "trash") return;
        StickyNotes.Open(OwnerDir(m), m, null);
    }

    private void Select(MemoNote? m, bool add = false)
    {
        if (add && m != null)
        {
            if (!selIds.Remove(m.Id)) selIds.Add(m.Id);
            selectedId = selIds.Contains(m.Id) ? m.Id : selIds.FirstOrDefault();
            ShowSelected();
            Invalidate();
            return;
        }
        selIds.Clear();
        if (m != null) selIds.Add(m.Id);
        if (m?.Id == selectedId) { Invalidate(); return; }
        selectedId = m?.Id;
        ShowSelected();
        Invalidate();
    }

    private void ShowSelected()
    {
        var m = Selected;
        if (m != null)
        {
            var (body, _, _) = StickyColors.Of(m.Color);
            preview.BackColor = body;
            preview.ForeColor = StickyColors.Text(m.Color);
            previewBar.Colors(body, StickyColors.Text(m.Color));
            try { if (!string.IsNullOrEmpty(m.Rtf)) preview.Rtf = m.Rtf; else preview.Text = m.Text; }
            catch { preview.Text = m.Text; }
        }
        preview.Visible = m != null;
        previewBar.Visible = m != null;
        LayoutParts();
    }

    // ───────── 자리 ─────────

    private int SideW => mainMode ? S(210) : S(184); // 메인 모드는 "소설메모N · 작품 이름"이 들어가서 조금 넓게
    private int Gap => S(16);
    // 미리보기 메모지를 끌어서 바꾼 크기(0 = 자동). 다음에 열어도 이어지도록 static.
    private static int userW, userH;
    private int resizeEdge; // 1 왼쪽, 2 아래, 3 모서리(끄는 중)
    private Point resizeDown; private Size resizeStart;
    private int AutoPreviewW => mainMode ? Math.Clamp((int)(Width * 0.22), S(170), S(260)) : Width < S(840) ? S(180) : Math.Clamp((int)(Width * 0.32), S(220), S(320)); // 넓으면 새 메모 창의 폭(320)과 같다
    private int MaxPreviewW => Math.Max(S(180), Width - SideW - S(120) - Gap * 2 - S(16));
    private int PreviewW => userW > 0 ? Math.Clamp(userW, S(160), MaxPreviewW) : AutoPreviewW;
    private Rectangle TableRect => new(SideW + Gap, 0, Math.Max(S(120), Width - SideW - PreviewW - Gap * 2 - S(16)), BodyH);
    private Rectangle PreviewRect => new(Width - PreviewW - S(16), 0, PreviewW, userH > 0 ? Math.Min(BodyH, Math.Max(userH, S(140))) : Math.Min(BodyH, PreviewW * 340 / 320)); // 오른쪽 끝에서 띄운다. 모양은 새 메모 창(320×340)과 같다
    private int HeaderH => S(40);
    private int RowH => S(44);
    private int TitleH => S(44);
    private int BodyH => Math.Max(10, Height);

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutParts(); }

    private void LayoutParts()
    {
        var r = PreviewRect;
        // 기본 스크롤바가 있는 자리만큼 상자를 오른쪽으로 더 늘려 창 영역에서 잘라 내고(안 보인다), 그 자리에 메모 색에 어울리는 가는 막대를 둔다. 글은 막대와 간격을 두고 줄을 바꾼다.
        int sb = SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi);
        int vw = Math.Max(10, r.Width - S(16) - S(10)), ph = Math.Max(10, r.Height - S(32) - TitleH);
        preview.Bounds = new Rectangle(r.X + S(16), r.Y + S(16) + TitleH, vw + sb, ph);
        preview.Region?.Dispose();
        preview.Region = new Region(new Rectangle(0, 0, vw, ph));
        preview.RightMargin = Math.Max(1, vw - S(12) - S(8));
        previewBar.SetBounds(preview.Left + vw - S(12), preview.Top, S(12), ph);
        previewBar.BringToFront();
        ClampOffset();
    }

    private void ClampOffset()
    {
        int max = Math.Max(0, Rows().Count * RowH - (BodyH - HeaderH));
        offset = Math.Clamp(offset, 0, max);
        sideOff = Math.Clamp(sideOff, 0, SideMax);
    }

    /// <summary>왼쪽 목록이 다 보이는 데 필요한 높이(그룹이 많으면 늘어난다) — 모자라면 휴지통이 잘려 안 보인다.</summary>
    public int PreferredHeight => Math.Max(S(420), SideItemRaw(Side().Count - 1).Bottom + S(16));

    /// <summary>왼쪽 목록이 칸보다 길 때 모자란 만큼(그룹이 많아지면 목록이 스크롤된다).</summary>
    private int SideMax => Math.Max(0, SideItemRaw(Side().Count - 1).Bottom + S(16) - Height);

    private Rectangle SideItem(int i) { var r = SideItemRaw(i); r.Y -= sideOff; return r; }

    private Rectangle SideItemRaw(int i)
    {
        var side = Side();
        int gaps = 0;
        for (int k = 0; k <= i && k < side.Count; k++) if (side[k].Gap) gaps++;
        return new Rectangle(S(6), S(8) + i * S(38) + gaps * S(14), SideW - S(12), S(34));
    }

    private Rectangle RowRect(int i) => new(TableRect.X, HeaderH + i * RowH - offset, TableRect.Width, RowH);
    private Rectangle TrashRect(Rectangle row) => new(row.Right - S(36), row.Y + (row.Height - S(26)) / 2, S(26), S(26));

    private int SideAt(Point pt) { int n = Side().Count; for (int i = 0; i < n; i++) if (SideItem(i).Contains(pt)) return i; return -1; }

    private int RowAt(Point pt)
    {
        if (!TableRect.Contains(pt) || pt.Y < HeaderH) return -1;
        int i = (pt.Y - HeaderH + offset) / RowH;
        return i >= 0 && i < Rows().Count ? i : -1;
    }

    /// <summary>지금 보이는 목록의 메모를 모두 고른다.</summary>
    public void SelectAll() { foreach (var m in Rows()) selIds.Add(m.Id); Invalidate(); }

    /// <summary>고른 메모들을 휴지통으로(휴지통 안이면 완전히 지운다). 고른 게 없으면 미리보기에 떠 있는 메모.</summary>
    public void DeleteSelected()
    {
        var targets = Rows().Where(m => selIds.Contains(m.Id)).ToList();
        if (targets.Count == 0 && Selected is { } one && Rows().Contains(one)) targets.Add(one);
        if (targets.Count == 0 || dir == null) return;
        var owned = targets.Select(m => (M: m, D: OwnerDir(m))).ToList(); // 어느 폴더 메모인지 먼저 적어 둔다(지운 뒤에는 찾을 수 없다)
        if (filter == "trash")
        {
            if (MessageBox.Show(FindForm(), $"메모 {targets.Count}개를 완전히 지울까요? 되돌릴 수 없어요.", AppShared.AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            foreach (var g in owned.GroupBy(x => x.D))
            {
                var list = TrashOf(g.Key);
                foreach (var x in g) list.RemoveAll(t => t.Note.Id == x.M.Id);
                MemoTrash.Save(g.Key, list);
            }
        }
        else
        {
            foreach (var g in owned.GroupBy(x => x.D))
            {
                var list = TrashOf(g.Key);
                foreach (var x in g) list.Insert(0, new MemoTrashEntry { Note = x.M, Deleted = DateTime.Now });
                MemoTrash.Save(g.Key, list);
            }
            foreach (var x in owned) StickyNotes.Delete((IWin32Window?)FindForm() ?? this, x.D, x.M, ask: false);
        }
        selIds.Clear(); selectedId = null;
        ShowSelected();
        Invalidate();
    }

    /// <summary>[그룹 추가하기]: 이름을 받아 새 메모 그룹을 만든다(사이드바 목록에도 나타난다).</summary>
    private void AddGroup()
    {
        if (dir == null) return;
        using var dlg = new NovelInputDialog("그룹 추가하기", "그룹 이름", "");
        if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK || dlg.FirstValue.Trim().Length == 0) return;
        string made = MemoStore.CreateGroup(dir);
        string final = MemoStore.RenameGroup(dir, made, dlg.FirstValue);
        filter = "g:" + final; offset = 0; selIds.Clear(); selectedId = null;
        ShowSelected();
        Invalidate();
    }

    // ───────── 입력 ─────────

    /// <summary>미리보기 메모지의 왼쪽 · 아래 가장자리(1 · 2 · 3=모서리), 아니면 0.</summary>
    private int EdgeAt(Point pt)
    {
        var pr = PreviewRect; int g = S(7);
        bool inY = pt.Y >= pr.Y && pt.Y <= pr.Bottom + g, inX = pt.X >= pr.X - g && pt.X <= pr.Right;
        if (!inX || !inY) return 0;
        bool left = pt.X <= pr.X + g, bottom = pt.Y >= pr.Bottom - g;
        return left && bottom ? 3 : left ? 1 : bottom ? 2 : 0;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (resizeEdge != 0)
        {
            if (e.Button != MouseButtons.Left) { resizeEdge = 0; return; }
            if ((resizeEdge & 1) != 0) userW = Math.Clamp(resizeStart.Width - (e.X - resizeDown.X), S(160), MaxPreviewW);
            if ((resizeEdge & 2) != 0) userH = Math.Min(BodyH, Math.Max(resizeStart.Height + (e.Y - resizeDown.Y), S(140)));
            if (userW <= 0) userW = PreviewW;
            if (userH <= 0) userH = PreviewRect.Height;
            LayoutParts(); Invalidate();
            return;
        }
        int edge = EdgeAt(e.Location);
        if (edge != 0 && e.Button == MouseButtons.None) { Cursor = edge == 3 ? Cursors.SizeNESW : edge == 1 ? Cursors.SizeWE : Cursors.SizeNS; return; }
        if (sweeping && e.Button == MouseButtons.Left) { Sweep(e.Location); return; }
        if (e.Button == MouseButtons.Left && downRow >= 0 && !held)
        {
            var d = SystemInformation.DragSize;
            if (Math.Abs(e.X - downPt.X) > d.Width / 2 || Math.Abs(e.Y - downPt.Y) > d.Height / 2)
            {
                holdTimer.Stop();
                var rows0 = Rows();
                int from = downRow; downRow = -1;
                if (from < rows0.Count && filter != "trash")
                {
                    var m0 = rows0[from];
                    var ids = selIds.Contains(m0.Id) ? selIds.ToArray() : new[] { m0.Id };
                    var data = new DataObject();
                    data.SetData(DragFormat, ids);
                    DoDragDrop(data, DragDropEffects.Move); // 왼쪽 목록의 그룹 위에서 놓는다
                    dropSide = -1; Invalidate();
                }
                return;
            }
        }
        int r = RowAt(e.Location), s = SideAt(e.Location);
        bool t = r >= 0 && TrashRect(RowRect(r)).Contains(e.Location);
        if (r != hoverRow || s != hoverSide || t != hoverTrash) { hoverRow = r; hoverSide = s; hoverTrash = t; Invalidate(); }
        Cursor = r >= 0 || s >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverRow = hoverSide = -1; hoverTrash = false; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.X < SideW) { sideOff -= Math.Sign(e.Delta) * S(38); ClampOffset(); Invalidate(); return; } // 왼쪽 목록 스크롤
        if (!TableRect.Contains(e.Location)) return;
        offset -= Math.Sign(e.Delta) * RowH;
        ClampOffset();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left && EdgeAt(e.Location) is int edge0 and not 0)
        {
            resizeEdge = edge0; resizeDown = e.Location; resizeStart = PreviewRect.Size; downRow = -1;
            return;
        }
        held = false;
        int r = RowAt(e.Location);
        if (e.Button == MouseButtons.Left && r >= 0 && !TrashRect(RowRect(r)).Contains(e.Location))
        {
            downRow = r; downPt = e.Location;
            holdTimer.Stop(); holdTimer.Start(); // 꾹 누르면 선택
        }
        else downRow = -1;
    }

    private void HoldFired()
    {
        holdTimer.Stop();
        var rows = Rows();
        if (downRow < 0 || downRow >= rows.Count || MouseButtons != MouseButtons.Left) { downRow = -1; return; }
        var m = rows[downRow];
        if (!selIds.Remove(m.Id)) selIds.Add(m.Id);
        holdMode = selIds.Count > 0;
        selectedId = selIds.Contains(m.Id) ? m.Id : selIds.FirstOrDefault();
        ShowSelected();
        sweeping = true; sweepValue = selIds.Contains(m.Id); sweepLast = downRow; // 누른 채로 위아래로 끌면 이어서(처음 줄이 해제였으면 해제로)
        held = true;
        downRow = -1;
        Invalidate();
    }

    /// <summary>꾹 눌러 선택한 뒤 누른 채로 끄는 동안: 처음 줄에서 지금 줄까지 같은 값(선택 또는 해제)으로 맞춘다. 위 · 아래 끝에 닿으면 표도 같이 스크롤한다.</summary>
    private void Sweep(Point pt)
    {
        var rows = Rows();
        if (rows.Count == 0) return;
        if (pt.Y > BodyH - S(10)) { offset += RowH / 2; ClampOffset(); }
        else if (pt.Y < HeaderH + S(10)) { offset -= RowH / 2; ClampOffset(); }
        int r = Math.Clamp((pt.Y - HeaderH + offset) / RowH, 0, rows.Count - 1);
        if (r == sweepLast) { Invalidate(); return; }
        for (int i = Math.Min(sweepLast, r); i <= Math.Max(sweepLast, r); i++)
        {
            if (sweepValue) selIds.Add(rows[i].Id); else selIds.Remove(rows[i].Id);
        }
        sweepLast = r;
        holdMode = selIds.Count > 0;
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Escape || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape && selIds.Count > 0) { selIds.Clear(); holdMode = false; e.Handled = true; Invalidate(); }
    }

    // ───────── 끌어 놓기: 그룹(왼쪽 목록) 위에서 놓으면 그 그룹으로 ─────────

    /// <summary>끌어 온 메모를 놓을 수 있는 왼쪽 항목(기본그룹 · 만든 그룹 · 소설메모N). 아니면 -1.</summary>
    private int SideDropAt(DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DragFormat) != true) return -1;
        int s = SideAt(PointToClient(new Point(e.X, e.Y)));
        if (s < 0) return -1;
        string k = Side()[s].Key;
        return k == "grp" || k.StartsWith("g:", StringComparison.Ordinal) || k.StartsWith("n:", StringComparison.Ordinal) ? s : -1;
    }

    protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); OnDragOver(e); }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        int s = SideDropAt(e);
        e.Effect = s >= 0 ? DragDropEffects.Move : DragDropEffects.None;
        if (s != dropSide) { dropSide = s; Invalidate(); }
    }

    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); dropSide = -1; Invalidate(); }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        int s = SideDropAt(e);
        dropSide = -1;
        if (s < 0 || e.Data?.GetData(DragFormat) is not string[] ids) { Invalidate(); return; }
        MoveNotes(ids, Side()[s].Key);
    }

    /// <summary>메모들을 왼쪽 항목이 뜻하는 곳으로 옮긴다: 기본그룹(메인 · 이 작품의 그룹 밖) · 만든 그룹 · 소설메모N(그 작품의 메모).
    /// 다른 폴더(저장소)로 가는 것이면 원래 폴더에서 빼서 옮기고, 열려 있던 메모 창은 닫힌다.</summary>
    private void MoveNotes(IEnumerable<string> ids, string key)
    {
        if (dir == null) return;
        var idSet = ids.ToHashSet();
        var owned = Notes.Where(n => idSet.Contains(n.Id)).Select(n => (N: n, Src: OwnerDir(n))).ToList(); // 어느 폴더 것인지 먼저 적어 둔다
        string destDir = key.StartsWith("n:", StringComparison.Ordinal) ? key[2..] : dir;
        string? destGroup = key.StartsWith("g:", StringComparison.Ordinal) ? key[2..] : null;
        var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (n, src) in owned)
        {
            if (SameDir(src, destDir))
            {
                if (n.Group == destGroup || (string.IsNullOrEmpty(n.Group) && destGroup == null)) continue; // 이미 거기 있다
                n.Group = destGroup; changed.Add(destDir);
                continue;
            }
            StickyNotes.Delete((IWin32Window?)FindForm() ?? this, src, n, ask: false); // 원래 폴더 목록에서 빼고 열린 창을 닫는다
            n.Group = destGroup; n.Open = false;
            MemoStore.Get(destDir).Insert(0, n);
            changed.Add(destDir);
        }
        foreach (var d in changed) MemoStore.Save(d);
        selIds.Clear(); holdMode = false;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (resizeEdge != 0) { resizeEdge = 0; return; }
        holdTimer.Stop();
        downRow = -1;
        sweeping = false;
        if (held) { held = false; return; } // 꾹 눌러 선택이 바뀐 뒤의 놓기는 클릭이 아니다
        int s = SideAt(e.Location);
        if (s >= 0 && e.Button == MouseButtons.Right && Side()[s].Key.StartsWith("g:", StringComparison.Ordinal)) { ShowGroupMenu(Side()[s].Key[2..]); return; }
        if (s >= 0 && e.Button == MouseButtons.Left)
        {
            if (Side()[s].Key == "add") { AddGroup(); return; }
            filter = Side()[s].Key; offset = 0; selIds.Clear(); holdMode = false;
            if (Selected is { } cur && !Rows().Contains(cur)) { selectedId = null; ShowSelected(); }
            Invalidate();
            return;
        }
        int r = RowAt(e.Location);
        if (r < 0) return;
        var m = Rows()[r];
        if (e.Button == MouseButtons.Right) { Select(m); ShowRowMenu(m); return; }
        if (e.Button != MouseButtons.Left) return;
        if (TrashRect(RowRect(r)).Contains(e.Location)) { if (filter == "trash") DeleteForever(m); else MoveToTrash(m); }
        else if (holdMode && selIds.Count > 0) { if (!selIds.Remove(m.Id)) selIds.Add(m.Id); holdMode = selIds.Count > 0; selectedId = selIds.Contains(m.Id) ? m.Id : selIds.FirstOrDefault(); ShowSelected(); Invalidate(); } // 꾹 눌러 고르기를 시작한 뒤에는 짧게 눌러도 선택이 바뀐다
        else Select(m, add: (ModifierKeys & Keys.Control) != 0);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        int r = RowAt(e.Location);
        if (r < 0 || TrashRect(RowRect(r)).Contains(e.Location)) return;
        var m = Rows()[r];
        BeginInvoke(() => OpenWindow(m));
    }

    /// <summary>만든 그룹을 우클릭: 이름 바꾸기 · 그룹 지우기(기본그룹은 바꾸거나 지울 수 없어서 메뉴가 없다).</summary>
    private void ShowGroupMenu(string group)
    {
        if (dir == null) return;
        string d = dir;
        menu?.Dispose();
        var cm = menu = new ContextMenuStrip();
        MenuGuard.Attach(cm);
        cm.Items.Add("이름 바꾸기…", null, (_, _) => BeginInvoke(() =>
        {
            using var dlg = new NovelInputDialog("그룹 이름 바꾸기", "그룹 이름", group);
            if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK) return;
            string renamed = MemoStore.RenameGroup(d, group, dlg.FirstValue);
            if (filter == "g:" + group) filter = "g:" + renamed; // 보고 있던 그룹이면 새 이름으로 이어서
            Invalidate();
        }));
        cm.Items.Add(new ToolStripSeparator());
        cm.Items.Add("그룹 지우기…", null, (_, _) => BeginInvoke(() =>
        {
            if (MessageBox.Show(FindForm(), $"'{group}' 그룹을 지울까요?\n그룹 안의 메모는 지워지지 않고 기본그룹으로 나와요.", "메모 그룹 지우기", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (filter == "g:" + group) { filter = "all"; selectedId = null; ShowSelected(); }
            MemoStore.DeleteGroup(d, group);
            Invalidate();
        }));
        cm.Show(Cursor.Position);
    }

    private void ShowRowMenu(MemoNote m)
    {
        menu?.Dispose();
        var cm = menu = new ContextMenuStrip();
        MenuGuard.Attach(cm);
        if (filter == "trash")
        {
            cm.Items.Add("복원", null, (_, _) => BeginInvoke(() => Restore(m)));
            cm.Items.Add("완전히 삭제", null, (_, _) => BeginInvoke(() => DeleteForever(m)));
        }
        else
        {
            cm.Items.Add("메모 열기", null, (_, _) => BeginInvoke(() => OpenWindow(m)));
            cm.Items.Add("삭제", null, (_, _) => BeginInvoke(() => MoveToTrash(m)));
        }
        cm.Show(Cursor.Position);
    }

    // ───────── 그리기 ─────────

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

        // 왼쪽 목록(길어지면 스크롤: 표 쪽으로 넘치지 않게 잘라서 그린다)
        var side = Side();
        g.SetClip(new Rectangle(0, 0, SideW, Height));
        for (int i = 0; i < side.Count; i++)
        {
            var r = SideItem(i);
            bool sel = side[i].Key == filter;
            if (side[i].Gap) using (var pen = new Pen(line)) g.DrawLine(pen, S(14), r.Y - S(8), SideW - S(14), r.Y - S(8));
            if (sel) using (var path = LibraryPalette.Rounded(r, S(8))) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.22f : 0.14f))) g.FillPath(b, path);
            else if (i == hoverSide) using (var path = LibraryPalette.Rounded(r, S(8))) using (var b = new SolidBrush(p.CardHover)) g.FillPath(b, path);
            if (i == dropSide) // 끌어 온 메모를 놓을 수 있는 그룹
            {
                using var path = LibraryPalette.Rounded(r, S(8)); using var db = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.30f : 0.20f)); g.FillPath(db, path);
                using var dp = new Pen(p.Accent, Math.Max(1.5f, S(2))); g.DrawPath(dp, path);
            }
            if (side[i].Key == "add")
            {
                TextRenderer.DrawText(g, side[i].Glyph, icon, new Rectangle(r.X + S(10), r.Y, S(22), r.Height), i == hoverSide ? p.Fore : p.Dim, F | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, side[i].Label, Font, new Rectangle(r.X + S(40), r.Y, r.Width - S(46), r.Height), i == hoverSide ? p.Fore : p.Dim, F);
                continue;
            }
            TextRenderer.DrawText(g, side[i].Glyph, icon, new Rectangle(r.X + S(10), r.Y, S(22), r.Height), sel ? p.Accent : p.Dim, F | TextFormatFlags.HorizontalCenter);
            string cnt = $"({CountOf(side[i].Key)})"; int cw = TextRenderer.MeasureText(g, cnt, Font, Size.Empty, TextFormatFlags.NoPadding).Width + S(4);
            TextRenderer.DrawText(g, side[i].Label, Font, new Rectangle(r.X + S(40), r.Y, Math.Max(10, r.Width - S(46) - cw), r.Height), sel ? p.Accent : p.Fore, F);
            TextRenderer.DrawText(g, cnt, Font, new Rectangle(r.Right - S(6) - cw, r.Y, cw, r.Height), sel ? p.Accent : p.Dim, F | TextFormatFlags.Right);
        }
        if (SideMax > 0) // 목록이 길어 스크롤될 때: 오른쪽 가장자리에 가는 막대
        {
            int total = SideItemRaw(side.Count - 1).Bottom + S(16);
            int th = Math.Max(S(24), (int)((long)Height * Height / total)), ty = (int)((long)(Height - th) * sideOff / SideMax);
            using var sp = LibraryPalette.Rounded(new Rectangle(SideW - S(6), ty, S(4), th), S(2)); using var sb = new SolidBrush(Themes.Blend(p.Main, p.Fore, 0.22f)); g.FillPath(sb, sp);
        }
        g.ResetClip();

        // 가운데 표
        var tr = TableRect;
        int cDelete = S(60), cDate = S(108), cGroup = mainMode ? S(150) : S(104);
        int titleMin = S(150), nDates = 2; // 표가 좁으면 제목이 한 글자로 잘리지 않게 날짜 칸을 줄인다(생성일 → 수정일 순서로)
        if (tr.Width - cDelete - cGroup - 2 * cDate < titleMin) nDates = 1;
        if (tr.Width - cDelete - cGroup - cDate < titleMin) nDates = 0;
        int xDelete = tr.Right - cDelete, xCreated = nDates >= 2 ? xDelete - cDate : xDelete, xModified = nDates >= 1 ? xCreated - cDate : xCreated, xGroup = xModified - cGroup;
        using (var path = LibraryPalette.Rounded(new Rectangle(tr.X, 0, tr.Width, HeaderH), S(8)))
        using (var b = new SolidBrush(Themes.Blend(p.Main, p.Fore, p.Dark ? 0.10f : 0.05f))) g.FillPath(b, path);
        void Head(string t, int x, int w, bool left = false) => TextRenderer.DrawText(g, t, small, new Rectangle(x, 0, w, HeaderH), p.Dim, F | (left ? 0 : TextFormatFlags.HorizontalCenter));
        Head("제목", tr.X + S(16), Math.Max(10, xGroup - tr.X - S(24)), left: true);
        Head("그룹", xGroup, cGroup); if (nDates >= 1) Head(filter == "trash" ? "삭제일" : "수정일", xModified, cDate); if (nDates >= 2) Head("생성일", xCreated, cDate); Head(filter == "trash" ? "완전삭제" : "삭제", xDelete - S(12), cDelete + S(12));

        var rows = Rows();
        var trashAll = filter == "trash" ? AllTrash() : null; // 휴지통 보기에서 삭제일을 찾는 데 쓴다(줄마다 새로 만들지 않게)
        var clip = g.Clip;
        g.SetClip(new Rectangle(tr.X, HeaderH, tr.Width, Math.Max(0, BodyH - HeaderH)));
        for (int i = 0; i < rows.Count; i++)
        {
            var r = RowRect(i);
            if (r.Bottom < HeaderH || r.Y > BodyH) continue;
            var m = rows[i];
            bool sel = m.Id == selectedId || selIds.Contains(m.Id);
            if (sel) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Accent, p.Dark ? 0.16f : 0.09f))) g.FillRectangle(b, r);
            else if (i == hoverRow) using (var b = new SolidBrush(p.CardHover)) g.FillRectangle(b, r);
            using (var pen = new Pen(line)) g.DrawLine(pen, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
            int tx = r.X + S(16);
            if (holdMode && selIds.Count > 0)
            {
                // 체크 표시(꾹 눌러 고르기를 시작하면 모든 줄 앞에 동그라미가 나오고, 고른 줄은 ✓)
                int d = S(20);
                var cb = new Rectangle(tx, r.Y + (r.Height - d) / 2, d, d);
                if (selIds.Contains(m.Id))
                {
                    using var fb = new SolidBrush(p.Accent); g.FillEllipse(fb, cb);
                    using var ck = new Pen(Color.White, Math.Max(1.6f, S(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawLines(ck, new[] { new PointF(cb.X + d * 0.26f, cb.Y + d * 0.54f), new PointF(cb.X + d * 0.43f, cb.Y + d * 0.71f), new PointF(cb.X + d * 0.76f, cb.Y + d * 0.32f) });
                }
                else using (var rp = new Pen(Themes.Blend(p.Main, p.Dim, 0.6f), Math.Max(1.2f, S(1)))) g.DrawEllipse(rp, cb);
                tx += d + S(10);
            }
            TextRenderer.DrawText(g, TitleOf(m), Font, new Rectangle(tx, r.Y, Math.Max(10, xGroup - tx - S(8)), r.Height), filter == "trash" ? p.Dim : p.Fore, F);
            TextRenderer.DrawText(g, GroupOf(m), small, new Rectangle(xGroup, r.Y, cGroup, r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            DateTime shown = trashAll != null ? trashAll.FirstOrDefault(t => t.Note.Id == m.Id)?.Deleted ?? m.Modified : m.Modified;
            if (nDates >= 1) TextRenderer.DrawText(g, shown.ToString("yyyy-MM-dd"), small, new Rectangle(xModified, r.Y, cDate, r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            if (nDates >= 2) TextRenderer.DrawText(g, m.Created.ToString("yyyy-MM-dd"), small, new Rectangle(xCreated, r.Y, cDate, r.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
            var tb = TrashRect(r);
            if (i == hoverRow && hoverTrash) using (var path = LibraryPalette.Rounded(tb, S(6))) using (var b = new SolidBrush(Themes.Blend(p.Main, p.Fore, 0.12f))) g.FillPath(b, path);
            TextRenderer.DrawText(g, "\uE74D", icon, tb, hoverRow == i && hoverTrash ? p.Fore : p.Dim, F | TextFormatFlags.HorizontalCenter);
        }
        g.Clip = clip;
        if (rows.Count == 0)
        {
            string msg = query.Length > 0 ? $"'{query}'에 맞는 메모가 없어요." : filter == "trash" ? "휴지통이 비었어요." : "메모가 없어요. [새 메모]로 만들어 보세요.";
            TextRenderer.DrawText(g, msg, Font, new Rectangle(tr.X, HeaderH + S(30), tr.Width, S(30)), p.Dim, F | TextFormatFlags.HorizontalCenter);
        }

        // 오른쪽 미리보기(메모지: 고른 메모의 색)
        var pr = PreviewRect;
        var sel0 = Selected;
        Color paper = sel0 != null ? StickyColors.Of(sel0.Color).Body : Color.FromArgb(0xFF, 0xF7, 0xD1);
        using (var path = LibraryPalette.Rounded(new Rectangle(pr.X, pr.Y, pr.Width - 1, pr.Height - 1), S(12)))
        using (var b = new SolidBrush(paper)) g.FillPath(b, path);
        if (sel0 == null)
            TextRenderer.DrawText(g, "메모를 선택해주세요", small, pr, Themes.Blend(paper, Color.Black, 0.45f), F | TextFormatFlags.HorizontalCenter);
        else
        {
            using var bold = new Font(Font.FontFamily, 12f, FontStyle.Bold);
            TextRenderer.DrawText(g, TitleOf(sel0), bold, new Rectangle(pr.X + S(16), pr.Y + S(14), pr.Width - S(32), TitleH - S(8)), StickyColors.Text(sel0.Color), F);
        }
        // 왼쪽 아래 모서리: 끌어서 크기를 바꿀 수 있다는 표시
        using var gp = new Pen(Themes.Blend(paper, Color.Black, 0.35f), Math.Max(1f, S(1)));
        for (int k = 1; k <= 3; k++) g.DrawLine(gp, pr.X + S(5), pr.Bottom - S(6) - k * S(4), pr.X + S(5) + k * S(4), pr.Bottom - S(6));
    }
}

/// <summary>메모 탭의 도구 줄: [새 메모](강조색) [모두 선택] [삭제](옅은 테두리). 작품 화면의 도구 줄 오른쪽 끝에 놓인다.</summary>
internal sealed class MemoActionBar : Control
{
    private LibraryPalette? p;
    private int hover = -1;
    private static readonly string[] Texts = { "새 메모", "모두 선택", "삭제" };
    private static readonly string[] Glyphs = { "\uE70F", "\uE73E", "\uE74D" };
    public event Action? NewClicked, SelectAllClicked, DeleteClicked;

    public MemoActionBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = new Font(NovelStore.UiFontFamily, 10f, FontStyle.Bold);
        Cursor = Cursors.Hand;
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    public void SetPalette(LibraryPalette pal) { p = pal; Invalidate(); }

    private int WidthOf(int i) => i == 0 ? S(112) : i == 1 ? S(122) : S(88);
    /// <summary>세 버튼이 차지하는 폭.</summary>
    public int FitWidth() => WidthOf(0) + WidthOf(1) + WidthOf(2) + S(20);
    private Rectangle Rect(int i) { int x = 0; for (int k = 0; k < i; k++) x += WidthOf(k) + S(10); return new Rectangle(x, 0, WidthOf(i), Height); }
    private int At(Point pt) { for (int i = 0; i < 3; i++) if (Rect(i).Contains(pt)) return i; return -1; }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = At(e.Location); if (i != hover) { hover = i; Invalidate(); } Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        switch (At(e.Location)) { case 0: NewClicked?.Invoke(); break; case 1: SelectAllClicked?.Invoke(); break; case 2: DeleteClicked?.Invoke(); break; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        if (p == null) return;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        const TextFormatFlags F = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        using var icon = new Font(MainForm.IconFontName(), 10.5f);
        for (int i = 0; i < 3; i++)
        {
            var br = Rect(i);
            bool hot = hover == i;
            using var path = LibraryPalette.Rounded(new Rectangle(br.X, br.Y, br.Width - 1, br.Height - 1), S(8));
            if (i == 0)
            {
                using var fill = new SolidBrush(hot ? Themes.Blend(p.Accent, Color.White, 0.12f) : p.Accent);
                g.FillPath(fill, path);
                TextRenderer.DrawText(g, Glyphs[0], icon, new Rectangle(br.X + S(12), br.Y, S(24), br.Height), Color.White, F | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, Texts[0], Font, new Rectangle(br.X + S(40), br.Y, br.Width - S(46), br.Height), Color.White, F);
            }
            else
            {
                using var fill = new SolidBrush(hot ? p.CardHover : Themes.Blend(p.Main, p.Fore, p.Dark ? 0.07f : 0.035f));
                g.FillPath(fill, path);
                using var pen = new Pen(p.Line); g.DrawPath(pen, path);
                TextRenderer.DrawText(g, Glyphs[i], icon, new Rectangle(br.X + S(10), br.Y, S(24), br.Height), p.Dim, F | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, Texts[i], Font, new Rectangle(br.X + S(40), br.Y, br.Width - S(46), br.Height), p.Fore, F);
            }
        }
    }
}
