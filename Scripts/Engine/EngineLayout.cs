using Vortice.DirectWrite;

namespace Cafeum.Engine;

/// <summary>한 줄의 자리: 문단 글에서의 시작 번호 · 글자 수(줄바꿈 제외) · 문단 맨 위에서의 높이 위치 · 줄 높이. 단위는 논리 크기(1/96인치).</summary>
internal readonly record struct LineSpan(int Start, int Length, float Top, float Height);

/// <summary>한 문단을 배치한 결과. 배치는 화면 배율과 상관없는 논리 크기(DIP, 소수점)로 하므로 배율이 달라져도 줄바꿈 · 쪽 나눔이 늘 같다.</summary>
internal sealed class ParaLayout : IDisposable
{
    public IDWriteTextLayout Layout { get; }
    public IDWriteTextFormat Format { get; }
    public LineSpan[] Lines { get; }
    public float Height { get; }
    public string Text { get; }
    public ParaLayout(string text, IDWriteTextFormat format, IDWriteTextLayout layout, LineSpan[] lines, float height) { Text = text; Format = format; Layout = layout; Lines = lines; Height = height; }
    public void Dispose() { Layout.Dispose(); Format.Dispose(); }
}

/// <summary>
/// 새 편집 엔진의 배치(0단계). 문단마다 DirectWrite 글 배치(IDWriteTextLayout)를 만든다.
/// · 단위는 1/96인치(DIP)이고 소수점이다 → 글자 폭 · 줄 높이가 정수로 반올림되지 않아 배율과 무관하다.
/// · 줄 나눔은 한글 "글자 단위"(어느 글자에서나 줄을 바꾼다). 줄 높이는 모든 줄이 같은 값(균일).
/// </summary>
internal static class EngineLayout
{
    private static readonly IDWriteFactory Factory = DWrite.DWriteCreateFactory<IDWriteFactory>();

    public static IDWriteFactory DWriteFactory => Factory;

    /// <summary>글 text를 폭 widthDip의 칸에 배치한다. sizePt는 글자 크기(pt), lineHeightDip는 한 줄의 높이.</summary>
    public static ParaLayout Layout(string text, string fontName, float sizePt, float widthDip, float lineHeightDip, bool charWrap = true)
    {
        float sizeDip = sizePt * 96f / 72f;
        var format = Factory.CreateTextFormat(fontName, null!, FontWeight.Normal, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, sizeDip, "ko-KR");
        format.WordWrapping = charWrap ? WordWrapping.Character : WordWrapping.Wrap;
        format.SetLineSpacing(LineSpacingMethod.Uniform, lineHeightDip, lineHeightDip * 0.8f);
        var layout = Factory.CreateTextLayout(text, format, widthDip, 1_000_000f);
        var metrics = new LineMetrics[Math.Max(1, (int)layout.Metrics.LineCount)];
        layout.GetLineMetrics(metrics, out uint lineCount);
        if (lineCount < metrics.Length) Array.Resize(ref metrics, (int)lineCount);
        var lines = new LineSpan[metrics.Length];
        int pos = 0; float top = 0;
        for (int i = 0; i < metrics.Length; i++)
        {
            int len = (int)(metrics[i].Length - metrics[i].NewlineLength);
            lines[i] = new LineSpan(pos, len, top, metrics[i].Height);
            pos += (int)metrics[i].Length; top += metrics[i].Height;
        }
        return new ParaLayout(text, format, layout, lines, top);
    }
}

/// <summary>엔진의 오류 기록 연결(앱에서는 AppLog로 이어 준다. 시험 도구에서는 콘솔).</summary>
internal static class EngineLog
{
    public static Action<string, Exception?> Hook = (m, e) => Console.WriteLine(m + (e == null ? "" : " " + e.Message));
    public static void Write(string msg, Exception? ex = null) => Hook(msg, ex);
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
