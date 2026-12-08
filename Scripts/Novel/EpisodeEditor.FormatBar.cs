namespace Cafeum;

/// <summary>회차 전용 편집기의 서식줄: 위젯 모음의 [서식줄 추가]를 누르면 글 칸 위에 만들고, 다시 누르면 없앤다(켜 둔 채로 기억한다).</summary>
internal sealed partial class EpisodeEditor
{
    private EpisodeFormatBar? bar;
    private readonly System.Windows.Forms.Timer barSyncTimer = new() { Interval = 90 };

    internal bool FormatBarOn => bar is { Visible: true };

    /// <summary>[서식줄 추가] 켜고 끄기. 켜 둔 상태는 설정에 기억해서 다음 회차에도 이어진다.</summary>
    internal void ToggleFormatBar()
    {
        SetFormatBar(!FormatBarOn);
        settings.EpisodeFormatBar = FormatBarOn;
        settings.Save();
    }

    /// <summary>위젯 모음의 톱니바퀴에서 서식줄 설정(항목 · 순서 · 글자색)을 고쳤다.</summary>
    internal void RebuildFormatBar()
    {
        if (bar == null) return;
        bar.Rebuild(settings);
        if (bar.Visible) { bar.FitSizes(); bar.SetColors(theme.Back, theme.Fore); SyncFormatBar(); }
    }

    private void SetFormatBar(bool on)
    {
        if (on && bar == null) CreateFormatBar();
        if (bar == null) return;
        bar.Visible = on;
        if (on) { bar.FitSizes(); bar.SetColors(theme.Back, theme.Fore); SyncFormatBar(); }
        editor.Relayout();
        PerformLayout();
    }

    /// <summary>글자를 드래그해 고른 뒤 오른쪽 단추: 글자 크기 · 글꼴 · 글자 서식 · 글 정렬.</summary>
    private ToolStripItem[] BuildSelectionMenu()
    {
        var size = new ToolStripMenuItem("글자 크기");
        foreach (int s in new[] { 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 36, 48 })
        {
            int v = s;
            size.DropDownItems.Add(new ToolStripMenuItem(v + " pt", null, (_, _) => ChangeFontLook(r => r.LookSize = v)) { Checked = EffSize == v });
        }

        var font = new ToolStripMenuItem("글꼴");
        foreach (var name in FontFamily.Families.Select(x => x.Name).OrderBy(n => n, StringComparer.CurrentCulture))
        {
            string n = name;
            font.DropDownItems.Add(new ToolStripMenuItem(n, null, (_, _) => ChangeFontLook(r => r.LookFont = n)) { Checked = string.Equals(EffFont, n, StringComparison.CurrentCultureIgnoreCase) });
        }

        // 줄 간격(글자 크기 대비 %): 서식줄의 줄 간격 칸과 같은 값들
        var line = new ToolStripMenuItem("줄 간격");
        foreach (int l in new[] { 100, 120, 130, 150, 160, 170, 180, 200, 250, 300 })
        {
            int v = l;
            line.DropDownItems.Add(new ToolStripMenuItem(v + " %", null, (_, _) => SetLook(r => { r.LookLine = v; if (r.Para is { LineMode: 0 } pf) pf.LinePercent = v; })) { Checked = EffLine == v });
        }

        var fmt = new ToolStripMenuItem("글자 서식");
        void Style(string text, FontStyle s, string keys) =>
            fmt.DropDownItems.Add(new ToolStripMenuItem(text, null, (_, _) => { editor.ToggleStyle(s); MarkFormatDirty(); editor.Focus(); SyncFormatBar(); }) { ShortcutKeyDisplayString = keys, Checked = editor.HasStyle(s) });
        Style("진하게", FontStyle.Bold, "Ctrl+B");
        Style("기울임", FontStyle.Italic, "Ctrl+I");
        Style("밑줄", FontStyle.Underline, "Ctrl+U");
        Style("취소선", FontStyle.Strikeout, "");
        fmt.DropDownItems.Add(new ToolStripSeparator());
        fmt.DropDownItems.Add(new ToolStripMenuItem("글자 색…", null, (_, _) => BeginInvoke(PickTextColor)));

        var align = new ToolStripMenuItem("글 정렬");
        void Align(string text, string a) =>
            align.DropDownItems.Add(new ToolStripMenuItem(text, null, (_, _) => SetLook(r => { r.LookAlign = a; if (r.Para != null) r.Para.Align = a; })) { Checked = EffAlign == a || (a == "justify" && EffAlign is "distribute" or "divide") });
        Align("왼쪽 정렬", "left"); Align("가운데 정렬", "center"); Align("오른쪽 정렬", "right"); Align("양쪽 정렬", "justify");

        return new ToolStripItem[]
        {
            size, font, line, fmt, align, new ToolStripSeparator(),
            new ToolStripMenuItem("문단 서식…", null, (_, _) => BeginInvoke(ShowParagraphDialog)),
            new ToolStripMenuItem("편집 용지…", null, (_, _) => BeginInvoke(OpenPaperSetup)),
        };
    }

    private void CreateFormatBar()
    {
        var b = bar = new EpisodeFormatBar();
        Controls.Add(b);
        b.SendToBack();          // 맨 위에 붙는다(다른 칸보다 먼저 자리를 잡는다)
        editorHost.BringToFront();
        b.FontChosen += name => ChangeFontLook(r => r.LookFont = name);
        b.SizeChosen += size => ChangeFontLook(r => r.LookSize = Math.Clamp(size, 8, 48));
        b.LineChosen += line => SetLook(r => { r.LookLine = Math.Clamp(line, 100, 300); if (r.Para is { LineMode: 0 } pf) pf.LinePercent = r.LookLine.Value; });
        b.AlignChosen += a => SetLook(r => { r.LookAlign = a; if (r.Para != null) r.Para.Align = a; });
        b.StyleToggled += style =>
        {
            if (editor.ReadOnly) { ShowToast("원고 보호 중이라 고칠 수 없어요"); return; }
            editor.ToggleStyle(style); MarkFormatDirty(); editor.Focus(); SyncFormatBar();
        };
        b.ColorPicked += c =>
        {
            if (editor.ReadOnly) { ShowToast("원고 보호 중이라 고칠 수 없어요"); return; }
            editor.ApplyColor(c ?? theme.Fore); MarkFormatDirty(); editor.Focus(); // null = 기본 글자색으로
        };
        b.ColorRequested += () =>
        {
            if (editor.ReadOnly) { ShowToast("원고 보호 중이라 고칠 수 없어요"); return; }
            using var dlg = new ColorDialog { FullOpen = true, Color = editor.SelectionColor };
            if (dlg.ShowDialogOver(HostForm) != DialogResult.OK) return;
            editor.ApplyColor(dlg.Color); MarkFormatDirty(); editor.Focus();
        };
        b.ParagraphRequested += ShowParagraphDialog;
        b.PaperRequested += OpenPaperSetup;

        barSyncTimer.Tick += (_, _) => { barSyncTimer.Stop(); SyncFormatBar(); };
        editor.SelectionChanged += (_, _) => { if (FormatBarOn) { barSyncTimer.Stop(); barSyncTimer.Start(); } }; // 커서가 움직일 때마다 읽지 않고 잠깐 쉴 때 한 번만
        Disposed += (_, _) => barSyncTimer.Dispose();
        VisibleChanged += (_, _) => { if (FormatBarOn) bar?.FitSizes(); };
    }

    /// <summary>서식줄의 값들을 이 회차의 서식(없으면 설정 기본값)과 커서 자리의 글자 서식에 맞춘다.</summary>
    private void SyncFormatBar()
    {
        if (bar is not { Visible: true }) return;
        if (editor.IsComposing) { barSyncTimer.Start(); return; } // 한글 조합 중에 글꼴을 읽으면 조합이 끊긴다
        bool can = !editor.ReadOnly;
        var f = can ? editor.SelectionFont : null; // 글꼴은 한 번만 읽는다
        bool Has(FontStyle s) => f != null && (f.Style & s) == s;
        bar.Sync(EffFont, EffSize, EffLine, EffAlign, Has(FontStyle.Bold), Has(FontStyle.Italic), Has(FontStyle.Underline), Has(FontStyle.Strikeout), can);
    }

    /// <summary>글꼴 · 크기를 바꾼다. 글 상자의 글꼴을 다시 정하면 굵게 · 기울임 같은 글자 서식이 지워지니, 서식이 있으면 먼저 묻는다.</summary>
    private void ChangeFontLook(Action<BookRecord> change)
    {
        MarkFormatDirty(); // 바뀐 글꼴 · 크기가 서식 보관본에도 반영되게
        SetLook(change);
    }
}
