#pragma warning disable WFO1000
namespace Cafeum;

/// <summary>
/// 쪽 나눠 쓰기의 글자 서식(굵게 · 기울임 · 밑줄 · 취소선 · 글자색).
/// 서식은 글 상자(쪽)가 들고 있고, 서식이 있는 쪽은 HasFormat으로 표시한다. 서식이 없는 쪽은 글자만 다루는 빠른 길을 그대로 쓴다.
/// · 쪽 사이로 글이 옮겨질 때: 서식 있는 쪽은 숨은 상자(Fmt)에서 RTF 조각으로 잘라 붙여서 서식째 옮긴다(CutRange · PasteAt).
/// · 창이 없는 쪽: 서식 있는 글(RTF)을 FormatRtf에 들고 있다가 보이게 될 때 입힌다.
/// · 저장 · 되돌리기: 쪽의 서식을 하나의 RTF로 합치고(AssembleRtf), 불러올 때 쪽 길이대로 나눠 입힌다(ApplyGlobalRtf).
/// 합치거나 옮긴 뒤 글이 달라지면 서식을 포기하고 글만 지킨다(원고가 우선).
/// </summary>
internal sealed partial class PagedEditor
{
    private PageLockTextBox? fmtBox;

    private static readonly System.Text.RegularExpressions.Regex fmtRx = new(@"\\(b|i|ul|strike)(?![a-z0-9\-])|\\cf([2-9]|[1-9]\d+)(?![0-9])", System.Text.RegularExpressions.RegexOptions.Compiled);
    /// <summary>이 RTF에서 실제로 쓰인 글자 서식(굵게 · 기울임 · 밑줄 · 취소선, 기본이 아닌 글자색)이 있는가. 색 표에 색이 여럿 있어도 쓰이지 않았으면 서식이 아니다.</summary>
    internal static bool RtfHasFormat(string rtf) => fmtRx.IsMatch(rtf);

    /// <summary>서식 조각을 자르고 붙이는 숨은 글 상자(화면 밖).</summary>
    private PageLockTextBox Fmt()
    {
        if (fmtBox == null)
        {
            fmtBox = new PageLockTextBox { BorderStyle = BorderStyle.None, Visible = false, TabStop = false, Location = new Point(-30000, 0) };
            Controls.Add(fmtBox);
        }
        if (font != null && !ReferenceEquals(fmtBox.Font, font)) fmtBox.Font = font;
        if (!fmtBox.IsHandleCreated) _ = fmtBox.Handle;
        return fmtBox;
    }

    private bool AnyFormat => pages.Any(p => p.HasFormat);

    /// <summary>이 쪽의 서식 있는 글(RTF). 서식이 없으면 null.</summary>
    private string? GetRtf(PageLockTextBox p) => !p.HasFormat ? null : p.IsHandleCreated ? p.Rtf : p.FormatRtf;

    /// <summary>쪽의 서식을 정한다(글자는 이미 들어 있다). 서식이 없으면 서식 표시를 지운다.</summary>
    private void SetPageRtf(PageLockTextBox p, string? rtf)
    {
        p.RtfCache = null; BumpFmt();
        string text = p.CachedText;
        if (rtf == null || !RtfHasFormat(rtf))
        {
            if (p.HasFormat && p.IsHandleCreated) { bool was = reflowing; reflowing = true; try { p.Text = text; } finally { reflowing = was; } fmtDirtyPara = true; }
            p.HasFormat = false; p.FormatRtf = null;
            return;
        }
        p.HasFormat = true;
        if (!p.IsHandleCreated) { p.FormatRtf = rtf; return; }
        bool w = reflowing; reflowing = true;
        try
        {
            if (!ApplyPageRtf(p, rtf, text)) { p.HasFormat = false; AppLog.Write("쪽 서식을 입힌 뒤 글이 달라 서식은 건너뛰었어요."); } // 글이 우선
            p.FormatRtf = null;
        }
        finally { reflowing = w; }
        fmtDirtyPara = true;
    }

    private bool fmtDirtyPara; // 서식을 다시 입힌 쪽이 있다 → 문단 서식(줄 높이)을 다시 건다

    /// <summary>쪽 p의 [at, at+len) 글을 잘라 낸다. 서식이 있는 글이면 그 서식(RTF)을 돌려준다(없으면 null).</summary>
    private string? CutRange(PageLockTextBox p, int at, int len)
    {
        if (len <= 0) return null;
        if (!p.HasFormat) { RemoveRange(p, at, len); return null; }
        string before = p.CachedText;
        string expect = before.Remove(at, len);
        var f = Fmt();
        f.Rtf = GetRtf(p) ?? "";
        string? cut = null, remain = null;
        if (f.Text == before)
        {
            f.Select(at, len);
            cut = f.SelectedRtf;
            f.SelectedText = "";
            if (f.Text == expect) remain = f.Rtf;
        }
        if (remain == null)
        {
            // 서식을 못 지켰다 — 글만 맞춘다(서식은 이 쪽에서 잃는다)
            AppLog.Write("쪽에서 글을 잘라 낼 때 서식을 지키지 못했어요.");
            RemovePlain(p, expect);
            return null;
        }
        ReplacePageWith(p, expect, remain);
        return cut != null && RtfHasFormat(cut) ? cut : null;
    }

    /// <summary>쪽 p의 at 자리에 글 text를 넣는다. rtf가 있으면 서식째, 쪽에 서식이 있으면 서식을 지키며 넣는다.</summary>
    private void PasteAt(PageLockTextBox p, int at, string text, string? rtf)
    {
        if (text.Length == 0) return;
        if (rtf == null && !p.HasFormat) { InsertAt(p, at, text); return; }
        string before = p.CachedText;
        string expect = before.Insert(at, text);
        var f = Fmt();
        if (p.HasFormat) f.Rtf = GetRtf(p) ?? ""; else f.Text = before;
        string? result = null;
        if (f.Text == before)
        {
            f.Select(at, 0);
            if (rtf != null) f.SelectedRtf = rtf; else f.SelectedText = text;
            if (f.Text == expect) result = f.Rtf;
        }
        if (result == null)
        {
            AppLog.Write("쪽에 글을 붙일 때 서식을 지키지 못했어요.");
            RemovePlain(p, expect);
            return;
        }
        ReplacePageWith(p, expect, result);
    }

    /// <summary>서식 없이 글만 바꾼다(서식을 지키지 못했을 때의 마지막 수단).</summary>
    private void RemovePlain(PageLockTextBox p, string expect)
    {
        p.RtfCache = null; BumpFmt();
        p.HasFormat = false; p.FormatRtf = null;
        bool was = reflowing; reflowing = true;
        try { p.Text = expect; } finally { reflowing = was; }
        fmtDirtyPara = true;
    }

    /// <summary>쪽의 글과 서식을 한꺼번에 바꾼다(글 expect, 서식 rtf).</summary>
    private void ReplacePageWith(PageLockTextBox p, string expect, string rtf)
    {
        p.RtfCache = null; BumpFmt();
        bool fmt = RtfHasFormat(rtf);
        bool was = reflowing; reflowing = true;
        try
        {
            if (p.IsHandleCreated)
            {
                if (fmt) fmt = ApplyPageRtf(p, rtf, expect);
                else p.Text = expect;
                p.FormatRtf = null;
            }
            else { p.Text = expect; p.FormatRtf = fmt ? rtf : null; }
        }
        finally { reflowing = was; }
        p.HasFormat = fmt;
        p.InvalidateTextCache();
        fmtDirtyPara = true;
    }

    /// <summary>한 시점의 서식: 쪽마다의 글자 수와 그 쪽의 RTF(서식이 없는 쪽은 null). 바뀌지 않은 쪽의 RTF 문자열은 여러 기록이 같이 쓴다(복사하지 않는다).</summary>
    private sealed record FmtState(int[] Len, string?[] Rtf);

    private int fmtVer, assembledVer = -1;
    private string? assembledRtf;
    /// <summary>글이나 서식이 바뀌었다(합친 RTF를 다시 만들어야 한다).</summary>
    private void BumpFmt() => fmtVer++;

    /// <summary>쪽의 RTF. 글 · 서식이 바뀌지 않았으면 전에 읽은 것을 그대로 쓴다(쪽 하나를 RTF로 내보내는 데도 시간이 든다).</summary>
    private string? PageRtfCached(PageLockTextBox p) => !p.HasFormat ? null : p.RtfCache ??= GetRtf(p);

    /// <summary>지금 서식 상태를 가볍게 적어 둔다(바뀐 쪽만 RTF를 새로 읽는다). 서식이 없으면 null.</summary>
    private FmtState? CaptureFmt()
    {
        if (!AnyFormat) return null;
        var len = new int[pages.Count];
        var rtf = new string?[pages.Count];
        for (int i = 0; i < pages.Count; i++) { len[i] = pages[i].CachedLength; rtf[i] = PageRtfCached(pages[i]); }
        return new FmtState(len, rtf);
    }

    /// <summary>모든 쪽의 서식을 하나의 RTF로 합친다. 서식이 하나도 없으면 "", 합친 뒤 글이 달라지면 null(저장하지 않는다). 글 · 서식이 그대로면 전에 합친 것을 돌려준다.</summary>
    internal string? AssembleRtf()
    {
        if (!AnyFormat) return "";
        if (assembledRtf != null && assembledVer == fmtVer) return assembledRtf;
        var parts = new List<(string Text, string? Rtf)>(pages.Count);
        foreach (var p in pages) parts.Add((p.CachedText, PageRtfCached(p)));
        var r = AssembleParts(parts);
        if (r != null) { assembledRtf = r; assembledVer = fmtVer; }
        return r;
    }

    /// <summary>적어 둔 서식 상태(fmt)를 글(text)에 맞춰 하나의 RTF로 합친다. 쪽 글자 수의 합이 글 길이와 다르면 null.</summary>
    private string? AssembleFrom(FmtState fmt, string text)
    {
        var parts = new List<(string Text, string? Rtf)>(fmt.Len.Length);
        int off = 0;
        for (int i = 0; i < fmt.Len.Length; i++)
        {
            if (off + fmt.Len[i] > text.Length) return null;
            parts.Add((text.Substring(off, fmt.Len[i]), fmt.Rtf[i]));
            off += fmt.Len[i];
        }
        return off == text.Length ? AssembleParts(parts) : null;
    }

    private string? AssembleParts(List<(string Text, string? Rtf)> parts)
    {
        var f = Fmt();
        f.Text = "";
        var sb = new System.Text.StringBuilder();
        foreach (var (text, r) in parts)
        {
            sb.Append(text);
            if (text.Length == 0) continue;
            int before = f.TextLength;
            f.Select(before, 0);
            if (r != null) f.SelectedRtf = r; else f.SelectedText = text;
            // 쪽의 RTF는 끝에 문단 끝(\par)이 있어 글 끝에 줄바꿈 하나가 더 붙을 수 있다 → 쪽 글보다 길어졌으면 덜어낸다
            int extra = f.TextLength - before - text.Length;
            if (extra == 1 && f.Text.EndsWith('\n')) { f.Select(f.TextLength - 1, 1); f.SelectedText = ""; }
            else if (extra == -1 && text.EndsWith('\n')) { f.Select(f.TextLength, 0); f.SelectedText = "\n"; } // 조각 RTF가 끝 줄바꿈을 잃었다
        }
        if (f.Text != sb.ToString()) { AppLog.Write("서식을 합친 뒤 글이 달라 서식 저장을 건너뛰어요."); return null; }
        return f.Rtf;
    }

    /// <summary>합친 RTF(rtf)를 쪽 길이대로 나눠 쪽마다 입힌다. 글(Text)은 이미 쪽에 들어 있어야 하고, 글이 다르면 서식은 버린다.</summary>
    internal void ApplyGlobalRtf(string rtf)
    {
        if (string.IsNullOrEmpty(rtf) || !RtfHasFormat(rtf)) return;
        var f = Fmt();
        f.Rtf = rtf;
        string all = Text; BumpFmt();
        if (f.Text != all) { AppLog.Write("서식 파일의 글이 달라 서식은 입히지 않았어요."); return; }
        int off = 0;
        foreach (var p in pages)
        {
            int len = p.CachedLength;
            if (len > 0)
            {
                f.Select(off, len);
                SetPageRtf(p, f.SelectedRtf);
            }
            off += len;
        }
        if (fmtDirtyPara) { fmtDirtyPara = false; ApplyParaToLive(); }
    }

    /// <summary>글을 연 직후: 이 파일의 서식 보관본이 있고 글자가 똑같으면 서식을 쪽마다 입힌다.</summary>
    internal void LoadFormatSidecar(string path, string text)
    {
        string? p = EpisodeText.FormatSidecarPath(path);
        if (p == null || !File.Exists(p)) return;
        try
        {
            var f = Fmt();
            f.Text = "";
            EpisodeText.TryLoadFormatSidecar(path, f, text);
            if (f.Text == Text && RtfHasFormat(f.Rtf)) ApplyGlobalRtf(f.Rtf);
        }
        catch (Exception ex) { AppLog.Write("서식 파일을 읽지 못했어요: " + p, ex); }
    }

    /// <summary>쪽에 새로 글자 서식을 줬다 → 서식 있는 쪽으로 표시한다.</summary>
    private void MarkFormat(PageLockTextBox p) { p.HasFormat = true; p.RtfCache = null; BumpFmt(); }

    /// <summary>서식을 바꿨다: 되돌리기가 이 서식을 기억하도록 합친 서식을 바로 갱신한다(글 치기와 달리 드물게 일어나니 바로 해도 된다).</summary>
    private void FormatChanged() { BumpFmt(); committedFmt = CaptureFmt(); }

    /// <summary>쪽 상자 p에 서식 있는 글(rtf)을 입힌다. 조각 RTF는 끝에 문단 끝(\par)이 있어 줄바꿈이 하나 더 붙을 수 있으니 덜어내고, 그래도 글이 expect와 다르면 서식을 버리고 글만 둔다. 서식을 지켰으면 true.</summary>
    private bool ApplyPageRtf(PageLockTextBox p, string rtf, string expect)
    {
        p.RtfCache = null;
        p.Rtf = rtf;
        string t = p.Text;
        // 조각 RTF의 끝 문단 끝(\par)은 글 끝의 암묵적인 문단 끝으로 읽혀서 글이 줄바꿈 하나 모자라거나(쪽 글이 줄바꿈으로 끝날 때) 하나 남을 수 있다
        if (t == expect + "\n") { p.Select(p.TextLength - 1, 1); p.SelectedText = ""; }
        else if (expect.EndsWith('\n') && t == expect[..^1]) { p.Select(p.TextLength, 0); p.SelectedText = "\n"; }
        if (p.Text != expect) { p.Text = expect; return false; }
        return true;
    }

    private string? pendingFontRtf;

    /// <summary>합친 RTF의 글꼴 이름 · 크기를 새 글꼴로 바꾼다(굵게 · 기울임 · 색은 그대로). 글꼴 표는 새 글꼴 하나로, 글꼴 번호는 모두 0, 크기(\fsN)는 새 크기로.</summary>
    private static string RetargetFont(string rtf, Font f)
    {
        int at = rtf.IndexOf("{\\fonttbl", StringComparison.Ordinal);
        if (at >= 0)
        {
            int depth = 0, end = at;
            for (; end < rtf.Length; end++)
            {
                if (rtf[end] == '{') depth++;
                else if (rtf[end] == '}' && --depth == 0) { end++; break; }
            }
            var name = new System.Text.StringBuilder();
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            foreach (byte b in System.Text.Encoding.GetEncoding(949).GetBytes(f.Name)) { if (b < 128 && b != '\\' && b != '{' && b != '}') name.Append((char)b); else name.Append("\\'").Append(b.ToString("x2")); } // 한글 이름은 RTF의 ANSI(949) 문자 코드로
            rtf = rtf[..at] + "{\\fonttbl{\\f0\\fnil\\fcharset129 " + name + ";}}" + rtf[end..];
        }
        rtf = System.Text.RegularExpressions.Regex.Replace(rtf, @"\\f\d+(?![\d])", @"\f0");
        int half = (int)Math.Round(f.SizeInPoints * 2);
        rtf = System.Text.RegularExpressions.Regex.Replace(rtf, @"\\fs\d+", "\\fs" + half);
        return rtf;
    }

    /// <summary>쪽에 걸친 선택이면 걸린 쪽마다 같은 서식을 준다(한 쪽 안이면 그 쪽만).</summary>
    private void ApplyToSelection(Action<PageLockTextBox> apply)
    {
        if (!multi) { var c = Cur; MarkFormat(c); apply(c); return; }
        int lo = Lo, hi = Hi, off = 0;
        var hits = new List<(PageLockTextBox P, int At, int Len)>();
        foreach (var p in pages)
        {
            int len = p.CachedLength, s = Math.Max(lo, off), e = Math.Min(hi, off + len);
            if (e > s) hits.Add((p, s - off, e - s));
            off += len;
        }
        bool was = applyingSel; applyingSel = true;
        try
        {
            foreach (var (p, at, len) in hits)
            {
                EnsureLive(p);
                p.Select(at, len);
                MarkFormat(p);
                apply(p);
            }
        }
        finally { applyingSel = was; }
        SetMulti(selA, selB); // 선택 표시를 다시 칠한다
    }
}
