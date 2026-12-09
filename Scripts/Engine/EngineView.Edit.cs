using System.Runtime.InteropServices;

#pragma warning disable WFO1000
namespace Cafeum.Engine;

/// <summary>
/// 새 편집 엔진의 편집(2단계): 글자 넣기 · 지우기 · 붙여넣기 · 잘라내기 · 되돌리기 · 한글 조합(IMM32).
/// 글은 문서 하나(EngineText)뿐이라 쪽을 넘는 선택을 지우거나 되돌려도 "쪽 경계"를 따로 다룰 일이 없다.
/// 한글 조합 중인 글자는 문서에 "임시로" 들어가 있고(조합 구간 compAt~compAt+compLen), 확정되면 그대로 남고 취소되면 지워진다.
/// 조합 중에는 되돌리기 기록을 남기지 않고, 확정된 때 한 번에 기록한다.
/// </summary>
internal sealed partial class EngineView
{
    public bool ReadOnly { get; set; }
    public event EventHandler? DocChanged;
    private string? lastTextRef;

    // ───────── 되돌리기 ─────────
    // 단계마다 글 전체를 들고 있지 않고 "바뀐 부분만"(자리 · 지운 글 · 넣은 글, 그 글의 서식 구간) 기록한다. 800ms 안에 이어 친 글은 한 단계로 묶는다.
    // 서식만 바꾼 단계(굵게 · 색 …)는 글 없이 서식 구간만 기록한다(FormatOnly).
    private sealed class Edit
    {
        public int At; public string Old = "", New = ""; public int CaretBefore, CaretAfter;
        public List<(int Len, Attr A)> OldRuns = new(), NewRuns = new();
        public bool FormatOnly; public int FmtLen;
    }
    private readonly List<Edit> undo = new(), redo = new();
    private Edit? openEdit;
    private string committedText = "";
    private List<(int Len, Attr A)> committedRuns = new(), groupBaseRuns = new();
    private int committedCaret;
    private long lastEdit;
    public int UndoGroupMs = 800;
    private string groupBase = "";

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    /// <summary>글이 새로 들어왔다(되돌리기 기록을 비운다).</summary>
    private void ResetUndo()
    {
        undo.Clear(); redo.Clear(); openEdit = null; lastEdit = 0;
        committedText = Doc.Text; groupBase = committedText; committedCaret = caret;
        committedRuns = Doc.Runs.Snapshot(0, Doc.Length); groupBaseRuns = committedRuns;
        compLen = 0; compAt = 0; typingAttr = null;
    }

    private static void Diff(string a, string b, Edit e)
    {
        int p = a.AsSpan().CommonPrefixLength(b.AsSpan());
        int max = Math.Min(a.Length, b.Length) - p, s = 0;
        // 뒤에서부터 같은 글자 수: 한 글자씩 보면 큰 글에서 느리니 덩어리로 견주고, 다른 덩어리에서만 글자 단위로 본다
        while (s < max)
        {
            int n = Math.Min(512, max - s);
            var sa = a.AsSpan(a.Length - s - n, n); var sb = b.AsSpan(b.Length - s - n, n);
            if (sa.SequenceEqual(sb)) { s += n; continue; }
            for (int k = n - 1; k >= 0 && sa[k] == sb[k]; k--) s++;
            break;
        }
        e.At = p; e.Old = a.Substring(p, a.Length - p - s); e.New = b.Substring(p, b.Length - p - s);
    }

    /// <summary>떠 둔 전체 서식 구간에서 [at, at+len)만 잘라 낸다.</summary>
    private static List<(int Len, Attr A)> RunSlice(List<(int Len, Attr A)> all, int at, int len)
    {
        var res = new List<(int, Attr)>();
        int pos = 0;
        foreach (var (l, a) in all)
        {
            int s = Math.Max(at, pos), e = Math.Min(at + len, pos + l);
            if (e > s) res.Add((e - s, a));
            pos += l;
            if (pos >= at + len) break;
        }
        return res;
    }

    /// <summary>글이 바뀐 것을 되돌리기 기록에 남긴다(조합 중에는 부르지 않는다).</summary>
    private void RecordEdit()
    {
        long now = Environment.TickCount64;
        if (openEdit == null || now - lastEdit > UndoGroupMs)
        {
            groupBase = committedText; groupBaseRuns = committedRuns;
            openEdit = new Edit { CaretBefore = committedCaret };
            undo.Add(openEdit);
            if (undo.Count > 100) undo.RemoveAt(0);
            redo.Clear();
        }
        lastEdit = now;
        Diff(groupBase, Doc.Text, openEdit);
        openEdit.OldRuns = RunSlice(groupBaseRuns, openEdit.At, openEdit.Old.Length);
        openEdit.NewRuns = Doc.Runs.Snapshot(openEdit.At, openEdit.New.Length);
        openEdit.CaretAfter = caret;
        committedText = Doc.Text; committedCaret = caret;
        committedRuns = Doc.Runs.Snapshot(0, Doc.Length);
    }

    public void Undo()
    {
        if (ReadOnly || undo.Count == 0) return;
        CommitComposition();
        var e = undo[^1];
        if (e.FormatOnly) { Doc.SetRegion(e.At, e.FmtLen, e.OldRuns); }
        else
        {
            if (!Matches(e.At, e.New)) { undo.Clear(); redo.Clear(); return; }
            Doc.Replace(e.At, e.New.Length, e.Old);
            Doc.SetRegion(e.At, e.Old.Length, e.OldRuns);
        }
        undo.RemoveAt(undo.Count - 1);
        redo.Add(e);
        AfterRestore(e.FormatOnly ? e.CaretBefore : e.At + e.Old.Length); // 되돌린 글의 끝에 커서(기억해 둔 커서는 다른 곳을 눌러 쓴 뒤면 엉뚱한 자리라 화면이 맨 아래로 튄다)
    }

    public void Redo()
    {
        if (ReadOnly || redo.Count == 0) return;
        CommitComposition();
        var e = redo[^1];
        if (e.FormatOnly) { Doc.SetRegion(e.At, e.FmtLen, e.NewRuns); }
        else
        {
            if (!Matches(e.At, e.Old)) { undo.Clear(); redo.Clear(); return; }
            Doc.Replace(e.At, e.Old.Length, e.New);
            Doc.SetRegion(e.At, e.New.Length, e.NewRuns);
        }
        redo.RemoveAt(redo.Count - 1);
        undo.Add(e);
        AfterRestore(e.FormatOnly ? e.CaretAfter : e.At + e.New.Length); // 다시 넣은 글의 끝에 커서
    }

    private bool Matches(int at, string part) => at >= 0 && at + part.Length <= Doc.Length && string.CompareOrdinal(Doc.Text, at, part, 0, part.Length) == 0;

    private void AfterRestore(int caretAt)
    {
        openEdit = null; lastEdit = 0; typingAttr = null;
        committedText = Doc.Text; groupBase = committedText;
        committedRuns = Doc.Runs.Snapshot(0, Doc.Length); groupBaseRuns = committedRuns;
        int c = Math.Clamp(caretAt, 0, Doc.Length);
        caret = anchor = c; preferPrev = false; preferredX = -1; committedCaret = c;
        Changed();
    }

    // ───────── 글자 서식 ─────────

    /// <summary>선택이 없을 때 서식을 켜거나 끄면 그 뒤에 치는 글에 적용된다(커서를 옮기면 풀린다).</summary>
    private Attr? typingAttr;

    /// <summary>커서(또는 선택 맨 앞 글자)의 서식 — 서식 단추의 켜짐 표시에 쓴다.</summary>
    public Attr CurrentAttr => typingAttr ?? (SelLength > 0 ? Doc.Runs.AttrAt(SelStart) : Doc.Runs.Inherit(caret));

    /// <summary>선택한 글(없으면 이어 칠 글)의 서식을 f로 바꾼다. 되돌리기 한 단계로 기록한다.</summary>
    public void ApplyAttr(Func<Attr, Attr> f)
    {
        if (ReadOnly) return;
        CommitComposition();
        if (SelLength == 0) { typingAttr = f(typingAttr ?? Doc.Runs.Inherit(caret)); Changed(); return; }
        int at = SelStart, len = SelLength;
        var before = Doc.Runs.Snapshot(at, len);
        Doc.ApplyFormat(at, len, f);
        var after = Doc.Runs.Snapshot(at, len);
        if (before.SequenceEqual(after)) { Changed(); return; }
        undo.Add(new Edit { At = at, FormatOnly = true, FmtLen = len, OldRuns = before, NewRuns = after, CaretBefore = caret, CaretAfter = caret });
        if (undo.Count > 100) undo.RemoveAt(0);
        redo.Clear();
        openEdit = null; lastEdit = 0;
        committedText = Doc.Text; groupBase = committedText;
        committedRuns = Doc.Runs.Snapshot(0, Doc.Length); groupBaseRuns = committedRuns;
        Changed();
    }

    private bool SelAll(Func<Attr, bool> pred) => SelLength > 0 ? Doc.Runs.All(SelStart, SelLength, pred) : pred(typingAttr ?? Doc.Runs.Inherit(caret));

    public void ToggleBold() { bool on = !SelAll(a => a.Bold); ApplyAttr(a => a with { Bold = on }); }
    public void ToggleItalic() { bool on = !SelAll(a => a.Italic); ApplyAttr(a => a with { Italic = on }); }
    public void ToggleUnderline() { bool on = !SelAll(a => a.Underline); ApplyAttr(a => a with { Underline = on }); }
    public void ToggleStrike() { bool on = !SelAll(a => a.Strike); ApplyAttr(a => a with { Strike = on }); }
    /// <summary>글자색을 바꾼다(색 없음 = 기본색으로).</summary>
    public void SetColor(Color? c) { int v = c is { } cc ? cc.ToArgb() : 0; ApplyAttr(a => a with { Color = v }); }

    // ───────── 서식 보관본(.rtf) ─────────

    /// <summary>RTF를 읽어 서식을 입힌다. RTF의 글이 지금 글과 같을 때만 쓰고(원고가 우선), 아니면 false.</summary>
    public bool LoadRtf(string rtf)
    {
        var r = EngineRtf.Read(rtf, InkColor.ToArgb());
        if (r == null) return false;
        var (t, runs) = r.Value;
        string cur = Doc.Text;
        if (t != cur)
        {
            // RTF의 끝 문단 끝(\par)이 글 끝에 줄바꿈을 하나 더 만드는 경우가 있다
            if (t.Length == cur.Length + 1 && t.EndsWith('\n') && t.AsSpan(0, cur.Length).SequenceEqual(cur))
            {
                var cut = new FormatRuns(cur.Length);
                int pos = 0;
                foreach (var (l, a) in runs.All()) { int e = Math.Min(pos + l, cur.Length); if (e > pos && !a.IsDefault) cut.Apply(pos, e - pos, _ => a); pos += l; }
                runs = cut;
            }
            else return false;
        }
        Doc.SetRuns(runs);
        ResetUndo();
        UpdateScroll(); Invalidate();
        return true;
    }

    /// <summary>서식을 RTF로 내보낸다(서식이 없으면 빈 문자열).</summary>
    public string ExportRtf() => EngineRtf.Write(Doc.Text, Doc.Runs, Doc.Font, Doc.SizePt, InkColor.ToArgb());


    // ───────── 글 고치기 ─────────

    /// <summary>글이 바뀐 뒤의 뒷정리(쪽 수가 바뀌었을 수 있으니 스크롤 범위 · 커서 보이기 · 다시 그리기).</summary>
    private void Changed()
    {
        UpdateScroll();
        EnsureCaretVisible();
        caretOn = true; blink.Stop(); blink.Start();
        DocChanged?.Invoke(this, EventArgs.Empty);
        if (!ReferenceEquals(lastTextRef, Doc.Text)) { lastTextRef = Doc.Text; OnTextChanged(EventArgs.Empty); } // 글이 바뀌었을 때만 TextChanged
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    /// <summary>[at, at+rem)을 ins로 바꾸고 커서를 그 뒤에 둔다. 되돌리기에 기록한다.</summary>
    public void ReplaceRange(int at, int rem, string ins)
    {
        if (ReadOnly) return;
        pendingAt = -1; pendingLen = 0; // 확정 대기 중이던 조합 글자는 이 편집의 기록에 함께 들어간다
        Doc.Replace(at, rem, ins, typingAttr);
        caret = anchor = Math.Clamp(at + ins.Length, 0, Doc.Length);
        preferPrev = false; preferredX = -1;
        RecordEdit();
        Changed();
    }

    /// <summary>선택한 글을 ins로 바꾼다(선택이 없으면 커서 자리에 넣는다).</summary>
    public void InsertText(string ins)
    {
        if (ReadOnly) return;
        CommitComposition();
        ReplaceRange(SelStart, SelLength, ins.Replace("\r\n", "\n").Replace('\r', '\n'));
    }

    public void DeleteSelection() { if (!ReadOnly && SelLength > 0) { CommitComposition(); ReplaceRange(SelStart, SelLength, ""); } }

    /// <summary>Backspace: 선택이 있으면 선택을, 없으면 앞 글자(Ctrl이면 앞 낱말)를 지운다.</summary>
    public void Backspace(bool word)
    {
        if (ReadOnly) return;
        if (SelLength > 0) { DeleteSelection(); return; }
        if (caret == 0) return;
        int to = word ? Doc.Word(caret, -1) : Doc.Left(caret);
        ReplaceRange(to, caret - to, "");
    }

    public void DeleteForward(bool word)
    {
        if (ReadOnly) return;
        if (SelLength > 0) { DeleteSelection(); return; }
        if (caret >= Doc.Length) return;
        int to = word ? Doc.Word(caret, +1) : Doc.Right(caret);
        ReplaceRange(caret, to - caret, "");
    }

    public void Cut()
    {
        if (ReadOnly || SelLength == 0) return;
        try { Clipboard.SetText(SelectedText.Replace("\n", "\r\n")); } catch { return; } // 복사하지 못했으면 지우지 않는다(글을 잃지 않게)
        DeleteSelection();
    }

    public void Paste()
    {
        if (ReadOnly) return;
        string? t = null;
        try { if (Clipboard.ContainsText()) t = Clipboard.GetText(); } catch { }
        if (!string.IsNullOrEmpty(t)) InsertText(t);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (ReadOnly || e.Handled) return;
        char c = e.KeyChar;
        if (c == '\r') { if (!QuickEnter()) InsertText("\n"); e.Handled = true; return; } // 빠른 따옴표: 닫는 따옴표 앞의 Enter는 따옴표를 넘는다
        if (c == '\t') { InsertText("\t"); e.Handled = true; return; }
        if (char.IsControl(c)) return;
        if (QuickQuote(c)) { e.Handled = true; return; } // 빠른 따옴표
        InsertText(c.ToString());
        e.Handled = true;
    }

    // 편집 키는 OnKeyDown(EngineView.cs)에서 처리한 뒤 여기서 이어받는다
    private bool EditKey(KeyEventArgs e)
    {
        bool ctrl = e.Control, shift = e.Shift;
        switch (e.KeyCode)
        {
            case Keys.Back: Backspace(ctrl); return true;
            case Keys.Delete: if (shift && !ctrl) Cut(); else DeleteForward(ctrl); return true;
            case Keys.X when ctrl: Cut(); return true;
            case Keys.V when ctrl: Paste(); return true;
            case Keys.Insert when shift: Paste(); return true;
            case Keys.F when ctrl: ShowFind(false); return true;
            case Keys.H when ctrl: ShowFind(true); return true;
            case Keys.F3: if (LastFind.Length > 0) FindNext(LastFind, LastCase, !shift); return true;
            case Keys.B when ctrl: ToggleBold(); return true;
            case Keys.I when ctrl: ToggleItalic(); return true;
            case Keys.U when ctrl: ToggleUnderline(); return true;
            case Keys.Z when ctrl && !shift: Undo(); return true;
            case Keys.Y when ctrl: Redo(); return true;
            case Keys.Z when ctrl && shift: Redo(); return true;
        }
        return false;
    }

    // ───────── 한글 조합 (IMM32) ─────────

    private int compAt, compLen;     // 조합 중인 글자가 문서에서 차지하는 구간
    private bool composing;
    public bool IsComposing => composing;

    private const int WM_IME_STARTCOMPOSITION = 0x010D, WM_IME_ENDCOMPOSITION = 0x010E, WM_IME_COMPOSITION = 0x010F, WM_IME_SETCONTEXT = 0x0281, WM_IME_NOTIFY = 0x0282;
    private const int GCS_COMPSTR = 0x0008, GCS_CURSORPOS = 0x0080, GCS_RESULTSTR = 0x0800;
    private const int CFS_POINT = 0x0002, CFS_CANDIDATEPOS = 0x0040, ISC_SHOWUICOMPOSITIONWINDOW = unchecked((int)0x80000000);
    private const int NI_COMPOSITIONSTR = 0x0015, CPS_COMPLETE = 0x0001;

    [StructLayout(LayoutKind.Sequential)] private struct COMPOSITIONFORM { public int dwStyle; public int x, y; public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)] private struct CANDIDATEFORM { public int dwIndex, dwStyle; public int x, y; public int l, t, r, b; }
    [DllImport("imm32.dll")] private static extern IntPtr ImmGetContext(IntPtr hwnd);
    [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(IntPtr hwnd, IntPtr himc);
    [DllImport("imm32.dll", CharSet = CharSet.Unicode)] private static extern int ImmGetCompositionStringW(IntPtr himc, int index, byte[]? buf, int len);
    [DllImport("imm32.dll")] private static extern bool ImmNotifyIME(IntPtr himc, int action, int index, int value);
    [DllImport("imm32.dll")] private static extern bool ImmSetCompositionWindow(IntPtr himc, ref COMPOSITIONFORM cf);
    [DllImport("imm32.dll")] private static extern bool ImmSetCandidateWindow(IntPtr himc, ref CANDIDATEFORM cf);

    private string ImeString(IntPtr himc, int which)
    {
        int bytes = ImmGetCompositionStringW(himc, which, null, 0);
        if (bytes <= 0) return "";
        var buf = new byte[bytes];
        ImmGetCompositionStringW(himc, which, buf, bytes);
        return System.Text.Encoding.Unicode.GetString(buf, 0, bytes);
    }

    /// <summary>입력 문제를 찾기 위한 기록(시험 창에서만 켠다): 글자 · 키 · 입력기 메시지와 그때의 조합 구간 · 커서.</summary>
    public bool LogInput { get; set; }
    private void LogMsg(ref Message m)
    {
        string? what = m.Msg switch
        {
            0x0100 => $"WM_KEYDOWN vk=0x{(int)m.WParam:X}",
            0x0102 => $"WM_CHAR '{(char)(int)m.WParam}' (U+{(int)m.WParam:X4})",
            0x0286 => $"WM_IME_CHAR '{(char)(int)m.WParam}' (U+{(int)m.WParam:X4})",
            WM_IME_STARTCOMPOSITION => "WM_IME_STARTCOMPOSITION",
            WM_IME_ENDCOMPOSITION => "WM_IME_ENDCOMPOSITION",
            WM_IME_COMPOSITION => $"WM_IME_COMPOSITION flags=0x{(int)m.LParam:X}",
            _ => null,
        };
        if (what == null) return;
        EngineLog.Write($"[엔진 입력] {what} | 문서 {Doc.Length}자, 커서 {caret}, 조합 {(composing ? $"{compAt}+{compLen}" : "없음")}", null);
    }

    protected override void WndProc(ref Message m)
    {
        if (LogInput) LogMsg(ref m);
        switch (m.Msg)
        {
            case WM_IME_SETCONTEXT:
                // 입력기가 자기 조합 창을 따로 그리지 않게 한다(조합 중인 글자는 문서 안에 우리가 그린다)
                m.LParam = (IntPtr)((int)m.LParam & ~ISC_SHOWUICOMPOSITIONWINDOW);
                break;
            case WM_IME_STARTCOMPOSITION:
                if (!ReadOnly) ImeStart();
                m.Result = IntPtr.Zero; return;
            case WM_IME_COMPOSITION:
                {
                    if (ReadOnly) { m.Result = IntPtr.Zero; return; }
                    int flags = (int)m.LParam;
                    IntPtr himc = ImmGetContext(Handle);
                    if (himc == IntPtr.Zero) break;
                    try
                    {
                        string result = (flags & GCS_RESULTSTR) != 0 ? ImeString(himc, GCS_RESULTSTR) : "";
                        string comp = (flags & GCS_COMPSTR) != 0 ? ImeString(himc, GCS_COMPSTR) : (flags & GCS_RESULTSTR) != 0 ? "" : null!;
                        int curPos = (flags & GCS_CURSORPOS) != 0 ? ImmGetCompositionStringW(himc, GCS_CURSORPOS, null, 0) & 0xFFFF : -1;
                        if (LogInput) EngineLog.Write($"[엔진 입력]   → 확정 \"{result}\", 조합 \"{comp}\", 조합 커서 {curPos}", null);
                        ImeCompose(result, comp, curPos);
                        PlaceImeWindow(himc);
                    }
                    finally { ImmReleaseContext(Handle, himc); }
                    m.Result = IntPtr.Zero; // 기본 처리를 하면 결과 글자가 WM_CHAR로 또 들어오니 여기서 끝낸다
                    return;
                }
            case WM_IME_ENDCOMPOSITION:
                ImeEnd(deferResult: true);
                if (pendingLen > 0 && IsHandleCreated) BeginInvoke(new Action(FinalizePending)); // 확정 글자가 곧 오지 않으면 그대로 확정
                m.Result = IntPtr.Zero; return;
        }
        base.WndProc(ref m);
    }

    /// <summary>입력기의 조합 창 · 후보 창을 커서 자리로 옮긴다.</summary>
    private void PlaceImeWindow(IntPtr himc)
    {
        try
        {
            var c = Doc.CaretPos(caret, preferPrev);
            var o = PageOrigin(c.Page);
            float scale = Scale;
            int px = (int)((o.X + c.X) * scale - sx), py = (int)((o.Y + c.Y + c.H) * scale - sy);
            var cf = new COMPOSITIONFORM { dwStyle = CFS_POINT, x = px, y = py };
            ImmSetCompositionWindow(himc, ref cf);
            var cd = new CANDIDATEFORM { dwIndex = 0, dwStyle = CFS_CANDIDATEPOS, x = px, y = py };
            ImmSetCandidateWindow(himc, ref cd);
        }
        catch { }
    }

    // 아래 셋은 시험에서도 직접 부른다(입력기를 흉내낼 수 없으므로 같은 순서로 부른다)

    /// <summary>조합 시작: 선택이 있으면 먼저 지우고 그 자리에서 조합을 시작한다.</summary>
    internal void ImeStart()
    {
        if (ReadOnly) return;
        FinalizePending(); // 이전 조합의 끝에서 확정 글자를 기다리던 것이 있으면 그대로 확정한다
        if (SelLength > 0) { Doc.Replace(SelStart, SelLength, ""); caret = anchor = Math.Min(caret, anchor); }
        composing = true; compAt = caret; compLen = 0;
    }

    /// <summary>입력기가 보낸 확정 글자(result)와 새 조합 글자(comp; null이면 바뀌지 않음)를 반영한다.</summary>
    internal void ImeCompose(string result, string? comp, int cursor = -1)
    {
        if (ReadOnly) return;
        if (!composing)
        {
            if (pendingLen > 0 && pendingAt >= 0)
            {
                // 입력기가 "조합 끝"을 먼저 보내고 확정 글자를 그 뒤에 보냈다(스페이스로 끝낼 때) → 남아 있던 조합 글자 자리에서 확정 글자로 바꾼다
                composing = true; compAt = pendingAt; compLen = pendingLen; pendingAt = -1; pendingLen = 0;
            }
            else ImeStart();
        }
        if (result.Length > 0)
        {
            Doc.Replace(compAt, compLen, result, typingAttr);          // 조합 중이던 글자를 확정 글자로
            compAt += result.Length; compLen = 0;
            caret = anchor = compAt; preferPrev = false; preferredX = -1;
            RecordEdit();                                  // 확정된 때 한 번 기록
        }
        if (comp != null && (comp.Length != compLen || !string.Equals(Doc.Text.Substring(compAt, compLen), comp)))
        {
            Doc.Replace(compAt, compLen, comp, typingAttr);
            compLen = comp.Length;
            int cp = cursor >= 0 ? Math.Min(cursor, comp.Length) : comp.Length;
            caret = anchor = compAt + cp; preferPrev = false;
        }
        Changed();
    }

    // 입력기는 스페이스 · 엔터로 글자를 끝낼 때 "조합 끝(END)" 뒤에 "확정 글자(RESULT)"를 보낸다(순서가 거꾸로다).
    // 그래서 END에서 남은 조합 글자를 바로 확정해 버리면 뒤이어 오는 확정 글자가 한 번 더 들어가 "를를"처럼 두 번 적힌다.
    // → END에서는 남은 글자를 "확정 대기"로만 두고, 곧이어 확정 글자가 오면 그 자리에서 바꾸고, 안 오면 그대로 확정한다.
    private int pendingAt = -1, pendingLen;

    /// <summary>확정 대기 중인 조합 글자를 그대로 확정한다(되돌리기에 기록).</summary>
    private void FinalizePending()
    {
        if (pendingLen > 0) { RecordEdit(); }
        pendingAt = -1; pendingLen = 0;
    }

    /// <summary>조합 끝. deferResult가 참이면(입력기 메시지) 남은 글자는 확정 글자를 기다리고, 아니면 그대로 확정한다.</summary>
    internal void ImeEnd(bool deferResult = false)
    {
        if (!composing) { if (!deferResult) FinalizePending(); return; }
        if (compLen > 0) { pendingAt = compAt; pendingLen = compLen; caret = anchor = compAt + compLen; }
        composing = false; compLen = 0; compAt = caret;
        if (!deferResult) FinalizePending();
        Changed();
    }

    /// <summary>조합 중인 글자를 지금 모습 그대로 확정하고 조합을 끝낸다(마우스 · 화살표 · 되돌리기 같은 다른 동작 전에 부른다).</summary>
    public void CommitComposition()
    {
        if (!composing) { FinalizePending(); return; }
        IntPtr himc = IsHandleCreated ? ImmGetContext(Handle) : IntPtr.Zero;
        if (himc != IntPtr.Zero)
        {
            try { ImmNotifyIME(himc, NI_COMPOSITIONSTR, CPS_COMPLETE, 0); } finally { ImmReleaseContext(Handle, himc); }
        }
        ImeEnd(); // (입력기가 확정 신호를 보내면 위에서 이미 반영되고, 아니면 여기서 확정한다)
    }
}
