#pragma warning disable WFO1000
namespace Cafeum;

/// <summary>
/// 쪽 나눠 쓰기의 "여러 쪽에 걸친 선택". 한 쪽 안의 선택은 글 상자가 알아서 하고, 쪽을 넘는 선택만 여기서 관리한다(기준점 selA · 움직이는 끝 selB, 글 전체 번호).
/// 선택 표시는 쪽마다 그 쪽에 걸린 부분을 글 상자의 선택으로 칠해서 보인다. 끌기 · Ctrl+A · Shift+방향키로 만들고,
/// 복사 · 잘라내기 · 붙여넣기 · 지우기 · 글자 치기(덮어쓰기)를 받는다.
/// </summary>
internal sealed partial class PagedEditor
{
    private bool multi, dragging, applyingSel;
    private int selA, selB, dragAnchor;
    private int Lo => Math.Min(selA, selB);
    private int Hi => Math.Max(selA, selB);

    private void HookSelection(PageLockTextBox b)
    {
        b.MouseDown += OnPageMouseDown;
        b.MouseMove += OnPageMouseMove;
        b.MouseUp += (_, _) => dragging = false;
        b.KeyPress += OnPageKeyPress;
    }

    // ───────── 마우스 ─────────

    private void OnPageMouseDown(object? s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var b = (PageLockTextBox)s!;
        int i = pages.IndexOf(b);
        if (i < 0) return;
        bool shift = (ModifierKeys & Keys.Shift) != 0;
        int oldAnchor = multi ? selA : GlobalCaret();
        if (multi) ClearMulti();
        dragging = true;
        int at = PageStart(i) + b.GetCharIndexFromPosition(e.Location);
        dragAnchor = shift ? oldAnchor : at;
        if (shift) SetMulti(dragAnchor, at);
    }

    private void OnPageMouseMove(object? s, MouseEventArgs e)
    {
        if (!dragging || (e.Button & MouseButtons.Left) == 0) return;
        var pt = PointToClient(Cursor.Position);
        if (pt.Y < S(30)) ScrollTo(pos - S(30)); else if (pt.Y > Height - S(30)) ScrollTo(pos + S(30));
        var (q, local) = HitPage(pt);
        if (!multi && q == pages.IndexOf((PageLockTextBox)s!)) return; // 같은 쪽 안이면 글 상자가 알아서
        SetMulti(dragAnchor, PageStart(q) + local);
    }

    /// <summary>점 pt(이 컨트롤 기준)에 가장 가까운 쪽과, 그 쪽 안의 글자 번호.</summary>
    private (int Page, int Local) HitPage(Point pt)
    {
        int best = 0; long bd = long.MaxValue;
        for (int i = 0; i < pages.Count; i++)
        {
            var r = pages[i].Bounds;
            long dx = pt.X < r.Left ? r.Left - pt.X : pt.X > r.Right ? pt.X - r.Right : 0;
            long dy = pt.Y < r.Top ? r.Top - pt.Y : pt.Y > r.Bottom ? pt.Y - r.Bottom : 0;
            long d = dx * dx + dy * dy;
            if (d < bd) { bd = d; best = i; }
        }
        var p = pages[best];
        var lp = new Point(Math.Clamp(pt.X - p.Left, 0, Math.Max(0, p.Width - 1)), Math.Clamp(pt.Y - p.Top, 0, Math.Max(0, p.Height - 1)));
        return (best, Math.Clamp(p.GetCharIndexFromPosition(lp), 0, p.TextLength));
    }

    // ───────── 선택 만들기 · 지우기 ─────────

    /// <summary>기준점 a에서 끝 b까지를 선택한다. 한 쪽 안이면 글 상자 선택, 쪽을 넘으면 쪽마다 걸린 부분을 칠한다.</summary>
    private void SetMulti(int a, int b)
    {
        int n = TextLength;
        selA = Math.Clamp(a, 0, n); selB = Math.Clamp(b, 0, n);
        int lo = Lo, hi = Hi, off = 0;
        var hit = new List<(PageLockTextBox P, int At, int Len)>();
        foreach (var p in pages)
        {
            int len = p.CachedLength, s = Math.Max(lo, off), e = Math.Min(hi, off + len);
            if (e > s) hit.Add((p, s - off, e - s));
            off += len;
        }
        multi = hit.Count >= 2;
        applyingSel = true;
        try
        {
            if (hit.Count == 1) EnsureLive(hit[0].P); // 한 쪽 안의 선택은 그 쪽 상자가 보여 준다
            foreach (var p in pages)
            {
                if (!p.Visible) continue; // 창이 없는 쪽은 보이게 될 때 칠한다(ApplyMultiTo)
                var h = hit.FirstOrDefault(x => ReferenceEquals(x.P, p));
                if (h.P != null) p.Select(h.At, h.Len);
                else if (p.SelectionLength > 0) p.Select(p.SelectionStart, 0);
            }
        }
        finally { applyingSel = false; }
        active = pages[Locate(selB).Page];
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>쪽에 걸친 선택이 있는데 이 쪽이 이제야 보이게 됐다: 이 쪽 몫을 칠한다.</summary>
    private void ApplyMultiTo(PageLockTextBox p)
    {
        if (!multi) return;
        int off = 0;
        foreach (var q in pages) { if (ReferenceEquals(q, p)) break; off += q.CachedLength; }
        int len = p.CachedLength, s = Math.Max(Lo, off), e = Math.Min(Hi, off + len);
        if (e <= s) return;
        bool was = applyingSel; applyingSel = true;
        try { p.Select(s - off, e - s); } finally { applyingSel = was; }
    }

    private void ClearMulti()
    {
        multi = false;
        applyingSel = true;
        try { foreach (var p in pages) if (p.Visible && p.SelectionLength > 0) p.Select(p.SelectionStart, 0); }
        finally { applyingSel = false; }
    }

    private void CollapseTo(int g)
    {
        ClearMulti();
        var (i, loc) = Locate(Math.Clamp(g, 0, TextLength));
        pages[i].Select(loc, 0);
        active = pages[i];
        pages[i].Focus();
        EnsureCaretVisible(false);
    }

    private string MultiText() => Text.Substring(Lo, Hi - Lo);

    /// <summary>쪽에 걸친 선택을 지우고 커서를 그 자리에 둔다. 쪽 나눔은 한 번에 맞춘다.</summary>
    private void DeleteMulti(bool record = true)
    {
        if (!multi || readOnly) return;
        int lo = Lo, hi = Hi;
        multi = false;
        var spans = new List<(int Page, int At, int Len)>();
        int off = 0;
        for (int i = 0; i < pages.Count; i++)
        {
            int len = pages[i].CachedLength, s = Math.Max(lo, off), e = Math.Min(hi, off + len);
            if (e > s) spans.Add((i, s - off, e - s));
            off += len;
        }
        if (spans.Count == 0) return;
        reflowing = true;
        try
        {
            for (int k = spans.Count - 1; k >= 0; k--)
            {
                var (pi, at, len) = spans[k];
                CutRange(pages[pi], at, len);
            }
        }
        finally { reflowing = false; }
        ClearMulti();
        var (ci, cl) = Locate(lo);
        applyingSel = true;
        EnsureLive(pages[ci]);
        try { pages[ci].Select(cl, 0); } finally { applyingSel = false; }
        active = pages[ci];
        pages[ci].Focus();
        Reflow(spans[0].Page);
        if (record) { RecordEdit(); TextChanged?.Invoke(this, EventArgs.Empty); }
    }

    // ───────── 키 ─────────

    private void OnPageKeyPress(object? s, KeyPressEventArgs e)
    {
        if (!multi || readOnly) return;
        if (char.IsControl(e.KeyChar) && e.KeyChar != '\r' && e.KeyChar != '\t') return;
        e.Handled = true;
        string ins = e.KeyChar == '\r' ? "\n" : e.KeyChar.ToString();
        DeleteMulti(record: false); // 글자를 넣는 쪽에서 한 번에 기록한다
        Cur.SelectedText = ins;
    }

    /// <summary>선택한 글을 클립보드에 넣는다. 다른 프로그램이 클립보드를 잡고 있어 못 넣으면 false.</summary>
    private bool TryCopyMulti()
    {
        try { Clipboard.SetText(MultiText().Replace("\n", "\r\n")); return true; }
        catch (Exception ex) { AppLog.Write("클립보드에 복사하지 못했어요", ex); return false; }
    }

    private static string? TryPasteText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText().Replace("\r\n", "\n") : null; }
        catch { return null; }
    }

    /// <summary>쪽에 걸친 선택이 있을 때의 키. 처리했으면 true.</summary>
    private bool HandleMultiKey(KeyEventArgs e)
    {
        void Done() { e.Handled = true; e.SuppressKeyPress = true; }
        bool ctrl = e.Control && !e.Alt, shift = e.Shift;
        switch (e.KeyCode)
        {
            case Keys.C when ctrl && !shift: TryCopyMulti(); Done(); return true;
            case Keys.X when ctrl && !shift:
                if (readOnly) { Done(); return true; }
                if (TryCopyMulti()) DeleteMulti(); // 복사하지 못했으면 지우지 않는다(글을 잃지 않게)
                Done(); return true;
            case Keys.V when ctrl && !shift:
                if (!readOnly && TryPasteText() is { } t) { DeleteMulti(record: t.Length == 0); Cur.SelectedText = t; }
                Done(); return true;
            case Keys.Back or Keys.Delete when !e.Control && !e.Alt && !e.Shift: DeleteMulti(); Done(); return true;
            case Keys.Escape: CollapseTo(selB); Done(); return true;
            case Keys.Left or Keys.Up when !e.Control && !e.Alt && !shift: CollapseTo(Lo); Done(); return true;
            case Keys.Right or Keys.Down when !e.Control && !e.Alt && !shift: CollapseTo(Hi); Done(); return true;
            case Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown when !e.Control && !e.Alt && !shift: CollapseTo(selB); Done(); return true;
            case Keys.Left when shift && !e.Control: SetMulti(selA, selB - 1); Done(); return true;
            case Keys.Right when shift && !e.Control: SetMulti(selA, selB + 1); Done(); return true;
            case Keys.Up when shift && !e.Control: SetMulti(selA, LineStep(selB, -1)); Done(); return true;
            case Keys.Down when shift && !e.Control: SetMulti(selA, LineStep(selB, +1)); Done(); return true;
        }
        return false;
    }

    /// <summary>글 번호 g에서 한 줄 위(−1) 또는 아래(+1)의 같은 가로 자리 번호. 쪽 끝이면 이웃 쪽으로 넘어간다.</summary>
    private int LineStep(int g, int dir)
    {
        var (i, loc) = Locate(Math.Clamp(g, 0, TextLength));
        var p = pages[i]; EnsureLive(p);
        int at = Math.Min(loc, p.TextLength);
        int x = p.GetPositionFromCharIndex(at).X;
        int line = p.GetLineFromCharIndex(at), count = LineCount(p);
        if (dir < 0)
        {
            if (line > 0) return PageStart(i) + p.GetCharIndexFromPosition(new Point(x, LineTop(p, line - 1) + 1));
            if (i == 0) return 0;
            var pv = pages[i - 1]; EnsureLive(pv); int c = LineCount(pv);
            return PageStart(i - 1) + pv.GetCharIndexFromPosition(new Point(x, LineTop(pv, Math.Max(0, c - 1)) + 1));
        }
        if (line < count - 1) return PageStart(i) + p.GetCharIndexFromPosition(new Point(x, LineTop(p, line + 1) + 1));
        if (i == pages.Count - 1) return TextLength;
        var nx = pages[i + 1]; EnsureLive(nx);
        return PageStart(i + 1) + nx.GetCharIndexFromPosition(new Point(x, nx.GetPositionFromCharIndex(0).Y + 1));
    }

    // ───────── 글 상자처럼 보이는 겉모습(선택) ─────────

    public void Select(int start, int length)
    {
        int n = TextLength;
        start = Math.Clamp(start, 0, n);
        if (length > 0) { SetMulti(start, Math.Min(n, start + length)); return; }
        ClearMulti();
        var (i, loc) = Locate(start);
        EnsureLive(pages[i]);
        pages[i].Select(loc, 0);
        active = pages[i];
    }

    public int SelectionStart { get => multi ? Lo : GlobalCaret(); set => Select(value, 0); }
    public int SelectionLength { get => multi ? Hi - Lo : Cur.SelectionLength; set { if (multi) SetMulti(Lo, Lo + Math.Max(0, value)); else Cur.SelectionLength = value; } }
    public string SelectedText
    {
        get => multi ? MultiText() : Cur.SelectedText;
        set { if (multi) DeleteMulti(record: string.IsNullOrEmpty(value)); Cur.SelectedText = value; }
    }
}
