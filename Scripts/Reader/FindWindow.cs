namespace Cafeum;

/// <summary>
/// 뷰어의 찾기 · 바꾸기 창(Ctrl+F · Ctrl+H). 예전에는 찾기 막대(FindBar)를 글 위에 겹쳐 띄워서, 뷰어를 줄이거나 PIP처럼 작은 창에서는
/// 칸이 잘려 쓰기 불편했다. 이제 그 막대를 그대로 작은 창에 담아 띄운다 — 뷰어 크기와 상관없이 제 크기로 쓰고, 옆으로 끌어 둘 수 있다.
/// 창 크기는 막대(접힘 · 펼침)에 맞추고, 위치는 설정에 기억해 다음에 열 때도 그 자리에 뜬다.
/// </summary>
internal sealed class FindWindow : Form
{
    private readonly FindBar bar;
    private readonly Func<Form> owner;

    public FindWindow(FindBar bar, Func<Form> owner)
    {
        this.bar = bar;
        this.owner = owner;
        Text = "찾기 · 바꾸기";
        FormBorderStyle = FormBorderStyle.None; // 제목 줄 없이 막대만(닫기는 막대의 ✕ · Esc, 옮기기는 막대의 빈 곳을 끈다)
        ShowInTaskbar = false;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        bar.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        bar.Location = Point.Empty;
        Controls.Add(bar);
        bar.SizeChanged += (_, _) => FitToBar(); // 바꾸기 줄을 펼치고 접으면 창도 따라
        bar.VisibleChanged += (_, _) => { if (!bar.Visible && Visible && !hiding) HideWindow(); }; // 막대의 ✕ · Esc
        bar.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, 0xA1 /*WM_NCLBUTTONDOWN*/, (IntPtr)2 /*HTCAPTION*/, IntPtr.Zero); } }; // 막대의 빈 곳을 끌면 창이 따라 움직인다
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true; // 창의 ×도 숨기기만 한다(다시 열면 찾던 말이 그대로)
            bar.Hide();
        };
    }

    private bool hiding;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    /// <summary>제목 줄이 없어도 창 아래에 옅은 그림자를 두른다(바탕 글과 구분되게).</summary>
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ClassStyle |= 0x00020000; /* CS_DROPSHADOW */ return cp; } }

    private void FitToBar()
    {
        ClientSize = bar.Size;
        Region = bar.Region?.Clone(); // 막대의 둥근 모서리대로 창도 자른다(네모 귀퉁이가 비쳐 보이지 않게)
        BackColor = bar.BackColor;
    }

    /// <summary>창을 띄운다(처음이면 뷰어 오른쪽 위, 그 뒤로는 마지막 자리). replace면 바꾸기 줄까지 펼친다.</summary>
    public void Open(bool replace)
    {
        if (!Visible)
        {
            FitToBar();
            var host = owner();
            var s = AppShared.Settings;
            var at = s.FindWindowX is int x && s.FindWindowY is int y ? new Point(x, y)
                : new Point(host.Right - Width - 24, host.Top + 90);
            var wa = Screen.FromPoint(at).WorkingArea; // 화면 밖(모니터를 뺐을 때 등)이면 안으로 들인다
            Location = new Point(Math.Clamp(at.X, wa.Left, Math.Max(wa.Left, wa.Right - Width)), Math.Clamp(at.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - Height)));
            TopMost = host.TopMost; // 항상 위인 뷰어(PIP 등) 위에도 뜨게
            Show(host);
        }
        Activate();
        if (replace) bar.ShowReplace(); else bar.Show();
    }

    private void HideWindow()
    {
        hiding = true;
        try
        {
            var s = AppShared.Settings;
            if (s.FindWindowX != Left || s.FindWindowY != Top) { s.FindWindowX = Left; s.FindWindowY = Top; s.Save(); }
            Hide();
        }
        finally { hiding = false; }
    }
}
