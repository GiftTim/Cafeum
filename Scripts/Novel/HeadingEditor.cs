using System.Runtime.InteropServices;
using System.Text;

namespace Cafeum;

/// <summary>
/// 위키 본문 편집기(Muvel처럼 제목이 바로 제목으로 보이는 글 상자).
/// 줄 맨 앞에서 "## " · "### " · "#### "를 치면 그 표시가 사라지고 줄이 항목(큰 제목) · 부항목 · 세부항목(작은 제목)으로 바뀐다.
/// 항목 왼쪽 여백에는 "1." · "1.1" · "1.1.1" 번호가 흐리게 붙는다 — 글자가 아니라 그려 넣은 것이라 지워지거나 겹치지 않고,
/// 항목을 넣고 빼면 저절로 다시 매겨진다. 이 상자가 읽고 내놓는 글(LoadText · ToText)은 "1. 제목" · "1-1. 제목" · "1-1-1. 제목" 모양이고(화면에 보이는 번호와 달리 파일 번호는 "-"로 잇는다),
/// 파일에 적을 때 .md는 "## 제목" · "### 제목" · "#### 제목"으로, .txt는 이 번호 그대로 바꿔 쓴다(WikiDoc). 제목이 아닌데 "1. 글"처럼 보이는 줄에는 보이지 않는 표시(WikiDoc.ListMark)를 붙여 제목과 구분한다.
/// 제목 줄 끝에서 Enter를 치면 다음 줄은 보통 글, 제목 줄 맨 앞에서 Backspace를 치면 보통 줄로 돌아간다.
/// 어느 줄이 제목인지는 커서를 움직이지 않고(TOM의 ITextRange로) 읽는다 — 한글을 조합하는 도중에 커서를 옮기면 글자가 깨진다.
/// </summary>
internal sealed class HeadingEditor : RichTextBox
{
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref Point lParam);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, out IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    private const int WM_PAINT = 0x0F, WM_SETREDRAW = 0x0B, EM_SETRECT = 0xB3, EM_GETSCROLLPOS = 0x4DD, EM_SETSCROLLPOS = 0x4DE, EM_GETOLEINTERFACE = 0x43C;

    private readonly Font normal, h2, h3, h4;
    private bool busy;
    private int columnWidth = 760;
    private dynamic? tom; // ITextDocument
    /// <summary>지금 글의 항목들(깊이, 화면에 보이는 번호 "1." · "1.1" · "1.1.1", 이 상자 안 위치, 제목, 파일에 적는 번호 "1." · "1-1." · "1-1-1.").</summary>
    private List<(int Level, string Num, int Offset, string Title, string FileNum)> heads = new();

    /// <summary>사용자가 글을 고쳤다(불러오기 중의 변화는 빼고).</summary>
    public event Action? ContentChanged;
    /// <summary>항목이 바뀌었다(목차를 다시 그리라고). (깊이, "1. 제목", 위치)</summary>
    public event Action<List<(int Level, string Text, int Offset)>>? HeadingsChanged;

    public HeadingEditor()
    {
        BorderStyle = BorderStyle.None;
        DetectUrls = false;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        AcceptsTab = true;
        WordWrap = true;
        HideSelection = false;
        normal = new Font(NovelStore.UiFontFamily, 11f);
        h2 = new Font(NovelStore.UiFontFamily, 16f, FontStyle.Bold);
        h3 = new Font(NovelStore.UiFontFamily, 13f, FontStyle.Bold);
        h4 = new Font(NovelStore.UiFontFamily, 12f, FontStyle.Bold);
        Font = normal;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { normal.Dispose(); h2.Dispose(); h3.Dispose(); h4.Dispose(); }
        base.Dispose(disposing);
    }

    private int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
    private int LevelOf(Font? f) => f == null ? 0 : LevelOf(f.Size, f.Bold);
    private int LevelOf(float size, bool bold) => size >= h2.Size - 0.1f ? 2 : bold && size >= h3.Size - 0.1f ? 3 : bold && size >= h4.Size - 0.1f ? 4 : 0;
    private Font FontFor(int level) => level == 2 ? h2 : level == 3 ? h3 : level == 4 ? h4 : normal;

    /// <summary>제목 줄을 들여 쓰는 폭(px) — 그 앞자리에 번호가 들어간다(번호는 글 칸 왼쪽 끝에 그리고, 본문 글과 같은 줄에 맞춘다).</summary>
    private int IndentFor(int level) => level == 2 ? TextRenderer.MeasureText("00.", h2, Size.Empty, TextFormatFlags.NoPadding).Width + S(12)
        : level == 3 ? TextRenderer.MeasureText("0.00", h3, Size.Empty, TextFormatFlags.NoPadding).Width + S(12)
        : level == 4 ? TextRenderer.MeasureText("0.00.00", h4, Size.Empty, TextFormatFlags.NoPadding).Width + S(12) : 0;

    // ───────── 커서를 건드리지 않고 서식 읽기(TOM) ─────────

    private dynamic? Tom
    {
        get
        {
            if (tom != null || !IsHandleCreated) return tom;
            try
            {
                SendMessage(Handle, EM_GETOLEINTERFACE, IntPtr.Zero, out IntPtr unk);
                if (unk != IntPtr.Zero)
                {
                    try { tom = Marshal.GetObjectForIUnknown(unk); }
                    finally { Marshal.Release(unk); }
                }
            }
            catch { tom = null; }
            return tom;
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (tom != null) { try { Marshal.ReleaseComObject(tom); } catch { } tom = null; }
        base.OnHandleDestroyed(e);
    }

    /// <summary>idx 글자의 제목 깊이(0 = 보통 글). TOM이 없으면 커서를 잠깐 옮겨 읽는다.</summary>
    private int LevelAt(int idx)
    {
        if (idx < 0 || idx >= TextLength) return 0;
        if (Tom is { } doc)
        {
            try
            {
                dynamic font = doc.Range(idx, idx + 1).Font;
                float size = (float)font.Size;
                int bold = (int)font.Bold;
                return LevelOf(size, bold != 0);
            }
            catch { }
        }
        int s = SelectionStart, l = SelectionLength;
        bool was = busy;
        busy = true;
        try { Select(idx, 1); return LevelOf(SelectionFont); }
        finally { Select(s, l); busy = was; }
    }

    /// <summary>항목 목록을 새로 세고 번호를 매긴다. 바뀌었으면 여백을 다시 그리고 HeadingsChanged.</summary>
    private void RecomputeHeads()
    {
        var list = new List<(int, string, int, string, string)>();
        string text = Text;
        int off = 0, major = 0, minor = 0, sub = 0;
        // 깊이별 번호를 올리고 (화면 번호, 파일 번호)를 돌려준다. 위 단계 없이 아래 단계가 먼저 나오면 1로 친다(파일을 다시 읽을 때와 같게).
        (string, string) Number(int level)
        {
            if (level == 2) { major++; minor = 0; sub = 0; return ($"{major}.", $"{major}."); }
            if (major == 0) major = 1;
            if (level == 3) { minor++; sub = 0; return ($"{major}.{minor}", $"{major}-{minor}."); }
            if (minor == 0) minor = 1;
            sub++;
            return ($"{major}.{minor}.{sub}", $"{major}-{minor}-{sub}.");
        }
        foreach (var p in text.Split('\n'))
        {
            if (p.Length == 0 && off == SelectionStart && SelectionLength == 0 && LevelOf(SelectionFont) > 0)
            {
                // 막 "## "를 쳐서 아직 글이 없는 제목 줄: 번호만 먼저 보여 준다(목차 · 저장에서는 빠진다)
                int lv = LevelOf(SelectionFont);
                var (num, fnum) = Number(lv);
                list.Add((lv, num, off, "", fnum));
            }
            else if (p.Trim().Length > 0)
            {
                int level = LevelAt(off);
                if (level > 0)
                {
                    var (num, fnum) = Number(level);
                    list.Add((level, num, off, p.Trim(), fnum));
                }
            }
            off += p.Length + 1;
        }
        bool same = list.Where(h => h.Item4.Length > 0).SequenceEqual(heads.Where(h => h.Title.Length > 0));
        heads = list;
        headsTextLen = text.Length;
        if (IsHandleCreated) Invalidate(new Rectangle(0, 0, Math.Max(1, SideMargin), ClientSize.Height));
        if (!same) HeadingsChanged?.Invoke(heads.Where(h => h.Title.Length > 0).Select(h => (h.Level, $"{h.Num} {h.Title}", h.Offset)).ToList());
    }

    /// <summary>글은 아직 없지만 막 "## "를 쳐서 제목 줄이 된 빈 줄이 있다(번호만 보이는 중).</summary>
    public bool PendingHeading => heads.Any(h => h.Title.Length == 0);

    protected override void OnSelectionChanged(EventArgs e)
    {
        base.OnSelectionChanged(e);
        if (busy || !IsHandleCreated) return;
        bool hasEmpty = heads.Any(h => h.Title.Length == 0);
        int s = SelectionStart;
        bool wantEmpty = SelectionLength == 0 && LineStart(s) == s && LineEnd(s) == s && LevelOf(SelectionFont) > 0;
        if (hasEmpty != wantEmpty || (hasEmpty && heads.First(h => h.Title.Length == 0).Offset != s)) RecomputeHeads();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        if (busy) return;
        RecomputeHeads();
        QueueNormalize();
        ContentChanged?.Invoke();
    }

    private bool normalizeQueued;
    private void QueueNormalize()
    {
        if (normalizeQueued || !IsHandleCreated) return;
        normalizeQueued = true;
        BeginInvoke(() => { normalizeQueued = false; NormalizeParagraphs(); });
    }

    /// <summary>줄마다 제목 깊이에 맞는 들여쓰기 · 위아래 여백으로 바로잡는다. 글을 고치다 문단 서식이 앞 줄에서 넘어오거나 빠져서
    /// (보통 글이 제목처럼 들여 써지고, 제목이 들여쓰기를 잃어 번호가 밖으로 나가는 일) 어긋난 줄만 고친다. 커서는 건드리지 않는다(TOM).</summary>
    private void NormalizeParagraphs()
    {
        if (busy || !IsHandleCreated || Tom is not { } doc) return;
        bool changed = false; // 어긋난 줄을 실제로 고쳤을 때만 다시 그린다(글자마다 전체를 다시 그리면 깜빡인다)
        try
        {
            int off = 0;
            foreach (var line in Text.Split('\n'))
            {
                if (line.Length > 0)
                {
                    int level = LevelAt(off);
                    float want = level == 0 ? 0f : IndentFor(level) * 72f / DeviceDpi; // TOM은 포인트
                    float before = level == 2 ? 14f : level == 3 ? 10f : level == 4 ? 8f : 0f, after = level > 0 ? 9f : 0f;
                    dynamic para = doc.Range(off, off).Para;
                    float cur = (float)para.LeftIndent;
                    bool badIndent = level == 0 ? cur > 2f : Math.Abs(cur - want) > want * 0.4f;
                    if (badIndent) { para.SetIndents(0f, want, -9999999f); changed = true; }
                    if (Math.Abs((float)para.SpaceBefore - before) > 0.5f) { para.SpaceBefore = before; changed = true; }
                    if (Math.Abs((float)para.SpaceAfter - after) > 0.5f) { para.SpaceAfter = after; changed = true; }
                }
                off += line.Length + 1;
            }
        }
        catch (Exception ex) { LogTomFailOnce("제목 줄의 들여쓰기 · 여백을 맞추지 못했어요", ex); }
        if (changed) Invalidate();
    }

    // ───────── 글 칸 폭(가운데 정렬) · 번호 그리기 ─────────

    /// <summary>글이 놓일 칸의 폭(px). 남는 폭은 좌우 여백이 된다(왼쪽 여백에 항목 번호가 들어갈 만큼은 늘 남긴다).</summary>
    public void SetColumnWidth(int px) { columnWidth = px; ApplyRect(); }

    public int SideMargin => Math.Max(S(64), (ClientSize.Width - columnWidth) / 2);

    private void ApplyRect()
    {
        if (!IsHandleCreated) return;
        int m = SideMargin;
        var r = new RECT { Left = m, Top = 2, Right = Math.Max(m + 10, ClientSize.Width - Math.Min(m, Math.Max(S(16), (ClientSize.Width - columnWidth) / 2))), Bottom = ClientSize.Height };
        SendMessage(Handle, EM_SETRECT, IntPtr.Zero, ref r);
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyRect(); RecomputeHeads(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); ApplyRect(); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEWHEEL && WheelIntercept != null)
        {
            int delta = (short)(((long)m.WParam >> 16) & 0xFFFF);
            if (WheelIntercept.Invoke(delta)) return;
        }
        base.WndProc(ref m);
        if (m.Msg == WM_PAINT && heads.Count > 0)
        {
            // 한글을 조합하는 도중에는 글이 바뀌어도 TextChanged가 늦게 와서 항목 위치(heads)가 옛 값이다 — 그대로 그리면 번호 · 밑줄이 엉뚱한 줄 · 자리에 찍힌다.
            // 글 길이가 달라졌으면 그리기 전에 다시 센다.
            if (!inPaintRecalc && !busy && Text.Length != headsTextLen)
            {
                inPaintRecalc = true;
                try { RecomputeHeads(); } finally { inPaintRecalc = false; }
            }
            PaintNumbers();
        }
        else if ((m.Msg == WM_IME_COMPOSITION || m.Msg == WM_IME_ENDCOMPOSITION) && !busy) QueueRecomputeHeads();
    }

    private const int WM_IME_COMPOSITION = 0x010F, WM_IME_ENDCOMPOSITION = 0x010E;
    private int headsTextLen = -1;
    private bool inPaintRecalc, recomputeQueued;

    /// <summary>조합 중 글이 바뀔 때마다 항목 위치를 다시 세고 번호를 다시 그린다(커서는 건드리지 않는다).</summary>
    private void QueueRecomputeHeads()
    {
        if (recomputeQueued || !IsHandleCreated) return;
        recomputeQueued = true;
        BeginInvoke(() => { recomputeQueued = false; if (!busy && !inPaintRecalc) RecomputeHeads(); }); // RecomputeHeads가 번호 자리(왼쪽 여백)만 다시 그린다 — 전체를 다시 그리면 글 칸 전체가 깜빡인다
    }

    /// <summary>커서가 든 문단의 위 · 아래 여백(제목은 밑줄이 들어갈 만큼 띄운다, 보통 글은 0).</summary>
    private void SpaceAround(int level)
    {
        try
        {
            if (Tom is not { } doc) return;
            dynamic para = doc.Range(SelectionStart, SelectionStart).Para;
            para.SpaceBefore = level == 2 ? 14f : level == 3 ? 10f : level == 4 ? 8f : 0f;
            para.SpaceAfter = level > 0 ? 9f : 0f;
        }
        catch (Exception ex) { LogTomFailOnce("제목 위아래 여백을 바꾸지 못했어요", ex); }
    }

    private static bool tomFailLogged;

    /// <summary>문단 서식(TOM) 실패는 글을 고칠 때마다 되풀이될 수 있어서, 실행마다 처음 한 번만 기록한다.</summary>
    private static void LogTomFailOnce(string message, Exception ex)
    {
        if (tomFailLogged) return;
        tomFailLogged = true;
        AppLog.Write(message + " (이번 실행에서 같은 종류는 더 기록하지 않아요)", ex);
    }

    /// <summary>idx 글자가 놓인 줄의 밑선 높이(이 상자 안 y). 못 읽으면 null.</summary>
    private int? BaselineY(int idx)
    {
        try
        {
            if (Tom is not { } doc) return null;
            dynamic range = doc.Range(idx, idx);
            int x, y;
            range.GetPoint(56, out x, out y); // tomStart + TA_BASELINE
            return PointToClient(new Point(x, y)).Y;
        }
        catch { return null; }
    }

    private int AscentPx(Font f) => (int)Math.Round(f.FontFamily.GetCellAscent(f.Style) / (float)f.FontFamily.GetEmHeight(f.Style) * f.SizeInPoints * DeviceDpi / 72f);
    private int DescentPx(Font f) => (int)Math.Round(f.FontFamily.GetCellDescent(f.Style) / (float)f.FontFamily.GetEmHeight(f.Style) * f.SizeInPoints * DeviceDpi / 72f);

    /// <summary>항목 줄 왼쪽 여백에 "1." · "1-1."을 흐리게 그린다.</summary>
    private void PaintNumbers()
    {
        try
        {
            using var g = Graphics.FromHwnd(Handle);
            var dim = Themes.Blend(BackColor, ForeColor, 0.42f);
            var rule = Themes.Blend(BackColor, ForeColor, 0.2f);
            int right = ClientSize.Width - Math.Min(SideMargin, Math.Max(S(16), (ClientSize.Width - columnWidth) / 2));
            foreach (var (level, num, offset, title, _) in heads)
            {
                if (offset > TextLength || (offset == TextLength && TextLength > 0 && Text[^1] != '\n')) continue;
                var pt = GetPositionFromCharIndex(offset);
                if (pt.Y > ClientSize.Height || pt.Y < -S(40)) continue;
                // 제목 줄 밑에 얇은 줄(제목이 여러 줄로 접히면 마지막 줄 밑에)
                int lastIdx = Math.Min(TextLength, offset + Math.Max(0, title.Length - 1));
                if (offset <= TextLength && lastIdx >= 0)
                {
                    var lp = GetPositionFromCharIndex(lastIdx);
                    int y = (BaselineY(lastIdx) is int bl ? bl + DescentPx(FontFor(level)) : lp.Y + FontFor(level).Height) + S(6);
                    if (y >= 0 && y <= ClientSize.Height)
                        using (var pen = new Pen(rule, Math.Max(1f, DeviceDpi / 96f))) g.DrawLine(pen, pt.X - IndentFor(level), y, right, y);
                }
                var f = FontFor(level);
                var size = TextRenderer.MeasureText(g, num, f, Size.Empty, TextFormatFlags.NoPadding);
                int top = BaselineY(offset) is int b0 ? b0 - AscentPx(f) : pt.Y + S(3); // 번호의 밑선을 제목 글자의 밑선에 맞춘다
                TextRenderer.DrawText(g, num, f, new Point(pt.X - IndentFor(level), top), dim, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }
        catch { }
    }

    // ───────── 불러오기 · 저장 ─────────

    public void LoadText(string body)
    {
        busy = true;
        bool redrawOff = IsHandleCreated;
        if (redrawOff) SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        try
        {
            var lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (lines.Length > 1 && lines[^1].Length == 0) lines = lines[..^1]; // 파일 끝의 줄바꿈 하나는 빈 줄로 보이지 않게
            var levels = new int[lines.Length];
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                // 파일의 "1. 제목"(항목) · "1-1. 제목"(부항목) — 번호는 떼고 제목 서식으로 보여 준다(번호는 여백에 그린다)
                var (lvl, l) = WikiDoc.HeadingOf(lines[i]);
                levels[i] = lvl;
                if (i > 0) sb.Append('\n');
                sb.Append(l);
                lines[i] = l;
            }
            Text = sb.ToString();
            SelectAll();
            SelectionFont = normal;
            SelectionColor = ForeColor;
            int off = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (levels[i] > 0 && lines[i].Length > 0) { Select(off, lines[i].Length); SelectionFont = FontFor(levels[i]); SelectionIndent = IndentFor(levels[i]); SpaceAround(levels[i]); }
                off += lines[i].Length + 1;
            }
            Select(0, 0);
            SelectionFont = normal;
            ClearUndo();
        }
        finally
        {
            if (redrawOff) SendMessage(Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            busy = false;
        }
        heads = new();
        RecomputeHeads();
        Refresh();
    }

    /// <summary>지금 글을 파일에 적을 평범한 글로 바꾼다(항목 "1. 제목" · 부항목 "1-1. 제목"). 목차(깊이, 번호 붙은 제목, 위치)도 함께.
    /// 커서는 건드리지 않는다.</summary>
    public string ToText(out List<(int Level, string Text, int Offset)> headings)
    {
        RecomputeHeads();
        headings = heads.Where(h => h.Title.Length > 0).Select(h => (h.Level, $"{h.Num} {h.Title}", h.Offset)).ToList();
        var byOffset = heads.Where(h => h.Title.Length > 0).ToDictionary(h => h.Offset);
        var sb = new StringBuilder();
        int off = 0;
        var parts = Text.Split('\n');
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) sb.Append("\r\n");
            if (byOffset.TryGetValue(off, out var h)) sb.Append(h.FileNum).Append(' ').Append(h.Title);
            else sb.Append(WikiDoc.HeadingOf(parts[i]).Level > 0 ? WikiDoc.ListMark + parts[i] : parts[i]); // 제목이 아닌데 "1. 글"처럼 보이는 줄은 표시를 붙여 다음에 읽을 때 제목으로 바뀌지 않게

            off += parts[i].Length + 1;
        }
        if (sb.Length > 0) sb.Append("\r\n");
        return sb.ToString();
    }

    private const int WM_MOUSEWHEEL = 0x020A;
    /// <summary>휠을 굴렸다(delta). true를 돌려주면 이 상자는 스크롤하지 않는다(위의 머리를 먼저 올리고 내리려고).</summary>
    public event Func<int, bool>? WheelIntercept;

    /// <summary>글이 위로 스크롤된 높이(px).</summary>
    public int ScrollY
    {
        get
        {
            if (!IsHandleCreated) return 0;
            var pt = Point.Empty;
            SendMessage(Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref pt);
            return pt.Y;
        }
    }

    /// <summary>맨 위로 스크롤하고 커서를 글 맨 앞에.</summary>
    public void ScrollToTop()
    {
        Select(0, 0);
        if (!IsHandleCreated) return;
        var zero = Point.Empty;
        SendMessage(Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref zero);
    }

    // ───────── 입력 ─────────

    private int LineStart(int idx) => idx <= 0 ? 0 : Text.LastIndexOf('\n', idx - 1) + 1;
    private int LineEnd(int idx) { int e = Text.IndexOf('\n', idx); return e < 0 ? TextLength : e; }

    /// <summary>idx가 든 줄 전체를 이 깊이로 바꾼다(0 = 보통 글).</summary>
    private void SetLineLevel(int idx, int level)
    {
        int ls = LineStart(idx), le = LineEnd(idx), caret = SelectionStart;
        busy = true;
        try
        {
            if (le > ls) { Select(ls, le - ls); SelectionFont = FontFor(level); }
            Select(caret, 0);
            SelectionFont = FontFor(level);
            SelectionIndent = IndentFor(level);
            SpaceAround(level);
        }
        finally { busy = false; }
        RecomputeHeads();
        ContentChanged?.Invoke();
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (e.KeyChar == ' ' && SelectionLength == 0)
        {
            int idx = SelectionStart, ls = LineStart(idx);
            string prefix = Text.Substring(ls, idx - ls);
            int level = prefix switch { "####" => 4, "###" => 3, "##" => 2, "#" => 2, _ => 0 };
            if (level > 0)
            {
                e.Handled = true;
                busy = true;
                try { Select(ls, idx - ls); SelectedText = ""; }
                finally { busy = false; }
                SetLineLevel(ls, level);
                return;
            }
        }
        base.OnKeyPress(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // 서식 없이 붙여 넣기(다른 곳의 글꼴 · 색이 섞여 들어와 제목으로 잘못 보이지 않게)
        if ((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert))
        {
            e.SuppressKeyPress = e.Handled = true;
            if (Clipboard.ContainsText())
            {
                int ls = LineStart(SelectionStart);
                var f = ls < TextLength && LineEnd(ls) > ls ? null : SelectionFont;
                SelectionFont = f != null && LevelOf(f) > 0 ? f : normal;
                SelectionColor = ForeColor;
                SelectedText = Clipboard.GetText().Replace("\r\n", "\n");
            }
            return;
        }
        if (e.KeyCode == Keys.Enter && e.Shift && SelectionLength > 0)
        {
            // Shift+Enter도 일반 Enter와 같게(소프트 줄바꿈 글자가 들어가 줄 · 번호 계산이 어긋나지 않게)
            e.SuppressKeyPress = e.Handled = true;
            SelectedText = "\n";
            return;
        }
        if (e.KeyCode == Keys.Enter && SelectionLength == 0)
        {
            int idx = SelectionStart;
            // 제목 줄인지는 커서 자리 글꼴이 아니라 그 줄 첫 글자로 본다(줄 끝 글자가 다른 글꼴이면 SelectionFont가 비거나 어긋나 제목 줄로 안 보이고, 그러면 다음 줄이 들여쓰기 · 서식을 물려받는다)
            int curLs = LineStart(idx);
            int lineLevel = LineEnd(idx) > curLs ? LevelAt(curLs) : LevelOf(SelectionFont);
            if (idx == LineEnd(idx) && lineLevel > 0)
            {
                // 제목 줄 끝에서 Enter: 다음 줄은 보통 글로
                e.SuppressKeyPress = e.Handled = true;
                SelectedText = "\n";
                SelectionFont = normal;
                SelectionColor = ForeColor;
                SelectionIndent = 0;
                SpaceAround(0);
                return;
            }
            if (e.Shift)
            {
                // Shift+Enter도 일반 Enter와 같은 새 문단으로(소프트 줄바꿈 글자가 들어가지 않게)
                e.SuppressKeyPress = e.Handled = true;
                SelectedText = "\n";
                return;
            }
        }
        if (e.KeyCode == Keys.Back && SelectionLength == 0)
        {
            int idx = SelectionStart;
            if (idx == LineStart(idx))
            {
                int le = LineEnd(idx);
                int level = le > idx ? LevelAt(idx) : LevelOf(SelectionFont);
                if (level > 0) { e.SuppressKeyPress = e.Handled = true; SetLineLevel(idx, 0); return; }
            }
        }
        base.OnKeyDown(e);
    }
}
