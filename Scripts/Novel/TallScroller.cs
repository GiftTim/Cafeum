using System.Runtime.InteropServices;

namespace Cafeum;

/// <summary>
/// 집필 화면에서 상세 정보(머리)와 글 상자를 한 장으로 이어 같이 스크롤시키는 자리.
/// 글 상자(TextBox)는 스스로 스크롤하지 않도록 글 길이만큼 키워 두고, 이 패널이 머리 + 글 상자를 통째로 민다.
/// 자동 스크롤(AutoScroll) 대신 세로 스크롤바 하나를 직접 쓴다 — 그래서 가로 스크롤바는 생길 수가 없다.
/// </summary>
internal sealed class TallScroller : Panel
{
    private Control? header;
    private PageLockTextBox? editor;
    private readonly VScrollBar vbar = new() { Dock = DockStyle.Right, Visible = false };
    private bool busy, pending;
    private int pos; // 지금 스크롤된 거리(px)
    private const int EM_GETFIRSTVISIBLELINE = 0x00CE, EM_LINESCROLL = 0x00B6, EM_GETLINECOUNT = 0x00BA;
    // 글을 칠 때마다 전체 높이를 다시 재면(글 끝 위치 · 끝 줄 번호를 묻느라 글 전체를 배치) 글이 길수록 느려진다.
    // 줄 수 · 폭 · 머리 높이 · 글꼴 배율이 그대로면 높이도 그대로이니 다시 재지 않는다.
    private int lastLines = -1, lastW = -1, lastHeaderH = -1, lastHeight = -1;
    private float lastZoom;
    private bool lastTypewriter;

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    public TallScroller()
    {
        SetStyle(ControlStyles.ResizeRedraw, true);
        vbar.Scroll += (_, _) => { pos = vbar.Value; glide.Stop(); Place(); };
        Controls.Add(vbar);
        glide.Tick += (_, _) =>
        {
            int d = glideTarget - pos;
            if (Math.Abs(d) <= 1 || !vbar.Visible) { ScrollTo(glideTarget); glide.Stop(); return; }
            ScrollTo(pos + (int)Math.Round(d * 0.3 + Math.Sign(d) * 0.5)); // 남은 거리의 30%씩 — 점점 느려지며 가운데에 닿는다
        };
        Disposed += (_, _) => glide.Dispose();
    }

    private readonly System.Windows.Forms.Timer glide = new() { Interval = 15 };
    private int glideTarget;

    /// <summary>타입라이터: 부드럽게 value까지 스크롤한다.</summary>
    private void GlideTo(int value)
    {
        if (!vbar.Visible) return;
        int max = Math.Max(0, vbar.Maximum - vbar.LargeChange + 1);
        glideTarget = Math.Clamp(value, 0, max);
        if (Math.Abs(glideTarget - pos) <= 1) { glide.Stop(); return; }
        if (!glide.Enabled) glide.Start();
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public void Attach(Control head, PageLockTextBox box)
    {
        header = head;
        editor = box;
        head.Dock = DockStyle.None;
        box.Dock = DockStyle.None;
        box.ScrollBars = ScrollBars.None;
        Controls.Add(head);
        Controls.Add(box);
        box.TallHost = this;
        BackColor = box.BackColor;
        box.BackColorChanged += SyncBack;
        box.TextChanged += OnChanged;
        box.KeyUp += OnCaretMoved;
        box.MouseUp += OnMouseCaret;
        prevHeaderH = head.Height;
        head.SizeChanged += OnHeaderResized;
        pos = 0;
        Relayout();
    }

    public void Detach()
    {
        if (editor == null) return;
        editor.TextChanged -= OnChanged;
        editor.KeyUp -= OnCaretMoved;
        editor.MouseUp -= OnMouseCaret;
        editor.TallHost = null;
        editor.BackColorChanged -= SyncBack;
        if (header != null) header.SizeChanged -= OnHeaderResized;
        if (header != null) Controls.Remove(header);
        Controls.Remove(editor);
        vbar.Visible = false;
        editor = null;
        header = null;
    }

    private int prevHeaderH;

    /// <summary>상세 정보를 펼치거나 접어 머리 높이가 바뀌었다. 커서 쪽으로 끌어가지 않고(커서가 글 맨 끝에 있으면 갑자기 맨 밑으로 내려갔다),
    /// 글 본문을 보고 있던 자리는 머리가 늘어난 만큼 따라 내려가서 보던 글이 그 자리에 그대로 있게 한다.</summary>
    private void OnHeaderResized(object? s, EventArgs e)
    {
        if (header == null || !IsHandleCreated) return;
        int d = header.Height - prevHeaderH;
        if (pos > 0 && pos >= prevHeaderH) pos = Math.Max(0, pos + d); // 본문을 보는 중이면 보던 글이 같은 자리에(맨 위에 있을 때는 그대로 맨 위: 처음 머리 높이가 잡힐 때 밀리지 않게)
        prevHeaderH = header.Height;
        if (busy || pending) return;
        pending = true;
        BeginInvoke(() => { pending = false; Relayout(); });
    }

    private void OnChanged(object? s, EventArgs e)
    {
        if (busy || pending || !IsHandleCreated) return;
        pending = true;
        BeginInvoke(() => { pending = false; Relayout(typing: true); EnsureCaretVisible(); });
    }

    private void SyncBack(object? s, EventArgs e) { if (editor != null) BackColor = editor.BackColor; }
    private void OnCaretMoved(object? s, EventArgs e) => EnsureCaretVisible();
    private void OnMouseCaret(object? s, EventArgs e) => EnsureCaretVisible(false); // 눌러서 옮긴 커서는 가운데로 끌어오지 않는다

    protected override void OnResize(EventArgs eventargs) { base.OnResize(eventargs); Relayout(); }

    /// <summary>머리 + 글 상자의 전체 높이를 다시 재고(쓸 수 있는 폭에 맞춰), 스크롤바와 두 자식의 자리를 맞춘다.</summary>
    public void Relayout(bool typing = false)
    {
        if (busy || header == null || editor == null || !editor.IsHandleCreated || Width <= 0) return;
        if (typing)
        {
            int lines0 = (int)SendMessage(editor.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero);
            if (lines0 == lastLines && Width == lastW && header.Height == lastHeaderH && Height == lastHeight && editor.ZoomFactor == lastZoom && editor.TypewriterMode == lastTypewriter) return; // 칠 글자가 줄 수를 안 바꿨다
        }
        busy = true;
        try
        {
            SuspendLayout();
            // 세로 스크롤바가 필요한지는 글 높이에 달렸고 글 높이는 폭에 달렸으니, 두 번 맞춰 본다.
            bool needBar = vbar.Visible;
            int w = 0, total = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                w = Math.Max(10, Width - (needBar ? vbar.Width : 0));
                if (header.Width != w) header.Width = w;
                if (editor.Width != w) editor.Width = w;
                int first = (int)SendMessage(editor.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);
                if (first != 0) SendMessage(editor.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-first));
                int fh = (int)Math.Ceiling(editor.Font.Height * editor.ZoomFactor);
                int contentH = fh;
                try { contentH = editor.GetPositionFromCharIndex(editor.TextLength).Y + fh; } catch { }
                int lines = editor.GetLineFromCharIndex(Math.Max(0, editor.TextLength)) + 1;
                contentH = Math.Max(contentH, lines * fh);
                int minH = Math.Max(0, Height - header.Height);
                int h = Math.Max(minH, contentH + (editor.TypewriterMode ? Math.Max(S(160), Height) : S(160))); // 타입라이터는 맨 끝 줄도 가운데에 올 만큼 아래를 비운다
                if (editor.Height != h) editor.Height = h;
                total = header.Height + h;
                bool want = total > Height;
                if (want == needBar) break;
                needBar = want;
            }
            lastLines = (int)SendMessage(editor.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero);
            lastW = Width; lastHeaderH = header.Height; lastHeight = Height; lastZoom = editor.ZoomFactor; lastTypewriter = editor.TypewriterMode;
            vbar.Visible = needBar;
            if (needBar)
            {
                int max = Math.Max(0, total - Height);
                pos = Math.Clamp(pos, 0, max);
                vbar.Minimum = 0;
                vbar.LargeChange = Math.Max(1, Height);
                vbar.SmallChange = Math.Max(1, (int)(editor.Font.Height * editor.ZoomFactor) * 3);
                vbar.Maximum = total - 1; // VScrollBar는 Value가 Maximum - LargeChange + 1까지만 간다
                vbar.Value = Math.Min(pos, Math.Max(0, vbar.Maximum - vbar.LargeChange + 1));
                pos = vbar.Value;
            }
            else pos = 0;
            Place();
            ResumeLayout(false);
        }
        finally { busy = false; }
    }

    /// <summary>글이 보이는 영역(스크롤바를 뺀 이 패널 안쪽). 타입라이터 하이라이트 창이 이 영역에 맞춘다.</summary>
    public Rectangle ViewportClient => new(0, 0, Math.Max(0, Width - (vbar.Visible ? vbar.Width : 0)), Height);

    private void Place()
    {
        if (header == null || editor == null) return;
        int ey = header.Height - pos;
        if (ey < editor.Top) { editor.Location = new Point(0, ey); header.Location = new Point(0, -pos); }  // 글이 위로 올라갈 때: 글 상자를 먼저
        else { header.Location = new Point(0, -pos); editor.Location = new Point(0, ey); }                   // 글이 아래로 내려올 때: 머리를 먼저
    }

    public void EnsureCaretVisible(bool recenter = true)
    {
        if (editor == null || !editor.IsHandleCreated) return;
        Point p;
        try { p = editor.GetPositionFromCharIndex(editor.SelectionStart); } catch { return; }
        int lh = (int)Math.Ceiling(editor.Font.Height * editor.ZoomFactor);
        int y = editor.Top + p.Y; // 이 패널 화면 기준(스크롤이 이미 반영된 값)
        if (editor.TypewriterMode && recenter)
        {
            GlideTo(pos + y + lh / 2 - Height / 2); // 커서 줄의 가운데가 화면 가운데에 오도록
            return;
        }
        if (y < 0) ScrollTo(pos + y - S(40));
        else if (y + lh > Height) ScrollTo(pos + (y + lh - Height) + S(80));
    }

    private void ScrollTo(int value)
    {
        if (!vbar.Visible) return;
        int max = Math.Max(0, vbar.Maximum - vbar.LargeChange + 1);
        pos = vbar.Value = Math.Clamp(value, 0, max);
        Place();
    }

    /// <summary>글 상자 위에서 돌린 휠을 받아 통째로 민다.</summary>
    public void WheelScroll(int delta)
    {
        int step = (int)((editor?.Font.Height ?? 20) * (editor?.ZoomFactor ?? 1f)) * 3;
        ScrollTo(pos - delta / 120 * step);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        WheelScroll(e.Delta);
    }
}
