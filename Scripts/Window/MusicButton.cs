using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace Cafeum;

/// <summary>
/// 전체 화면 아이콘 왼쪽의 음표 버튼(서재 · 스케줄러 · 도서관 같은 모양). 배경음악(BgmPlayer) 상태를 보여 준다:
/// 꺼짐 = 흐린 음표 · 재생 중 = 강조색 음표 · 일시 정지 = 강조색 음표 + 작은 정지 표시.
/// 한 번 누르면 켜기 / 일시 정지 / 이어 재생, 두 번 누르면 재생목록 · 재생 방식 · 소리 창.
/// </summary>
internal sealed class MusicButton : Control
{
    private LibraryPalette? palette;
    private bool hover;
    private bool doubled;
    private readonly ToolTip tip = new();
    private readonly System.Windows.Forms.Timer clickTimer = new() { Interval = Math.Max(250, SystemInformation.DoubleClickTime) };

    public MusicButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.StandardDoubleClick, true);
        TabStop = false;
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        AccessibleName = "배경음악";
        clickTimer.Tick += (_, _) => { clickTimer.Stop(); SingleClick(); };
        BgmPlayer.Changed += OnChanged;
        UpdateTip();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color? Surface { get => BackColor.A == 255 ? BackColor : null; set { if (value is { } c) BackColor = c; } }

    /// <summary>그림 크기의 기준(40칸 = 이 값). 버튼이 40보다 작은 칸 머리 줄에서도 서재의 음표와 같은 크기로 그리려고 쓴다(0이면 버튼 크기).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int RefSize { get; set; }

    public void SetPalette(LibraryPalette p) { palette = p; Invalidate(); }

    private void OnChanged() { if (IsDisposed) return; UpdateTip(); Invalidate(); }

    private void UpdateTip()
    {
        string t = !BgmPlayer.Active ? "배경음악 켜기 (두 번 누르면 설정)"
            : BgmPlayer.Paused ? "배경음악 이어 재생 (두 번 누르면 설정)"
            : "배경음악 일시 정지 (두 번 누르면 설정)";
        if (BgmPlayer.Active && BgmPlayer.CurrentName.Length > 0) t += "\n♪ " + BgmPlayer.CurrentName;
        tip.SetToolTip(this, t);
    }

    private void SingleClick()
    {
        if (!BgmPlayer.Toggle()) OpenSettings(); // 틀 곡이 없으면 곡부터 고르게
    }

    public void OpenSettings()
    {
        BgmDialog.ShowPlayer(FindForm(), palette);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (doubled) { doubled = false; return; } // 두 번 누름의 두 번째 놓기
        if (!ClientRectangle.Contains(e.Location)) return;
        clickTimer.Stop(); clickTimer.Start(); // 두 번째 누름이 안 오면 한 번 누름으로 처리
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        clickTimer.Stop();
        doubled = true;
        base.OnDoubleClick(e);
        BeginInvoke(OpenSettings);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { BgmPlayer.Changed -= OnChanged; clickTimer.Dispose(); tip.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (BackColor.A == 255) g.Clear(BackColor);
        var p = palette;
        if (p == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        if (hover)
        {
            using var path = LibraryPalette.Rounded(r, DeviceDpi / 96f * 8);
            using var b = new SolidBrush(p.CardHover);
            g.FillPath(b, path);
        }
        Color c = BgmPlayer.Active ? p.Accent : hover ? p.Fore : p.Dim;
        float basis = RefSize > 0 ? RefSize : Math.Min(Width, Height);
        float u = basis / 40f * 0.72f; // 전체 화면 아이콘과 같은 크기로(40칸 기준)
        float cx = Width / 2f - 1.1f * u, cy = Height / 2f - basis / 40f * 2.5f; // 그림 전체의 가운데가 버튼 가운데에 오게
        using var br = new SolidBrush(c);
        using var pen = new Pen(c, Math.Max(1.1f, 1.3f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }; // 아주 얇게

        // 8분음표(♪): 속이 빈 둥근 머리 · 줄기 · 깃발. 칠하지 않고 선만 긋는다
        float hw = 9f * u, hh = 7f * u;
        float hx = cx - 3f * u, hy = cy + 7f * u; // 머리 가운데
        var st = g.Save();
        g.TranslateTransform(hx, hy); g.RotateTransform(-22);
        g.DrawEllipse(pen, -hw / 2, -hh / 2, hw, hh);
        g.Restore(st);
        float sx = hx + hw / 2 - 0.8f * u, top = cy - 11f * u;
        g.DrawLine(pen, sx, hy - 1.5f * u, sx, top);
        g.DrawBezier(pen, sx, top, sx + 1.5f * u, top + 5f * u, sx + 9f * u, top + 6f * u, sx + 7f * u, top + 13f * u); // 깃발

        if (BgmPlayer.Active && BgmPlayer.Paused) // 일시 정지: 오른쪽 아래에 작은 || 표시
        {
            float bx = cx + 9f * u, by = cy + 9f * u, bw = 2.2f * u, bh = 7f * u;
            using var back = new SolidBrush(BackColor.A == 255 ? BackColor : p.Main);
            g.FillEllipse(back, bx - 5.5f * u, by - 5.5f * u, 11f * u, 11f * u);
            g.FillRectangle(br, bx - 2.6f * u, by - bh / 2, bw, bh);
            g.FillRectangle(br, bx + 0.6f * u, by - bh / 2, bw, bh);
        }
    }
}
