using Vortice.DirectWrite;

namespace Cafeum.Engine;

/// <summary>한 줄의 자리: 문단 글에서의 시작 번호 · 글자 수(줄바꿈 제외) · 문단 맨 위에서의 높이 위치 · 줄 높이. 단위는 논리 크기(1/96인치).</summary>
internal readonly record struct LineSpan(int Start, int Length, float Top, float Height);

/// <summary>문단 서식(문서 전체에 같게 쓴다). 길이는 모두 논리 크기(DIP).</summary>
internal sealed record ParaFmt(float First = 0f, float Left = 0f, float Right = 0f, float Before = 0f, float After = 0f, int Align = 0);

/// <summary>
/// 한 문단을 배치한 결과. 배치는 화면 배율과 상관없는 논리 크기(DIP, 소수점)로 하므로 배율이 달라져도 줄바꿈 · 쪽 나눔이 늘 같다.
/// 첫 줄 들여쓰기는 문단 맨 앞에 폭만 가진 자리 표시 글자 하나(U+3000, 글자 크기를 들여쓰기 폭에 맞춘다)를 끼워서 만든다.
/// 그래서 DirectWrite 글 번호와 문단 글 번호가 Pre(0 또는 1)만큼 어긋난다 → 바깥에서는 문단 글 번호(local)만 쓰고 이 어긋남은 여기서 맞춘다.
/// </summary>
internal sealed class ParaLayout : IDisposable
{
    public IDWriteTextLayout Layout { get; }
    public IDWriteTextFormat Format { get; }
    public LineSpan[] Lines { get; }
    public float Height { get; }
    public string Text { get; }
    public int Pre { get; }
    /// <summary>글자색이 있는 구간(배치 글 번호 기준: 시작 · 길이 · ARGB). 그릴 때 붓을 입힌다.</summary>
    public List<(int Start, int Len, int Color)> ColorRuns { get; } = new();
    public ParaLayout(string text, int pre, IDWriteTextFormat format, IDWriteTextLayout layout, LineSpan[] lines, float height) { Text = text; Pre = pre; Format = format; Layout = layout; Lines = lines; Height = height; }
    public void Dispose() { Layout.Dispose(); Format.Dispose(); }

    /// <summary>문단 글 번호 local의 (x, y) 자리(배치 안 좌표). trailing이면 그 글자의 오른쪽 끝.</summary>
    public (float X, float Y) PosXY(int local, bool trailing)
    {
        var (x, y, _) = Layout.PosXY(local + Pre, trailing);
        return (x, y);
    }

    /// <summary>점 (x, y)에 가장 가까운 문단 글 번호.</summary>
    public int PointToLocal(float x, float y) => Math.Clamp(Layout.PointToPos(x, y) - Pre, 0, Text.Length);

    /// <summary>문단 글 번호 [local, local+len)에 칠할 사각형들(배치 안 좌표).</summary>
    public HitTestMetrics[] Range(int local, int len) => Layout.HitTestTextRange((uint)(local + Pre), (uint)len, 0f, 0f);
}

/// <summary>
/// 새 편집 엔진의 배치. 문단마다 DirectWrite 글 배치(IDWriteTextLayout)를 만든다.
/// · 단위는 1/96인치(DIP)이고 소수점이다 → 글자 폭 · 줄 높이가 정수로 반올림되지 않아 배율과 무관하다.
/// · 줄 나눔은 한글 "글자 단위"(어느 글자에서나 줄을 바꾼다). 줄 높이는 모든 줄이 같은 값(균일).
/// </summary>
internal static class EngineLayout
{
    private static readonly IDWriteFactory Factory = DWrite.DWriteCreateFactory<IDWriteFactory>();

    public static IDWriteFactory DWriteFactory => Factory;

    /// <summary>글 text를 폭 widthDip의 칸에 배치한다. sizePt는 글자 크기(pt), lineHeightDip는 한 줄의 높이. fmt가 있으면 들여쓰기 · 정렬을 적용한다.</summary>
    public static ParaLayout Layout(string text, string fontName, float sizePt, float widthDip, float lineHeightDip, bool charWrap = true, ParaFmt? fmt = null, List<(int Start, int Len, Attr A)>? runs = null)
    {
        fmt ??= new ParaFmt();
        float sizeDip = sizePt * 96f / 72f;
        var format = Factory.CreateTextFormat(fontName, null!, FontWeight.Normal, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, sizeDip, "ko-KR");
        format.WordWrapping = charWrap ? WordWrapping.Character : WordWrapping.Wrap;
        format.TextAlignment = fmt.Align switch { 1 => TextAlignment.Center, 2 => TextAlignment.Trailing, 3 => TextAlignment.Justified, _ => TextAlignment.Leading };
        format.SetLineSpacing(LineSpacingMethod.Uniform, lineHeightDip, lineHeightDip * 0.8f);
        int pre = fmt.First > 0.01f ? 1 : 0;
        string lt = pre == 1 ? "　" + text : text;
        float w = Math.Max(20f, widthDip - fmt.Left - fmt.Right);
        var layout = Factory.CreateTextLayout(lt, format, w, 1_000_000f);
        if (pre == 1)
        {
            // 자리 표시 글자의 폭이 들여쓰기 폭과 같아지도록 글자 크기를 맞춘다(전각 공백은 보통 글자 크기만큼 넓다)
            var range = new TextRange(0, 1);
            layout.SetFontSize(fmt.First, range);
            layout.HitTestTextPosition(0, true, out float tx, out float ty, out HitTestMetrics hm0);
            float got = hm0.Width;
            if (got > 0.05f && Math.Abs(got - fmt.First) > 0.2f) layout.SetFontSize(fmt.First * fmt.First / got, range);
        }
        // 글자 서식(굵게 · 기울임 · 밑줄 · 취소선): 글자 폭에 영향을 주므로 줄 나눔을 재기 전에 건다. 글자색은 그릴 때 붓으로 입힌다
        var colorRuns = new List<(int, int, int)>();
        if (runs != null)
            foreach (var (rs, rl, a) in runs)
            {
                var tr = new TextRange((uint)(rs + pre), (uint)rl);
                if (a.Bold) layout.SetFontWeight(FontWeight.Bold, tr);
                if (a.Italic) layout.SetFontStyle(Vortice.DirectWrite.FontStyle.Italic, tr);
                if (a.Underline) layout.SetUnderline(true, tr);
                if (a.Strike) layout.SetStrikethrough(true, tr);
                if (a.Color != 0) colorRuns.Add((rs + pre, rl, a.Color));
            }
        var metrics = new LineMetrics[Math.Max(1, (int)layout.Metrics.LineCount)];
        layout.GetLineMetrics(metrics, out uint lineCount);
        if (lineCount < metrics.Length) Array.Resize(ref metrics, (int)lineCount);
        var lines = new LineSpan[metrics.Length];
        int pos = 0; float top = 0;
        for (int i = 0; i < metrics.Length; i++)
        {
            int len = (int)(metrics[i].Length - metrics[i].NewlineLength);
            int start = pos, lineLen = len;
            if (pre == 1) { if (i == 0) lineLen = Math.Max(0, len - 1); else start = pos - 1; }
            else start = pos;
            if (pre == 1 && i == 0) start = 0;
            lines[i] = new LineSpan(start, lineLen, top, metrics[i].Height);
            pos += (int)metrics[i].Length; top += metrics[i].Height;
        }
        var pl = new ParaLayout(text, pre, format, layout, lines, top);
        pl.ColorRuns.AddRange(colorRuns);
        return pl;
    }
}

/// <summary>엔진의 오류 기록 연결(앱에서는 AppLog로 이어 준다. 시험 도구에서는 콘솔).</summary>
internal static class EngineLog
{
    public static Action<string, Exception?> Hook = (m, e) => Console.WriteLine(m + (e == null ? "" : " " + e.Message));
    public static void Write(string msg, Exception? ex = null) { try { Hook(msg, ex); } catch { /* 기록 때문에 입력이 막히면 안 된다 */ } }
}

/// <summary>DirectWrite 호출을 쓰기 쉽게 감싼 것(글 번호는 int로).</summary>
internal static class DwExt
{
    /// <summary>글 번호 pos의 (x, y) 자리(문단 배치 안 좌표). trailing이면 그 글자의 오른쪽 끝.</summary>
    public static (float X, float Y, HitTestMetrics M) PosXY(this IDWriteTextLayout l, int pos, bool trailing)
    {
        l.HitTestTextPosition((uint)Math.Max(0, pos), trailing, out float x, out float y, out HitTestMetrics m);
        return (x, y, m);
    }

    /// <summary>점 (x, y)에 가장 가까운 글 번호(오른쪽 반이면 그 글자 뒤).</summary>
    public static int PointToPos(this IDWriteTextLayout l, float x, float y)
    {
        l.HitTestPoint(x, y, out SharpGen.Runtime.RawBool trailing, out SharpGen.Runtime.RawBool inside, out HitTestMetrics m);
        return (int)m.TextPosition + (trailing ? 1 : 0);
    }
}
