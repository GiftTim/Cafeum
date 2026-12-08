using System.Drawing.Drawing2D;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cafeum;

// 플롯 보드: 에피소드 그룹마다 하나. 파트(칸)를 옆으로 늘어놓고, 파트 안에 블록(카드)을 위아래로 쌓아 이야기의 흐름을 정리한다.
// 파일 트리의 에피소드 그룹 줄 오른쪽 아이콘 → 그 그룹의 보드가 문서 칸에 열린다(작품폴더\plot\그룹이름.plot.json).
// 블록은 위키 문서 · 에피소드를 가리킬 수 있다(작품 폴더 기준 경로, 원본은 복사하지 않는다). 카드의 링크를 누르면 옆 칸에 원본이 열린다.

public sealed class PlotBlock
{
    [JsonPropertyName("id")] public string Id { get; set; } = PlotBoardStore.NewId();
    [JsonPropertyName("title")] public string Title { get; set; } = "새 블록";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("wiki")] public List<string> Wiki { get; set; } = new();
    [JsonPropertyName("episodes")] public List<string> Episodes { get; set; } = new();
    /// <summary>카드를 접어 이름만 보인다(오른쪽 위 화살표로 펼치고 숨긴다).</summary>
    [JsonPropertyName("collapsed")] public bool Collapsed { get; set; }
}

public sealed class PlotPart
{
    [JsonPropertyName("id")] public string Id { get; set; } = PlotBoardStore.NewId();
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("hideDescription")] public bool HideDescription { get; set; }
    [JsonPropertyName("blocks")] public List<PlotBlock> Blocks { get; set; } = new();
}

public sealed class PlotBoardDoc
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("hideDescription")] public bool HideDescription { get; set; }
    [JsonPropertyName("parts")] public List<PlotPart> Parts { get; set; } = new();

    /// <summary>새 보드: 파트 1 · 2 · 3(설명 없이).</summary>
    public static PlotBoardDoc New() => new() { Parts = Enumerable.Range(1, 3).Select(i => new PlotPart { Name = $"파트 {i}" }).ToList() };
}

/// <summary>플롯 보드 파일 읽기 · 쓰기 · 이름 바꾸기 · 지우기.</summary>
internal static class PlotBoardStore
{
    public const string Folder = "plot";
    public const string Extension = ".plot.json";
    public const string Glyph = "";

    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string NewId() => Guid.NewGuid().ToString("N")[..16];

    public static bool IsBoard(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>에피소드 그룹의 보드 파일 경로(파일 이름에 못 쓰는 글자는 _).</summary>
    public static string PathFor(string novelDir, string group)
    {
        var bad = Path.GetInvalidFileNameChars();
        string safe = new(group.Select(c => bad.Contains(c) ? '_' : c).ToArray());
        return Path.Combine(novelDir, Folder, safe.Trim() + Extension);
    }

    /// <summary>그룹 이름(파일 이름에서 확장자를 뺀 것).</summary>
    public static string GroupOf(string path) { string n = Path.GetFileName(path); return n.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? n[..^Extension.Length] : n; }

    /// <summary>보드를 읽는다. 없으면 새 보드. 깨졌으면 JsonFile이 .bak에서 되살린다.</summary>
    public static PlotBoardDoc Load(string path) => JsonFile.LoadWith(path, Parse) ?? PlotBoardDoc.New();

    public static PlotBoardDoc? Parse(string json)
    {
        try
        {
            var d = JsonSerializer.Deserialize<PlotBoardDoc>(json, Opt);
            if (d == null) return null;
            d.Title ??= ""; d.Description ??= "";
            d.Parts ??= new();
            d.Parts.RemoveAll(p => p == null);
            foreach (var p in d.Parts)
            {
                p.Name ??= ""; p.Description ??= ""; p.Blocks ??= new();
                p.Blocks.RemoveAll(b => b == null);
                foreach (var b in p.Blocks) { b.Title ??= ""; b.Content ??= ""; b.Wiki ??= new(); b.Episodes ??= new(); }
            }
            return d;
        }
        catch { return null; }
    }

    public static bool Save(string path, PlotBoardDoc doc) => JsonFile.Save(path, doc, Opt);

    /// <summary>그룹을 지우면 그 보드 파일(과 .bak)을 휴지통으로 보낸다 — 같은 이름의 새 그룹이 옛 보드를 물려받지 않게.</summary>
    public static void Delete(string novelDir, string group) => DeleteFile(PathFor(novelDir, group));

    public static void DeleteFile(string path)
    {
        foreach (string f in new[] { path, path + ".bak" })
        {
            try
            {
                if (File.Exists(f))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch (Exception ex) { AppLog.Write("플롯 보드 파일을 휴지통으로 보내지 못했어요", ex); }
        }
    }

    /// <summary>그룹 이름이 바뀌면 보드 파일도 따라간다(백업 .bak도 함께).</summary>
    public static void Rename(string novelDir, string oldGroup, string newGroup)
    {
        string a = PathFor(novelDir, oldGroup), b = PathFor(novelDir, newGroup);
        try
        {
            if (!File.Exists(a) || File.Exists(b)) return;
            File.Move(a, b);
            if (File.Exists(a + ".bak") && !File.Exists(b + ".bak")) File.Move(a + ".bak", b + ".bak");
        }
        catch (Exception ex) { AppLog.Write("플롯 보드 파일 이름을 바꾸지 못했어요", ex); }
    }

    /// <summary>문서 이름이 바뀌면(에피소드 · 위키) 이 작품의 모든 보드에서 그 문서를 가리키는 링크를 새 경로로 고친다.</summary>
    public static void RelinkAll(string novelDir, string oldFull, string newFull)
    {
        try
        {
            string dir = Path.Combine(novelDir, Folder);
            if (!Directory.Exists(dir)) return;
            string oldRel = ToRel(novelDir, oldFull), newRel = ToRel(novelDir, newFull);
            foreach (var f in Directory.EnumerateFiles(dir, "*" + Extension))
            {
                var d = JsonFile.LoadWith(f, Parse);
                if (d == null) continue;
                bool changed = false;
                foreach (var b in d.Parts.SelectMany(p => p.Blocks))
                    foreach (var list in new[] { b.Wiki, b.Episodes })
                        for (int i = 0; i < list.Count; i++)
                            if (string.Equals(list[i], oldRel, StringComparison.OrdinalIgnoreCase)) { list[i] = newRel; changed = true; }
                if (changed) Save(f, d);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("플롯 보드의 링크를 고치지 못했어요", ex); }
    }

    /// <summary>작품 폴더 기준 경로(슬래시) ↔ 전체 경로.</summary>
    public static string ToRel(string novelDir, string full) => Path.GetRelativePath(novelDir, full).Replace('\\', '/');

    /// <summary>링크가 가리키는 문서의 전체 경로. 작품 폴더 밖을 가리키면 없는 문서 자리(.outside)를 돌려준다.</summary>
    public static string ToFull(string novelDir, string rel)
    {
        string root = Path.GetFullPath(novelDir).TrimEnd('\\', '/') + "\\";
        string full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : Path.Combine(root, ".outside");
    }
}

/// <summary>보드 한 장: 맨 위 제목 · 설명, 그 아래 파트 칸들(이름 · 블록 수 · 설명 숨기기 · + · ⋯ · 설명 · 블록 카드 · [+ 새 블록]), 맨 오른쪽 [+ 새 파트].
/// 그리기만 맡고 스크롤은 감싼 패널(PlotBoardPage)이 한다 — 크기는 내용에 맞춰 스스로 정한다.</summary>
internal sealed class PlotBoardView : Control
{
    private readonly string path, novelDir;
    public PlotBoardDoc Doc { get; private set; }
    private LibraryPalette palette = LibraryPalette.From(Themes.All[0]);
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 500 };
    private bool dirty;

    /// <summary>카드의 위키 · 에피소드 링크를 눌렀다(전체 경로, 에피소드인지).</summary>
    public event Action<string, bool>? OpenRequested;
    /// <summary>블록을 눌렀다(편집 칸을 띄워 달라). null이면 편집 칸을 닫는다.</summary>
    public event Action<PlotPart?, PlotBlock?>? BlockChosen;
    /// <summary>내용 크기가 바뀌었다(스크롤 범위를 다시 잡으라고).</summary>
    public event Action? ContentSizeChanged;

    // ── 자리(그릴 때마다 다시 잡는다) ──
    private sealed class PartBox
    {
        public PlotPart Part = null!;
        public Rectangle Rect, Name, Count, Hide, Plus, More, Desc, Add;
        public int SepY;
        public List<CardBox> Cards = new();
    }
    private sealed class CardBox
    {
        public PlotBlock Block = null!;
        public Rectangle Rect, More;
        public int TitleH, ContentH;
        public List<(Rectangle R, string Full, string Label, bool Wiki, bool Exists)> Links = new();
        public List<int> Seps = new();
    }
    private readonly List<PartBox> parts = new();
    private Rectangle titleRect, boardHide, boardMore, boardDesc, addPart;
    private Size contentSize;

    private Font titleFont = null!, descFont = null!, partFont = null!, cardTitleFont = null!, bodyFont = null!, smallFont = null!;
    private string? hotKey;            // 마우스가 올라간 곳(아이콘 · 카드 · 링크)
    private PlotBlock? selected;       // 편집 칸에 열린 블록
    private readonly Dictionary<string, Bitmap?> photos = new(StringComparer.OrdinalIgnoreCase);

    // 끌어 옮기기
    private PlotBlock? pressBlock;
    private Point pressAt;
    private bool dragging;
    private (int Part, int Index)? drop;

    private TextBox? inline;           // 제목 · 설명 · 파트 이름을 그 자리에서 고치는 칸
    private Action<string>? inlineCommit;

    public PlotBoardView(string path, string novelDir)
    {
        this.path = path;
        this.novelDir = novelDir;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Doc = PlotBoardStore.Load(path);
        MakeFonts();
        saveTimer.Tick += (_, _) => Flush();
        Disposed += (_, _) => { saveTimer.Dispose(); foreach (var b in photos.Values) b?.Dispose(); };
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0 * zoom);

    // ── 배율: 보드 전체(칸 · 카드 · 글자)를 키우고 줄인다. Ctrl+휠 · Ctrl+- · Ctrl++ · Ctrl+0(100%) ──
    private float zoom = 1f;
    public event Action? ZoomChanged;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public float Zoom
    {
        get => zoom;
        set
        {
            float z = Math.Clamp((float)Math.Round(value, 2), 0.5f, 2f);
            if (Math.Abs(z - zoom) < 0.001f) return;
            CommitInline();
            zoom = z;
            MakeFonts();
            Relayout();
            ZoomChanged?.Invoke();
        }
    }
    public void ZoomBy(int dir) => Zoom = (float)Math.Round(zoom * 10 + dir) / 10f; // 10%씩

    private void MakeFonts()
    {
        string ff = NovelStore.UiFontFamily;
        foreach (var f in new[] { titleFont, descFont, partFont, cardTitleFont, bodyFont, smallFont }) f?.Dispose();
        titleFont = new Font(ff, 15f * zoom, FontStyle.Bold);
        descFont = new Font(ff, 9f * zoom);
        partFont = new Font(ff, 9.5f * zoom, FontStyle.Bold);
        cardTitleFont = new Font(ff, 9.5f * zoom, FontStyle.Bold);
        bodyFont = new Font(ff, 9f * zoom);
        smallFont = new Font(ff, 8.5f * zoom);
        docIcon?.Dispose(); docIcon = null;
    }

    public void ApplyTheme(LibraryPalette p) { palette = p; BackColor = p.Main; if (inline != null) inline.BackColor = p.Main; Relayout(); }

    // ───────── 저장 ─────────

    public void Changed() { dirty = true; saveTimer.Stop(); saveTimer.Start(); Relayout(); }

    /// <summary>파일에서 다시 읽는다(밖에서 링크를 고쳤을 때). 편집 칸은 닫는다.</summary>
    public void Reload()
    {
        Flush();
        Choose(null, null);
        Doc = PlotBoardStore.Load(path);
        Relayout();
    }

    public void Flush()
    {
        saveTimer.Stop();
        CommitInline();
        if (!dirty) return;
        dirty = false;
        PlotBoardStore.Save(path, Doc);
    }

    // ───────── 자리 잡기 ─────────

    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding;
    private const TextFormatFlags Line1 = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;

    private static int TextH(string s, Font f, int w) => s.Length == 0 ? 0 : TextRenderer.MeasureText(s, f, new Size(Math.Max(1, w), int.MaxValue), Wrap).Height;

    private int PartW => S(250);
    private int PartGap => S(10);
    private int Left0 => S(16);

    public void Relayout()
    {
        if (IsDisposed) return;
        parts.Clear();
        int y = S(12);
        string title = Doc.Title.Length > 0 ? Doc.Title : "새 플롯";
        int tw = TextRenderer.MeasureText(title, titleFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        titleRect = new Rectangle(Left0, y, Math.Max(S(40), tw + S(4)), titleFont.Height + S(4));
        boardHide = new Rectangle(titleRect.Right + S(8), titleRect.Y + (titleRect.Height - S(22)) / 2, S(22), S(22));
        boardMore = new Rectangle(boardHide.Right + S(4), boardHide.Y, S(22), S(22));
        y = titleRect.Bottom + S(6);
        int descW = Math.Max(S(300), Math.Min(S(900), Width - Left0 * 2));
        if (!Doc.HideDescription)
        {
            string d = Doc.Description.Length > 0 ? Doc.Description : "플롯 설명";
            boardDesc = new Rectangle(Left0, y, descW, Math.Max(descFont.Height, TextH(d, descFont, descW)));
            y = boardDesc.Bottom + S(20);
        }
        else { boardDesc = Rectangle.Empty; y += S(12); }

        int top = y, bottom = top;
        for (int i = 0; i < Doc.Parts.Count; i++)
        {
            var part = Doc.Parts[i];
            var pb = new PartBox { Part = part };
            int x = Left0 + i * (PartW + PartGap);
            int r = x + PartW;
            pb.More = new Rectangle(r - S(30), top + S(9), S(22), S(22));
            pb.Plus = new Rectangle(pb.More.X - S(24), pb.More.Y, S(22), S(22));
            pb.Hide = new Rectangle(pb.Plus.X - S(24), pb.More.Y, S(22), S(22));
            pb.Count = new Rectangle(pb.Hide.X - S(26), pb.More.Y + 1, S(20), S(20));
            pb.Name = new Rectangle(x + S(10), pb.More.Y, Math.Max(S(20), pb.Count.X - S(6) - (x + S(10))), S(22));
            int py = top + S(38);
            if (!part.HideDescription)
            {
                string d = part.Description.Length > 0 ? part.Description : "파트 설명";
                pb.Desc = new Rectangle(x + S(10), py, PartW - S(20), Math.Max(smallFont.Height, TextH(d, smallFont, PartW - S(20))));
                py = pb.Desc.Bottom + S(8);
            }
            else pb.Desc = Rectangle.Empty;
            pb.SepY = py;
            py += S(8);
            foreach (var b in part.Blocks)
            {
                var cb = new CardBox { Block = b };
                int cx = x + S(8), cw = PartW - S(16), iw = cw - S(20);
                int cy = py + S(10);
                cb.More = new Rectangle(cx + cw - S(30), cy - S(3), S(24), S(24)); // 이름 줄 오른쪽 ⋯
                cb.TitleH = Math.Max(cardTitleFont.Height, TextH(b.Title.Length > 0 ? b.Title : "제목 없음", cardTitleFont, iw - S(26)));
                cy += cb.TitleH;
                if (!b.Collapsed && b.Content.Length > 0) { cy += S(8); cb.ContentH = TextH(b.Content, bodyFont, iw); cy += cb.ContentH; }
                void Links(List<string> rels, bool wiki)
                {
                    if (rels.Count == 0) return;
                    cy += S(10); cb.Seps.Add(cy); cy += S(6);
                    foreach (var rel in rels)
                    {
                        string full = PlotBoardStore.ToFull(novelDir, rel);
                        string label = Path.GetFileNameWithoutExtension(full);
                        cb.Links.Add((new Rectangle(cx + S(6), cy, cw - S(12), S(26)), full, label, wiki, File.Exists(full)));
                        cy += S(26);
                    }
                }
                if (!b.Collapsed) Links(b.Wiki, true); // 접은 카드는 이름만
                if (!b.Collapsed) Links(b.Episodes, false);
                cy += S(10);
                cb.Rect = new Rectangle(cx, py, cw, cy - py);
                pb.Cards.Add(cb);
                py = cb.Rect.Bottom + S(6);
            }
            pb.Add = new Rectangle(x + S(8), py + S(2), S(92), S(28));
            py = pb.Add.Bottom + S(10);
            pb.Rect = new Rectangle(x, top, PartW, py - top);
            bottom = Math.Max(bottom, pb.Rect.Bottom);
            parts.Add(pb);
        }
        addPart = new Rectangle(Left0 + Doc.Parts.Count * (PartW + PartGap) + S(2), top + S(4), S(86), S(26));
        var size = new Size(Math.Max(addPart.Right, Math.Max(titleRect.Right, boardMore.Right)) + Left0, bottom + S(40));
        if (size != contentSize) { contentSize = size; ContentSizeChanged?.Invoke(); }
        Invalidate();
    }

    public Size ContentSize => contentSize;

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Relayout(); }

    // ───────── 그리기 ─────────

    private Color PartBack => Themes.Blend(palette.Main, palette.Fore, 0.035f);
    private Color CardBack => palette.Main;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var p = palette;
        g.Clear(p.Main);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // 맨 위: 제목 · 설명 숨기기 · ⋯ · 설명
        if (inline == null || inlineKey != "title")
            TextRenderer.DrawText(g, Doc.Title.Length > 0 ? Doc.Title : "새 플롯", titleFont, titleRect, Doc.Title.Length > 0 ? p.Fore : p.Dim, Line1);
        DrawHideIcon(g, boardHide, Doc.HideDescription, hotKey == "b:hide");
        DrawTrash(g, boardMore, hotKey == "b:more");
        if (!Doc.HideDescription && (inline == null || inlineKey != "desc"))
            TextRenderer.DrawText(g, Doc.Description.Length > 0 ? Doc.Description : "플롯 설명", descFont, boardDesc, Doc.Description.Length > 0 ? p.Fore : p.Dim, Wrap);

        for (int i = 0; i < parts.Count; i++)
        {
            var pb = parts[i];
            var part = pb.Part;
            using (var path = LibraryPalette.Rounded(new RectangleF(pb.Rect.X + 0.5f, pb.Rect.Y + 0.5f, pb.Rect.Width - 1, pb.Rect.Height - 1), S(5)))
            {
                using (var b = new SolidBrush(PartBack)) g.FillPath(b, path);
                using (var pen = new Pen(p.Line)) g.DrawPath(pen, path);
            }
            if (inline == null || inlineKey != "pn:" + part.Id)
                TextRenderer.DrawText(g, part.Name.Length > 0 ? part.Name : "이름 없음", partFont, pb.Name, part.Name.Length > 0 ? p.Fore : p.Dim, Line1);
            using (var cb = new SolidBrush(Themes.Blend(PartBack, p.Fore, 0.09f))) g.FillEllipse(cb, pb.Count);
            TextRenderer.DrawText(g, part.Blocks.Count.ToString(), smallFont, pb.Count, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            DrawHideIcon(g, pb.Hide, part.HideDescription, hotKey == "p:hide:" + part.Id);
            DrawPlus(g, pb.Plus, hotKey == "p:plus:" + part.Id);
            DrawTrash(g, pb.More, hotKey == "p:more:" + part.Id);
            if (!part.HideDescription && (inline == null || inlineKey != "pd:" + part.Id))
                TextRenderer.DrawText(g, part.Description.Length > 0 ? part.Description : "파트 설명", smallFont, pb.Desc, p.Dim, Wrap);
            using (var lp = new Pen(p.Line)) g.DrawLine(lp, pb.Rect.X + S(10), pb.SepY, pb.Rect.Right - S(10), pb.SepY);

            foreach (var c in pb.Cards) DrawCard(g, c);

            bool addHot = hotKey == "p:add:" + part.Id;
            if (addHot) using (var hb = new SolidBrush(Themes.Blend(PartBack, p.Fore, 0.06f))) using (var hp = LibraryPalette.Rounded(pb.Add, S(5))) g.FillPath(hb, hp);
            TextRenderer.DrawText(g, "+  새 블록", partFont, new Rectangle(pb.Add.X + S(8), pb.Add.Y, pb.Add.Width - S(8), pb.Add.Height), p.Fore, Line1);
        }

        bool apHot = hotKey == "b:addpart";
        if (apHot) using (var hb = new SolidBrush(Themes.Blend(p.Main, p.Fore, 0.06f))) using (var hp = LibraryPalette.Rounded(addPart, S(5))) g.FillPath(hb, hp);
        TextRenderer.DrawText(g, "+  새 파트", partFont, new Rectangle(addPart.X + S(6), addPart.Y, addPart.Width - S(6), addPart.Height), p.Fore, Line1);

        // 끌어 옮길 자리
        if (dragging && drop is (int dp, int di) && dp < parts.Count)
        {
            var pb = parts[dp];
            var vis = pb.Cards.Where(c => c.Block != pressBlock).ToList();
            int ly = vis.Count == 0 ? pb.SepY + S(6) : di < vis.Count ? vis[di].Rect.Y - S(3) : vis[^1].Rect.Bottom + S(3);
            using var pen = new Pen(p.Accent, S(2));
            g.DrawLine(pen, pb.Rect.X + S(8), ly, pb.Rect.Right - S(8), ly);
        }
    }

    private void DrawCard(Graphics g, CardBox c)
    {
        var p = palette;
        var b = c.Block;
        bool sel = b == selected, hot = hotKey == "c:" + b.Id, moving = dragging && b == pressBlock;
        using (var path = LibraryPalette.Rounded(new RectangleF(c.Rect.X + 0.5f, c.Rect.Y + 0.5f, c.Rect.Width - 1, c.Rect.Height - 1), S(5)))
        {
            using (var bb = new SolidBrush(moving ? Themes.Blend(CardBack, p.Fore, 0.05f) : CardBack)) g.FillPath(bb, path);
            using (var pen = new Pen(sel ? p.Accent : hot ? Themes.Blend(p.Line, p.Fore, 0.35f) : p.Line, sel ? Math.Max(1.5f, DeviceDpi / 96f * 1.5f) : 1f)) g.DrawPath(pen, path);
        }
        int ix = c.Rect.X + S(10), iw = c.Rect.Width - S(20), y = c.Rect.Y + S(10);
        TextRenderer.DrawText(g, b.Title.Length > 0 ? b.Title : "제목 없음", cardTitleFont, new Rectangle(ix, y, iw - S(26), c.TitleH), b.Title.Length > 0 ? p.Fore : p.Dim, Wrap);
        DrawChevron(g, c.More, b.Collapsed, hotKey == "cm:" + b.Id);
        y += c.TitleH;
        if (!b.Collapsed && b.Content.Length > 0) { y += S(8); TextRenderer.DrawText(g, b.Content, bodyFont, new Rectangle(ix, y, iw, c.ContentH), Themes.Blend(p.Main, p.Fore, 0.8f), Wrap); }
        using (var lp = new Pen(p.Line)) foreach (int sy in c.Seps) g.DrawLine(lp, ix, sy, c.Rect.Right - S(10), sy);
        foreach (var l in c.Links)
        {
            bool lh = hotKey == "l:" + b.Id + ":" + l.Full;
            if (lh) using (var hb = new SolidBrush(Themes.Blend(CardBack, p.Fore, 0.06f))) using (var hp = LibraryPalette.Rounded(l.R, S(5))) g.FillPath(hb, hp);
            var icon = new Rectangle(l.R.X + S(4), l.R.Y + (l.R.Height - S(18)) / 2, S(18), S(18));
            if (l.Wiki) DrawAvatar(g, icon, l.Full, l.Label);
            else DrawDocIcon(g, icon);
            var tr = new Rectangle(icon.Right + S(6), l.R.Y, l.R.Right - icon.Right - S(8), l.R.Height);
            using var f = l.Exists ? null : new Font(bodyFont, FontStyle.Strikeout);
            if (l.Wiki && CategoryOf(l.Full) is { Length: > 0 } cat)
            {
                // 이름 옆에 대분류(인물 · 장소 …)를 흐리게: 어느 위키인지 알게
                int nw = Math.Min(tr.Width - S(30), TextRenderer.MeasureText(l.Label, f ?? bodyFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + S(2));
                TextRenderer.DrawText(g, l.Label, f ?? bodyFont, new Rectangle(tr.X, tr.Y, nw, tr.Height), l.Exists ? p.Fore : p.Dim, Line1);
                TextRenderer.DrawText(g, cat, smallFont, new Rectangle(tr.X + nw + S(6), tr.Y, Math.Max(0, tr.Right - tr.X - nw - S(6)), tr.Height), p.Dim, Line1);
            }
            else TextRenderer.DrawText(g, l.Label, f ?? bodyFont, tr, l.Exists ? p.Fore : p.Dim, Line1);
        }
    }

    private void DrawAvatar(Graphics g, Rectangle r, string full, string label)
    {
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
        string ch = label.Length > 0 ? label[..1] : "?";
        using var f = new Font(NovelStore.UiFontFamily, 7.5f * zoom, FontStyle.Bold);
        TextRenderer.DrawText(g, ch, f, r, palette.Fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private Bitmap? docIcon;
    private Color docIconColor;
    private void DrawDocIcon(Graphics g, Rectangle r)
    {
        if (docIcon == null || docIconColor != palette.Dim || docIcon.Width != S(16)) { docIcon?.Dispose(); docIcon = PurpleIcons.Document(S(16), palette.Dim); docIconColor = palette.Dim; }
        g.DrawImage(docIcon, r.X + (r.Width - docIcon.Width) / 2, r.Y + (r.Height - docIcon.Height) / 2);
    }

    private void HotBack(Graphics g, Rectangle r, bool hot)
    {
        if (!hot) return;
        using var b = new SolidBrush(Themes.Blend(palette.Main, palette.Fore, 0.08f));
        using var path = LibraryPalette.Rounded(r, S(5));
        g.FillPath(b, path);
    }

    /// <summary>설명 숨기기 아이콘: 가로줄 셋에 빗금. 숨겨져 있으면 강조색.</summary>
    private void DrawHideIcon(Graphics g, Rectangle r, bool on, bool hot)
    {
        HotBack(g, r, hot);
        float u = r.Width / 22f, cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
        using var pen = new Pen(on ? palette.Accent : palette.Dim, Math.Max(1.2f, DeviceDpi / 96f * 1.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float x0 = cx - 6f * u;
        g.DrawLine(pen, x0, cy - 4f * u, x0 + 12f * u, cy - 4f * u);
        g.DrawLine(pen, x0, cy, x0 + 9f * u, cy);
        g.DrawLine(pen, x0, cy + 4f * u, x0 + 6f * u, cy + 4f * u);
        g.DrawLine(pen, cx - 6f * u, cy - 6.5f * u, cx + 6f * u, cy + 6.5f * u);
    }

    private void DrawPlus(Graphics g, Rectangle r, bool hot)
    {
        HotBack(g, r, hot);
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, h = r.Width * 0.25f;
        using var pen = new Pen(palette.Fore, Math.Max(1.2f, DeviceDpi / 96f * 1.3f));
        g.DrawLine(pen, cx - h, cy, cx + h, cy);
        g.DrawLine(pen, cx, cy - h, cx, cy + h);
    }

    /// <summary>카드 펼치기 · 숨기기 화살표: 접혀 있으면 ∨(펼치기), 펼쳐져 있으면 ∧(숨기기).</summary>
    private void DrawChevron(Graphics g, Rectangle r, bool collapsed, bool hot)
    {
        HotBack(g, r, hot);
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, w = r.Width * 0.2f, h = r.Width * 0.11f;
        using var pen = new Pen(palette.Dim, Math.Max(1.3f, DeviceDpi / 96f * 1.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float d = collapsed ? h : -h;
        g.DrawLines(pen, new[] { new PointF(cx - w, cy - d), new PointF(cx, cy + d), new PointF(cx + w, cy - d) });
    }

    private void DrawMore(Graphics g, Rectangle r, bool hot)
    {
        HotBack(g, r, hot);
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, d = Math.Max(2.4f, S(3)), step = S(5);
        using var b = new SolidBrush(palette.Dim);
        for (int i = -1; i <= 1; i++) g.FillEllipse(b, cx + i * step - d / 2, cy - d / 2, d, d);
    }

    // ───────── 마우스 ─────────

    /// <summary>점 아래의 것: 키(hotKey와 같은 모양)와 파트 · 블록 · 링크.</summary>
    private (string? Key, PartBox? Part, CardBox? Card, string? Link) HitTest(Point pt)
    {
        if (titleRect.Contains(pt)) return ("b:title", null, null, null);
        if (boardHide.Contains(pt)) return ("b:hide", null, null, null);
        if (boardMore.Contains(pt)) return ("b:more", null, null, null);
        if (!boardDesc.IsEmpty && boardDesc.Contains(pt)) return ("b:desc", null, null, null);
        if (addPart.Contains(pt)) return ("b:addpart", null, null, null);
        foreach (var pb in parts)
        {
            if (!pb.Rect.Contains(pt)) continue;
            string id = pb.Part.Id;
            if (pb.Hide.Contains(pt)) return ("p:hide:" + id, pb, null, null);
            if (pb.Plus.Contains(pt)) return ("p:plus:" + id, pb, null, null);
            if (pb.More.Contains(pt)) return ("p:more:" + id, pb, null, null);
            if (pb.Name.Contains(pt)) return ("p:name:" + id, pb, null, null);
            if (!pb.Desc.IsEmpty && pb.Desc.Contains(pt)) return ("p:desc:" + id, pb, null, null);
            if (pb.Add.Contains(pt)) return ("p:add:" + id, pb, null, null);
            foreach (var c in pb.Cards)
            {
                if (!c.Rect.Contains(pt)) continue;
                if (c.More.Contains(pt)) return ("cm:" + c.Block.Id, pb, c, null);
                foreach (var l in c.Links) if (l.R.Contains(pt)) return ("l:" + c.Block.Id + ":" + l.Full, pb, c, l.Full);
                return ("c:" + c.Block.Id, pb, c, null);
            }
            return (null, pb, null, null);
        }
        return (null, null, null, null);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pressBlock != null) // 누른 채 움직이는 중(누를 때 잡고 뗄 때 놓는다)
        {
            var ds = SystemInformation.DragSize;
            if (!dragging && (Math.Abs(e.X - pressAt.X) > ds.Width || Math.Abs(e.Y - pressAt.Y) > ds.Height)) { dragging = true; Capture = true; }
            if (dragging) { drop = DropAt(e.Location); Cursor = Cursors.SizeAll; Invalidate(); return; }
        }
        var hit = HitTest(e.Location);
        string? key = hit.Key is { } k && (k.StartsWith("b:title") || k.StartsWith("b:desc") || k.StartsWith("p:name") || k.StartsWith("p:desc")) ? null : hit.Key;
        Cursor = hit.Key == null ? Cursors.Default : hit.Key.StartsWith("b:title") || hit.Key.StartsWith("b:desc") || hit.Key.StartsWith("p:name") || hit.Key.StartsWith("p:desc") ? Cursors.IBeam : Cursors.Hand;
        if (key != hotKey) { hotKey = key; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hotKey != null && !dragging) { hotKey = null; Invalidate(); } }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (inline != null) CommitInline();
        Focus();
        if (e.Button != MouseButtons.Left) return;
        var hit = HitTest(e.Location);
        if (hit.Card != null) { pressBlock = hit.Card.Block; pressAt = e.Location; dragging = false; }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragging)
        {
            // 놓을 자리를 먼저 챙기고 끌기를 끝낸 뒤에 마우스를 놓는다 — 먼저 놓으면 OnMouseCaptureChanged가 끌기를 취소해 버린다
            var moving = pressBlock; var at = drop;
            dragging = false; pressBlock = null; drop = null;
            Capture = false;
            Cursor = Cursors.Default;
            if (at is (int dp, int di) && moving != null) MoveBlock(moving, dp, di);
            Invalidate();
            return;
        }
        var block = pressBlock;
        pressBlock = null;
        var hit = HitTest(e.Location);
        if (e.Button == MouseButtons.Right)
        {
            if (hit.Card != null) ShowBlockMenu(hit.Card.Block, PointToScreen(e.Location));
            return;
        }
        if (e.Button != MouseButtons.Left || hit.Key == null) return;
        string k = hit.Key;
        var part = hit.Part?.Part;
        if (k == "b:title") BeginTitleEdit();
        else if (k == "b:desc") BeginInline("desc", boardDesc, Doc.Description, descFont, true, v => { Doc.Description = v; Changed(); });
        else if (k == "b:hide") { Doc.HideDescription = !Doc.HideDescription; Changed(); }
        else if (k == "b:more") BeginInvoke(DeleteBoard);
        else if (k == "b:addpart") AddPart();
        else if (part != null && k.StartsWith("p:hide:")) { part.HideDescription = !part.HideDescription; Changed(); }
        else if (part != null && k.StartsWith("p:plus:")) AddBlock(part, 0);
        else if (part != null && k.StartsWith("p:add:")) AddBlock(part, part.Blocks.Count);
        else if (part != null && k.StartsWith("p:more:")) BeginInvoke(() => DeletePart(part));
        else if (part != null && k.StartsWith("p:name:")) BeginPartNameEdit(part);
        else if (part != null && k.StartsWith("p:desc:")) BeginInline("pd:" + part.Id, hit.Part!.Desc, part.Description, smallFont, true, v => { part.Description = v; Changed(); });
        else if (k.StartsWith("cm:") && hit.Card != null) { hit.Card.Block.Collapsed = !hit.Card.Block.Collapsed; Changed(); } // 펼치기 · 숨기기
        else if (hit.Link != null)
        {
            string full = hit.Link;
            bool episode = hit.Card?.Links.FirstOrDefault(l => l.Full == full).Wiki == false;
            if (File.Exists(full)) BeginInvoke(() => OpenRequested?.Invoke(full, episode)); // 보드가 닫힐 수 있어서 마우스 처리가 끝난 뒤에
            else Warn("이 문서를 찾을 수 없어요(이름이 바뀌었거나 지워졌어요).");
        }
        else if (hit.Card != null && block == hit.Card.Block) Choose(part, hit.Card.Block);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (dragging && !Capture) { dragging = false; pressBlock = null; drop = null; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Escape || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            if (dragging) { Capture = false; return; }
            if (selected != null) Choose(null, null);
        }
    }

    /// <summary>끌던 블록을 놓을 자리: 마우스가 있는 파트(가장 가까운 칸)와 그 안의 순서(끄는 블록은 빼고 센다).</summary>
    private (int, int)? DropAt(Point pt)
    {
        if (parts.Count == 0) return null;
        int best = 0, bestD = int.MaxValue;
        for (int i = 0; i < parts.Count; i++)
        {
            var r = parts[i].Rect;
            int d = pt.X < r.X ? r.X - pt.X : pt.X > r.Right ? pt.X - r.Right : 0;
            if (d < bestD) { bestD = d; best = i; }
        }
        var vis = parts[best].Cards.Where(c => c.Block != pressBlock).ToList();
        int idx = vis.Count(c => c.Rect.Y + c.Rect.Height / 2 < pt.Y);
        return (best, idx);
    }

    private void MoveBlock(PlotBlock b, int partIndex, int index)
    {
        var from = Doc.Parts.FirstOrDefault(p => p.Blocks.Contains(b));
        if (from == null || partIndex >= Doc.Parts.Count) return;
        var to = Doc.Parts[partIndex];
        int old = from.Blocks.IndexOf(b);
        from.Blocks.RemoveAt(old);
        index = Math.Clamp(index, 0, to.Blocks.Count);
        to.Blocks.Insert(index, b);
        if (from == to && old == index) { Relayout(); return; }
        Changed();
        if (b == selected) BlockChosen?.Invoke(to, b); // 편집 칸의 파트 이름도 따라 바뀐다
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((ModifierKeys & Keys.Control) != 0) { ZoomBy(Math.Sign(e.Delta)); return; } // Ctrl+휠: 배율
        if (Parent is ScrollableControl sc)
        {
            var pos = sc.AutoScrollPosition;
            int step = S(90) * Math.Sign(e.Delta);
            if ((ModifierKeys & Keys.Shift) != 0) sc.AutoScrollPosition = new Point(-pos.X - step, -pos.Y);
            else sc.AutoScrollPosition = new Point(-pos.X, -pos.Y - step);
        }
    }

    // ───────── 블록 · 파트 ─────────

    public PlotBlock? Selected => selected;

    public void Choose(PlotPart? part, PlotBlock? b)
    {
        selected = b;
        BlockChosen?.Invoke(part, b);
        Invalidate();
    }

    private void AddBlock(PlotPart part, int index)
    {
        var b = new PlotBlock();
        part.Blocks.Insert(Math.Clamp(index, 0, part.Blocks.Count), b);
        Changed();
        Choose(part, b);
    }

    public void DeleteBlock(PlotBlock b)
    {
        var part = Doc.Parts.FirstOrDefault(p => p.Blocks.Contains(b));
        if (part == null) return;
        if (MessageBox.Show(FindForm(), $"'{(b.Title.Length > 0 ? b.Title : "제목 없음")}' 블록을 지울까요?", AppShared.AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        part.Blocks.Remove(b);
        if (selected == b) Choose(null, null);
        Changed();
    }

    private void AddPart()
    {
        int n = Doc.Parts.Count + 1;
        while (Doc.Parts.Any(p => p.Name == $"파트 {n}")) n++;
        var part = new PlotPart { Name = $"파트 {n}" };
        Doc.Parts.Add(part);
        Changed();
        BeginPartNameEdit(part);
    }

    public void ShowBlockMenu(PlotBlock b, Point screen, bool leftward = false)
    {
        var m = NewMenu();
        AddBlockItems(m, b);
        if (leftward) m.Show(screen, ToolStripDropDownDirection.BelowLeft); // 편집 칸 오른쪽 끝의 ⋯: 칸 안쪽으로 펼친다
        else m.Show(screen);
    }

    /// <summary>블록 ⋯ 메뉴(카드와 편집 칸이 같이 쓴다): 삭제하기 · 복제하기.</summary>
    public void AddBlockItems(ContextMenuStrip m, PlotBlock b)
    {
        m.Items.Add("삭제하기", null, (_, _) => BeginInvoke(() => DeleteBlock(b)));
        m.Items.Add("복제하기", null, (_, _) => BeginInvoke(() => DuplicateBlock(b)));
    }

    /// <summary>블록을 바로 아래에 똑같이 하나 더 만든다(편집 칸은 열지 않는다).</summary>
    public void DuplicateBlock(PlotBlock b)
    {
        var part = Doc.Parts.FirstOrDefault(p => p.Blocks.Contains(b));
        if (part == null) return;
        var copy = new PlotBlock { Title = b.Title, Content = b.Content, Wiki = b.Wiki.ToList(), Episodes = b.Episodes.ToList(), Collapsed = b.Collapsed };
        part.Blocks.Insert(part.Blocks.IndexOf(b) + 1, copy);
        Changed();
    }

    /// <summary>파트 머리줄의 휴지통: 파트를 지운다(블록이 있으면 개수를 알리고 묻는다). 이름은 이름을 눌러 바로 고친다.</summary>
    private void DeletePart(PlotPart part)
    {
        string name = part.Name.Length > 0 ? part.Name : "이름 없음";
        string q = part.Blocks.Count > 0 ? $"'{name}' 파트를 지울까요?\n안에 있는 블록 {part.Blocks.Count}개도 함께 지워져요." : $"'{name}' 파트를 지울까요?";
        if (MessageBox.Show(FindForm(), q, AppShared.AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        if (selected != null && part.Blocks.Contains(selected)) Choose(null, null);
        Doc.Parts.Remove(part);
        Changed();
    }

    /// <summary>제목 옆 휴지통: 플롯을 지우고 새 플롯으로 돌아간다(파일은 휴지통으로).</summary>
    private void DeleteBoard()
    {
        if (MessageBox.Show(FindForm(), "이 플롯을 지울까요?\n파트와 블록이 모두 지워지고 새 플롯으로 돌아가요(파일은 휴지통으로 가요).", AppShared.AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Choose(null, null);
        saveTimer.Stop(); dirty = false;
        PlotBoardStore.DeleteFile(path);
        Doc = PlotBoardDoc.New();
        Relayout();
    }

    /// <summary>휴지통 아이콘: 뚜껑 · 손잡이 · 아래가 좁은 통 · 세로줄 둘.</summary>
    private void DrawTrash(Graphics g, Rectangle r, bool hot)
    {
        HotBack(g, r, hot);
        float u = r.Width / 22f, cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
        using var pen = new Pen(palette.Dim, Math.Max(1.2f, DeviceDpi / 96f * 1.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLine(pen, cx - 6.5f * u, cy - 4.5f * u, cx + 6.5f * u, cy - 4.5f * u);
        g.DrawLines(pen, new[] { new PointF(cx - 2.5f * u, cy - 4.5f * u), new PointF(cx - 2.5f * u, cy - 6.5f * u), new PointF(cx + 2.5f * u, cy - 6.5f * u), new PointF(cx + 2.5f * u, cy - 4.5f * u) });
        g.DrawLines(pen, new[] { new PointF(cx - 5f * u, cy - 4.5f * u), new PointF(cx - 4f * u, cy + 6.5f * u), new PointF(cx + 4f * u, cy + 6.5f * u), new PointF(cx + 5f * u, cy - 4.5f * u) });
        g.DrawLine(pen, cx - 1.5f * u, cy - 1.5f * u, cx - 1.5f * u, cy + 3.5f * u);
        g.DrawLine(pen, cx + 1.5f * u, cy - 1.5f * u, cx + 1.5f * u, cy + 3.5f * u);
    }

    private ContextMenuStrip? menu;
    private ContextMenuStrip NewMenu()
    {
        menu?.Dispose();
        var m = menu = new ContextMenuStrip { Font = new Font(NovelStore.UiFontFamily, 9.5f) };
        MenuGuard.Attach(m);
        return m;
    }

    private void Warn(string msg) => MessageBox.Show(FindForm(), msg, AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);

    // ───────── 그 자리에서 고치기 ─────────

    private string? inlineKey;

    private void BeginTitleEdit() => BeginInline("title", new Rectangle(titleRect.X, titleRect.Y, Math.Max(S(320), titleRect.Width + S(40)), titleRect.Height), Doc.Title, titleFont, false, v => { Doc.Title = v; Changed(); });

    private void BeginPartNameEdit(PlotPart part)
    {
        var pb = parts.FirstOrDefault(x => x.Part == part);
        if (pb == null) return;
        BeginInline("pn:" + part.Id, pb.Name, part.Name, partFont, false, v => { part.Name = v; Changed(); });
    }

    private void BeginInline(string key, Rectangle r, string text, Font font, bool multi, Action<string> commit)
    {
        CommitInline();
        var back = key.StartsWith("p") ? PartBack : palette.Main;
        var tb = new TextBox
        {
            BorderStyle = BorderStyle.None, Font = font, Text = text, BackColor = back, ForeColor = palette.Fore,
            Multiline = multi, WordWrap = multi, AcceptsReturn = false,
        };
        tb.SetBounds(r.X, r.Y + (multi ? 0 : Math.Max(0, (r.Height - font.Height) / 2)), r.Width, multi ? Math.Max(r.Height, font.Height) + S(4) : font.Height + S(2));
        if (multi) tb.TextChanged += (_, _) => tb.Height = Math.Max(font.Height, TextH(tb.Text.Length > 0 ? tb.Text : " ", font, tb.Width)) + S(4);
        tb.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitInline(); Focus(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CancelInline(); Focus(); }
        };
        tb.LostFocus += (_, _) => BeginInvoke(CommitInline);
        inline = tb; inlineKey = key; inlineCommit = commit;
        Controls.Add(tb);
        tb.Focus();
        tb.SelectAll();
        Invalidate();
    }

    private void CommitInline()
    {
        if (inline == null) return;
        var tb = inline; var commit = inlineCommit;
        inline = null; inlineKey = null; inlineCommit = null;
        string v = tb.Text.Replace("\r", "").Replace("\n", " ").Trim();
        Controls.Remove(tb);
        tb.Dispose();
        commit?.Invoke(v);
        Invalidate();
    }

    private void CancelInline()
    {
        if (inline == null) return;
        var tb = inline;
        inline = null; inlineKey = null; inlineCommit = null;
        Controls.Remove(tb);
        tb.Dispose();
        Invalidate();
    }

    /// <summary>사진이 바뀌었을 수 있으니 다시 읽게 한다(문서 칸에 다시 들어올 때).</summary>
    public void ForgetPhotos() { foreach (var b in photos.Values) b?.Dispose(); photos.Clear(); categories = null; Invalidate(); }

    private Dictionary<string, string>? categories; // 위키 문서 경로 → 대분류 이름(처음 쓸 때 한 번 읽는다)
    /// <summary>위키 문서의 대분류 이름(인물 · 장소 …). 모르면 빈 글자.</summary>
    public string CategoryOf(string full)
    {
        if (categories == null)
        {
            categories = new(StringComparer.OrdinalIgnoreCase);
            try { foreach (var w in WikiStore.List(novelDir)) categories[Path.GetFullPath(w.Path)] = WikiCategory.Find(w.Category).Label; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return categories.TryGetValue(full, out var c) ? c : "";
    }
}

/// <summary>문서 칸에 여는 플롯 보드: 스크롤되는 보드(PlotBoardView)와 그 위 오른쪽에 뜨는 블록 편집 칸(PlotBlockEditor).</summary>
internal sealed class PlotBoardPage : Panel
{
    private readonly Panel scroller = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly PlotBlockEditor editor;
    private readonly ToastLabel zoomTip = new(); // 화면 배율 알림(에피소드 편집기와 같은 것)
    public PlotBoardView View { get; }
    /// <summary>위키 문서를 열어 달라(옆 칸의 위키 문서를 바꾸거나, 보드를 닫고 이 칸에).</summary>
    public event Action<string>? OpenRequested;
    /// <summary>에피소드를 열어 달라(옆 칸의 에피소드를 바꾸거나, 보드를 닫고 이 칸에).</summary>
    public event Action<string>? EpisodeRequested;

    public PlotBoardPage(string path, string novelDir)
    {
        View = new PlotBoardView(path, novelDir) { Location = Point.Empty };
        editor = new PlotBlockEditor(novelDir) { Visible = false };
        void Open(string p, bool episode) => (episode ? EpisodeRequested : OpenRequested)?.Invoke(p);
        View.OpenRequested += Open;
        editor.CategoryOf = View.CategoryOf;
        View.ContentSizeChanged += FitView;
        View.BlockChosen += (part, b) =>
        {
            if (part == null || b == null) { editor.Reset(); return; }
            editor.Show(part, b);
            PlaceEditor();
            editor.BringToFront();
        };
        editor.BlockChanged += () => View.Changed();
        editor.CloseRequested += () => { View.Choose(null, null); View.Focus(); };
        editor.MenuRequested += (b, at) => View.ShowBlockMenu(b, at, leftward: true);
        scroller.Controls.Add(View);
        scroller.Resize += (_, _) => { FitView(); PlaceEditor(); };
        Resize += (_, _) => PlaceEditor();
        scroller.Layout += (_, _) => PlaceEditor(); // 스크롤 막대가 생기고 없어질 때
        View.ZoomChanged += ShowZoomTip;
        Controls.Add(zoomTip);
        Controls.Add(editor);
        Controls.Add(scroller);
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    /// <summary>보드 크기: 내용 크기와 보이는 칸 중 큰 쪽(빈 곳도 눌리게).</summary>
    private void FitView()
    {
        var cs = View.ContentSize;
        var client = scroller.ClientSize;
        var size = new Size(Math.Max(cs.Width, client.Width), Math.Max(cs.Height, client.Height));
        if (View.Size != size) View.Size = size;
    }

    /// <summary>배율을 바꾸면 아래 가운데에 "화면 배율 80%"를 잠깐 보인다 — 에피소드 편집기와 같은 알림(ToastLabel) · 같은 자리 · 같은 시간.</summary>
    private void ShowZoomTip()
    {
        zoomTip.ShowMessage($"화면 배율 {Math.Round(View.Zoom * 100)}%", 1200);
        int hbar = scroller.HorizontalScroll.Visible ? SystemInformation.HorizontalScrollBarHeight : 0;
        zoomTip.Left = Math.Max(0, (ClientSize.Width - zoomTip.Width) / 2);
        zoomTip.Top = Math.Max(0, ClientSize.Height - hbar - zoomTip.Height - LogicalToDeviceUnits(24));
        zoomTip.BringToFront();
    }

    private bool placing;
    private void PlaceEditor()
    {
        if (placing || !editor.Visible) return;
        placing = true;
        try
        {
            int w = Math.Min(S(320), Math.Max(S(220), Width - S(40)));
            int hbar = scroller.HorizontalScroll.Visible ? SystemInformation.HorizontalScrollBarHeight : 0;
            int h = Math.Max(S(200), Height - S(24) - hbar); // 위아래 끝까지(아래 가로 스크롤 막대 위에서 멈춘다)
            editor.SetBounds(Width - w - S(12) - (scroller.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0), S(12), w, h);
        }
        finally { placing = false; }
    }

    public void ApplyTheme(LibraryPalette p)
    {
        BackColor = scroller.BackColor = p.Main;
        View.ApplyTheme(p);
        editor.ApplyTheme(p);
    }

    public void Save() => View.Flush();
    public void Reload() => View.Reload();

    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) View.ForgetPhotos(); }

    /// <summary>배율 단축키: Ctrl+- 줄이기 · Ctrl++(=) 키우기 · Ctrl+0 100%. 보드 · 편집 칸 어디에 포커스가 있어도 듣는다.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.OemMinus: case Keys.Control | Keys.Subtract: View.ZoomBy(-1); return true;
            case Keys.Control | Keys.Oemplus: case Keys.Control | Keys.Add: case Keys.Control | Keys.Shift | Keys.Oemplus: View.ZoomBy(1); return true;
            case Keys.Control | Keys.D0: case Keys.Control | Keys.NumPad0: View.Zoom = 1f; return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
