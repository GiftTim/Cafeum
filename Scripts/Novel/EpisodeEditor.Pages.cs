namespace Cafeum;

/// <summary>
/// 쪽 보기(칸 머리 [⋯] > 쪽 보기). 글은 늘 편집 용지 크기의 쪽(종이)마다 따로 놓인다(PagedEditor).
/// · 나란히 보기: 쪽을 1~4개씩 가로로 놓는다. 2개 이상이면 이름 · 상세 정보도 첫 칸의 쪽 하나가 된다.
/// · 폭 맞춤 / 쪽 맞춤: 종이 폭(또는 한 줄의 쪽 전체)이 창에 딱 맞게 화면 배율을 바꾼다.
/// </summary>
internal sealed partial class EpisodeEditor
{
    /// <summary>쪽(종이) 크기 · 위 아래 여백 · 책상색 · 나란히 놓을 수를 현재 용지 · 배율 · 테마에 맞춘다.</summary>
    private void SyncPageView()
    {
        var p = EffPaper;
        var desk = Themes.Blend(theme.Back, theme.Fore, 0.14f);
        editor.PageLineColor = Themes.Blend(editor.BackColor, editor.ForeColor, 0.45f);
        editor.Columns = settings.EpisodePageCols;
        editor.SetPaper(MmToPx(p.Width), MmToPx(p.Height), MmToPx(p.Top), MmToPx(p.Bottom), desk, Themes.Blend(theme.Back, theme.Fore, 0.35f));
        editorHost.BackColor = desk;
    }

    private void SetPageCols(int cols)
    {
        if (cols > 1 && settings.Typewriter) { settings.Typewriter = false; editor.TypewriterMode = false; ShowToast("타입라이터를 끄고 나란히 봐요"); } // 타입라이터는 1쪽에서만 쓴다: 먼저 끈다
        settings.EpisodePageCols = Math.Clamp(cols, 1, 4);
        settings.Save();
        ApplyLook();
        if (lookRec?.LookZoom != null && cols > 1)
        {
            // 직접 정한 배율이 있어도 나란히 볼 때는 쪽 수가 바뀔 때마다 파일 트리를 펼친 폭에 가로 스크롤이 안 생기는 가장 큰 배율(100% 이하)로 맞춘다(없으면 자동 맞춤이 한다)
            int gaps = (cols - 1) * LogicalToDeviceUnits(14), pad = LogicalToDeviceUnits(48);
            int z = Math.Clamp((editor.ViewportClient.Width - TreeReserve - pad - gaps) * 100 / Math.Max(1, editor.CellWidth100 * cols), 50, 100);
            if (z != Zoom) SetZoom(z);
        }
        else if (lookRec?.LookZoom != null && editor.GridWidth > editor.ViewportClient.Width) FitPage(false);
        editor.EnsureCaretVisible(false);
    }

    /// <summary>직접 정한 배율이 없는 회차: 쪽(나란히 놓은 폭 전체)이 창보다 넓으면 창 폭에 맞춰 배율을 줄인다(100%보다 키우지는 않는다). 저장하지 않으니 창을 넓히면 다시 커진다.</summary>
    private void AutoFitZoom()
    {
        if (lookRec == null || lookRec.LookZoom != null || IsDisposed) return;
        var p = EffPaper;
        int cols = editor.Columns;
        int vw = editor.ViewportClient.Width - (cols > 1 ? TreeReserve : 0), pad = LogicalToDeviceUnits(48); // 2쪽 이상은 파일 트리를 펼친 폭 기준
        int gaps = (cols - 1) * LogicalToDeviceUnits(14);
        if (vw <= pad + gaps + 50) return; // 아직 크기가 잡히지 않았다
        int z = Math.Clamp((vw - pad - gaps) * 100 / Math.Max(1, editor.CellWidth100 * cols), 50, 100);
        if (z == autoZoom) return;
        autoZoom = z;
        ApplyLook();
    }

    /// <summary>직접 정한 배율을 지우고 창 폭에 맞춰 자동으로 잡는 상태로 되돌린다.</summary>
    private void ResetAutoZoom()
    {
        if (lookRec == null) return;
        lookRec.LookZoom = null;
        library.MarkDirty();
        library.SaveIfDirty();
        autoZoom = 100;
        AutoFitZoom();
        ApplyLook();
        ShowToast("창 폭에 맞춰 자동으로 맞춰요", 1500);
    }

    /// <summary>종이 폭(폭 맞춤) 또는 종이 한 장 전체(쪽 맞춤)가 창에 꼭 맞도록 화면 배율을 바꾼다.</summary>
    private void FitPage(bool wholePage)
    {
        var p = EffPaper;
        var vp = editor.ViewportClient;
        int pad = LogicalToDeviceUnits(40);
        int cols = editor.Columns, gaps = (cols - 1) * LogicalToDeviceUnits(14);
        int z = (vp.Width - pad - gaps) * 100 / Math.Max(1, editor.CellWidth100 * cols);
        if (wholePage) z = Math.Min(z, (vp.Height - pad) * 100 / Math.Max(1, MmToPx(p.Height)));
        SetZoom(Math.Clamp(z, 50, 300));
    }

    private ToolStripMenuItem BuildPageMenu()
    {
        var m = new ToolStripMenuItem("쪽 보기");
        var side = new ToolStripMenuItem("나란히 보기");
        for (int c = 1; c <= 4; c++)
        {
            int cols = c;
            side.DropDownItems.Add(new ToolStripMenuItem(c == 1 ? "1쪽 (세로로)" : $"{c}쪽 나란히", null, (_, _) => SetPageCols(cols)) { Checked = settings.EpisodePageCols == c });
        }
        m.DropDownItems.Add(side);
        m.DropDownItems.Add(new ToolStripMenuItem("폭 맞춤", null, (_, _) => FitPage(false)));
        m.DropDownItems.Add(new ToolStripMenuItem("쪽 맞춤", null, (_, _) => FitPage(true)));
        m.DropDownItems.Add(new ToolStripMenuItem("창에 맞춰 자동", null, (_, _) => ResetAutoZoom()) { Checked = lookRec?.LookZoom == null });
        return m;
    }
}
