using Color = System.Drawing.Color;

namespace Cafeum.Engine;

/// <summary>
/// 새 편집 엔진 시험 창(읽기 전용): 지금 보던 글을 새 엔진으로 보여 준다. 클릭 · 끌기 · 더블클릭(낱말) · 트리플클릭(문단) · 방향키 · Home/End · PageUp/Down ·
/// Ctrl+방향키(낱말) · Shift 선택 · Ctrl+A · Ctrl+C · 휠(스크롤) · Ctrl+휠(배율)을 써 볼 수 있다. 글은 바뀌지 않고 저장도 하지 않는다.
/// </summary>
internal sealed class EngineTestForm : Form
{
    private readonly EngineView view = new() { Dock = DockStyle.Fill };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };

    public EngineTestForm(string text, string font, float sizePt, float linePercent, float pageWmm, float pageHmm, float topMm, float bottomMm, float leftMm, float rightMm)
    {
        Text = "새 편집 엔진 시험 (읽기 전용)";
        StartPosition = FormStartPosition.CenterParent;
        Width = 1000; Height = 800;
        float D(float mm) => mm * 96f / 25.4f;
        var d = view.Doc;
        d.PageW = D(pageWmm); d.PageH = D(pageHmm); d.MTop = D(topMm); d.MBottom = D(bottomMm); d.MLeft = D(leftMm); d.MRight = D(rightMm);
        d.Font = font; d.SizePt = sizePt; d.LinePercent = linePercent;
        Controls.Add(view); Controls.Add(status);
        view.DocText = text;
        view.SelectionChanged += (_, _) => UpdateStatus();
        UpdateStatus();
        Shown += (_, _) => view.Focus();
    }

    private void UpdateStatus()
    {
        var c = view.CaretRect();
        status.Text = $"쪽 {c.Page + 1}/{view.Doc.PageCount}   커서 {view.Caret:N0}/{view.Doc.Length:N0}   선택 {view.SelLength:N0}자   배율 {view.Zoom * 100:0}%   (읽기 전용)";
    }
}
