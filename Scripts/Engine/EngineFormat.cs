using System.Text;

namespace Cafeum.Engine;

/// <summary>글자 서식 한 벌: 굵게 · 기울임 · 밑줄 · 취소선 · 글자색(ARGB, 0이면 기본색).</summary>
internal readonly record struct Attr(bool Bold, bool Italic, bool Underline, bool Strike, int Color)
{
    public static readonly Attr Default = default;
    public bool IsDefault => !Bold && !Italic && !Underline && !Strike && Color == 0;
}

/// <summary>
/// 글 전체에 걸친 글자 서식 구간(run) 목록. 구간은 빈틈없이 글 전체를 덮고, 이웃한 같은 서식은 하나로 합친다.
/// 글을 넣고 지우는 데 따라 같이 움직이고(넣은 글은 앞 글자의 서식을 이어받는다), 되돌리기를 위해 구간 단위로 떠 두고 되돌려 넣을 수 있다.
/// </summary>
internal sealed class FormatRuns
{
    private readonly List<(int Len, Attr A)> runs = new();
    public int Length { get; private set; }

    public FormatRuns(int length = 0) { Reset(length); }

    public void Reset(int length) { runs.Clear(); Length = length; if (length > 0) runs.Add((length, Attr.Default)); }

    public bool AllDefault => runs.Count == 0 || (runs.Count == 1 && runs[0].A.IsDefault);

    /// <summary>위치 index가 속한 구간의 번호와 그 구간이 시작하는 위치.</summary>
    private (int Run, int Start) Find(int index)
    {
        int pos = 0;
        for (int i = 0; i < runs.Count; i++)
        {
            if (index < pos + runs[i].Len) return (i, pos);
            pos += runs[i].Len;
        }
        return (runs.Count, pos);
    }

    /// <summary>위치 index에서 구간을 둘로 가른다(이미 경계면 그대로). 가른 뒤 index에서 시작하는 구간의 번호를 돌려준다.</summary>
    private int SplitAt(int index)
    {
        if (index >= Length) return runs.Count;
        var (r, start) = Find(index);
        if (start == index) return r;
        var (len, a) = runs[r];
        runs[r] = (index - start, a);
        runs.Insert(r + 1, (len - (index - start), a));
        return r + 1;
    }

    private void Merge()
    {
        for (int i = runs.Count - 1; i > 0; i--)
            if (runs[i].A.Equals(runs[i - 1].A)) { runs[i - 1] = (runs[i - 1].Len + runs[i].Len, runs[i].A); runs.RemoveAt(i); }
    }

    public Attr AttrAt(int index)
    {
        if (runs.Count == 0) return Attr.Default;
        index = Math.Clamp(index, 0, Length - 1);
        return runs[Find(index).Run].A;
    }

    /// <summary>글자를 넣을 때 이어받을 서식: 앞 글자의 서식(맨 앞이면 뒤 글자).</summary>
    public Attr Inherit(int at) => Length == 0 ? Attr.Default : AttrAt(at > 0 ? at - 1 : 0);

    public void Delete(int at, int len)
    {
        if (len <= 0) return;
        len = Math.Min(len, Length - at);
        int a = SplitAt(at), b = SplitAt(at + len);
        runs.RemoveRange(a, b - a);
        Length -= len;
        Merge();
    }

    public void Insert(int at, int len, Attr a)
    {
        if (len <= 0) return;
        at = Math.Clamp(at, 0, Length);
        int r = SplitAt(at);
        runs.Insert(r, (len, a));
        Length += len;
        Merge();
    }

    /// <summary>[at, at+len)의 서식을 f로 바꾼다.</summary>
    public void Apply(int at, int len, Func<Attr, Attr> f)
    {
        if (len <= 0) return;
        len = Math.Min(len, Length - at);
        int a = SplitAt(at), b = SplitAt(at + len);
        for (int i = a; i < b; i++) runs[i] = (runs[i].Len, f(runs[i].A));
        Merge();
    }

    /// <summary>[at, at+len)가 모두 pred를 만족하는가(서식 켜짐 · 꺼짐 판단).</summary>
    public bool All(int at, int len, Func<Attr, bool> pred)
    {
        if (len <= 0) return pred(Inherit(at));
        int pos = 0;
        foreach (var (l, a) in runs)
        {
            int s = Math.Max(at, pos), e = Math.Min(at + len, pos + l);
            if (e > s && !pred(a)) return false;
            pos += l;
            if (pos >= at + len) break;
        }
        return true;
    }

    /// <summary>[at, at+len)의 구간 목록(길이, 서식) — 되돌리기용으로 떠 둔다.</summary>
    public List<(int Len, Attr A)> Snapshot(int at, int len)
    {
        var res = new List<(int, Attr)>();
        int pos = 0;
        foreach (var (l, a) in runs)
        {
            int s = Math.Max(at, pos), e = Math.Min(at + len, pos + l);
            if (e > s) res.Add((e - s, a));
            pos += l;
            if (pos >= at + len) break;
        }
        return res;
    }

    /// <summary>[at, at+len)의 서식을 떠 둔 구간 목록으로 바꾼다(목록의 길이 합 = len).</summary>
    public void SetRegion(int at, int len, List<(int Len, Attr A)> region)
    {
        Apply(at, len, a => a); // 경계만 만든다
        int a0 = SplitAt(at), b0 = SplitAt(at + len);
        runs.RemoveRange(a0, b0 - a0);
        int ins = a0;
        foreach (var (l, a) in region) runs.Insert(ins++, (l, a));
        Merge();
    }

    /// <summary>[at, at+len) 안의 기본이 아닌 구간들(at 기준 상대 위치).</summary>
    public List<(int Start, int Len, Attr A)> Slice(int at, int len)
    {
        var res = new List<(int, int, Attr)>();
        if (AllDefault || len <= 0) return res;
        int pos = 0;
        foreach (var (l, a) in runs)
        {
            int s = Math.Max(at, pos), e = Math.Min(at + len, pos + l);
            if (e > s && !a.IsDefault) res.Add((s - at, e - s, a));
            pos += l;
            if (pos >= at + len) break;
        }
        return res;
    }

    public int RunCount => runs.Count;
    public IEnumerable<(int Len, Attr A)> All() => runs;
}

/// <summary>
/// 서식 보관본(.rtf)의 읽기 · 쓰기. 지금 앱이 쓰는 RTF(RichEdit가 만든 것)를 그대로 읽고, 우리가 만든 RTF도 RichEdit가 읽을 수 있다.
/// 다루는 서식은 굵게(\b) · 기울임(\i) · 밑줄(\ul) · 취소선(\strike) · 글자색(\cf)뿐이고, 글자는 \par(문단), \'xx(ANSI 949), \uN(유니코드)를 읽는다.
/// </summary>
internal static class EngineRtf
{
    static EngineRtf() { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); }

    private static readonly System.Text.RegularExpressions.Regex fmtRx = new(@"\\(b|i|ul|strike)(?![a-z0-9\-])|\\cf([2-9]|[1-9]\d+)(?![0-9])", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>이 RTF에서 실제로 쓰인 글자 서식(굵게 · 기울임 · 밑줄 · 취소선, 기본이 아닌 글자색)이 있는가. 색 표에 색이 여럿 있어도 쓰이지 않았으면 서식이 아니다(서식 보관본을 저장할지 정할 때 쓴다).</summary>
    public static bool HasFormat(string rtf) => fmtRx.IsMatch(rtf);

    /// <summary>RTF를 읽어 (글, 서식 구간)을 돌려준다. defaultColor와 같은 색은 "기본색"(0)으로 본다. 읽지 못하면 null.</summary>
    public static (string Text, FormatRuns Runs)? Read(string rtf, int defaultColorArgb)
    {
        if (string.IsNullOrEmpty(rtf) || !rtf.StartsWith("{\\rtf", StringComparison.Ordinal)) return null;
        try { return ReadCore(rtf, defaultColorArgb); }
        catch { return null; }
    }

    private sealed class State { public Attr A; public int Uc = 1; public bool Skip; }

    private static (string, FormatRuns)? ReadCore(string s, int defaultArgb)
    {
        var text = new StringBuilder();
        var attrs = new List<(int Len, Attr A)>();   // 글자 하나하나가 아니라 이어진 구간으로
        var colors = new List<int>();                // 색 표(RTF의 첫 칸은 비어 있는 "자동" = 기본색이라 0번이 된다)
        int cp = 1252;
        var stack = new Stack<State>();
        var cur = new State();
        var bytes = new List<byte>();
        int i = 0, n = s.Length;
        int colorBuild = -1, cr = 0, cg = 0, cb = 0; bool inColorTbl = false, haveRgb = false;

        void Emit(string t)
        {
            if (t.Length == 0 || cur.Skip) return;
            text.Append(t);
            if (attrs.Count > 0 && attrs[^1].A.Equals(cur.A)) attrs[^1] = (attrs[^1].Len + t.Length, cur.A);
            else attrs.Add((t.Length, cur.A));
        }
        void FlushBytes()
        {
            if (bytes.Count == 0) return;
            Emit(Encoding.GetEncoding(cp).GetString(bytes.ToArray()));
            bytes.Clear();
        }

        while (i < n)
        {
            char c = s[i];
            if (c == '{') { FlushBytes(); stack.Push(new State { A = cur.A, Uc = cur.Uc, Skip = cur.Skip }); i++;
                // 무시할 그룹({\*...}, 글꼴 표, 스타일 …)이면 통째로 건너뛴다. 색 표는 읽는다
                int j = i; if (j < n && s[j] == '\\')
                {
                    int k = j + 1; while (k < n && (char.IsLetter(s[k]) || s[k] == '*')) k++;
                    string w = s.Substring(j + 1, k - j - 1);
                    if (w == "*" || w is "fonttbl" or "stylesheet" or "info" or "pict" or "object" or "header" or "footer" or "generator" or "listtable" or "listoverridetable" or "revtbl" or "rsidtbl" or "latentstyles" or "themedata" or "colorschememapping") cur.Skip = true;
                    if (w == "colortbl") { inColorTbl = true; cur.Skip = true; colorBuild = 0; }
                }
                continue; }
            if (c == '}')
            {
                FlushBytes();
                if (inColorTbl && cur.Skip) inColorTbl = false;
                if (stack.Count > 0) cur = stack.Pop();
                i++; continue;
            }
            if (c == '\\')
            {
                i++;
                if (i >= n) break;
                char d = s[i];
                if (d == '\\' || d == '{' || d == '}') { FlushBytes(); Emit(d.ToString()); i++; continue; }
                if (d == '\'')
                {
                    if (i + 2 < n + 0 && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2])) { if (!cur.Skip) bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16)); i += 3; }
                    else i++;
                    continue;
                }
                FlushBytes();
                if (d == '~') { Emit(" "); i++; continue; }
                if (d == '-' || d == '_') { i++; continue; }
                if (d == '*') { i++; continue; }
                if (!char.IsLetter(d)) { i++; continue; }
                int st = i; while (i < n && char.IsLetter(s[i])) i++;
                string word = s.Substring(st, i - st);
                // 숫자 매개변수
                int num = 0; bool hasNum = false; int sign = 1;
                if (i < n && s[i] == '-') { sign = -1; i++; }
                int ns = i; while (i < n && char.IsDigit(s[i])) i++;
                if (i > ns) { hasNum = true; num = sign * int.Parse(s.Substring(ns, Math.Min(i - ns, 9))); }
                if (i < n && s[i] == ' ') i++; // 제어어 뒤의 공백 하나는 구분자
                switch (word)
                {
                    case "ansicpg": if (hasNum) cp = num; break;
                    case "uc": if (hasNum) cur.Uc = num; break;
                    case "par": Emit("\n"); break;
                    case "line": Emit("\u000B"); break;
                    case "tab": Emit("\t"); break;
                    case "emdash": Emit("—"); break;
                    case "endash": Emit("–"); break;
                    case "bullet": Emit("•"); break;
                    case "lquote": Emit("‘"); break;
                    case "rquote": Emit("’"); break;
                    case "ldblquote": Emit("“"); break;
                    case "rdblquote": Emit("”"); break;
                    case "u":
                        {
                            int cu = hasNum ? (num < 0 ? num + 65536 : num) : 0;
                            Emit(((char)cu).ToString());
                            // 대신 쓸 글자(uc 개)를 건너뛴다
                            for (int k = 0; k < cur.Uc && i < n; k++)
                            {
                                if (s[i] == '\\' && i + 3 < n && s[i + 1] == '\'') i += 4;
                                else if (s[i] != '{' && s[i] != '}' && s[i] != '\\') i++;
                            }
                            break;
                        }
                    case "b": cur.A = cur.A with { Bold = !hasNum || num != 0 }; break;
                    case "i": cur.A = cur.A with { Italic = !hasNum || num != 0 }; break;
                    case "ul": case "uld": case "uldb": case "ulw": cur.A = cur.A with { Underline = !hasNum || num != 0 }; break;
                    case "ulnone": cur.A = cur.A with { Underline = false }; break;
                    case "strike": cur.A = cur.A with { Strike = !hasNum || num != 0 }; break;
                    case "plain": cur.A = Attr.Default; break;
                    case "cf":
                        {
                            int argb = hasNum && num >= 0 && num < colors.Count ? colors[num] : 0;
                            if (argb == defaultArgb) argb = 0;
                            cur.A = cur.A with { Color = argb };
                            break;
                        }
                    case "red": if (inColorTbl) { cr = num; haveRgb = true; } break;
                    case "green": if (inColorTbl) cg = num; break;
                    case "blue": if (inColorTbl) cb = num; break;
                }
                continue;
            }
            if (c == ';' && inColorTbl)
            {
                colors.Add(haveRgb ? unchecked((int)(0xFF000000u | (uint)(cr << 16) | (uint)(cg << 8) | (uint)cb)) : 0);
                cr = cg = cb = 0; haveRgb = false; i++; continue;
            }
            if (c == '\r' || c == '\n') { i++; continue; }
            FlushBytes();
            Emit(c.ToString()); i++;
        }
        FlushBytes();
        var runs = new FormatRuns(text.Length);
        int pos = 0;
        foreach (var (l, a) in attrs) { if (!a.IsDefault) runs.Apply(pos, l, _ => a); pos += l; }
        return (text.ToString(), runs);
    }

    /// <summary>글과 서식 구간을 RTF로 쓴다(RichEdit도 읽는다). 서식이 하나도 없으면 빈 문자열.</summary>
    public static string Write(string text, FormatRuns runs, string fontName, float sizePt, int defaultColorArgb)
    {
        if (runs.AllDefault) return "";
        var colorList = new List<int> { defaultColorArgb };
        foreach (var (_, a) in runs.All()) if (a.Color != 0 && !colorList.Contains(a.Color)) colorList.Add(a.Color);
        var sb = new StringBuilder();
        sb.Append("{\\rtf1\\ansi\\ansicpg949\\deff0\\uc1");
        sb.Append("{\\fonttbl{\\f0\\fnil\\fcharset129 ").Append(EscapeAscii(fontName)).Append(";}}");
        sb.Append("{\\colortbl ;");
        foreach (int col in colorList) sb.Append($"\\red{(col >> 16) & 255}\\green{(col >> 8) & 255}\\blue{col & 255};");
        sb.Append('}');
        sb.Append("\\viewkind4\\pard\\f0\\fs").Append((int)Math.Round(sizePt * 2));
        int pos = 0;
        var cur = Attr.Default;
        sb.Append(' ');
        foreach (var (len, a) in runs.All())
        {
            // 서식 바뀜
            if (a.Bold != cur.Bold) sb.Append(a.Bold ? "\\b " : "\\b0 ");
            if (a.Italic != cur.Italic) sb.Append(a.Italic ? "\\i " : "\\i0 ");
            if (a.Underline != cur.Underline) sb.Append(a.Underline ? "\\ul " : "\\ulnone ");
            if (a.Strike != cur.Strike) sb.Append(a.Strike ? "\\strike " : "\\strike0 ");
            if (a.Color != cur.Color) sb.Append("\\cf").Append(a.Color == 0 ? 1 : colorList.IndexOf(a.Color) + 1).Append(' ');
            cur = a;
            AppendText(sb, text, pos, len);
            pos += len;
        }
        sb.Append("}");
        return sb.ToString();
    }

    private static string EscapeAscii(string s)
    {
        // 글꼴 이름: 영문은 그대로, 한글 등은 RTF가 쓰는 ANSI(949) 글자 코드(\'xx)로 쓴다
        var sb = new StringBuilder();
        foreach (byte b in Encoding.GetEncoding(949).GetBytes(s))
        {
            if (b < 128 && b != '\\' && b != '{' && b != '}' && b != ';') sb.Append((char)b);
            else if (b >= 128) sb.Append("\\'").Append(b.ToString("x2"));
        }
        return sb.ToString();
    }

    private static void AppendText(StringBuilder sb, string text, int at, int len)
    {
        for (int k = at; k < at + len; k++)
        {
            char ch = text[k];
            if (ch == '\n') { sb.Append("\\par "); }
            else if (ch == '\t') sb.Append("\\tab ");
            else if (ch == '\\' || ch == '{' || ch == '}') sb.Append('\\').Append(ch);
            else if (ch < 32) { }                     // 다른 제어 글자는 쓰지 않는다
            else if (ch < 128) sb.Append(ch);
            else sb.Append("\\u").Append((short)ch).Append('?');
        }
    }
}
