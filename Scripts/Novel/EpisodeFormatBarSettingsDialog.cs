namespace Cafeum;

/// <summary>
/// 서식줄 설정(위젯 모음 > 서식줄 추가의 톱니바퀴): 설정창의 [txt 서식창]과 같은 "항목 순서 · 켜고 끄기"(▲ ▼ · 구분선 추가 · 삭제)와,
/// 서식줄의 [글자색] 단추가 보여 주는 색 목록(색 추가 · 빼기), 서식줄 정렬(왼쪽 · 가운데 · 오른쪽)을 고친다. 확인을 누르면 저장하고 열려 있는 서식줄에 바로 반영한다.
/// </summary>
internal sealed class EpisodeFormatBarSettingsDialog : Form
{
    private readonly AppSettings settings;
    private readonly CheckedListBox itemList = new() { CheckOnClick = false, IntegralHeight = false };
    private readonly ListBox colorList = new() { IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed };
    private readonly List<string> order;
    private readonly HashSet<string> hidden;
    private readonly List<string> colors;
    private bool filling;
    private readonly RadioButton alignLeft = new() { Text = "왼쪽" }, alignCenter = new() { Text = "가운데" }, alignRight = new() { Text = "오른쪽" };

    private int D(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public EpisodeFormatBarSettingsDialog(AppSettings s)
    {
        settings = s;
        order = EpisodeFormatBar.OrderOf(s);
        hidden = new HashSet<string>(s.EpisodeBarHidden);
        colors = (s.EpisodeBarColors.Count == 0 ? EpisodeFormatBar.DefaultColors.ToList() : s.EpisodeBarColors.ToList());

        Text = "서식줄 설정";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font(NovelStore.UiFontFamily, 10f);
        ClientSize = new Size(D(700), D(620));

        // 왼쪽: 항목 순서 · 켜고 끄기
        var h1 = new Label { Text = "항목 순서 · 켜고 끄기", Font = new Font(Font, FontStyle.Bold), AutoSize = false };
        h1.SetBounds(D(20), D(16), D(330), D(26));
        itemList.SetBounds(D(20), D(46), D(330), D(330));
        var up = new Button { Text = "▲" }; var down = new Button { Text = "▼" };
        var addSep = new Button { Text = "구분선 추가" }; var delSep = new Button { Text = "구분선 삭제" }; var reset = new Button { Text = "처음 순서로" };
        up.SetBounds(D(20), D(384), D(52), D(32)); down.SetBounds(D(78), D(384), D(52), D(32));
        addSep.SetBounds(D(138), D(384), D(100), D(32)); delSep.SetBounds(D(244), D(384), D(106), D(32));
        reset.SetBounds(D(20), D(422), D(130), D(32));
        var hint1 = new Label { Text = "항목을 고르고 ▲ ▼로 순서를 바꾸고, 체크를 풀면 그 항목이 사라져요. 구분선은 고른 항목 뒤에 들어가요.", AutoSize = false, ForeColor = SystemColors.GrayText };
        hint1.SetBounds(D(20), D(458), D(330), D(48));

        // 오른쪽: 글자색 목록
        var h2 = new Label { Text = "글자색 목록", Font = new Font(Font, FontStyle.Bold), AutoSize = false };
        h2.SetBounds(D(370), D(16), D(310), D(26));
        colorList.SetBounds(D(370), D(46), D(310), D(330)); colorList.ItemHeight = D(30);
        var addColor = new Button { Text = "색 추가…" }; var delColor = new Button { Text = "빼기" }; var resetColor = new Button { Text = "처음 색으로" };
        addColor.SetBounds(D(370), D(384), D(110), D(32)); delColor.SetBounds(D(486), D(384), D(70), D(32)); resetColor.SetBounds(D(370), D(422), D(130), D(32));
        var hint2 = new Label { Text = "서식줄의 [가] 단추를 누르면 여기 있는 색이 나와요. [색 추가…]로 원하는 색을 더할 수 있어요.", AutoSize = false, ForeColor = SystemColors.GrayText };
        hint2.SetBounds(D(370), D(458), D(310), D(56));

        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK }; var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        // 아래: 서식줄 정렬(항목들을 줄의 왼쪽 · 가운데 · 오른쪽에 모은다)
        var h3 = new Label { Text = "서식줄 정렬", Font = new Font(Font, FontStyle.Bold), AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        h3.SetBounds(D(20), D(520), D(110), D(30));
        alignLeft.SetBounds(D(134), D(520), D(80), D(30)); alignCenter.SetBounds(D(218), D(520), D(90), D(30)); alignRight.SetBounds(D(312), D(520), D(90), D(30));
        (s.EpisodeBarAlign == "center" ? alignCenter : s.EpisodeBarAlign == "right" ? alignRight : alignLeft).Checked = true;

        ok.SetBounds(D(486), D(572), D(90), D(34)); cancel.SetBounds(D(588), D(572), D(90), D(34));
        AcceptButton = ok; CancelButton = cancel;
        Controls.AddRange(new Control[] { h1, itemList, up, down, addSep, delSep, reset, hint1, h2, colorList, addColor, delColor, resetColor, hint2, h3, alignLeft, alignCenter, alignRight, ok, cancel });

        FillItems(); FillColors();

        // 체크 칸(왼쪽 네모)을 눌렀을 때만 체크가 바뀌게(줄을 눌러 고르기만 해서는 안 바뀐다)
        itemList.MouseDown += (_, e) =>
        {
            int i = itemList.IndexFromPoint(e.Location);
            if (i < 0 || e.Button != MouseButtons.Left) return;
            itemList.SelectedIndex = i;
            if (e.X <= D(22)) itemList.SetItemChecked(i, !itemList.GetItemChecked(i));
        };
        itemList.ItemCheck += (_, e) =>
        {
            if (filling) return;
            string key = order[e.Index];
            if (e.NewValue == CheckState.Checked) hidden.Remove(key); else hidden.Add(key);
        };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        addSep.Click += (_, _) =>
        {
            int at = itemList.SelectedIndex < 0 ? order.Count - 1 : itemList.SelectedIndex;
            int n = 1; while (order.Contains("sepX" + n)) n++;
            order.Insert(at + 1, "sepX" + n); FillItems(at + 1);
        };
        delSep.Click += (_, _) =>
        {
            int i = itemList.SelectedIndex;
            if (i < 0 || !order[i].StartsWith("sepX", StringComparison.Ordinal)) { MessageBox.Show(this, "직접 추가한 구분선만 지울 수 있어요. 처음부터 있던 구분선은 체크를 풀어 숨겨 주세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            hidden.Remove(order[i]); order.RemoveAt(i); FillItems(Math.Min(i, order.Count - 1));
        };
        reset.Click += (_, _) => { order.Clear(); order.AddRange(EpisodeFormatBar.DefaultOrder); hidden.Clear(); FillItems(0); };
        colorList.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            e.DrawBackground();
            var sw = new Rectangle(e.Bounds.X + D(8), e.Bounds.Y + D(5), D(40), e.Bounds.Height - D(10));
            Color c; try { c = ColorTranslator.FromHtml(colors[e.Index]); } catch { c = Color.Gray; }
            using (var b = new SolidBrush(c)) e.Graphics.FillRectangle(b, sw);
            e.Graphics.DrawRectangle(Pens.Gray, sw);
            TextRenderer.DrawText(e.Graphics, colors[e.Index].ToUpperInvariant(), Font, new Rectangle(sw.Right + D(10), e.Bounds.Y, e.Bounds.Width - sw.Right, e.Bounds.Height), e.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        };
        addColor.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { FullOpen = true };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            string h = ColorTranslator.ToHtml(dlg.Color);
            if (!colors.Any(x => string.Equals(x, h, StringComparison.OrdinalIgnoreCase))) colors.Add(h);
            FillColors(colors.Count - 1);
        };
        delColor.Click += (_, _) => { int i = colorList.SelectedIndex; if (i < 0) return; colors.RemoveAt(i); FillColors(Math.Min(i, colors.Count - 1)); };
        resetColor.Click += (_, _) => { colors.Clear(); colors.AddRange(EpisodeFormatBar.DefaultColors); FillColors(0); };
        FormClosing += (_, _) => { if (DialogResult == DialogResult.OK) Commit(); };
    }

    private void FillItems(int select = 0)
    {
        filling = true;
        itemList.BeginUpdate();
        itemList.Items.Clear();
        foreach (var k in order) itemList.Items.Add(EpisodeFormatBar.LabelOf(k), !hidden.Contains(k));
        if (itemList.Items.Count > 0) itemList.SelectedIndex = Math.Clamp(select, 0, itemList.Items.Count - 1);
        itemList.EndUpdate();
        filling = false;
    }

    private void FillColors(int select = 0)
    {
        colorList.BeginUpdate();
        colorList.Items.Clear();
        foreach (var c in colors) colorList.Items.Add(c);
        if (colorList.Items.Count > 0) colorList.SelectedIndex = Math.Clamp(select, 0, colorList.Items.Count - 1);
        colorList.EndUpdate();
    }

    private void Move(int delta)
    {
        int i = itemList.SelectedIndex, j = i + delta;
        if (i < 0 || j < 0 || j >= order.Count) return;
        (order[i], order[j]) = (order[j], order[i]);
        FillItems(j);
    }

    private void Commit()
    {
        settings.EpisodeBarOrder = order.SequenceEqual(EpisodeFormatBar.DefaultOrder) ? new List<string>() : order.ToList();
        settings.EpisodeBarHidden = hidden.ToList();
        settings.EpisodeBarColors = colors.SequenceEqual(EpisodeFormatBar.DefaultColors) ? new List<string>() : colors.ToList();
        settings.EpisodeBarAlign = alignCenter.Checked ? "center" : alignRight.Checked ? "right" : "left";
        settings.Save();
        AppShared.NotifySettingsChanged(SettingKind.Toolbar); // 열려 있는 서식줄이 바로 다시 짜진다
    }
}
