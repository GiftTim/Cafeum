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

    private int? preColsZoom;

    /// <summary>회차 글 쓰기에 새 편집 엔진(시험)을 쓸지 바꾼다. 켜면 이 회차를 다시 열 때부터 새 엔진으로 열린다(글과 서식 보관본 형식은 같아서 언제든 되돌릴 수 있다).</summary>
    private void ToggleNewEngine()
    {
        settings.NewEditEngine = !settings.NewEditEngine;
        settings.Save();
        ShowToast(settings.NewEditEngine ? "새 편집 엔진을 켰어요. 회차를 다시 열면 적용돼요" : "기존 편집기로 돌려놨어요. 회차를 다시 열면 적용돼요", 3200);
    }

    /// <summary>개발 중인 새 편집 엔진으로 이 회차의 복사본을 여는 시험 창(고칠 수 있지만 원래 글은 바뀌지 않고 저장도 하지 않는다).</summary>
    private void OpenEngineTest()
    {
        Cafeum.Engine.EngineLog.Hook = (m, e) => { if (e == null) AppLog.Write(m); else AppLog.Write(m, e); };
        var p = EffPaper;
        var pf = lookRec?.Para ?? settings.DefaultPara ?? new ParaFormat();
        const float ptDip = 96f / 72f;
        var fmt = new Cafeum.Engine.ParaFmt(
            First: pf.FirstMode == 1 ? (float)(pf.FirstPt * ptDip) : 0f, Left: (float)(pf.Left * ptDip), Right: (float)(pf.Right * ptDip),
            Before: (float)(pf.Before * ptDip), After: (float)(pf.After * ptDip),
            Align: pf.Align switch { "center" => 1, "right" => 2, "justify" or "distribute" or "divide" => 3, _ => 0 });
        float line = pf.LineMode == 1 ? (float)(pf.LinePt / Math.Max(1, EffSize) * 100) : EffLine;
        var f = new Cafeum.Engine.EngineTestForm(editor.Text, EffFont, EffSize, line, (float)p.Width, (float)p.Height, (float)p.Top, (float)p.Bottom, (float)(p.Left + p.Gutter), (float)p.Right, fmt, editor.Rtf, settings.EpisodePageCols, path == null ? "" : Path.GetFileNameWithoutExtension(path), path == null ? "" : $"{NovelStore.GetEpisodeType(path)} · {NovelStore.GetWriteStatus(path)}");
        f.Show(HostForm);
    }

    private void SetPageCols(int cols)
    {
        if (cols > 1 && settings.Typewriter) { settings.Typewriter = false; editor.TypewriterMode = false; ShowToast("타입라이터를 끄고 나란히 봐요"); } // 타입라이터는 1쪽에서만 쓴다: 먼저 끈다
        int prevCols = settings.EpisodePageCols;
        if (prevCols == 1 && cols > 1) preColsZoom = lookRec?.LookZoom; // 1쪽에서 직접 정했던 배율(없으면 null = 자동)을 기억해 둔다
        settings.EpisodePageCols = Math.Clamp(cols, 1, 4);
        settings.Save();
        ApplyLook();
        if (cols == 1 && prevCols > 1 && lookRec != null)
        {
            // 나란히 보려고 줄인 배율을 풀고 1쪽에서 쓰던 배율로 돌아간다(없으면 창 폭에 맞춘 자동 배율)
            if (preColsZoom is int pz) SetZoom(pz);
            else if (lookRec.LookZoom != null) { lookRec.LookZoom = null; library.MarkDirty(); library.SaveIfDirty(); autoZoom = 100; AutoFitZoom(); ApplyLook(); }
            preColsZoom = null;
        }
        else if (cols > 1 && lookRec?.LookZoom != null)
        {
            // 직접 정한 배율이 있어도 나란히 볼 때는 쪽 수가 바뀔 때마다 파일 트리를 펼친 폭에 가로 스크롤이 안 생기는 가장 큰 배율(100% 이하)로 맞춘다(없으면 자동 맞춤이 한다)
            int gaps = (cols - 1) * LogicalToDeviceUnits(14), pad = LogicalToDeviceUnits(48);
            int z = Math.Clamp((editor.ViewportClient.Width - TreeReserve - pad - gaps) * 100 / Math.Max(1, editor.CellWidth100 * cols), 25, 100);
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
        int z = Math.Clamp((vw - pad - gaps) * 100 / Math.Max(1, editor.CellWidth100 * cols), 25, 100);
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
        SetZoom(Math.Clamp(z, 25, 300));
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
