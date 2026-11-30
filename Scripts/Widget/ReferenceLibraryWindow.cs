using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 도서관 창: 메인 창 왼쪽 메뉴의 [도서관]을 누르면 따로 뜬다. 맨 위에 제목과 검색칸, 그 밑에 모든 작품의 참고 자료를 모아 보이는 표(ReferenceLibraryView).
/// 볼트마다 하나만 뜨고, 다른 창에 갔다가 돌아오면(활성화) 목록을 새로 읽어 작품 쪽의 변경을 따라간다.
/// </summary>
internal sealed class ReferenceLibraryWindow : Form
{
    private static readonly Dictionary<string, ReferenceLibraryWindow> Open = new(StringComparer.OrdinalIgnoreCase);

    private readonly ReferenceLibraryView view = new() { Dock = DockStyle.Fill };
    private readonly Panel head = new() { Dock = DockStyle.Top };
    private readonly Panel body = new() { Dock = DockStyle.Fill };
    private readonly Label title = new();
    private readonly Label sub = new();
    private readonly Panel searchBox = new();
    private readonly TextBox search = new();
    private LibraryPalette p;

    /// <summary>이 볼트의 도서관 창을 열고(이미 있으면 앞으로 가져오고 목록을 새로 읽는다) 돌려준다. open은 줄을 두 번 눌렀을 때, pip는 PIP 단추를 눌렀을 때 부른다(참고 자료 파일 경로).</summary>
    public static void ShowFor(string vaultPath, Form? owner, LibraryPalette pal, Action<string> open, Action<string> pip)
    {
        if (Open.TryGetValue(vaultPath, out var w) && !w.IsDisposed)
        {
            w.SetPalette(pal);
            w.view.Reload();
            if (w.WindowState == FormWindowState.Minimized) w.WindowState = FormWindowState.Normal;
            w.Activate();
            return;
        }
        w = new ReferenceLibraryWindow(vaultPath, pal, open, pip);
        Open[vaultPath] = w;
        w.FormClosed += (_, _) => Open.Remove(vaultPath);
        if (owner != null) w.Show(owner); else w.Show();
    }

    private ReferenceLibraryWindow(string vaultPath, LibraryPalette pal, Action<string> open, Action<string> pip)
    {
        p = pal;
        Text = "도서관";
        Font = new Font(NovelStore.UiFontFamily, 10f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        double k = DeviceDpi / 96.0;
        ClientSize = new Size((int)(1180 * k), (int)(540 * k));
        MinimumSize = new Size((int)(720 * k), (int)(420 * k));
        string ff = NovelStore.UiFontFamily;

        title.AutoSize = true;
        title.UseMnemonic = false;
        title.Text = "도서관";
        title.Font = new Font(ff, 16f, FontStyle.Bold);
        title.BackColor = Color.Transparent;
        sub.AutoSize = true;
        sub.UseMnemonic = false;
        sub.Text = "모든 작품의 참고 자료 · 두 번 누르면 열고, PIP 단추로 작은 창으로 봅니다";
        sub.Font = new Font(ff, 9f);
        sub.BackColor = Color.Transparent;

        head.Height = (int)(72 * k);
        title.Location = new Point((int)(24 * k), (int)(12 * k));
        sub.Location = new Point((int)(26 * k), (int)(46 * k));
        searchBox.Height = (int)(40 * k);
        searchBox.Width = (int)(330 * k);
        searchBox.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        searchBox.Location = new Point(head.Width - searchBox.Width - (int)(18 * k), (int)(14 * k));
        search.BorderStyle = BorderStyle.None;
        search.PlaceholderText = "제목 · 작품 검색";
        search.Font = new Font(ff, 10.5f);
        search.SetBounds((int)(38 * k), (int)(11 * k), searchBox.Width - (int)(38 * k) - (int)(14 * k), search.PreferredHeight);
        searchBox.Controls.Add(search);
        searchBox.Paint += PaintSearch;
        searchBox.MouseDown += (_, _) => search.Focus();
        search.GotFocus += (_, _) => searchBox.Invalidate();
        search.LostFocus += (_, _) => searchBox.Invalidate();
        search.TextChanged += (_, _) => view.SetQuery(search.Text);
        head.Controls.Add(title);
        head.Controls.Add(sub);
        head.Controls.Add(searchBox);
        head.Resize += (_, _) => searchBox.Left = head.Width - searchBox.Width - (int)(18 * k);

        body.Padding = new Padding((int)(18 * k), (int)(4 * k), (int)(18 * k), (int)(12 * k));
        body.Controls.Add(view);
        Controls.Add(body);
        Controls.Add(head);

        view.OpenRequested += open;
        view.PipRequested += pip;
        view.SetVault(vaultPath);
        Activated += (_, _) => view.Reload(); // 작품 쪽에서 참고 자료를 넣거나 독서상태를 바꿨을 수 있다
        SetPalette(pal);
    }

    private void SetPalette(LibraryPalette pal)
    {
        p = pal;
        BackColor = head.BackColor = body.BackColor = searchBox.BackColor = pal.Main;
        title.ForeColor = pal.Fore;
        sub.ForeColor = pal.Dim;
        search.BackColor = pal.Card;
        search.ForeColor = pal.Fore;
        view.SetPalette(pal);
        searchBox.Invalidate();
    }

    private void PaintSearch(object? s, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, searchBox.Width - 1.5f, searchBox.Height - 1.5f);
        using (var path = LibraryPalette.Rounded(r, searchBox.Height / 2f))
        using (var fill = new SolidBrush(p.Card))
        using (var pen = new Pen(search.Focused ? p.Accent : p.Line, search.Focused ? 1.6f : 1f)) { g.FillPath(fill, path); g.DrawPath(pen, path); }
        using var icon = new Font(MainForm.IconFontName(), 11f);
        TextRenderer.DrawText(g, "", icon, new Rectangle((int)(10 * DeviceDpi / 96.0), 0, (int)(26 * DeviceDpi / 96.0), searchBox.Height), p.Dim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
