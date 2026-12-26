namespace Cafeum;

/// <summary>
/// 에피소드 창의 맞춤법 검사기 위젯(SpellWidget)을 붙이고 다룬다. 글을 쓰는 동안 내장 규칙(SpellRules)과 한국어 사전(KoDictionary)으로 틀린 곳을 찾아 목록으로 보여 준다.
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

    private int version;           // 검사할 때마다 올린다(뒤에서 돌던 검사가 끝났을 때 그사이 글이 바뀌었는지 본다)
    private bool dictHooked;
    private const int MaxSuggest = 80; // 사전으로 찾은 곳 가운데 추천 말을 찾아 줄 개수(낱말마다 0.5초까지 걸린다)

    /// <summary>
    /// 글 전체를 다시 검사해 목록을 새로 만든다. ① 내장 규칙은 바로 보이고 ② 한국어 사전(Hunspell)에 없는 어절은 뒤에서 찾아 덧붙이며
    /// ③ 그 어절들의 추천 말은 하나씩 찾아 채운다(그동안 [고치기]는 바꾸지 않는다).
    /// </summary>
    private void Refresh()
    {
        if (!widget.Visible) return;
        if (!dictHooked) { dictHooked = true; KoDictionary.Loaded += () => { if (widget.Visible) Refresh(); }; } // 사전을 다 읽으면 다시
        KoDictionary.EnsureLoading();
        string text = host.Editor.Text;
        var rules = SpellRules.Find(text);
        int ver = ++version;
        Show(rules, KoDictionary.Ready ? "사전으로 찾는 중…" : "사전을 읽는 중…");
        if (!KoDictionary.Ready) return;
        var names = KoDictionary.KnownNamesFor(host.CurrentPath);
        Task.Run(() =>
        {
            var dict = SpellRules.FindByDictionary(text, names, rules);
            Post(ver, () => Show(rules.Concat(dict).OrderBy(i => i.Start).ToList(), dict.Count > 0 ? "추천 말을 찾는 중…" : ""));
            // 추천 말: 같은 말은 한 번만 찾는다
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var w in dict.Select(d => d.Wrong).Distinct().Take(MaxSuggest))
            {
                if (ver != version) return; // 그사이 다시 검사했다
                found[w] = KoDictionary.Suggest(w, 1).FirstOrDefault() ?? "";
            }
            var filled = dict.Select(d => found.TryGetValue(d.Wrong, out var s) && s.Length > 0 ? d with { Suggest = s } : d).ToList();
            Post(ver, () => Show(rules.Concat(filled).OrderBy(i => i.Start).ToList(), ""));
        });
    }

    /// <summary>뒤에서 만든 결과를 화면 쪽에서 보인다(그사이 다시 검사했으면 버린다).</summary>
    private void Post(int ver, Action a)
    {
        if (widget.IsDisposed || !widget.IsHandleCreated) return;
        widget.BeginInvoke(() => { if (ver == version && widget.Visible) a(); });
    }

    private void Show(List<SpellIssue> list, string busy)
    {
        all = list;
        string status = list.Count == 0 ? busy : $"틀린 곳 {list.Count}개" + (busy.Length > 0 ? " · " + busy : "");
        widget.SetIssues(all, status, true);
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
        if (it.Suggest.Length == 0) { host.ShowToast("추천할 말을 아직 찾지 못했어요 — 직접 고치거나 잠시 뒤에 눌러 주세요"); return; } // 사전으로 찾은 곳: 추천 말을 찾는 중이거나 없다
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
        foreach (var it in all.Where(i => i.Suggest.Length > 0 && !SpellRules.IsDictionaryIssue(i)).OrderByDescending(i => i.Start)) // 뒤에서부터 바꿔야 앞의 자리가 어긋나지 않는다. 사전 추천은 틀릴 수 있어 한꺼번에는 바꾸지 않는다(줄마다 [고치기])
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
