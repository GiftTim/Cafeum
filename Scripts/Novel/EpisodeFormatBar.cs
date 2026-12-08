using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 회차 전용 편집기의 서식줄(위젯 모음의 [서식줄 추가]로 만든다): 글꼴 · 크기 · 줄 간격 | 진하게 · 기울임 · 밑줄 · 취소선 · 글자색 | 정렬 넷 | 문단 서식 · 편집 용지.
/// 어떤 항목을 어떤 순서로 보일지는 설정(EpisodeBarOrder · EpisodeBarHidden)이 정하고, 글자색 목록은 EpisodeBarColors에 둔다(위젯 모음의 톱니바퀴에서 고친다).
/// 보이는 값만 그리고 일은 이벤트로 편집기에 넘긴다(뷰어의 서식줄과 코드를 나누지 않는다).
/// </summary>
internal sealed class EpisodeFormatBar : ToolStrip
{
    /// <summary>서식줄 항목(키, 설정창에 보이는 이름). 순서는 처음 모양이다.</summary>
    public static readonly (string Key, string Label)[] Catalog =
    {
        ("font", "글꼴"), ("size", "글자 크기"), ("line", "줄 간격(%)"),
        ("bold", "진하게"), ("italic", "기울임"), ("underline", "밑줄"), ("strike", "취소선"), ("color", "글자색"),
        ("left", "왼쪽 정렬"), ("center", "가운데 정렬"), ("right", "오른쪽 정렬"), ("justify", "양쪽 정렬"),
        ("para", "문단 서식"), ("paper", "편집 용지"),
    };

    /// <summary>처음 순서: 항목 사이 구분선은 sep1~sep3.</summary>
    public static readonly string[] DefaultOrder = { "font", "size", "line", "sep1", "bold", "italic", "underline", "strike", "color", "sep2", "left", "center", "right", "justify", "sep3", "para", "paper" };

    /// <summary>글자색 목록이 비었을 때 처음 보이는 색들.</summary>
    public static readonly string[] DefaultColors = { "#C0392B", "#E67E22", "#B7950B", "#27AE60", "#2980B9", "#8E44AD", "#7F8C8D" };

    public static bool IsSeparator(string key) => key.StartsWith("sep", StringComparison.Ordinal);
    public static string LabelOf(string key) => IsSeparator(key) ? "──────  구분선" : Catalog.FirstOrDefault(c => c.Key == key).Label ?? key;

    /// <summary>저장된 순서(없거나 비었으면 처음 순서)에 아직 없는 새 항목은 맨 뒤에 붙여 돌려준다.</summary>
    public static List<string> OrderOf(AppSettings s)
    {
        var known = new HashSet<string>(Catalog.Select(c => c.Key));
        var order = s.EpisodeBarOrder.Where(k => known.Contains(k) || IsSeparator(k)).Distinct().ToList();
        if (order.Count == 0) return DefaultOrder.ToList();
        foreach (var c in Catalog) if (!order.Contains(c.Key)) order.Add(c.Key);
        return order;
    }

    public static List<Color> ColorsOf(AppSettings s)
    {
        var list = new List<Color>();
        foreach (var h in s.EpisodeBarColors.Count == 0 ? DefaultColors : s.EpisodeBarColors.ToArray())
            try { list.Add(ColorTranslator.FromHtml(h)); } catch { }
        return list;
    }

    private readonly ToolStripComboBox fontBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ToolStripComboBox sizeBox = new() { DropDownStyle = ComboBoxStyle.DropDown };
    private readonly ToolStripComboBox lineBox = new() { DropDownStyle = ComboBoxStyle.DropDown };
    private readonly ToolStripButton bold = new(), italic = new(), underline = new(), strike = new(), color = new();
    private readonly ToolStripButton left = new(), center = new(), right = new(), justify = new(), para = new(), paper = new();
    private readonly Dictionary<string, ToolStripItem> byKey = new();
    private List<Color> colors = new();
    private bool syncing;
    private ContextMenuStrip? colorMenu;

    public event Action<string>? FontChosen;
    public event Action<int>? SizeChosen, LineChosen;
    public event Action<FontStyle>? StyleToggled;
    /// <summary>글자색 목록에서 색을 골랐다(null이면 기본 글자색으로 되돌리기).</summary>
    public event Action<Color?>? ColorPicked;
    /// <summary>[다른 색…]을 눌렀다.</summary>
    public event Action? ColorRequested;
    public event Action? ParagraphRequested, PaperRequested;
    public event Action<string>? AlignChosen;

    public EpisodeFormatBar()
    {
        GripStyle = ToolStripGripStyle.Hidden;
        Dock = DockStyle.Top;
        ShowItemToolTips = true;
        Visible = false;
        Padding = basePad = new Padding(LogicalToDeviceUnits(28), 3, LogicalToDeviceUnits(10), 3); // 왼쪽 벽에서 조금 띄운다(정렬이 가운데 · 오른쪽이면 OnLayout이 왼쪽 여백을 더 늘린다)

        foreach (var f in FontFamily.Families.Select(x => x.Name).OrderBy(n => n, StringComparer.CurrentCulture)) fontBox.Items.Add(f);
        foreach (int s in new[] { 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 36, 48 }) sizeBox.Items.Add(s + " pt");
        foreach (int l in new[] { 100, 120, 130, 150, 160, 170, 180, 200, 250, 300 }) lineBox.Items.Add(l + " %");
        fontBox.ToolTipText = "글꼴"; sizeBox.ToolTipText = "글자 크기(pt)"; lineBox.ToolTipText = "줄 간격(글자 크기 대비 %)";

        fontBox.SelectedIndexChanged += (_, _) => { if (!syncing && fontBox.SelectedItem is string n) FontChosen?.Invoke(n); };
        // 목록에서 고를 때는 Text가 아직 옛 값이라 고른 항목(SelectedItem)으로 읽는다(글꼴 칸처럼)
        sizeBox.SelectedIndexChanged += (_, _) => { if (!syncing && TryNum(sizeBox.SelectedItem as string ?? sizeBox.Text, out int v)) SizeChosen?.Invoke(v); };
        sizeBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && TryNum(sizeBox.Text, out int v)) { e.SuppressKeyPress = true; SizeChosen?.Invoke(Math.Clamp(v, 8, 48)); } };
        lineBox.SelectedIndexChanged += (_, _) => { if (!syncing && TryNum(lineBox.SelectedItem as string ?? lineBox.Text, out int v)) LineChosen?.Invoke(v); };
        lineBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && TryNum(lineBox.Text, out int v)) { e.SuppressKeyPress = true; LineChosen?.Invoke(Math.Clamp(v, 100, 300)); } };

        Setup(bold, "B", "진하게 (Ctrl+B)", FontStyle.Bold, () => StyleToggled?.Invoke(FontStyle.Bold));
        Setup(italic, "I", "기울임 (Ctrl+I)", FontStyle.Italic, () => StyleToggled?.Invoke(FontStyle.Italic));
        Setup(underline, "U", "밑줄 (Ctrl+U)", FontStyle.Underline, () => StyleToggled?.Invoke(FontStyle.Underline));
        Setup(strike, "S", "취소선", FontStyle.Strikeout, () => StyleToggled?.Invoke(FontStyle.Strikeout));
        Setup(color, "가", "글자 색 — 눌러서 색을 고른다(색 목록은 위젯 모음 > 서식줄 추가의 톱니바퀴에서 고친다)", FontStyle.Regular, ShowColorMenu);
        color.ForeColor = Color.FromArgb(0xC0, 0x3A, 0x2B);
        Setup(left, "", "왼쪽 정렬", FontStyle.Regular, () => AlignChosen?.Invoke("left"));
        Setup(center, "", "가운데 정렬", FontStyle.Regular, () => AlignChosen?.Invoke("center"));
        Setup(right, "", "오른쪽 정렬", FontStyle.Regular, () => AlignChosen?.Invoke("right"));
        Setup(justify, "", "양쪽 정렬", FontStyle.Regular, () => AlignChosen?.Invoke("justify"));
        Setup(para, "", "문단 서식 — 여백 · 첫 줄 · 간격", FontStyle.Regular, () => ParagraphRequested?.Invoke());
        Setup(paper, "", "편집 용지 — 판형 · 방향 · 여백", FontStyle.Regular, () => PaperRequested?.Invoke());

        byKey["font"] = fontBox; byKey["size"] = sizeBox; byKey["line"] = lineBox;
        byKey["bold"] = bold; byKey["italic"] = italic; byKey["underline"] = underline; byKey["strike"] = strike; byKey["color"] = color;
        byKey["left"] = left; byKey["center"] = center; byKey["right"] = right; byKey["justify"] = justify; byKey["para"] = para; byKey["paper"] = paper;
        Rebuild(AppShared.Settings);
    }

    /// <summary>"10 pt" · "160 %" · "12"처럼 앞쪽의 숫자를 읽는다.</summary>
    private static bool TryNum(string text, out int v)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text ?? "", @"^\s*(\d+)");
        v = m.Success ? int.Parse(m.Groups[1].Value) : 0;
        return m.Success;
    }

    private static void Setup(ToolStripButton b, string text, string tip, FontStyle style, Action click)
    {
        b.Text = text; b.ToolTipText = tip; b.AutoToolTip = false;
        b.DisplayStyle = text.Length > 0 ? ToolStripItemDisplayStyle.Text : ToolStripItemDisplayStyle.Image;
        if (text.Length > 0) b.Font = new Font(NovelStore.UiFontFamily, 10f, style);
        b.Click += (_, _) => click();
    }

    /// <summary>설정(항목 순서 · 숨김 · 글자색 목록)대로 줄을 다시 짠다.</summary>
    public void Rebuild(AppSettings s)
    {
        colors = ColorsOf(s);
        var hidden = new HashSet<string>(s.EpisodeBarHidden);
        Items.Clear();
        ToolStripItem? last = null;
        foreach (var key in OrderOf(s))
        {
            if (hidden.Contains(key)) continue;
            if (IsSeparator(key))
            {
                if (last == null || last is ToolStripSeparator) continue; // 맨 앞 · 겹친 구분선은 건너뛴다
                var sep = new ToolStripSeparator(); Items.Add(sep); last = sep; continue;
            }
            if (!byKey.TryGetValue(key, out var item)) continue;
            Items.Add(item); last = item;
        }
        if (last is ToolStripSeparator) Items.Remove(last); // 맨 끝 구분선
        MakeAlignIcons();
        barAlign = s.EpisodeBarAlign is "center" or "right" ? s.EpisodeBarAlign : "left";
        PerformLayout();
    }

    // ── 줄 안에서 항목들을 모을 자리(설정의 [정렬]: 왼쪽 · 가운데 · 오른쪽). ToolStrip에는 가운데 · 오른쪽 모으기가 없어서 왼쪽 여백을 늘려 민다 ──
    private string barAlign = "left";
    private Padding basePad;
    private bool aligning;

    protected override void OnLayout(LayoutEventArgs e)
    {
        if (!aligning)
        {
            aligning = true;
            try
            {
                // 항목 폭의 합(넘쳐서 숨은 항목도 센다 — 놓인 자리로 재면 넘친 항목이 빠져 여백이 커지는 되먹임이 생긴다)
                int used = Items.Cast<ToolStripItem>().Where(i => i.Available || i.Placement == ToolStripItemPlacement.Overflow).Sum(i => i.Width + i.Margin.Horizontal);
                int free = Math.Max(0, ClientSize.Width - basePad.Horizontal - used);
                int push = barAlign == "center" ? free / 2 : barAlign == "right" ? free : 0; // 넘치면(free = 0) 왼쪽부터
                var want = new Padding(basePad.Left + push, basePad.Top, basePad.Right, basePad.Bottom);
                if (Padding != want) Padding = want;
            }
            finally { aligning = false; }
        }
        base.OnLayout(e);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); PerformLayout(); }

    private void ShowColorMenu()
    {
        colorMenu?.Dispose();
        var m = colorMenu = new ContextMenuStrip { ShowImageMargin = true, Font = new Font(NovelStore.UiFontFamily, 10f) };
        MenuGuard.Attach(m);
        foreach (var c in colors)
        {
            var bmp = new Bitmap(LogicalToDeviceUnits(16), LogicalToDeviceUnits(16));
            using (var g = Graphics.FromImage(bmp)) { g.Clear(c); using var pen = new Pen(Color.FromArgb(120, Color.Black)); g.DrawRectangle(pen, 0, 0, bmp.Width - 1, bmp.Height - 1); }
            var color0 = c;
            m.Items.Add(new ToolStripMenuItem(ColorTranslator.ToHtml(c), bmp, (_, _) => ColorPicked?.Invoke(color0)));
        }
        if (colors.Count > 0) m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("다른 색…", null, (_, _) => ColorRequested?.Invoke()));
        m.Items.Add(new ToolStripMenuItem("기본 글자색으로", null, (_, _) => ColorPicked?.Invoke(null)));
        m.Show(this, new Point(color.Bounds.Left, color.Bounds.Bottom));
    }

    /// <summary>화면 배율에 맞춰 칸 너비를 정한다(DPI가 정해진 뒤에 불러야 한다).</summary>
    public void FitSizes()
    {
        Padding = basePad = new Padding(LogicalToDeviceUnits(28), 3, LogicalToDeviceUnits(10), 3);
        fontBox.Size = new Size(LogicalToDeviceUnits(150), fontBox.Height);
        sizeBox.Size = new Size(LogicalToDeviceUnits(72), sizeBox.Height);
        lineBox.Size = new Size(LogicalToDeviceUnits(72), lineBox.Height);
        MakeAlignIcons();
    }

    public void SetColors(Color back, Color fore)
    {
        BackColor = back; ForeColor = fore;
        fontBox.BackColor = sizeBox.BackColor = lineBox.BackColor = Themes.Blend(back, Color.White, back.GetBrightness() < 0.4f ? 0.08f : 0.8f);
        fontBox.ForeColor = sizeBox.ForeColor = lineBox.ForeColor = fore;
        foreach (var b in new[] { bold, italic, underline, strike }) b.ForeColor = fore;
        boxLine = Themes.Blend(back, fore, 0.28f);
        MakeAlignIcons();
        Invalidate();
    }

    private Color boxLine = Color.FromArgb(200, 200, 200);

    /// <summary>글꼴 · 글자 크기 · 줄 간격 칸에 얇은 테두리를 두른다(서식줄의 콤보 상자는 테두리 없이 그려져 칸이 잘 안 보인다).</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(boxLine);
        foreach (var box in new[] { fontBox, sizeBox, lineBox })
        {
            if (!box.Visible || box.Placement != ToolStripItemPlacement.Main) continue;
            var r = box.ComboBox.Bounds; // 칸(콤보 상자 컨트롤)이 덮는 자리의 바로 바깥에 그린다
            r.Inflate(1, 1);
            e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
        }
    }

    /// <summary>지금 값들을 칸에 보인다(이벤트는 일으키지 않는다).</summary>
    public void Sync(string font, int size, int line, string align, bool isBold, bool isItalic, bool isUnderline, bool isStrike, bool canFormat)
    {
        syncing = true;
        try
        {
            if (!string.Equals(fontBox.Text, font, StringComparison.CurrentCultureIgnoreCase)) fontBox.SelectedItem = fontBox.Items.Cast<string>().FirstOrDefault(f => string.Equals(f, font, StringComparison.CurrentCultureIgnoreCase));
            if (sizeBox.Text != size + " pt") sizeBox.Text = size + " pt";
            if (lineBox.Text != line + " %") lineBox.Text = line + " %";
            bold.Checked = isBold; italic.Checked = isItalic; underline.Checked = isUnderline; strike.Checked = isStrike;
            foreach (var b in new[] { bold, italic, underline, strike, color }) b.Enabled = canFormat;
            left.Checked = align == "left"; center.Checked = align == "center"; right.Checked = align == "right"; justify.Checked = align is "justify" or "distribute" or "divide";
        }
        finally { syncing = false; }
    }

    /// <summary>정렬 버튼 아이콘: 가는 줄 다섯 개로 정렬 모양을 그린다.</summary>
    private void MakeAlignIcons()
    {
        int s = LogicalToDeviceUnits(16);
        Image Make(string kind)
        {
            var bmp = new Bitmap(s, s);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.None;
            using var pen = new Pen(ForeColor.IsEmpty ? Color.Black : ForeColor, Math.Max(1f, s / 12f));
            int[] widths = { s - 3, (int)((s - 3) * 0.62), s - 3, (int)((s - 3) * 0.62), s - 3 };
            for (int i = 0; i < 5; i++)
            {
                int w = kind == "justify" ? s - 3 : widths[i], y = 2 + i * (s - 4) / 5 + 1;
                int x = kind switch { "center" => (s - w) / 2, "right" => s - 1 - w, _ => 1 };
                g.DrawLine(pen, x, y, x + w, y);
            }
            return bmp;
        }
        left.Image = Make("left"); center.Image = Make("center"); right.Image = Make("right"); justify.Image = Make("justify");

        Color ink = ForeColor.IsEmpty ? Color.Black : ForeColor;
        // 문단 서식: ¶(필크로) — 글자 대신 그려서 글꼴과 상관없이 같은 모양이다
        var pb = new Bitmap(s, s);
        using (var g = Graphics.FromImage(pb))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var f = new Font("Segoe UI", s * 0.78f, FontStyle.Bold, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, "\u00B6", f, new Rectangle(0, 0, s, s), ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        para.Image = pb;
        // 편집 용지: 모서리가 접힌 종이 한 장
        var kb = new Bitmap(s, s);
        using (var g = Graphics.FromImage(kb))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(ink, Math.Max(1f, s / 12f)) { LineJoin = LineJoin.Round };
            float x0 = s * 0.2f, x1 = s * 0.8f, y0 = s * 0.08f, y1 = s * 0.92f, fold = s * 0.26f;
            g.DrawLines(pen, new[] { new PointF(x1 - fold, y0), new PointF(x0, y0), new PointF(x0, y1), new PointF(x1, y1), new PointF(x1, y0 + fold), new PointF(x1 - fold, y0) });
            g.DrawLines(pen, new[] { new PointF(x1 - fold, y0), new PointF(x1 - fold, y0 + fold), new PointF(x1, y0 + fold) });
            g.DrawLine(pen, s * 0.34f, s * 0.58f, s * 0.66f, s * 0.58f);
            g.DrawLine(pen, s * 0.34f, s * 0.74f, s * 0.66f, s * 0.74f);
        }
        paper.Image = kb;
    }
}
