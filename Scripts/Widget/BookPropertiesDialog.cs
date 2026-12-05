namespace Cafeum;

/// <summary>책 속성 창: 표지 사진(400×600) · 이름 · 글쓴이 · 태그(내 서재 작품 화면과 같은 태그 칩) · 현재 상태(연재중 / 연재 중단 / 완결).</summary>
internal sealed class BookPropertiesDialog : Form
{
    private readonly string vault;
    private readonly LibraryProps.Props props;
    private readonly LibraryPalette? pal;
    private readonly PictureBox cover = new() { SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.WhiteSmoke };
    private readonly Label coverHint = new() { TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Gray, Dock = DockStyle.Fill, BackColor = Color.Transparent };
    private readonly TextBox name = new();
    private readonly TextBox author = new();
    private readonly TagStrip tagStrip = new();
    private readonly Label sCap = new() { Text = "현재 상태", AutoSize = false };
    private readonly ComboBox status = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly List<string> tagList;
    private Bitmap? newCover;      // 새로 고른 사진(저장할 때 400×600으로 만들어 넣는다)
    private bool coverCleared;

    /// <summary>저장한 속성(OK로 닫았을 때).</summary>
    public LibraryProps.Props Result { get; private set; }
    /// <summary>고친 이름(확장자 없이).</summary>
    public string NewTitle { get; private set; }

    private int D(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public BookPropertiesDialog(string vault, string fileName, string autoAuthor, LibraryProps.Props current, LibraryPalette? palette = null)
    {
        this.vault = vault;
        pal = palette;
        props = new LibraryProps.Props { Author = current.Author, Tags = current.Tags.ToList(), Status = current.Status, Cover = current.Cover };
        tagList = props.Tags.ToList();
        Result = props;
        NewTitle = Path.GetFileNameWithoutExtension(fileName);
        Text = "속성";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font(NovelStore.UiFontFamily, 10f);
        ClientSize = new Size(D(600), D(500));

        // 왼쪽: 표지(400×600을 반으로 줄여 보인다). 안내 글은 액자 안쪽에 넣어 액자를 가리지 않게 한다.
        cover.SetBounds(D(20), D(20), D(200), D(300));
        coverHint.Text = "400 × 600\n사진을 넣어 주세요";
        cover.Controls.Add(coverHint);
        var pick = new Button { Text = "사진 고르기…" };
        var clear = new Button { Text = "지우기" };
        pick.SetBounds(D(20), D(330), D(118), D(34));
        clear.SetBounds(D(146), D(330), D(74), D(34));
        var size = new Label { Text = "저장하면 400 × 600으로 맞춰져요", ForeColor = Color.Gray, AutoSize = false };
        size.SetBounds(D(20), D(372), D(210), D(40));
        size.Font = new Font(Font.FontFamily, 8.5f);

        // 오른쪽: 글
        int x = D(250), w = D(330);
        var nCap = new Label { Text = "이름", AutoSize = false }; nCap.SetBounds(x, D(20), w, D(22));
        name.SetBounds(x, D(44), w, D(30)); name.Text = NewTitle;
        var aCap = new Label { Text = "글쓴이", AutoSize = false }; aCap.SetBounds(x, D(88), w, D(22));
        author.SetBounds(x, D(112), w, D(30)); author.Text = props.Author; author.PlaceholderText = autoAuthor.Length > 0 ? autoAuthor + " (파일에서 찾은 이름)" : "글쓴이";
        var tCap = new Label { Text = "태그", AutoSize = false }; tCap.SetBounds(x, D(158), w, D(22));
        tagStrip.Location = new Point(x, D(184)); tagStrip.Width = w;
        sCap.Width = w; sCap.Height = D(22);
        status.Width = D(180); status.Height = D(30);
        status.Items.Add("선택 안 함"); status.Items.AddRange(LibraryProps.Statuses);
        status.SelectedIndex = Math.Max(0, Array.IndexOf(LibraryProps.Statuses, props.Status) + 1);

        var ok = new Button { Text = "저장", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel };
        ok.SetBounds(D(380), D(448), D(96), D(36));
        cancel.SetBounds(D(484), D(448), D(96), D(36));
        AcceptButton = ok; CancelButton = cancel;
        Controls.AddRange(new Control[] { cover, pick, clear, size, nCap, name, aCap, author, tCap, tagStrip, sCap, status, ok, cancel });

        // 창 색(테마)에 맞춘다
        if (pal != null)
        {
            BackColor = pal.Main; ForeColor = pal.Fore;
            foreach (var c in new Control[] { name, author }) { c.BackColor = pal.Card; c.ForeColor = pal.Fore; }
            tagStrip.SetPalette(pal);
            size.ForeColor = pal.Dim; coverHint.ForeColor = pal.Dim; cover.BackColor = pal.Card;
        }
        tagStrip.SetTags(tagList);
        tagStrip.TagSubmitted += t => { if (!tagList.Any(x2 => string.Equals(x2, t, StringComparison.CurrentCultureIgnoreCase)) && tagList.Count < 20) tagList.Add(t); tagStrip.SetTags(tagList); RelayoutRight(); };
        tagStrip.RemoveRequested += t => { tagList.Remove(t); tagStrip.SetTags(tagList); RelayoutRight(); };
        tagStrip.Layout += (_, _) => { };
        RelayoutRight();

        ShowCurrentCover();
        cover.Cursor = Cursors.Hand;
        cover.Click += (_, _) => PickCover();
        coverHint.Click += (_, _) => PickCover();
        pick.Click += (_, _) => PickCover();
        clear.Click += (_, _) => { newCover?.Dispose(); newCover = null; coverCleared = true; ShowCurrentCover(); };
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK) return;
            if (name.Text.Trim().Length == 0) { e.Cancel = true; MessageBox.Show(this, "이름을 적어 주세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            Commit();
        };
        FormClosed += (_, _) => { cover.Image?.Dispose(); newCover?.Dispose(); };
    }

    /// <summary>태그를 적는 중에 누른 Enter는 [저장]이 아니라 태그 확정으로 쓴다(그냥 두면 창의 기본 버튼이 먼저 받아 저장되며 닫히고 적던 태그가 사라진다).</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter && tagStrip.IsEditing) { tagStrip.EnterPressed(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>태그 줄(내 서재의 [새 태그 추가 +]와 같은 칩 · 입력칸)의 높이에 맞춰 그 밑의 상태 칸을 내린다.</summary>
    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (tagStrip == null || sCap == null) return;
        RelayoutRight();
    }

    private void RelayoutRight()
    {
        tagStrip.Height = Math.Max(D(28), tagStrip.FitHeight(tagStrip.Width));
        sCap.Location = new Point(tagStrip.Left, tagStrip.Bottom + D(16));
        status.Location = new Point(tagStrip.Left, sCap.Bottom + D(4));
        tagStrip.Invalidate();
    }

    private void ShowCurrentCover()
    {
        cover.Image?.Dispose(); cover.Image = null;
        Bitmap? shown = null;
        if (newCover != null) shown = new Bitmap(newCover);
        else if (!coverCleared && props.Cover.Length > 0)
        {
            string f = LibraryProps.CoverPath(vault, props);
            try { if (File.Exists(f)) { using var src = Image.FromFile(f); shown = new Bitmap(src); } } catch { shown = null; }
        }
        cover.Image = shown;
        coverHint.Visible = shown == null;
    }

    private void PickCover()
    {
        using var dlg = new OpenFileDialog { Title = "표지 사진 고르기", Filter = "그림 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|모든 파일|*.*" };
        if (dlg.ShowDialogOver(this) != DialogResult.OK) return;
        try
        {
            using var src = ImageLoader.Decode(File.ReadAllBytes(dlg.FileName), dlg.FileName);
            newCover?.Dispose();
            newCover = LibraryProps.FitCover(src);
            coverCleared = false;
            ShowCurrentCover();
        }
        catch (Exception ex) when (ex is OutOfMemoryException or IOException or ArgumentException)
        {
            MessageBox.Show(this, "이 사진을 열 수 없어요. png · jpg 같은 그림 파일을 골라 주세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Commit()
    {
        tagStrip.EnterPressedIfTyping(); // 적다 만 태그가 있으면 그것도 넣는다
        NewTitle = name.Text.Trim();
        props.Author = author.Text.Trim();
        props.Tags = tagList.ToList();
        props.Status = status.SelectedIndex <= 0 ? "" : LibraryProps.Statuses[status.SelectedIndex - 1];
        if (newCover != null)
        {
            try { props.Cover = LibraryProps.SaveCover(vault, newCover); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
            {
                // 표지만 예전 그대로 두고 나머지 속성은 저장한다
                AppLog.Write("책 표지 사진을 저장하지 못했어요", ex);
                MessageBox.Show(this, $"표지 사진을 저장하지 못해서 표지는 예전 그대로 둬요. 다른 속성은 저장해요.\n\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        else if (coverCleared) props.Cover = "";
        Result = props;
    }
}
