using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 글 칸 위의 머리: 작은 [N편 / 유형]과 큰 회차 제목, 그 밑에 [상세 정보 펼치기].
/// 펼치면 상세 정보가 열린다: [요약] [작가의 말](추가한 것만) / [유형] [상태] [수위] [시점] [등장] [태그](추가한 것만) — 모두 한 줄씩 / [+ 속성 추가하기].
/// 유형 · 상태는 늘 있고, 나머지 속성은 [속성 추가하기]로 추가한다. 값은 눌러서 고른다(목록 · 입력 창 · 태그 칸).
/// </summary>
internal sealed class WriterHeader : Control
{
    private enum CellKind { Text, Button, Chips }
    private sealed class Cell
    {
        public string Key = "", Label = "", Glyph = "";
        public CellKind Kind;
        public Rectangle LabelRect, ValueRect, DelRect;
        public int ColRight;
        public string ValueText = "";
        public bool IsPlaceholder;
        public List<(Rectangle Rect, string Text)> Chips = new();
        public Rectangle PlusRect;
        public string PlusText = "";
    }

    private string? number;
    private string title = "";
    private int margin, marginR = -1; // marginR: 오른쪽 여백(-1이면 왼쪽과 같게)
    private Color back = Color.White, fore = Color.Black;
    private float scale = 1f; // 화면 배율(쪽과 같이 글자 · 간격을 줄이고 키운다)
    private Font numFont = new(NovelStore.UiFontFamily, 10f);
    private Font titleFont = new(NovelStore.UiFontFamily, 20f, FontStyle.Bold);
    private Font labelFont = new(NovelStore.UiFontFamily, 10.5f);
    private Font chipFont = new(NovelStore.UiFontFamily, 9.5f);
    private Font iconFont = new("Segoe MDL2 Assets", 11f);
    private bool expanded;
    private string type = "일반", status = "집필 예정";
    private EpisodeProps props = new();
    private readonly List<Cell> cells = new();
    private readonly List<(Rectangle Rect, string Id)> hits = new();
    private Rectangle toggleRect, addRect;
    private string? hoverId;
    private string? hoverCell;
    private ContextMenuStrip? menu;
    private readonly TextBox tagEditor;
    private bool tagEditing;
    private bool saved;

    public Func<List<(string Category, string Title)>>? WikiLister;
    public event Action<string>? TypeChosen, StatusChosen;
    public event Action<EpisodeProps>? PropsChanged;
    public event Action<string>? TitleChanged;
    private readonly TextBox titleEditor;
    private bool titleEditing;
    private Rectangle titleRect;

    public WriterHeader()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        tagEditor = new TextBox { BorderStyle = BorderStyle.None, Visible = false, PlaceholderText = "새 태그", Font = chipFont };
        tagEditor.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                string t = tagEditor.Text.Replace("\r", " ").Replace('\n', ' ').Trim().TrimStart('#').Trim();
                if (t.Length == 0) { EndTagEdit(); return; }
                tagEditor.Clear();
                Change(p => { p.Tags ??= new(); if (!p.Tags.Contains(t)) p.Tags.Add(t); });
                tagEditor.Focus();
            }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndTagEdit(); }
        };
        tagEditor.LostFocus += (_, _) => { if (tagEditing) EndTagEdit(); };
        tagEditor.TextChanged += (_, _) => { if (tagEditing) { Fit(); Invalidate(); } }; // 치는 글자에 맞춰 입력 칸 폭이 늘어난다
        Controls.Add(tagEditor);
        titleEditor = new TextBox { BorderStyle = BorderStyle.None, Visible = false, Font = titleFont };
        titleEditor.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; EndTitleEdit(true); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndTitleEdit(false); }
        };
        titleEditor.LostFocus += (_, _) => EndTitleEdit(true);
        Controls.Add(titleEditor);
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0 * scale);

    /// <summary>화면 배율에 맞춰 이름 · 상세 정보의 글자와 간격을 함께 줄이거나 키운다(쪽은 작아졌는데 제목만 큰 것을 막는다).</summary>
    public void SetScale(float s)
    {
        s = Math.Clamp(s, 0.5f, 3f);
        if (Math.Abs(s - scale) < 0.005f) return;
        scale = s;
        var old = new[] { numFont, titleFont, labelFont, chipFont, iconFont };
        numFont = new Font(NovelStore.UiFontFamily, 10f * s);
        titleFont = new Font(NovelStore.UiFontFamily, 20f * s, FontStyle.Bold);
        labelFont = new Font(NovelStore.UiFontFamily, 10.5f * s);
        chipFont = new Font(NovelStore.UiFontFamily, 9.5f * s);
        iconFont = new Font("Segoe MDL2 Assets", 11f * s);
        tagEditor.Font = chipFont; titleEditor.Font = titleFont;
        foreach (var o in old) o.Dispose();
        Fit(); Invalidate();
    }

    /// <summary>저장된 상태면 제목 옆에 보라색 동그라미를 보인다.</summary>
    public void SetSaved(bool value) { if (saved == value) return; saved = value; Invalidate(); }

    public void SetText(string? num, string t) { number = num; title = t; Fit(); Invalidate(); }
    public void SetProps(string typeName, string statusName, EpisodeProps p) { type = typeName; status = statusName; props = p; Fit(); Invalidate(); }
    public void SetColors(Color b, Color f) { if (b == back && f == fore) return; back = b; fore = f; tagEditor.BackColor = Themes.Blend(b, f, 0.06f); tagEditor.ForeColor = f; titleEditor.BackColor = b; titleEditor.ForeColor = f; Invalidate(); }
    public void SetMargin(int m, int right = -1) { if (m == margin && right == marginR) return; margin = m; marginR = right; Fit(); Invalidate(); }

    private void Change(Action<EpisodeProps> edit)
    {
        edit(props);
        PropsChanged?.Invoke(props);
        Fit();
        Invalidate();
    }

    private bool Has(string key) => props.Added?.Contains(key) == true;

    // ───────── 배치 ─────────

    private int TextWidth(string text, Font f) => TextRenderer.MeasureText(text, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;

    /// <summary>칸(속성 하나)을 정하고 전체 높이를 돌려준다.</summary>
    private int LayoutAll()
    {
        cells.Clear();
        hits.Clear();
        int x = margin, w = Math.Max(0, Width - margin - (marginR < 0 ? margin : marginR));
        int y = S(28);
        if (number != null) y += numFont.Height + S(4);
        y += titleFont.Height + S(10);
        toggleRect = addRect = Rectangle.Empty;
        titleRect = new Rectangle(x, y - titleFont.Height - S(10), w, titleFont.Height + S(4));
        hits.Add((titleRect, "title"));
        if (titleEditing) titleEditor.SetBounds(x, titleRect.Y + S(2), w, titleFont.Height);
        // 태그를 치는 중이면 입력칸을 숨기지 않는다(그리기마다 배치를 다시 하는데, 포커스가 있는 칸을 숨기면 포커스가 빠져 입력이 바로 끝났다)
        if (!tagEditing) tagEditor.Visible = false;
        if (expanded)
        {
            int rowH = S(40), btnH = S(28), valueDx = S(110);
            // 모든 속성을 한 줄씩 아래로 쌓는다(머리 종이의 폭에 맞춰 줄이 칸 폭 전체를 쓴다)
            int fullRight = x + w;
            // 한 줄 전체를 쓰는 글 속성: 요약 · 작가의 말
            foreach (var key in new[] { "summary", "note" })
            {
                if (!Has(key)) continue;
                string? v = key == "summary" ? props.Summary : props.AuthorNote;
                var def = EpisodeProps.Defs.First(d => d.Key == key);
                var cell = new Cell { Key = key, Label = def.Label, Glyph = def.Glyph, ColRight = fullRight, Kind = CellKind.Text, ValueText = string.IsNullOrWhiteSpace(v) ? "비어 있음" : v!.Replace("\r", "").Replace('\n', ' '), IsPlaceholder = string.IsNullOrWhiteSpace(v) };
                cell.LabelRect = new Rectangle(x, y, valueDx - S(8), rowH);
                cell.ValueRect = new Rectangle(x + valueDx, y, Math.Max(S(60), fullRight - x - valueDx), rowH);
                cells.Add(cell);
                hits.Add((cell.ValueRect, key));
                hits.Add((cell.LabelRect, "label:" + key));
                y += rowH;
            }
            // 유형 · 상태는 늘 있고, 수위 · 시점 · 등장 · 태그는 추가한 것만 — 모두 한 줄씩
            foreach (var k in new[] { "type", "status", "rating", "pov", "appear", "tags" })
            {
                if (k is not ("type" or "status") && !Has(k)) continue;
                cells.Add(BuildGridCell(k, x, y, rowH, btnH, valueDx, w));
                y += rowH;
            }
            if (EpisodeProps.Defs.Any(d => !Has(d.Key)))
            {
                addRect = new Rectangle(x, y, S(180), S(36));
                hits.Add((addRect, "add"));
                y += S(40);
            }
        }
        foreach (var c in cells) // 유형 · 상태 말고는 지울 수 있다: 줄에 마우스를 올리면 끝에 x가 나온다
        {
            if (c.Key is "type" or "status") continue;
            if (c.Kind == CellKind.Text) c.ValueRect = new Rectangle(c.ValueRect.X, c.ValueRect.Y, Math.Max(S(40), c.ValueRect.Width - S(30)), c.ValueRect.Height);
            int dx = c.ColRight - S(22);
            c.DelRect = new Rectangle(dx, c.LabelRect.Y + (c.LabelRect.Height - S(22)) / 2, S(22), S(22));
            hits.Add((c.DelRect, "del:" + c.Key));
        }
        toggleRect = new Rectangle(x, y, Math.Min(Math.Max(w, S(120)), S(220)), S(32));
        hits.Add((toggleRect, "toggle"));
        y += S(32);
        if (tagEditing && !cells.Any(cl => cl.Key == "tags")) { tagEditing = false; tagEditor.Visible = false; } // 태그 칸이 사라졌으면(접기 · 속성 빼기) 입력도 끝낸다
        return y + S(16);
    }

    /// <summary>격자 칸 하나(유형 · 상태 · 수위 · 시점 · 줄바꿈은 버튼, 태그 · 등장은 칩 줄).</summary>
    private Cell BuildGridCell(string key, int cx, int y, int rowH, int btnH, int valueDx, int cellW)
    {
        string label = key switch { "type" => "유형", "status" => "상태", _ => EpisodeProps.Defs.First(d => d.Key == key).Label };
        string glyph = key switch { "type" => "", "status" => "", _ => EpisodeProps.Defs.First(d => d.Key == key).Glyph };
        var cell = new Cell { Key = key, Label = label, Glyph = glyph };
        cell.ColRight = cx + cellW;
        cell.LabelRect = new Rectangle(cx, y, valueDx - S(8), rowH);
        if (key is "tags" or "appear") hits.Add((cell.LabelRect, "label:" + key)); // 오른쪽 눌러 속성 지우기
        else if (key is "rating" or "pov") hits.Add((cell.LabelRect, "label:" + key));
        int vx = cx + valueDx;
        if (key is "tags" or "appear")
        {
            cell.Kind = CellKind.Chips;
            var list = (key == "tags" ? props.Tags : props.Appear) ?? new();
            // 줄 끝에는 속성을 지우는 X 자리(22)가 있으니 그 앞까지만 쓴다 — 칩과 [추가] 칸이 X와 겹치지 않게
            int chipH = btnH - S(2), cy = y + (rowH - chipH) / 2, x = vx, right = cx + cellW - S(30);
            cell.PlusText = key == "tags" ? "새 태그 추가" : "등장한 캐릭터 · 설정";
            int plusW = TextWidth(cell.PlusText, chipFont) + S(36);
            for (int i = 0; i < list.Count; i++)
            {
                int cw = TextWidth(list[i], chipFont) + S(32);
                if (x + cw + S(6) + S(28) > right) break; // 최소한 [+] 단추 자리는 남겨 두고, 모자라면 거기서 멈춘다
                var rect = new Rectangle(x, cy, cw, chipH);
                cell.Chips.Add((rect, list[i]));
                hits.Add((new Rectangle(rect.Right - S(22), rect.Y, S(22), rect.Height), key + ":x:" + i));
                x += cw + S(6);
            }
            bool editingHere = key == "tags" && tagEditing;
            // 입력 중인 칸은 칩과 같은 식(글자 폭 + 32)으로 폭을 정한다. 치는 대로 늘어나서, 엔터를 쳐서 만들어진 태그와 길이가 같다(비었을 땐 안내 글 폭).
            int pw = editingHere
                ? Math.Min(TextWidth(tagEditor.Text.Length > 0 ? tagEditor.Text : tagEditor.PlaceholderText, chipFont) + S(32), Math.Max(S(60), right - x))
                : x + plusW <= right ? plusW : Math.Max(S(28), Math.Min(S(28), right - x)); // 안내 글까지 들어가면 글 + [+], 모자라면 [+]만
            cell.PlusRect = new Rectangle(x, cy, pw, chipH);
            if (!editingHere && pw < plusW) cell.PlusText = ""; // 자리가 모자라면 안내 글은 빼고 [+]만 둔다
            if (editingHere)
            {
                // 칩의 글자 자리(왼쪽 8, 오른쪽 x 버튼 자리)와 같게 두되, 오른쪽을 조금 남겨 커서가 들어갈 틈을 준다
                tagEditor.SetBounds(cell.PlusRect.X + S(8), cell.PlusRect.Y + (chipH - tagEditor.Height) / 2, Math.Max(S(20), cell.PlusRect.Width - S(26)), tagEditor.Height);
                tagEditor.Visible = true;
            }
            else hits.Add((cell.PlusRect, key + ":add"));
            cell.ValueRect = new Rectangle(vx, cy, Math.Max(0, cell.PlusRect.Right - vx), chipH);
            return cell;
        }
        cell.Kind = CellKind.Button;
        cell.ValueText = key switch
        {
            "type" => type,
            "status" => status,
            "rating" => string.IsNullOrEmpty(props.Rating) ? "수위 선택" : props.Rating!,
            "pov" => string.IsNullOrEmpty(props.Pov) ? "미지정" : props.Pov!,
            _ => string.IsNullOrEmpty(props.LineBreak) ? EpisodeProps.LineBreakOptions[0] : props.LineBreak!,
        };
        int bw = TextWidth(cell.ValueText, labelFont) + S(key == "status" ? 62 : 42);
        cell.ValueRect = new Rectangle(vx, y + (rowH - btnH) / 2, bw, btnH);
        hits.Add((cell.ValueRect, key));
        return cell;
    }

    private void Fit()
    {
        // 값을 고르는 창(모달)이 떠 있는 동안 이 머리가 사라졌다면, 놓아 버린 글꼴로 크기를 재다 "Parameter is not valid"가 난다.
        // 값은 그 전에 이미 저장됐으니(Change가 PropsChanged를 먼저 부른다) 화면만 건너뛴다.
        if (IsDisposed || Disposing) return;
        int h = LayoutAll();
        if (Height != h) Height = h;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Fit(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Fit(); }

    // ───────── 마우스 ─────────

    private string? HitId(Point p)
    {
        for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Rect.Contains(p)) return hits[i].Id;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        string? hc = null;
        foreach (var c in cells) if (c.DelRect != Rectangle.Empty && new Rectangle(c.LabelRect.X, c.LabelRect.Y, c.DelRect.Right - c.LabelRect.X, c.LabelRect.Height).Contains(e.Location)) hc = c.Key;
        if (hc != hoverCell) { hoverCell = hc; Invalidate(); }
        string? id = HitId(e.Location);
        if (id != hoverId) { hoverId = id; Cursor = id != null && !id.StartsWith("label:") ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverCell = null; if (hoverId != null) { hoverId = null; Invalidate(); } }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        string? id = HitId(e.Location);
        if (id == null) return;
        if (e.Button == MouseButtons.Right)
        {
            if (id.StartsWith("label:")) ShowRemoveMenu(id[6..], e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left || id.StartsWith("label:")) return;
        if (id.StartsWith("del:")) { RemoveProp(id[4..]); return; }
        switch (id)
        {
            case "title": BeginTitleEdit(); break;
            case "toggle": expanded = !expanded; EndTagEdit(); Fit(); Invalidate(); break;
            case "type": ShowChoiceMenu(id, type, NovelStore.EpisodeTypes, TypeLabel, v => TypeChosen?.Invoke(v)); break;
            case "status": ShowChoiceMenu(id, status, NovelStore.WriteStatusNames, v => v == "집필 완료" ? "집필 완료      (원고 보호)" : v, v => StatusChosen?.Invoke(v)); break;
            case "rating": ShowChoiceMenu(id, props.Rating ?? "", EpisodeProps.RatingOptions, v => v, v => Change(p => p.Rating = v), clearText: "수위 선택 안 함", onClear: () => Change(p => p.Rating = null), icon: v => GlyphImage("", RatingColor(v))); break;
            case "pov": ShowChoiceMenu(id, props.Pov ?? "", EpisodeProps.PovOptions, v => v, v => Change(p => p.Pov = v), clearText: "미지정", onClear: () => Change(p => p.Pov = null), icon: v => GlyphImage(PovGlyph(v), Color.FromArgb(150, 110, 230))); break;
            case "summary": EditText("요약", props.Summary, v => Change(p => p.Summary = v)); break;
            case "note": EditText("작가의 말", props.AuthorNote, v => Change(p => p.AuthorNote = v)); break;
            case "tags:add": BeginTagEdit(); break;
            case "appear:add": ShowAppearMenu(); break;
            case "add": ShowAddMenu(); break;
            default:
                if (id.StartsWith("tags:x:") && int.TryParse(id[7..], out int ti)) Change(p => { if (p.Tags != null && ti < p.Tags.Count) p.Tags.RemoveAt(ti); });
                else if (id.StartsWith("appear:x:") && int.TryParse(id[9..], out int ai)) Change(p => { if (p.Appear != null && ai < p.Appear.Count) p.Appear.RemoveAt(ai); });
                break;
        }
    }

    private static Color RatingColor(string v) => v switch
    {
        "전체 이용가" => Color.FromArgb(30, 160, 80),
        "12세 이상" => Color.FromArgb(50, 110, 230),
        "15세 이상" => Color.FromArgb(235, 190, 30),
        "19세 이상" => Color.FromArgb(235, 110, 30),
        "제한 관람가" => Color.FromArgb(220, 50, 50),
        _ => Color.FromArgb(40, 40, 40),
    };

    private static string PovGlyph(string v) => v switch
    {
        "1인칭 주인공 시점" => "\uE77B",
        "1인칭 관찰자 시점" => "\uE721",
        "2인칭 관찰자 시점" => "\uE7C9",
        "3인칭 관찰자 시점" => "\uE7B3",
        "전지적 작가 시점" => "\uE774",
        "선택적 시점" => "\uE8B1",
        "복합 시점" => "\uE716",
        "의식의 흐름" => "\uE9D9",
        _ => "\uE897",
    };

    private Image GlyphImage(string glyph, Color color)
    {
        int sz = S(18);
        var bmp = new Bitmap(sz, sz);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        TextRenderer.DrawText(g, glyph, iconFont, new Rectangle(0, 0, sz, sz), color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        return bmp;
    }

    private static string TypeLabel(string t) => t switch
    {
        "일반" => "일반 에피소드로 지정",
        "프롤로그" => "프롤로그로 지정",
        "에필로그" => "에필로그로 지정",
        "특별편" => "특별편으로 지정",
        _ => "단편으로 지정",
    };

    private Rectangle RectOf(string id) => hits.LastOrDefault(h => h.Id == id).Rect;

    private void ShowMenuAt(ContextMenuStrip m, Rectangle anchor) { menu?.Dispose(); menu = m; m.Show(this, new Point(anchor.Left, anchor.Bottom + S(4))); }

    private ContextMenuStrip NewMenu() => new() { Font = new Font(NovelStore.UiFontFamily, 10.5f), ShowImageMargin = false };

    private void ShowChoiceMenu(string id, string current, string[] values, Func<string, string> label, Action<string> chosen, string? clearText = null, Action? onClear = null, Func<string, Image?>? icon = null)
    {
        var m = NewMenu();
        if (icon != null) m.ShowImageMargin = true;
        foreach (var v in values)
        {
            string value = v;
            m.Items.Add(new ToolStripMenuItem(label(v), icon?.Invoke(v), (_, _) => chosen(value)) { Enabled = !string.Equals(v, current, StringComparison.Ordinal), Padding = new Padding(4, 6, 4, 6) });
        }
        if (clearText != null && onClear != null && !string.IsNullOrEmpty(current))
        {
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(new ToolStripMenuItem(clearText, null, (_, _) => onClear()) { Padding = new Padding(4, 6, 4, 6) });
        }
        ShowMenuAt(m, RectOf(id));
    }

    private void EditText(string caption, string? current, Action<string?> save)
    {
        using var dlg = new TextEditDialog(caption, current ?? "");
        if (dlg.ShowDialogOver(FindForm()) != DialogResult.OK) return;
        save(string.IsNullOrWhiteSpace(dlg.Value) ? null : dlg.Value);
    }

    /// <summary>[속성 추가하기]: 아직 안 넣은 속성들을 목록으로 보여 주고, 고르면 상세 정보에 그 속성 줄이 생긴다.</summary>
    private void ShowAddMenu()
    {
        var m = NewMenu();
        foreach (var d in EpisodeProps.Defs.Where(d => !Has(d.Key)))
        {
            string key = d.Key;
            m.Items.Add(new ToolStripMenuItem(d.Label, null, (_, _) => Change(p => { p.Added ??= new(); if (!p.Added.Contains(key)) p.Added.Add(key); })) { Padding = new Padding(4, 6, 4, 6) });
        }
        ShowMenuAt(m, addRect);
    }

    /// <summary>속성 이름을 오른쪽 누르면 [이 속성 지우기](값도 함께 비운다).</summary>
    private void RemoveProp(string key) => Change(p => p.Added?.Remove(key)); // 값은 두고 숨기기만 한다: [속성 추가하기]로 다시 넣으면 그대로 돌아온다

    private void ShowRemoveMenu(string key, Point at)
    {
        var m = NewMenu();
        m.Items.Add(new ToolStripMenuItem("이 속성 빼기", null, (_, _) => RemoveProp(key)));
        menu?.Dispose();
        menu = m;
        m.Show(this, at);
    }

    /// <summary>[등장]: 이 소설의 위키 문서(인물 · 장소 · 설정 …)를 목록으로 보여 주고 체크로 고른다.</summary>
    private void ShowAppearMenu()
    {
        var m = NewMenu();
        var docs = WikiLister?.Invoke() ?? new();
        if (docs.Count == 0) m.Items.Add(new ToolStripMenuItem("아직 위키 문서가 없어요") { Enabled = false });
        foreach (var (cat, name) in docs)
        {
            string n = name;
            bool on = props.Appear?.Contains(n) == true;
            m.Items.Add(new ToolStripMenuItem($"{n}   ·   {cat}", null, (_, _) => Change(p =>
            {
                p.Appear ??= new();
                if (!p.Appear.Remove(n)) p.Appear.Add(n);
            })) { Checked = on, Padding = new Padding(4, 6, 4, 6) });
        }
        ShowMenuAt(m, RectOf("appear:add"));
    }

    private void BeginTitleEdit()
    {
        titleEditing = true;
        titleEditor.Text = title;
        LayoutAll();
        titleEditor.Visible = true;
        titleEditor.Focus();
        titleEditor.SelectAll();
        Invalidate();
    }

    private void EndTitleEdit(bool commit)
    {
        if (!titleEditing) return;
        titleEditing = false;
        titleEditor.Visible = false;
        string t = titleEditor.Text.Trim();
        Invalidate();
        if (commit && t.Length > 0 && t != title) TitleChanged?.Invoke(t);
    }

    private void BeginTagEdit()
    {
        tagEditing = true;
        Fit();
        Invalidate();
        tagEditor.Clear();
        tagEditor.Visible = true;
        tagEditor.Focus();
    }

    private void EndTagEdit()
    {
        if (!tagEditing) return;
        tagEditing = false;
        tagEditor.Visible = false;
        tagEditor.Clear();
        Fit();
        Invalidate();
    }

    // ───────── 그리기 ─────────

    private void DrawChevron(Graphics g, Point c, int dir, Color color) // dir: 0 아래 · 1 오른쪽
    {
        using var cp = new Pen(color, Math.Max(1.3f, DeviceDpi / 96f * scale * 1.3f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        float d = S(4);
        Shapes.Chevron(g, cp, c.X, c.Y, d, d * 0.5f, dir == 0 ? Arrow.Down : Arrow.Right);
    }

    private void DrawButton(Graphics g, Rectangle r, string text, bool hot, string? leadGlyph, int chevronDir)
    {
        using (var path = LibraryPalette.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), S(6)))
        {
            using (var b = new SolidBrush(Themes.Blend(back, fore, hot ? 0.10f : 0.05f))) g.FillPath(b, path);
            using (var pen = new Pen(Themes.Blend(back, fore, 0.16f))) g.DrawPath(pen, path);
        }
        int tx = r.X + S(10);
        var vc = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        if (leadGlyph != null)
        {
            TextRenderer.DrawText(g, leadGlyph, iconFont, new Rectangle(tx - S(2), r.Y, S(20), r.Height), fore, vc | TextFormatFlags.HorizontalCenter);
            tx += S(22);
        }
        TextRenderer.DrawText(g, text, labelFont, new Rectangle(tx, r.Y, r.Right - tx - S(22), r.Height), fore, vc);
        DrawChevron(g, new Point(r.Right - S(15), r.Y + r.Height / 2), chevronDir, fore);
    }

    private void DrawChip(Graphics g, Rectangle r, string text, bool removable, bool xHot)
    {
        using (var path = LibraryPalette.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), S(5)))
        {
            using (var b = new SolidBrush(Themes.Blend(back, fore, 0.06f))) g.FillPath(b, path);
            using (var pen = new Pen(Themes.Blend(back, fore, 0.12f))) g.DrawPath(pen, path);
        }
        var vc = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, text, chipFont, new Rectangle(r.X + S(8), r.Y, r.Width - S(30), r.Height), Themes.Blend(back, fore, 0.75f), vc);
        if (!removable) return;
        using var xp = new Pen(xHot ? fore : Themes.Blend(back, fore, 0.5f), Math.Max(1.2f, DeviceDpi / 96f * scale * 1.2f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        float cx = r.Right - S(11), cy = r.Y + r.Height / 2f, d = S(3);
        Shapes.Cross(g, xp, cx, cy, d);
    }

    private void DrawPlus(Graphics g, Rectangle r, string text, bool hot)
    {
        if (hot) using (var hp = LibraryPalette.Rounded(r, S(5))) using (var hb = new SolidBrush(Themes.Blend(back, fore, 0.07f))) g.FillPath(hb, hp);
        var vc = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, text, chipFont, new Rectangle(r.X + S(8), r.Y, r.Width - S(28), r.Height), Themes.Blend(back, fore, 0.55f), vc);
        using var pen = new Pen(hot ? fore : Themes.Blend(back, fore, 0.55f), Math.Max(1.2f, DeviceDpi / 96f * scale * 1.2f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        float cx = r.Right - S(13), cy = r.Y + r.Height / 2f, d = S(4);
        Shapes.Plus(g, pen, cx, cy, d);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(back);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        LayoutAll();
        int x = margin, y = S(28), w = Math.Max(0, Width - margin - (marginR < 0 ? margin : marginR));
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        var vc = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        Color dim = Themes.Blend(back, fore, 0.55f);
        if (number != null)
        {
            TextRenderer.DrawText(g, number, numFont, new Rectangle(x, y, w, numFont.Height), Themes.Blend(back, fore, 0.5f), flags);
            y += numFont.Height + S(4);
        }
        if (!titleEditing) TextRenderer.DrawText(g, title, titleFont, new Rectangle(x, y, w, titleFont.Height), fore, flags);

        foreach (var c in cells)
        {
            // 속성 이름: [아이콘] 이름
            bool pilcrow = c.Glyph == "¶";
            TextRenderer.DrawText(g, c.Glyph, pilcrow ? labelFont : iconFont, new Rectangle(c.LabelRect.X, c.LabelRect.Y, S(22), c.LabelRect.Height), dim, vc | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, c.Label, labelFont, new Rectangle(c.LabelRect.X + S(30), c.LabelRect.Y, c.LabelRect.Width - S(30), c.LabelRect.Height), Themes.Blend(back, fore, 0.7f), vc | TextFormatFlags.EndEllipsis);
            if (hoverCell == c.Key && c.DelRect != Rectangle.Empty)
            {
                using var xp = new Pen(hoverId == "del:" + c.Key ? fore : dim, Math.Max(1.3f, DeviceDpi / 96f * scale * 1.3f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                float cx = c.DelRect.X + c.DelRect.Width / 2f, cy = c.DelRect.Y + c.DelRect.Height / 2f, d = S(4);
                Shapes.Cross(g, xp, cx, cy, d);
            }
            switch (c.Kind)
            {
                case CellKind.Text:
                    TextRenderer.DrawText(g, c.ValueText, labelFont, c.ValueRect, c.IsPlaceholder ? Themes.Blend(back, fore, 0.45f) : fore, vc | TextFormatFlags.EndEllipsis);
                    if (hoverId == c.Key) using (var hp = LibraryPalette.Rounded(Rectangle.Inflate(c.ValueRect, S(4), -S(4)), S(6))) using (var hpen = new Pen(Themes.Blend(back, fore, 0.14f))) g.DrawPath(hpen, hp);
                    break;
                case CellKind.Button:
                    DrawButton(g, c.ValueRect, c.ValueText, hoverId == c.Key, c.Key == "status" ? "" : null, c.Key == "linebreak" ? 1 : 0);
                    break;
                case CellKind.Chips:
                    for (int i = 0; i < c.Chips.Count; i++) DrawChip(g, c.Chips[i].Rect, c.Chips[i].Text, true, hoverId == c.Key + ":x:" + i);
                    if (c.Key == "tags" && tagEditing)
                    {
                        using var ep = LibraryPalette.Rounded(new RectangleF(c.PlusRect.X + 0.5f, c.PlusRect.Y + 0.5f, c.PlusRect.Width - 1, c.PlusRect.Height - 1), S(5));
                        using var eb = new SolidBrush(Themes.Blend(back, fore, 0.06f));
                        g.FillPath(eb, ep);
                        using var epen = new Pen(fore, 1.2f);
                        g.DrawPath(epen, ep);
                    }
                    else DrawPlus(g, c.PlusRect, c.PlusText, hoverId == c.Key + ":add");
                    break;
            }
        }

        if (expanded && addRect != Rectangle.Empty)
        {
            using (var pen = new Pen(hoverId == "add" ? fore : dim, Math.Max(1.3f, DeviceDpi / 96f * scale * 1.3f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
            {
                float px = addRect.X + S(11), py = addRect.Y + addRect.Height / 2f, pd = S(5);
                Shapes.Plus(g, pen, px, py, pd);
            }
            TextRenderer.DrawText(g, "속성 추가하기", labelFont, new Rectangle(addRect.X + S(30), addRect.Y, addRect.Width - S(30), addRect.Height), hoverId == "add" ? fore : dim, vc);
        }

        // [상세 정보 펼치기 / 접기]
        using (var pen = new Pen(hoverId == "toggle" ? fore : dim, Math.Max(1.4f, DeviceDpi / 96f * scale * 1.4f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
        {
            float cx = toggleRect.X + S(11), cy = toggleRect.Y + toggleRect.Height / 2f, d = S(4);
            float s = expanded ? -1 : 1;
            g.DrawLine(pen, cx - d, cy - d * 0.5f * s, cx, cy + d * 0.5f * s);
            g.DrawLine(pen, cx, cy + d * 0.5f * s, cx + d, cy - d * 0.5f * s);
        }
        TextRenderer.DrawText(g, expanded ? "상세 정보 접기" : "상세 정보 펼치기", labelFont, new Rectangle(toggleRect.X + S(30), toggleRect.Y, toggleRect.Width - S(30), toggleRect.Height), hoverId == "toggle" ? fore : dim, vc);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { numFont.Dispose(); titleFont.Dispose(); labelFont.Dispose(); chipFont.Dispose(); iconFont.Dispose(); menu?.Dispose(); }
        base.Dispose(disposing);
    }
}
