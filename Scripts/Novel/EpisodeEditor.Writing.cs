namespace Cafeum;

/// <summary>
/// 회차 전용 편집기의 글쓰기 부분: 회차 머리(제목 · 유형 · 상태 · 상세 정보), 원고 보호, 자동 저장, 글자 수 위젯, 문서 메뉴.
/// (EpisodeEditor의 한 조각 — 클래스 설명은 EpisodeEditor.cs)
/// </summary>
internal sealed partial class EpisodeEditor
{
    // ───────── 회차 머리 ─────────

    private void InitHeader()
    {
        header.TypeChosen += type =>
        {
            if (path == null) return;
            NovelStore.SaveEpisodeType(path, type);
            RefreshWriterProps();
            EpisodeMetaChanged?.Invoke();
        };
        header.StatusChosen += status =>
        {
            if (path == null) return;
            NovelStore.SaveWriteStatus(path, status);
            EpisodeMetaChanged?.Invoke();
            ApplyManuscriptProtection();
            RefreshWriterProps();
            if (status == "집필 완료") ShowToast("원고 보호 — 집필 완료한 원고는 고칠 수 없어요. 상태를 바꾸면 다시 고칠 수 있어요.");
        };
        header.TitleChanged += t => { if (path != null) { FlushAutoSave(); TitleRenameRequested?.Invoke(path, t); } };
        header.PropsChanged += p => { if (path != null) NovelStore.SaveProps(path, p); };
        header.WikiLister = () => WikiStore.List(path == null ? "" : Path.GetDirectoryName(path)!).Select(d => (WikiCategory.Find(d.Category).Label, d.Title)).ToList();
    }

    /// <summary>제목 위 작은 글("000.EP")과 상세 정보의 유형 · 상태 · 속성을 파일에 저장된 값으로 맞춘다(뷰어의 글쓰기 모양과 같은 규칙).</summary>
    private void RefreshWriterProps()
    {
        if (path == null) return;
        string? number = null;
        if (Path.GetDirectoryName(path) is string dir)
        {
            // 목록과 같은 순서(그룹 밖 회차 먼저, 그다음 그룹 순서대로)로 000부터 센다
            var eps = NovelStore.Episodes(dir);
            var order = eps.Where(p => NovelStore.GroupOfEpisode(p) == null).ToList();
            foreach (var g in NovelStore.Groups(dir)) order.AddRange(eps.Where(p => NovelStore.GroupOfEpisode(p) == g));
            int i = order.FindIndex(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) number = $"{i:000}.EP";
        }
        header.SetText(number, Path.GetFileNameWithoutExtension(path));
        header.SetProps(NovelStore.GetEpisodeType(path), NovelStore.GetWriteStatus(path), NovelStore.GetProps(path));
    }

    /// <summary>집필 상태가 [집필 완료]인 회차는 원고 보호로 글 상자를 잠근다(상태를 바꾸면 풀린다).</summary>
    private void ApplyManuscriptProtection()
    {
        if (path == null) return;
        bool protect = NovelStore.GetWriteStatus(path) == "집필 완료";
        if (editor.ReadOnly == protect) return;
        if (protect) FlushAutoSave(); // 잠그기 전에 고친 글부터 저장
        editor.ReadOnly = protect;
        SyncPlaceholder(force: true);
        UpdateSavedDot();
    }

    // ───────── 자동 저장 ─────────

    private void InitAutoSave()
    {
        autoSaveTimer.Interval = Math.Max(1, settings.AutoSaveIdleSeconds) * 1000;
        autoSaveMaxTimer.Interval = Math.Max(1, settings.AutoSaveMaxSeconds) * 1000;
        autoSaveTimer.Tick += (_, _) => FlushAutoSave();
        autoSaveMaxTimer.Tick += (_, _) => FlushAutoSave();
        editor.TextChanged += (_, _) =>
        {
            if (path == null || editor.ReadOnly) return;
            autoSaveTimer.Stop(); autoSaveTimer.Start();            // 칠 때마다 "쉰 시간"을 다시 잰다
            if (!autoSaveMaxTimer.Enabled) autoSaveMaxTimer.Start(); // 첫 변경부터 최대 간격을 잰다
            UpdateSavedDot();
        };
        FormClosing += (_, _) => FlushAutoSave(closing: true);
        FormClosed += (_, _) => { autoSaveTimer.Dispose(); autoSaveMaxTimer.Dispose(); };
    }

    private void MarkFormatDirty()
    {
        if (path == null || editor.ReadOnly) return;
        formatDirty = true;
        autoSaveTimer.Stop(); autoSaveTimer.Start();
        if (!autoSaveMaxTimer.Enabled) autoSaveMaxTimer.Start();
        UpdateSavedDot();
    }

    /// <summary>고친 글이 있으면 지금 바로 파일에 쓴다. 실패하면 상태 줄에 알리고 다음 기회에 다시 시도하고, 닫는 중이면 복구 사본을 남긴다.</summary>
    internal void FlushAutoSave(bool closing = false)
    {
        autoSaveTimer.Stop();
        autoSaveMaxTimer.Stop();
        if (path == null || editor.ReadOnly || savedSnapshot == null) return;
        string content = editor.Text;
        bool textChanged = content != savedSnapshot;
        if (!textChanged && !formatDirty) { UpdateSavedDot(); return; }
        try
        {
            if (textChanged)
            {
                if (ChangedOutside() && !ResolveOutsideChange(content, closing)) return;
                var enc = SafeFile.PickEncoding(content, saveEncoding);
                if (!ReferenceEquals(enc, saveEncoding))
                {
                    AppLog.Write($"저장 형식을 {saveEncoding.WebName}에서 UTF-8로 바꿨어요(이 형식으로는 저장할 수 없는 글자가 있어서): {path}");
                    ShowToast("이 파일의 옛 글자 형식으로는 저장할 수 없는 글자가 있어서 UTF-8로 저장했어요");
                    saveEncoding = enc;
                }
                SafeFile.WriteAllText(path, EpisodeText.ToCrlf(content), saveEncoding); // 임시 파일에 다 쓴 뒤 바꿔치기
                savedSnapshot = content;
                diskStamp = StampOf(path);
            }
            try { var rtf = editor.Rtf; if (rtf != null) EpisodeText.SaveFormatSidecar(path, PagedEditor.RtfHasFormat(rtf) ? rtf : ""); } // 서식(굵게 · 글자색 …)은 옆 .rtf에 보관한다. 합치지 못했으면(null) 있던 서식 파일을 그대로 둔다
            catch (Exception ex)
            {
                AppLog.Write($"서식 파일을 저장하지 못했어요: {EpisodeText.FormatSidecarPath(path)}", ex);
                if (!IsDisposed) ShowToast("글은 저장했지만 서식(굵게 · 색 등)은 저장하지 못했어요", 4000);
            }
            formatDirty = false;
            UpdateSavedDot();
        }
        catch (Exception ex)
        {
            AppLog.Write($"자동 저장에 실패했어요: {path}", ex);
            ShowToast($"저장하지 못했어요: {ex.Message}", 4000);
            if (closing && textChanged) SaveRescueCopy(content, ex);
        }
    }

    private static (DateTime, long)? StampOf(string? p)
    {
        try { var fi = new FileInfo(p ?? ""); return fi.Exists ? (fi.LastWriteTimeUtc, fi.Length) : null; }
        catch { return null; }
    }

    /// <summary>우리가 마지막으로 읽거나 쓴 뒤에 다른 프로그램(클라우드 동기화 · 다른 편집기)이 파일을 바꿨는가. 파일이 없어졌으면 바뀐 것으로 치지 않는다(그냥 다시 만든다).</summary>
    private bool ChangedOutside()
    {
        if (diskStamp is not { } was || StampOf(path) is not { } now || now == was) return false;
        try
        {
            // 시각만 바뀌고 글은 그대로면(동기화 프로그램이 건드린 경우) 묻지 않는다
            string disk = EpisodeText.ReadDetectEncoding(path!, null, CancellationToken.None).Text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (disk == savedSnapshot) { diskStamp = now; return false; }
        }
        catch { }
        return true;
    }

    /// <summary>밖에서 바뀐 파일을 덮어쓰기 전에 묻는다. 저장해도 되면 true.
    /// [예] 내 글로 덮어쓴다. [아니오] 파일은 그대로 두고 내 글은 복구 폴더에 사본으로 남긴 뒤(닫는 중이 아니면) 밖에서 바뀐 글을 불러온다.</summary>
    private bool ResolveOutsideChange(string content, bool closing)
    {
        string name = Path.GetFileName(path ?? "");
        var ans = MessageBox.Show(this,
            $"'{name}'이(가) 쓰는 동안 다른 곳에서 바뀌었어요.\n\n[예] 지금 쓴 글로 덮어써요\n[아니오] 파일은 그대로 두고, 지금 쓴 글은 복구 폴더에 사본으로 남겨요" + (closing ? "" : "\n          (그리고 바뀐 파일의 글을 불러와요)"),
            AppShared.AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (ans == DialogResult.Yes) return true;
        string? copy = SafeFile.WriteRescueCopy($"{Path.GetFileNameWithoutExtension(path)}-{DateTime.Now:yyyyMMdd-HHmmss}.txt", EpisodeText.ToCrlf(content));
        if (copy == null) { ShowToast("복구 사본을 만들지 못해서 파일을 그대로 두었어요", 4000); return false; }
        if (!closing && path != null) { ShowToast("내가 쓴 글은 복구 폴더에 남겼어요", 4000); LoadEpisode(path); }
        return false;
    }

    /// <summary>닫는 중에 저장하지 못했으면 글을 잃지 않게 복구 폴더에 사본을 남기고 알린다.</summary>
    private void SaveRescueCopy(string content, Exception cause)
    {
        string? copy = SafeFile.WriteRescueCopy($"{Path.GetFileNameWithoutExtension(path)}-{DateTime.Now:yyyyMMdd-HHmmss}.txt", EpisodeText.ToCrlf(content));
        string name = Path.GetFileName(path ?? "");
        string msg = copy != null
            ? $"'{name}'을(를) 저장하지 못했어요. ({cause.Message})\n\n쓰던 글은 여기에 따로 남겨 두었어요:\n{copy}"
            : $"'{name}'을(를) 저장하지 못했고, 복구 사본도 만들지 못했어요. ({cause.Message})";
        try { MessageBox.Show(this, msg, AppShared.AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
    }

    private void UpdateSavedDot()
    {
        bool? v = path != null && !editor.ReadOnly && savedSnapshot != null ? (editor.Text == savedSnapshot && !formatDirty) : null;
        if (v != lastSavedState)
        {
            lastSavedState = v;
            SavedStateChanged?.Invoke(v);
        }
    }

    // ───────── 글자 수 위젯 ─────────

    private bool goalShown = true; // 회차를 열면 글자 수 위젯은 켜진 채로 시작한다(뷰어와 같게)
    private bool goalMoved;
    private Point goalPos;

    internal void ToggleCountWidget()
    {
        goalShown = !goalShown;
        settings.WriterGoalWidget = goalShown;
        settings.Save();
        SyncGoalWidget(); SyncFloatingWidgets();
    }

    internal bool GoalWidgetOn => goalWidget.Visible;

    private void InitGoalWidget()
    {
        goalWidget.SettingsRequested += OpenGoalSettings;
        goalWidget.CloseRequested += () => { goalShown = false; settings.WriterGoalWidget = false; settings.Save(); SyncGoalWidget(); };
        goalWidget.Moved += () => { goalMoved = true; goalPos = goalWidget.Location; };
        goalWidget.ExpandedChanged += () => { goalMoved = true; ResizeGoalWidget(); };
        editorHost.SizeChanged += (_, _) => { if (goalWidget.Visible) PlaceGoalWidget(); else if (goalShown) SyncGoalWidget(); };
        FormClosed += (_, _) => goalWidget.Parent?.Controls.Remove(goalWidget);
    }

    private void SyncGoalWidget()
    {
        bool show = path != null && Visible && goalShown;
        goalWidget.ShowBar = settings.GoalBarLength != 3;
        if (goalWidget.Visible != show) { goalWidget.Visible = show; if (show) { PlaceGoalWidget(); goalWidget.BringToFront(); } }
        if (show) { goalWidget.SetColors(editor.BackColor, editor.ForeColor, theme.Link); UpdateGoalWidget(); }
    }

    private void UpdateGoalWidget() =>
        goalWidget.SetCount(GoalCounter.Count(editor.Text, settings), Math.Max(1, settings.WriterGoalChars), GoalCounter.UnitLabel(settings));

    internal void OpenGoalSettings()
    {
        using var dlg = new GoalSettingsDialog(settings);
        dlg.ShowDialogOver(HostForm);
        UpdateGoalWidget();
        ResizeGoalWidget();
        EpisodeMetaChanged?.Invoke(); // 목록의 글자 수 방식이 바뀌었을 수 있으니 목록을 다시 읽게
    }

    private int GoalWidgetWidth(bool expanded) => !expanded ? 262 : Math.Clamp(settings.GoalBarLength, 0, 3) switch { 3 => 190, 0 => 206 + 80, 2 => 206 + 320, _ => 206 + 160 };

    private void ResizeGoalWidget()
    {
        goalWidget.ShowBar = settings.GoalBarLength != 3;
        int w = LogicalToDeviceUnits(GoalWidgetWidth(goalWidget.Expanded));
        int right = goalWidget.Right;
        goalWidget.Bounds = new Rectangle(Math.Max(0, right - w), goalWidget.Top, w, goalWidget.Height);
        goalPos = goalWidget.Location;
    }

    /// <summary>위젯이 얹히는 곳: 창 전체(그래서 파일 트리 위로도 끌어 옮길 수 있다).</summary>
    private Control GoalHost => TopLevelControl ?? (Control)editorHost;

    private void PlaceGoalWidget()
    {
        var host = GoalHost;
        if (goalWidget.Parent != host)
        {
            Point? screen = goalWidget.Parent != null ? goalWidget.Parent.PointToScreen(goalWidget.Location) : null;
            goalWidget.Parent?.Controls.Remove(goalWidget);
            host.Controls.Add(goalWidget);
            if (screen is Point sp) goalWidget.Location = host.PointToClient(sp);
        }
        var size = new Size(LogicalToDeviceUnits(GoalWidgetWidth(goalWidget.Expanded)), LogicalToDeviceUnits(38));
        if (host.ClientSize.Width < size.Width || host.ClientSize.Height < size.Height || !host.IsHandleCreated) return;
        if (goalMoved)
        {
            int x = Math.Clamp(goalPos.X, 0, Math.Max(0, host.ClientSize.Width - size.Width));
            int y = Math.Clamp(goalPos.Y, 0, Math.Max(0, host.ClientSize.Height - size.Height));
            goalWidget.Bounds = new Rectangle(x, y, size.Width, size.Height);
        }
        else
        {
            // 처음 자리: 글 칸 오른쪽 아래
            int right = editorHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - LogicalToDeviceUnits(24);
            int bottom = editorHost.ClientSize.Height - LogicalToDeviceUnits(20);
            var at = host.PointToClient(editorHost.PointToScreen(new Point(Math.Max(0, right - size.Width), Math.Max(0, bottom - size.Height))));
            goalWidget.Bounds = new Rectangle(at, size);
        }
        goalWidget.BringToFront();
    }

    // ───────── 문단 서식 · 편집 용지 ─────────

    /// <summary>이 회차의 서식 기록을 바꾸고 화면에 바로 반영한다(뷰어와 같은 기록이라 두 화면이 똑같이 보인다).</summary>
    private void SetLook(Action<BookRecord> change)
    {
        if (lookRec == null) return;
        change(lookRec);
        library.MarkDirty();
        library.SaveIfDirty();
        ApplyLook();
    }

    private void ShowParagraphDialog()
    {
        if (lookRec == null) return;
        var cur = lookRec.Para ?? settings.DefaultPara?.Clone() ?? new ParaFormat();
        cur.Align = lookRec.LookAlign ?? cur.Align;
        cur.LinePercent = EffLine;
        using var dlg = new ParagraphDialog(cur);
        if (dlg.ShowDialogOver(HostForm) != DialogResult.OK) return;
        var p = dlg.Result;
        SetLook(r =>
        {
            r.Para = p;
            r.LookAlign = p.Align;
            if (p.LineMode == 0) r.LookLine = p.LinePercent;
        });
        ShowToast("문단 서식을 적용했어요");
    }

    private void PickTextColor()
    {
        using var dlg = new ColorDialog { FullOpen = true, Color = editor.SelectionColor };
        if (dlg.ShowDialogOver(HostForm) != DialogResult.OK) return;
        editor.ApplyColor(dlg.Color); MarkFormatDirty(); editor.Focus();
    }

    private void PickPageBack()
    {
        using var dlg = new ColorDialog { FullOpen = true, Color = PageBack };
        if (dlg.ShowDialogOver(HostForm) != DialogResult.OK) return;
        SetPageBack($"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}");
    }

    private void SetPageBack(string hex)
    {
        settings.EpisodePageBack = hex; settings.Save();
        ApplyTheme();
        editor.AsControl.Invalidate(true);
    }

    private void OpenPaperSetup()
    {
        if (lookRec == null) return;
        using var dlg = new PaperForm(lookRec.Paper ?? settings.Paper, allowFit: false);
        if (dlg.ShowDialogOver(HostForm) != DialogResult.OK) return;
        var result = dlg.Result;
        if (dlg.AsDefault) { settings.Paper = result.Clone(); settings.Save(); }
        SetLook(r => r.Paper = result);
    }

    // ───────── 문서 메뉴(칸 머리 ⋯) ─────────

    private ContextMenuStrip? docMenu;

    /// <summary>문서 메뉴를 만든다: 저장 · 편집 · 글자 서식 · 화면 배율 · 쪽 보기.</summary>
    private ContextMenuStrip BuildMenu()
    {
        var m = new ContextMenuStrip();
        MenuGuard.Attach(m);
        bool writable = !editor.ReadOnly;
        m.Items.Add(new ToolStripMenuItem("저장", null, (_, _) => { FlushAutoSave(); ShowToast("저장했어요", 1000); }) { ShortcutKeyDisplayString = "Ctrl+S", Enabled = writable });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("실행 취소", null, (_, _) => editor.Undo()) { ShortcutKeyDisplayString = "Ctrl+Z", Enabled = writable && editor.CanUndo });
        m.Items.Add(new ToolStripMenuItem("다시 실행", null, (_, _) => editor.Redo()) { ShortcutKeyDisplayString = "Ctrl+Y", Enabled = writable && editor.CanRedo });
        m.Items.Add(new ToolStripSeparator());

        var fmt = new ToolStripMenuItem("글자 서식") { Enabled = writable };
        void Style(string text, FontStyle s, string keys) =>
            fmt.DropDownItems.Add(new ToolStripMenuItem(text, null, (_, _) => { editor.ToggleStyle(s); MarkFormatDirty(); }) { ShortcutKeyDisplayString = keys, Checked = editor.HasStyle(s) });
        Style("진하게", FontStyle.Bold, "Ctrl+B");
        Style("기울임", FontStyle.Italic, "Ctrl+I");
        Style("밑줄", FontStyle.Underline, "Ctrl+U");
        Style("취소선", FontStyle.Strikeout, "");
        fmt.DropDownItems.Add(new ToolStripSeparator());
        fmt.DropDownItems.Add(new ToolStripMenuItem("글자 색…", null, (_, _) => BeginInvoke(PickTextColor)));
        m.Items.Add(fmt);

        var zoom = new ToolStripMenuItem($"화면 배율 ({Zoom}%)");
        zoom.DropDownItems.Add(new ToolStripMenuItem("크게", null, (_, _) => SetZoom(Zoom + 10)) { ShortcutKeyDisplayString = "Ctrl++" });
        zoom.DropDownItems.Add(new ToolStripMenuItem("작게", null, (_, _) => SetZoom(Zoom - 10)) { ShortcutKeyDisplayString = "Ctrl+-" });
        zoom.DropDownItems.Add(new ToolStripMenuItem("100%", null, (_, _) => SetZoom(100)) { ShortcutKeyDisplayString = "Ctrl+0" });
        m.Items.Add(zoom);
        m.Items.Add(new ToolStripMenuItem("문단 서식…", null, (_, _) => BeginInvoke(ShowParagraphDialog)));
        m.Items.Add(new ToolStripMenuItem("편집 용지…", null, (_, _) => BeginInvoke(OpenPaperSetup)));
        m.Items.Add(BuildPageMenu());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("새 편집 엔진으로 쓰기 (시험)", null, (_, _) => ToggleNewEngine()) { Checked = settings.NewEditEngine, ToolTipText = "회차 글 쓰기를 개발 중인 새 편집 엔진으로 합니다. 회차를 다시 열면 바뀌어요." });
        m.Items.Add(new ToolStripMenuItem("새 편집 엔진 시험 (저장 안 함)…", null, (_, _) => BeginInvoke(OpenEngineTest)) { ToolTipText = "개발 중인 새 편집 엔진으로 이 글의 복사본을 고쳐 봅니다. 원래 글은 바뀌지 않고 저장되지 않아요." });
        m.Items.Add(new ToolStripSeparator());
        var back = new ToolStripMenuItem("배경색");
        back.DropDownItems.Add(new ToolStripMenuItem("색 고르기…", null, (_, _) => BeginInvoke(PickPageBack)));
        back.DropDownItems.Add(new ToolStripMenuItem("기본 배경색으로", null, (_, _) => SetPageBack("")) { Enabled = settings.EpisodePageBack != "" });
        m.Items.Add(back);
        m.Items.Add(new ToolStripMenuItem("조판 부호", null, (_, _) => { settings.EpisodeShowMarks = !settings.EpisodeShowMarks; settings.Save(); editor.ShowMarks = settings.EpisodeShowMarks; }) { Checked = settings.EpisodeShowMarks, ToolTipText = "쪽 모서리의 ㄱ자 여백 표시선을 보이거나 숨겨요" });

        return m;
    }

    /// <summary>칸 머리 [⋯]: 문서 메뉴를 띄운다.</summary>
    internal void ShowMenu(Control anchor, Point at, params ToolStripItem[] extra)
    {
        docMenu?.Dispose();
        docMenu = BuildMenu();
        if (extra.Length > 0) { docMenu.Items.Add(new ToolStripSeparator()); docMenu.Items.AddRange(extra); }
        docMenu.Show(anchor, at);
    }

    /// <summary>칸 이름 메뉴의 [더보기]에 넣을 문서 메뉴 항목들.</summary>
    internal ToolStripItem[] TakeMenuItems()
    {
        var m = BuildMenu();
        var items = m.Items.Cast<ToolStripItem>().ToArray();
        m.Items.Clear();
        m.Dispose();
        return items;
    }
}
