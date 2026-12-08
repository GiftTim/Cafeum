namespace Cafeum;

/// <summary>
/// PIP 모드: 참고 자료를 다른 창 위에 늘 떠 있는 작은 창으로 띄운다. 원고를 쓰면서 옆에 참고 자료를 보는 용도.
/// PIP 창은 하나만 뜨고, 여러 파일을 PIP로 열면 그 창 안에 탭으로 쌓인다(위쪽 탭 막대로 옮겨 다닌다 · Ctrl+Tab · Ctrl+W).
/// 탭마다 참고 자료 서식창을 그대로 단 문서 화면(MainForm)이 들어 있고, 창 크기를 늘이고 줄이거나 끌어 옮길 수 있다.
/// </summary>
internal sealed class PipForm : Form
{
    private sealed record Page(string Path, MainForm Doc);

    private readonly List<Page> pages = new();
    private readonly DocTabStrip tabs = new() { Dock = DockStyle.Top, Visible = false };
    private readonly Panel body = new() { Dock = DockStyle.Fill };
    private Page? active;

    /// <summary>지금 떠 있는 PIP 창(없으면 null). PIP는 늘 하나만 띄운다.</summary>
    public static PipForm? Current { get; private set; }

    /// <summary>탭 하나가 닫혔다(그 탭의 파일 경로). 창을 닫을 때는 남아 있던 탭마다 한 번씩 온다.</summary>
    public event Action<string>? TabClosed;

    /// <summary>소유 창이어도 작업표시줄에 따로 버튼이 뜨게 한다.</summary>
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x00040000; /* WS_EX_APPWINDOW */ return cp; } }

    /// <summary>
    /// 파일을 PIP로 연다: PIP 창이 이미 떠 있으면 그 창에 탭으로 더하고(이미 열린 파일이면 그 탭으로) 앞으로 꺼내며,
    /// 없으면 새 PIP 창을 만들어 띄운다. isNew는 새 창을 만들었는지.
    /// </summary>
    public static PipForm Open(string path, IWin32Window? owner, out bool isNew)
    {
        if (Current is { IsDisposed: false } pip)
        {
            isNew = false;
            pip.AddPage(path);
            if (pip.WindowState == FormWindowState.Minimized) pip.WindowState = FormWindowState.Normal;
            pip.Activate();
            return pip;
        }
        isNew = true;
        var form = new PipForm(path);
        form.Show(owner);
        return form;
    }

    public PipForm(string path)
    {
        Current = this;
        Text = Path.GetFileNameWithoutExtension(path) + " — PIP";
        TopMost = false;                                 // 기본은 일반 창(작업표시줄로 꺼낼 수 있다). 서식창의 [항상 위] 버튼으로 켠다
        ShowInTaskbar = true;                            // 작업표시줄에 따로 떠서, 가려져도 눌러서 다시 꺼낼 수 있다
        FormBorderStyle = FormBorderStyle.Sizable;      // 도구 창이 아니어야 작업표시줄에 뜬다
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Icon = AppShared.LoadAppIcon();
        MinimumSize = new Size(360, 320);
        Size = new Size(720, 860);
        KeyPreview = true;

        tabs.SetPalette(LibraryPalette.From(AppShared.LibraryTheme));
        tabs.TabSelected += key => { if (Find(key) is { } pg) Show(pg); };
        tabs.TabCloseRequested += key => { if (Find(key) is { } pg) ClosePage(pg); };
        Controls.Add(body);
        Controls.Add(tabs);
        AddPage(path);

        // 중간 크기(화면 작업 영역의 가로 40% · 세로 80%쯤)로, 오른쪽 아래 구석에 띄운다.
        Load += (_, _) =>
        {
            tabs.Height = LogicalToDeviceUnits(36);
            var wa = Screen.FromControl(Owner ?? (Control)this).WorkingArea;
            int w = Math.Clamp((int)(wa.Width * 0.40), LogicalToDeviceUnits(640), Math.Min(wa.Width, LogicalToDeviceUnits(1100)));
            int h = Math.Clamp((int)(wa.Height * 0.80), LogicalToDeviceUnits(640), wa.Height);
            Size = new Size(w, h);
            Location = new Point(Math.Max(wa.Left, wa.Right - Width - 24), Math.Max(wa.Top, wa.Bottom - Height - 24));
        };
        FormClosing += (_, _) =>
        {
            // 읽던 자리를 저장하고 정리한다(doc.Close()는 볼트 창을 숨겨 버려서 쓰지 않는다)
            foreach (var pg in pages.ToList()) { pg.Doc.NotifyClosingInPip(); TabClosed?.Invoke(pg.Path); }
            pages.Clear();
        };
        FormClosed += (_, _) => { if (Current == this) Current = null; };
    }

    /// <summary>파일을 탭으로 더한다(이미 열려 있으면 그 탭으로 옮겨 가기만).</summary>
    public void AddPage(string path)
    {
        var have = pages.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
        if (have != null) { Show(have); return; }
        var doc = new MainForm(path) { TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill, InPip = true, Visible = false };
        AppShared.RegisterReader(doc);
        var pg = new Page(path, doc);
        pages.Add(pg);
        body.Controls.Add(doc);
        doc.TextChanged += (_, _) => { tabs.SetTitle(path, TitleOf(doc) ?? Path.GetFileNameWithoutExtension(path)); if (active == pg) SyncTitle(); }; // ] · [ 로 옆 작품을 열면 제목이 바뀐다
        tabs.Add(path, Path.GetFileNameWithoutExtension(path));
        Show(pg);
    }

    private Page? Find(object key) => pages.FirstOrDefault(p => string.Equals(p.Path, key as string, StringComparison.OrdinalIgnoreCase));

    private void Show(Page pg)
    {
        active = pg;
        foreach (var p in pages) if (p != pg && p.Doc.Visible) p.Doc.Hide();
        if (!pg.Doc.Visible) pg.Doc.Show();
        pg.Doc.BringToFront();
        tabs.SelectTab(pg.Path);
        tabs.Visible = pages.Count > 1; // 탭이 둘 이상일 때만 탭 막대를 보인다
        SyncTitle();
        pg.Doc.Focus();
    }

    private void ClosePage(Page pg)
    {
        if (pages.Count <= 1) { Close(); return; } // 마지막 탭이면 창을 닫는다(FormClosing이 정리한다)
        object? next = tabs.Remove(pg.Path);
        pages.Remove(pg);
        pg.Doc.NotifyClosingInPip();
        body.Controls.Remove(pg.Doc);
        pg.Doc.Dispose();
        TabClosed?.Invoke(pg.Path);
        var to = (next != null ? Find(next) : null) ?? (active == pg ? pages[^1] : active!);
        Show(to);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (active != null && pages.Count > 1)
        {
            int i = pages.IndexOf(active);
            switch (keyData)
            {
                case Keys.Control | Keys.Tab: Show(pages[(i + 1) % pages.Count]); return true;
                case Keys.Control | Keys.Shift | Keys.Tab: Show(pages[(i - 1 + pages.Count) % pages.Count]); return true;
                case Keys.Control | Keys.W: ClosePage(active); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>안쪽 문서의 제목("파일 이름 — Cafeum")에서 뒤의 앱 이름을 뗀 것. 아직 문서를 열기 전이면 null.</summary>
    private static string? TitleOf(MainForm doc)
    {
        string title = doc.Text;
        string suffix = " — " + AppShared.AppDisplayName;
        if (title.EndsWith(suffix, StringComparison.Ordinal)) title = title[..^suffix.Length];
        return title.Length == 0 || title == AppShared.AppDisplayName ? null : title;
    }

    /// <summary>창 제목은 지금 보고 있는 탭의 이름 + "— PIP".</summary>
    private void SyncTitle()
    {
        if (active != null && TitleOf(active.Doc) is { } t) Text = t + " — PIP";
        else if (active != null) Text = Path.GetFileNameWithoutExtension(active.Path) + " — PIP";
    }
}
