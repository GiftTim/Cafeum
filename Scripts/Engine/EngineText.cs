namespace Cafeum.Engine;

/// <summary>화면에 놓인 한 줄(글 전체에서의 자리): 어느 문단의 몇 번째 줄인지, 몇 쪽 어디(쪽 맨 위 기준, 논리 크기)에 있는지, 글 전체 번호로 어디서 어디까지인지.</summary>
internal sealed class GLine
{
    public int Para, Line, Page;
    public float Y;          // 쪽 맨 위에서 이 줄 위쪽까지
    public float Height;
    public int Start, Len;   // 글 전체 번호(줄바꿈 제외)
}

/// <summary>
/// 새 편집 엔진의 문서 + 쪽 나눔 + 자리 변환(1단계). 글 하나를 문단(줄바꿈 \n 기준)으로 나눠 DirectWrite로 배치하고, 모든 줄을 쪽 본문 높이에 차례로 쌓는다.
/// 한 문단이 쪽에 걸치면 줄 단위로 나뉜다. 쪽 · 줄 · 글 번호 사이의 변환(커서 자리 ↔ 글 번호)이 모두 여기 있다. 단위는 논리 크기(1/96인치).
/// </summary>
internal sealed class EngineText : IDisposable
{
    // 쪽 · 글 설정(논리 크기)
    public float PageW = 794f, PageH = 1123f;
    public float MLeft = 56.7f, MRight = 37.8f, MTop = 56.7f, MBottom = 37.8f;
    public string Font = "함초롬바탕";
    public float SizePt = 11f;
    public float LinePercent = 160f;
    public bool CharWrap = true;

    public float BodyW => Math.Max(50f, PageW - MLeft - MRight);
    public float BodyH => Math.Max(20f, PageH - MTop - MBottom);
    public float LineDip => SizePt * 96f / 72f * LinePercent / 100f;

    public string Text { get; private set; } = "";
    private readonly List<ParaLayout> paras = new();
    private int[] paraStart = Array.Empty<int>();   // 문단마다 글 전체 번호의 시작
    public readonly List<GLine> Lines = new();      // 글 전체의 줄 목록(앞에서부터)
    public int PageCount { get; private set; } = 1;
    public int ParaCount => paras.Count;

    public void Dispose() { foreach (var p in paras) p.Dispose(); paras.Clear(); }

    /// <summary>글을 통째로 넣고 전부 다시 배치한다.</summary>
    /// <summary>글자 서식 구간(글 전체를 빈틈없이 덮는다). 글을 고치면 같이 움직인다.</summary>
    public FormatRuns Runs { get; private set; } = new();

    /// <summary>글을 통째로 넣고 전부 다시 배치한다(서식은 모두 기본으로).</summary>
    public void SetText(string text) { Text = text ?? ""; Runs = new FormatRuns(Text.Length); Relayout(); }

    /// <summary>서식 구간을 통째로 바꾸고(글은 그대로) 다시 배치한다.</summary>
    public void SetRuns(FormatRuns runs) { Runs = runs; Relayout(); }

    private ParaLayout MakePara(string t, int absStart) =>
        EngineLayout.Layout(t, Font, SizePt, BodyW, LineDip, CharWrap, Fmt, Runs.AllDefault ? null : Runs.Slice(absStart, t.Length));

    /// <summary>설정(쪽 크기 · 글꼴 · 줄 간격 …)이 바뀌었을 때 전부 다시 배치한다.</summary>
    public void Relayout()
    {
        foreach (var p in paras) p.Dispose();
        paras.Clear();
        var starts = new List<int>();
        int pos = 0;
        while (true)
        {
            int nl = Text.IndexOf('\n', pos);
            string t = nl < 0 ? Text.Substring(pos) : Text.Substring(pos, nl - pos);
            starts.Add(pos);
            paras.Add(MakePara(t, pos));
            if (nl < 0) break;
            pos = nl + 1;
        }
        paraStart = starts.ToArray();
        Paginate();
    }

    public ParaFmt Fmt = new();

    /// <summary>글 [at, at+rem)을 ins로 바꾼다. 바뀐 문단만 다시 배치하고 쪽을 다시 나눈다(글 전체를 다시 배치하지 않는다).
    /// 넣은 글의 서식은 attr(없으면 앞 글자의 서식을 이어받는다).</summary>
    public void Replace(int at, int rem, string ins, Attr? attr = null)
    {
        at = Math.Clamp(at, 0, Text.Length); rem = Math.Clamp(rem, 0, Text.Length - at);
        if (rem == 0 && ins.Length == 0) return;
        var insAttr = attr ?? Runs.Inherit(at);
        Runs.Delete(at, rem);
        Runs.Insert(at, ins.Length, insAttr);
        int p0 = ParaOf(at), p1 = ParaOf(at + rem);
        int regionStart = paraStart[p0];
        int oldEnd = ParaEnd(p1);
        Text = string.Concat(Text.AsSpan(0, at), ins, Text.AsSpan(at + rem));
        int newEnd = oldEnd - rem + ins.Length;
        RebuildParas(p0, p1, regionStart, newEnd);
    }

    /// <summary>starts에 있는 여러 곳(각각 remLen자)을 모두 ins로 바꾼다. 곳마다 쪽을 다시 나누지 않고 끝에서 한 번만 다시 배치한다(모두 바꾸기용). 바뀐 글은 바뀌기 전 첫 글자의 서식을 가진다.</summary>
    public void ReplaceMany(List<int> starts, int remLen, string ins)
    {
        if (starts.Count == 0) return;
        for (int k = starts.Count - 1; k >= 0; k--)
        {
            var a = Runs.AttrAt(starts[k]);
            Runs.Delete(starts[k], remLen);
            Runs.Insert(starts[k], ins.Length, a);
        }
        var sb = new System.Text.StringBuilder(Text.Length + starts.Count * Math.Max(0, ins.Length - remLen));
        int pos = 0;
        foreach (int s in starts) { sb.Append(Text, pos, s - pos).Append(ins); pos = s + remLen; }
        sb.Append(Text, pos, Text.Length - pos);
        Text = sb.ToString();
        Relayout();
    }

    /// <summary>문단 p0~p1(이전 번호)을 [regionStart, newEnd) 구간의 글로 다시 만들어 끼워 넣고 쪽을 다시 나눈다.</summary>
    private void RebuildParas(int p0, int p1, int regionStart, int newEnd)
    {
        string region = Text.Substring(regionStart, newEnd - regionStart);
        for (int i = p0; i <= p1; i++) paras[i].Dispose();
        paras.RemoveRange(p0, p1 - p0 + 1);
        var news = new List<ParaLayout>();
        int pos = 0;
        while (true)
        {
            int nl = region.IndexOf('\n', pos);
            string t = nl < 0 ? region.Substring(pos) : region.Substring(pos, nl - pos);
            news.Add(MakePara(t, regionStart + pos));
            if (nl < 0) break;
            pos = nl + 1;
        }
        paras.InsertRange(p0, news);
        // 문단 시작 번호를 다시 구한다(뒤쪽은 길이만큼 밀린다)
        var starts = new int[paras.Count];
        int acc = 0;
        for (int i = 0; i < paras.Count; i++) { starts[i] = acc; acc += paras[i].Text.Length + 1; }
        paraStart = starts;
        Paginate();
    }

    /// <summary>[at, at+len)의 글자 서식을 f로 바꾸고 걸린 문단을 다시 배치한다(글은 그대로).</summary>
    public void ApplyFormat(int at, int len, Func<Attr, Attr> f)
    {
        at = Math.Clamp(at, 0, Text.Length); len = Math.Clamp(len, 0, Text.Length - at);
        if (len == 0) return;
        Runs.Apply(at, len, f);
        RelayoutRange(at, at + len);
    }

    /// <summary>[at, at+len)의 서식을 떠 둔 구간 목록으로 되돌려 놓는다(되돌리기용).</summary>
    public void SetRegion(int at, int len, List<(int Len, Attr A)> region)
    {
        at = Math.Clamp(at, 0, Text.Length); len = Math.Clamp(len, 0, Text.Length - at);
        if (len == 0) return;
        Runs.SetRegion(at, len, region);
        RelayoutRange(at, at + len);
    }

    private void RelayoutRange(int a, int b)
    {
        int p0 = ParaOf(a), p1 = ParaOf(b);
        RebuildParas(p0, p1, paraStart[p0], ParaEnd(p1));
    }


    private void Paginate()
    {
        Lines.Clear();
        int page = 0; float y = 0, bodyH = BodyH;
        for (int i = 0; i < paras.Count; i++)
        {
            var lay = paras[i];
            for (int j = 0; j < lay.Lines.Length; j++)
            {
                var ls = lay.Lines[j];
                if (j == 0 && y > 0) y += Fmt.Before;                                   // 문단 앞 간격(쪽 맨 위에서는 두지 않는다)
                if (y + ls.Height > bodyH + 0.01f && y > 0) { page++; y = 0; }
                Lines.Add(new GLine { Para = i, Line = j, Page = page, Y = MTop + y, Height = ls.Height, Start = paraStart[i] + ls.Start, Len = ls.Length });
                y += ls.Height;
            }
            y += Fmt.After;                                                              // 문단 뒤 간격
        }
        PageCount = Math.Max(1, page + 1);
        pageFirst = new int[PageCount]; pageLast = new int[PageCount];
        Array.Fill(pageFirst, -1); Array.Fill(pageLast, -1);
        for (int k = 0; k < Lines.Count; k++) { int pg = Lines[k].Page; if (pageFirst[pg] < 0) pageFirst[pg] = k; pageLast[pg] = k; }
    }

    /// <summary>쪽 page의 첫 줄 · 마지막 줄 번호(줄 목록에서). 줄이 없으면 (-1, -1).</summary>
    public (int First, int Last) PageLines(int page)
    {
        if (pageFirst == null || page < 0 || page >= pageFirst.Length) return (-1, -1);
        return (pageFirst[page], pageLast[page]);
    }
    private int[]? pageFirst, pageLast;

    public int Length => Text.Length;

    // ───────── 글 번호 ↔ 줄 ─────────

    /// <summary>글 번호 index가 놓인 줄의 번호. 줄이 이어진 곳(줄 끝 = 다음 줄 시작)이면 preferPrev가 앞 줄을 고른다.</summary>
    public int LineOf(int index, bool preferPrev = false)
    {
        index = Math.Clamp(index, 0, Length);
        int lo = 0, hi = Lines.Count - 1, found = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Lines[mid].Start <= index) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        // found: 시작 번호가 index 이하인 마지막 줄. 앞 줄 끝과 같은 번호면 선택에 따라 앞 줄.
        if (preferPrev && found > 0 && Lines[found].Start == index && Lines[found - 1].Para == Lines[found].Para) found--;
        return found;
    }

    public int ParaOf(int index)
    {
        index = Math.Clamp(index, 0, Length);
        int lo = 0, hi = paraStart.Length - 1, found = 0;
        while (lo <= hi) { int mid = (lo + hi) / 2; if (paraStart[mid] <= index) { found = mid; lo = mid + 1; } else hi = mid - 1; }
        return found;
    }

    public int ParaStart(int para) => paraStart[para];
    public int ParaEnd(int para) => paraStart[para] + paras[para].Text.Length;
    public ParaLayout Para(int i) => paras[i];

    /// <summary>글 번호 index의 커서 자리: 쪽 번호와 쪽 왼쪽 위에서의 (x, y 줄 위쪽, 줄 높이).</summary>
    public (int Page, float X, float Y, float H) CaretPos(int index, bool preferPrev = false)
    {
        index = Math.Clamp(index, 0, Length);
        int li = LineOf(index, preferPrev);
        var gl = Lines[li];
        var lay = paras[gl.Para];
        int local = index - paraStart[gl.Para];
        float x;
        // 앞 줄 끝에 놓는 경우(줄이 이어진 곳)는 앞 글자의 오른쪽 끝을 쓴다. 그 밖에는 그 번호 글자의 왼쪽
        if (preferPrev && local > 0 && index == gl.Start + gl.Len && gl.Len > 0) x = lay.PosXY(local - 1, true).X;
        else x = lay.PosXY(local, false).X;
        return (gl.Page, MLeft + Fmt.Left + x, gl.Y, gl.Height);
    }

    /// <summary>쪽 page 안의 점 (x, y; 쪽 왼쪽 위 기준)에 가장 가까운 글 번호.</summary>
    public int HitTest(int page, float x, float y)
    {
        // 그 쪽의 줄들을 찾는다
        var (first, last) = PageLines(page);
        if (first < 0) return page <= 0 ? 0 : Length;
        int li = first;
        for (int i = first; i <= last; i++) { if (y >= Lines[i].Y) li = i; else break; }
        var gl = Lines[li];
        var lay = paras[gl.Para];
        float lx = x - MLeft - Fmt.Left, ly = lay.Lines[gl.Line].Top + lay.Lines[gl.Line].Height * 0.5f;
        int local = lay.PointToLocal(lx, ly);
        local = Math.Clamp(local, gl.Start - paraStart[gl.Para], gl.Start - paraStart[gl.Para] + gl.Len);
        return paraStart[gl.Para] + local;
    }

    /// <summary>글 번호 [lo, hi) 선택이 칠해질 사각형들(쪽 번호, 쪽 왼쪽 위 기준 x · y · 폭 · 높이). 줄바꿈이 선택에 들어 있으면 그 줄 끝에 조금 더 칠한다.</summary>
    public List<(int Page, float X, float Y, float W, float H)> SelectionRects(int lo, int hi)
    {
        var res = new List<(int, float, float, float, float)>();
        if (hi <= lo) return res;
        int p0 = ParaOf(lo), p1 = ParaOf(hi);
        for (int p = p0; p <= p1 && p < paras.Count; p++)
        {
            int ps = paraStart[p], pe = ps + paras[p].Text.Length;
            int a = Math.Max(lo, ps), b = Math.Min(hi, pe);
            var lay = paras[p];
            if (b > a)
            {
                var rects = lay.Range(a - ps, b - a);
                foreach (var r in rects)
                {
                    // 이 사각형이 놓인 줄(문단 안 줄 번호)
                    int lj = 0;
                    for (int j = 0; j < lay.Lines.Length; j++) if (r.Top >= lay.Lines[j].Top - 0.5f) lj = j;
                    var gl = LineAt(p, lj);
                    if (gl != null) res.Add((gl.Page, MLeft + Fmt.Left + r.Left, gl.Y, r.Width, gl.Height));
                }
            }
            // 이 문단의 줄바꿈(\n)이 선택에 들어 있으면 마지막 줄 끝에 조금 칠한다
            if (pe < Length && lo <= pe && hi > pe)
            {
                var glEnd = LineAt(p, lay.Lines.Length - 1);
                if (glEnd != null)
                {
                    float ex = lay.PosXY(lay.Text.Length, false).X;
                    res.Add((glEnd.Page, MLeft + Fmt.Left + ex, glEnd.Y, 8f, glEnd.Height));
                }
            }
        }
        return res;
    }

    private GLine? LineAt(int para, int line)
    {
        // 문단의 첫 줄을 이분 탐색으로 찾고 line만큼 더한다
        int lo = 0, hi = Lines.Count - 1, found = -1;
        while (lo <= hi) { int mid = (lo + hi) / 2; if (Lines[mid].Para < para) lo = mid + 1; else if (Lines[mid].Para > para) hi = mid - 1; else { found = mid; hi = mid - 1; } }
        if (found < 0) return null;
        int idx = found + line;
        return idx < Lines.Count && Lines[idx].Para == para ? Lines[idx] : null;
    }

    // ───────── 이동 ─────────

    public int Left(int index) => Math.Max(0, index - (index >= 2 && char.IsLowSurrogate(Text[index - 1]) ? 2 : 1));
    public int Right(int index) => Math.Min(Length, index + (index < Length - 1 && char.IsHighSurrogate(Text[index]) ? 2 : 1));

    /// <summary>한 줄 위(−1) · 아래(+1)의 같은 가로 자리(preferredX)에 있는 글 번호. 맨 위 · 맨 아래 줄이면 글의 처음 · 끝.</summary>
    public int LineMove(int index, int dir, float preferredX, bool preferPrev = false)
    {
        int li = LineOf(index, preferPrev) + dir;
        if (li < 0) return 0;
        if (li >= Lines.Count) return Length;
        var gl = Lines[li];
        return HitTest(gl.Page, preferredX, gl.Y + gl.Height * 0.5f);
    }

    public int LineStart(int index, bool preferPrev = false) => Lines[LineOf(index, preferPrev)].Start;
    public int LineEnd(int index, bool preferPrev = false) { var g = Lines[LineOf(index, preferPrev)]; return g.Start + g.Len; }

    /// <summary>글 번호 index에서 낱말 단위로 왼쪽(−1) · 오른쪽(+1) 이동한 번호.</summary>
    public int Word(int index, int dir)
    {
        int n = Length;
        static int Kind(char c) => char.IsWhiteSpace(c) ? 0 : char.IsLetterOrDigit(c) ? 1 : 2;
        if (dir < 0)
        {
            int i = index;
            while (i > 0 && Kind(Text[i - 1]) == 0) i--;
            if (i == 0) return 0;
            int k = Kind(Text[i - 1]);
            while (i > 0 && Kind(Text[i - 1]) == k) i--;
            return i;
        }
        else
        {
            int i = index;
            if (i >= n) return n;
            int k = Kind(Text[i]);
            if (k != 0) while (i < n && Kind(Text[i]) == k) i++;
            while (i < n && Kind(Text[i]) == 0) i++;
            return i;
        }
    }

    /// <summary>글 번호 index가 속한 낱말(공백이 아닌 같은 종류 글자 묶음)의 범위.</summary>
    public (int Start, int End) WordAt(int index)
    {
        int n = Length;
        static int Kind(char c) => char.IsWhiteSpace(c) ? 0 : char.IsLetterOrDigit(c) ? 1 : 2;
        if (n == 0) return (0, 0);
        int i = Math.Clamp(index, 0, n - 1);
        if (index >= n) i = n - 1;
        int k = Kind(Text[i]);
        int s = i, e = i + 1;
        while (s > 0 && Kind(Text[s - 1]) == k && Text[s - 1] != '\n') s--;
        while (e < n && Kind(Text[e]) == k && Text[e] != '\n') e++;
        return (s, e);
    }
}
