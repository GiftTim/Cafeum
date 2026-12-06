namespace Cafeum;

/// <summary>
/// 에피소드 창의 맞춤법 검사기 위젯(SpellWidget)을 붙이고 다룬다. 글을 쓰는 동안 내장 사전(SpellRules)으로 틀린 곳을 바로 찾아 목록으로 보여 준다.
/// 고치기는 글 상자에 바로 넣으므로 Ctrl+Z로 되돌릴 수 있다.
/// </summary>
internal sealed class SpellWidgetController
{
    private readonly IWriterHost host;
    private readonly SpellWidget widget;
    private readonly FloatingWidgetPlacer placer;
    private bool shown;
    private List<SpellIssue> all = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 700 };

    public SpellWidgetController(IWriterHost host)
    {
        this.host = host;
        widget = new SpellWidget { Visible = false };
        host.EditorHost.Controls.Add(widget);
        placer = new FloatingWidgetPlacer(host, widget, widget.DesiredSize, widget.SetColors,
            () => (host.Settings.SpellRightGap, host.Settings.SpellTop),
            (gap, top) => { host.Settings.SpellRightGap = gap; host.Settings.SpellTop = top; },
            skipResizeWhenSame: true, placeAfterResize: false);
        widget.Moved += placer.SavePos;
        widget.ExpandedChanged += placer.Resize;
        widget.JumpRequested += Jump;
        widget.FixRequested += Fix;
        widget.FixAllRequested += FixAll;
        timer.Tick += (_, _) => { timer.Stop(); Refresh(); };
        host.Editor.TextChanged += (_, _) => { if (widget.Visible) { timer.Stop(); timer.Start(); } }; // 쓰다가 잠깐 멈추면 다시 찾는다
        placer.Hook(() => shown, Sync);
        host.FormClosed += (_, _) => timer.Dispose();
    }

    public bool IsOn => widget.Visible;

    /// <summary>위젯 모음의 맞춤법 검사기 카드 · 사이드바 아이콘: 위젯을 켜고 끈다.</summary>
    public void Toggle() { shown = !shown; Sync(); }

    public void Sync() => placer.Sync(host.TxtEditing && host.EditorHost.Visible && shown, nowShown =>
    {
        if (nowShown) Refresh();
    });

    // ───────── 검사 ─────────

    /// <summary>내장 사전으로 글 전체를 다시 검사해 목록을 새로 만든다.</summary>
    private void Refresh()
    {
        if (!widget.Visible) return;
        all = SpellRules.Find(host.Editor.Text);
        widget.SetIssues(all, all.Count == 0 ? "" : $"틀린 곳 {all.Count}개", true);
        placer.Resize();
    }

    // ───────── 고치기 · 이동 ─────────

    private void Jump(int index)
    {
        if (index < 0 || index >= all.Count) return;
        var it = all[index];
        var editor = host.Editor;
        if (it.Start + it.Length > editor.TextLength) return;
        editor.Focus();
        editor.Select(it.Start, it.Length);
        host.EnsureCaretVisible();
    }

    private void Fix(int index)
    {
        var editor = host.Editor;
        if (index < 0 || index >= all.Count || editor.ReadOnly) return;
        var it = all[index];
        string text = editor.Text;
        if (it.Start + it.Length > text.Length || string.CompareOrdinal(text, it.Start, it.Wrong, 0, it.Wrong.Length) != 0) { Refresh(); return; } // 그새 글이 바뀌었다
        editor.Select(it.Start, it.Length);
        editor.SelectedText = it.Suggest; // 서식은 그 자리 것을 이어 간다 · Ctrl+Z로 되돌린다
        Refresh();
    }

    private void FixAll()
    {
        var editor = host.Editor;
        if (editor.ReadOnly || all.Count == 0) return;
        string text = editor.Text;
        int fixedCount = 0;
        foreach (var it in all.OrderByDescending(i => i.Start)) // 뒤에서부터 바꿔야 앞의 자리가 어긋나지 않는다
        {
            if (it.Start + it.Length > text.Length || string.CompareOrdinal(text, it.Start, it.Wrong, 0, it.Wrong.Length) != 0) continue;
            editor.Select(it.Start, it.Length);
            editor.SelectedText = it.Suggest;
            fixedCount++;
        }
        Refresh();
        host.ShowToast($"{fixedCount}곳을 고쳤어요 (Ctrl+Z로 되돌릴 수 있어요)");
    }
}
