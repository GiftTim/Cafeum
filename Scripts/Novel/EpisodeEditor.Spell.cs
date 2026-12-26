namespace Cafeum;

/// <summary>
/// 회차 글의 맞춤법 빨간 물결 줄: 글을 쓰다 잠깐 멈추면 글 전체를 검사해 틀린 곳 밑에 줄을 긋는다.
///   ① 내장 규칙(SpellRules) — 되/돼 · 자주 틀리는 낱말 등, 추천하는 말이 정해져 있다
///   ② 한국어 사전(KoDictionary, Hunspell) — 사전에 없는 어절. 추천은 오른쪽 클릭할 때 만든다
/// 그 자리를 오른쪽 클릭하면 메뉴 맨 위에 "○○(으)로 고치기"(사전이면 추천 말 몇 개 · [사전에 추가])가 나온다.
/// 작품의 위키 문서 이름 · 다른 이름(인물 이름 등)은 맞는 말로 친다. 문서 메뉴의 [맞춤법 빨간 줄]로 켜고 끈다.
/// </summary>
internal sealed partial class EpisodeEditor
{
    private readonly System.Windows.Forms.Timer spellLineTimer = new() { Interval = 450 }; // 칠 때마다 검사하지 않고 잠깐 멈췄을 때 한 번
    private List<SpellIssue> spellIssues = new();

    private void InitSpellUnderline()
    {
        spellLineTimer.Tick += (_, _) => { spellLineTimer.Stop(); RunSpellUnderline(); };
        Action onDict = () => { if (!IsDisposed) RunSpellUnderline(); }; // 사전을 다 읽으면 다시 검사
        KoDictionary.Loaded += onDict;
        Disposed += (_, _) => { spellLineTimer.Dispose(); KoDictionary.Loaded -= onDict; };
        Load += (_, _) => BeginInvoke(() => { if (settings.EpisodeSpellUnderline) KoDictionary.EnsureLoading(); RunSpellUnderline(); }); // 회차를 연 직후 한 번(글을 다 불러온 뒤)
    }

    private void QueueSpellUnderline()
    {
        if (!settings.EpisodeSpellUnderline) return;
        spellLineTimer.Stop();
        spellLineTimer.Start();
    }


    /// <summary>글 전체를 검사해 빨간 줄을 다시 긋는다(꺼져 있으면 줄을 모두 지운다).</summary>
    private void RunSpellUnderline()
    {
        if (IsDisposed) return;
        if (editor.IsComposing) { spellLineTimer.Start(); return; } // 한글 조합 중에는 미뤘다가
        if (!settings.EpisodeSpellUnderline) { spellIssues = new(); editor.SetSpellMarks(Array.Empty<(int, int)>()); return; }
        string text = editor.Text;
        var rules = SpellRules.Find(text); // 규칙은 빠르니 바로
        spellIssues = rules;
        editor.SetSpellMarks(rules.Select(i => (i.Start, i.Length)));
        if (!settings.EpisodeSpellDictionary || !KoDictionary.Ready) return; // 사전 검사를 꺼 두었으면 규칙만
        // 사전 검사는 긴 회차(3만 자)면 0.5초쯤 걸려서 뒤에서 돌리고, 그동안 글이 안 바뀌었을 때만 줄을 더한다
        int ver = ++spellVersion;
        var names = KoDictionary.KnownNamesFor(path);
        if (spellBusy) { spellAgain = true; return; }
        spellBusy = true;
        Task.Run(() => SpellRules.FindByDictionary(text, names, rules)).ContinueWith(t =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                spellBusy = false;
                if (spellAgain) { spellAgain = false; RunSpellUnderline(); return; } // 도는 사이 또 바뀌었다: 새 글로 다시
                if (ver != spellVersion || t.Exception != null || !ReferenceEquals(text, editor.Text) && text != editor.Text) return;
                var all = rules.Concat(t.Result).OrderBy(i => i.Start).ToList();
                spellIssues = all;
                editor.SetSpellMarks(all.Select(i => (i.Start, i.Length)));
            });
        });
    }

    private int spellVersion;
    private bool spellBusy, spellAgain;

    /// <summary>설정을 바꾼 뒤 빨간 줄을 바로 다시 긋는다.</summary>
    internal void RefreshSpellUnderline() { if (settings.EpisodeSpellDictionary) KoDictionary.EnsureLoading(); RunSpellUnderline(); }

    /// <summary>문서 메뉴의 [맞춤법 빨간 줄] 켜고 끄기.</summary>
    private void ToggleSpellUnderline()
    {
        settings.EpisodeSpellUnderline = !settings.EpisodeSpellUnderline;
        settings.Save();
        if (settings.EpisodeSpellUnderline) KoDictionary.EnsureLoading();
        RunSpellUnderline();
    }

    /// <summary>오른쪽 클릭한 자리가 빨간 줄 위면: 고치기 항목들 · 이유(· 사전에 추가) · 구분선. 아니면 빈 목록.</summary>
    private ToolStripItem[] SpellMenuItems()
    {
        int at = editor.ContextIndex;
        if (at < 0 || editor.ReadOnly) return Array.Empty<ToolStripItem>();
        string text = editor.Text;
        var hit = spellIssues.FirstOrDefault(i => at >= i.Start && at < i.Start + i.Length
            && i.Start + i.Length <= text.Length && string.CompareOrdinal(text, i.Start, i.Wrong, 0, i.Length) == 0); // 그 사이 글이 바뀌었으면 건너뛴다
        if (hit == null) return Array.Empty<ToolStripItem>();
        var bold = new Font(NovelStore.UiFontFamily, 10f, FontStyle.Bold);
        ToolStripMenuItem Fix(string to) => new($"'{to}'(으)로 고치기", null, (_, _) =>
        {
            editor.Select(hit.Start, hit.Length);
            editor.SelectedText = to;
            RunSpellUnderline();
        }) { Font = bold };
        var items = new List<ToolStripItem>();
        if (hit.Suggest.Length > 0) items.Add(Fix(hit.Suggest)); // 내장 규칙: 맞는 말이 정해져 있다
        else
        {
            var sug = KoDictionary.Suggest(hit.Wrong); // 사전: 비슷한 말을 이때 찾는다(조금 걸릴 수 있다)
            if (sug.Count == 0) items.Add(new ToolStripMenuItem("추천할 말이 없어요") { Enabled = false });
            foreach (var s in sug) items.Add(Fix(s));
        }
        items.Add(new ToolStripMenuItem(hit.Note) { Enabled = false });
        if (hit.Suggest.Length == 0)
            items.Add(new ToolStripMenuItem($"'{hit.Wrong}' 사전에 추가", null, (_, _) => { KoDictionary.AddUserWord(hit.Wrong); RunSpellUnderline(); }) { ToolTipText = "이 말을 맞는 말로 기억해요(인물 이름 · 만든 말 등)" });
        items.Add(new ToolStripSeparator());
        return items.ToArray();
    }
}
