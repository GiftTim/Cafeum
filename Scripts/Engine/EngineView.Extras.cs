#pragma warning disable WFO1000
namespace Cafeum.Engine;

/// <summary>
/// 새 편집 엔진의 나머지 기능(6단계): 빠른 따옴표 · 찾기/바꾸기 · 스크린 리더(접근성).
/// </summary>
internal sealed partial class EngineView
{
    // ───────── 빠른 따옴표 ─────────
    // 따옴표를 치면 한 쌍이 만들어지고(커서는 그 사이), 닫는 따옴표를 치면 건너뛰며, 글자를 골라 둔 채 치면 그 글자를 감싼다. 닫는 따옴표 앞에서 Enter는 따옴표를 넘어 다음 줄로 간다.

    private static char CloseOf(char c) => c switch { '"' => '"', '\'' => '\'', '“' => '”', '‘' => '’', _ => '\0' };
    private static bool IsCloseQuote(char c) => c is '"' or '\'' or '”' or '’';

    /// <summary>idx 앞, 같은 문단에서 이 따옴표 글자가 몇 번 나왔는가(곧은 따옴표가 여는 쪽인지 닫는 쪽인지 홀짝으로 가린다).</summary>
    private static int CountBefore(string t, int idx, char c)
    {
        int ls = idx <= 0 ? 0 : t.LastIndexOf('\n', idx - 1) + 1, n = 0;
        for (int k = ls; k < idx; k++) if (t[k] == c) n++;
        return n;
    }

    /// <summary>따옴표 글자 c를 쳤을 때 빠른 따옴표로 처리했으면 true(이때는 글자를 따로 넣지 않는다).</summary>
    internal bool QuickQuote(char c)
    {
        if (!QuickQuotes || ReadOnly || (CloseOf(c) == '\0' && !IsCloseQuote(c))) return false;
        CommitComposition();
        string t = Doc.Text;
        int i = SelStart, len = SelLength; char close = CloseOf(c);
        if (len == 0 && i < t.Length && t[i] == c && IsCloseQuote(c) && (c is '”' or '’' || CountBefore(t, i, c) % 2 == 1))
        {
            Select(i + 1, i + 1); // 닫는 따옴표를 치는데 바로 뒤에 같은 따옴표가 있다: 새로 넣지 않고 건너뛴다
            return true;
        }
        if (close == '\0') return false;
        if (len > 0)
        {
            string sel = SelectedText;
            ReplaceRange(i, len, c + sel + close);   // 글자를 골라 둔 채 따옴표를 치면 그 글자를 따옴표로 감싼다
            Select(i + 1, i + 1 + sel.Length);
            return true;
        }
        char next = i < t.Length ? t[i] : '\0', prev = i > 0 ? t[i - 1] : '\0';
        bool nextOk = next == '\0' || char.IsWhiteSpace(next) || ")]}”’」』.,!?…".Contains(next);
        bool straight = c is '"' or '\'';
        bool opening = !straight || CountBefore(t, i, c) % 2 == 0;              // 곧은 따옴표는 앞에 짝이 안 맞는 게 없을 때만 여는 쪽
        bool apostrophe = c is '\'' or '‘' && char.IsLetterOrDigit(prev);        // 글자 바로 뒤의 작은따옴표는 아포스트로피로 본다
        if (!nextOk || !opening || apostrophe) return false;
        ReplaceRange(i, 0, c.ToString() + close);
        Select(i + 1, i + 1);
        return true;
    }

    /// <summary>닫는 따옴표 바로 앞(따옴표가 줄 끝일 때)에서 Enter: 따옴표를 넘어서 다음 줄로. 처리했으면 true.</summary>
    internal bool QuickEnter()
    {
        if (!QuickQuotes || ReadOnly || SelLength != 0) return false;
        string t = Doc.Text; int i = SelStart;
        if (i < t.Length && IsCloseQuote(t[i]) && (t[i] is '”' or '’' || CountBefore(t, i, t[i]) % 2 == 1) && (i + 1 >= t.Length || t[i + 1] == '\n'))
        {
            Select(i + 1, i + 1);
            InsertText("\n");
            return true;
        }
        return false;
    }

    // ───────── 찾기 · 바꾸기 ─────────

    private string lastFind = "";
    private bool lastCase;

    /// <summary>from부터(앞으로 · 뒤로) s를 찾고, 끝에 닿으면 반대쪽 끝에서 이어 찾는다. 못 찾으면 -1.</summary>
    public int FindIndex(string s, int from, bool matchCase, bool forward)
    {
        if (s.Length == 0 || Doc.Length == 0) return -1;
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string t = Doc.Text;
        if (forward)
        {
            int i = t.IndexOf(s, Math.Clamp(from, 0, t.Length), cmp);
            return i >= 0 ? i : t.IndexOf(s, 0, cmp);
        }
        else
        {
            int start = Math.Clamp(from - 1, 0, t.Length - 1);
            int i = t.LastIndexOf(s, start, cmp);
            return i >= 0 ? i : t.LastIndexOf(s, t.Length - 1, cmp);
        }
    }

    /// <summary>다음(또는 이전) 것을 찾아 골라 준다. 찾았으면 true.</summary>
    public bool FindNext(string s, bool matchCase, bool forward = true)
    {
        CommitComposition();
        lastFind = s; lastCase = matchCase;
        int from = forward ? SelStart + (SelLength > 0 ? 1 : 0) : SelStart;
        int i = FindIndex(s, from, matchCase, forward);
        if (i < 0) return false;
        Select(i, i + s.Length);
        return true;
    }

    /// <summary>지금 고른 글이 s이면 r로 바꾸고 다음 것으로 간다. 바꿨으면 true.</summary>
    public bool ReplaceCurrent(string s, string r, bool matchCase)
    {
        if (ReadOnly || s.Length == 0) return false;
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (SelLength == s.Length && string.Equals(SelectedText, s, cmp))
        {
            ReplaceRange(SelStart, s.Length, r);
            FindNext(s, matchCase, true);
            return true;
        }
        FindNext(s, matchCase, true);
        return false;
    }

    /// <summary>s를 모두 r로 바꾼다(되돌리기 한 단계). 바꾼 개수를 돌려준다. 바뀐 글은 바뀌기 전 글자의 서식을 그대로 가진다.</summary>
    public int ReplaceAll(string s, string r, bool matchCase)
    {
        if (ReadOnly || s.Length == 0) return 0;
        CommitComposition();
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string t = Doc.Text;
        var at = new List<int>();
        for (int i = t.IndexOf(s, 0, cmp); i >= 0; i = t.IndexOf(s, i + s.Length, cmp)) at.Add(i);
        if (at.Count == 0) return 0;
        openEdit = null; lastEdit = 0;                       // 이 바꾸기는 앞의 입력과 묶지 않는다
        Doc.ReplaceMany(at, s.Length, r); // 한꺼번에 바꾸고 끝에서 한 번만 다시 배치한다
        caret = anchor = Math.Min(at[0] + r.Length, Doc.Length); preferPrev = false; preferredX = -1;
        RecordEdit();
        Changed();
        return at.Count;
    }

    private FindWindow? findWindow;
    private FindBar? findBar;

    /// <summary>찾기 · 바꾸기 창을 연다(Ctrl+F · Ctrl+H). 뷰어와 같은 찾기 막대를 담은 창이고, 이미 열려 있으면 앞으로 가져온다.</summary>
    public void ShowFind(bool replace = false)
    {
        string seed = SelLength > 0 && SelLength < 200 && !SelectedText.Contains('\n') ? SelectedText : lastFind;
        if (findWindow == null || findWindow.IsDisposed)
        {
            // 글 상자가 아니라서 글 · 선택 · 바꾸기는 이 편집기의 것을 넘긴다(모두 바꾸기는 되돌리기 한 단계 · 글자 서식 유지)
            findBar = new FindBar(null,
                getText: () => Doc.Text,
                getSelectionStart: () => SelStart,
                getSelectionEnd: () => SelStart + SelLength,
                selectRange: (s, l) => { CommitComposition(); Select(s, s + l); lastFind = Doc.Text.Substring(s, l); EnsureCaretVisible(); },
                focusBody: () => Focus(),
                replaceOne: (q, r, mc) => ReplaceCurrent(q, r, mc),
                replaceAll: (q, r, mc) => ReplaceAll(q, r, mc),
                isReadOnly: () => ReadOnly) { Visible = false };
            findWindow = new FindWindow(findBar, () => FindForm() ?? Form.ActiveForm!);
            Disposed += (_, _) => findWindow?.Dispose();
        }
        findBar!.SetQuery(seed);
        findWindow.Open(replace);
    }

    internal string LastFind => lastFind;
    internal bool LastCase => lastCase;

    // ───────── 스크린 리더 ─────────

    protected override AccessibleObject CreateAccessibilityInstance() => new EngineAccessible(this);

    /// <summary>화면 읽어 주는 프로그램이 "글 입력 칸"으로 알아보고 글을 읽을 수 있게 하는 기본 접근성 객체(MSAA).</summary>
    private sealed class EngineAccessible : ControlAccessibleObject
    {
        private readonly EngineView v;
        public EngineAccessible(EngineView owner) : base(owner) { v = owner; }
        public override AccessibleRole Role => AccessibleRole.Text;
        public override string? Name { get => base.Name ?? "회차 본문"; set => base.Name = value; }
        public override string? Value { get => v.Doc.Text; set { if (!v.ReadOnly) v.DocText = value ?? ""; } }
        public override AccessibleStates State => base.State | AccessibleStates.Focusable | (v.ReadOnly ? AccessibleStates.ReadOnly : AccessibleStates.None);
        public override string? Description => "여러 쪽으로 이루어진 글 입력 칸";
    }
}
