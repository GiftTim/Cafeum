using Color = System.Drawing.Color;

namespace Cafeum.Engine;

/// <summary>
/// 새 편집 엔진 시험 창(편집 가능 · 저장 안 함): 지금 보던 글의 복사본을 새 엔진으로 고쳐 볼 수 있다.
/// 글자 넣기 · 지우기 · 붙여넣기 · 잘라내기 · 되돌리기(Ctrl+Z/Y) · 한글 조합 · 선택 · 이동 · 휠 · Ctrl+휠(배율)을 써 볼 수 있다.
/// 고친 글은 원래 글에 반영되지 않고 저장되지도 않는다(창을 닫으면 사라진다).
/// </summary>
internal sealed class EngineTestForm : Form
{
    private readonly EngineView view = new() { Dock = DockStyle.Fill };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(8, 0, 0, 0) };


    public EngineTestForm(string text, string font, float sizePt, float linePercent, float pageWmm, float pageHmm, float topMm, float bottomMm, float leftMm, float rightMm, ParaFmt? fmt = null)
    {
        Text = "새 편집 엔진 시험 (고칠 수 있지만 저장하지 않아요)";
        StartPosition = FormStartPosition.CenterParent;
        Width = 1000; Height = 800;
        status.TextAlign = ContentAlignment.MiddleLeft;
        float D(float mm) => mm * 96f / 25.4f;
        var d = view.Doc;
        d.PageW = D(pageWmm); d.PageH = D(pageHmm); d.MTop = D(topMm); d.MBottom = D(bottomMm); d.MLeft = D(leftMm); d.MRight = D(rightMm);
        d.Font = font; d.SizePt = sizePt; d.LinePercent = linePercent;
        if (fmt != null) d.Fmt = fmt;
        Controls.Add(view); Controls.Add(status);
        view.LogInput = true; // 입력 문제를 찾도록 글자 · 키 · 입력기 메시지를 cafeum.log에 남긴다
        view.DocText = text;
        view.SelectionChanged += (_, _) => UpdateStatus();
        view.DocChanged += (_, _) => { dirty = true; UpdateStatus(); };
        UpdateStatus();
        Shown += (_, _) => view.Focus();
    }

    private bool dirty;

    private void UpdateStatus()
    {
        var c = view.CaretRect();
        status.Text = $"쪽 {c.Page + 1}/{view.Doc.PageCount}   커서 {view.Caret:N0}/{view.Doc.Length:N0}   선택 {view.SelLength:N0}자   배율 {view.Zoom * 100:0}%   {(dirty ? "고침(저장 안 함)" : "")}{(view.IsComposing ? "   조합 중" : "")}";
    }
}
