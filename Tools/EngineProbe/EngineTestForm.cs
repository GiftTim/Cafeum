using Color = System.Drawing.Color;

namespace Cafeum.Engine;

/// <summary>
/// 새 편집 엔진 시험 창(편집 가능 · 저장 안 함): 지금 보던 글(과 서식)의 복사본을 새 엔진으로 고쳐 볼 수 있다.
/// 글자 넣기 · 지우기 · 붙여넣기 · 잘라내기 · 되돌리기(Ctrl+Z/Y) · 한글 조합 · 선택 · 이동 · 휠 · Ctrl+휠(배율),
/// 굵게(Ctrl+B) · 기울임(Ctrl+I) · 밑줄(Ctrl+U) · 취소선 · 글자색을 써 볼 수 있다. 서식 보관본(.rtf)이 있으면 함께 읽어 보여 준다.
/// 고친 글은 원래 글에 반영되지 않고 저장되지도 않는다(창을 닫으면 사라진다).
/// </summary>
internal sealed class EngineTestForm : Form
{
    private readonly EngineView view = new() { Dock = DockStyle.Fill };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(8, 0, 0, 0) };
    private readonly ToolStrip bar = new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top };
    private readonly ToolStripButton bBold = new("B") { ToolTipText = "굵게 (Ctrl+B)" };
    private readonly ToolStripButton bItalic = new("I") { ToolTipText = "기울임 (Ctrl+I)" };
    private readonly ToolStripButton bUnder = new("U") { ToolTipText = "밑줄 (Ctrl+U)" };
    private readonly ToolStripButton bStrike = new("S") { ToolTipText = "취소선" };
    private readonly ToolStripButton bColor = new("글자색…") { ToolTipText = "글자색 고르기" };
    private readonly ToolStripButton bPlain = new("기본색") { ToolTipText = "글자색을 기본색으로" };
    private readonly ToolStripDropDownButton bView = new("쪽 보기 ▾");
    private bool dirty;
    private string rtfNote = "";

    public EngineTestForm(string text, string font, float sizePt, float linePercent, float pageWmm, float pageHmm, float topMm, float bottomMm, float leftMm, float rightMm, ParaFmt? fmt = null, string? rtf = null, int cols = 1, string headerTitle = "", string headerInfo = "")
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
        view.LogInput = true; // 입력 문제를 찾도록 글자 · 키 · 입력기 메시지를 cafeum.log에 남긴다

        bBold.Font = new Font(Font, FontStyle.Bold); bItalic.Font = new Font(Font, FontStyle.Italic);
        bUnder.Font = new Font(Font, FontStyle.Underline); bStrike.Font = new Font(Font, FontStyle.Strikeout);
        bBold.Click += (_, _) => { view.ToggleBold(); view.Focus(); };
        bItalic.Click += (_, _) => { view.ToggleItalic(); view.Focus(); };
        bUnder.Click += (_, _) => { view.ToggleUnderline(); view.Focus(); };
        bStrike.Click += (_, _) => { view.ToggleStrike(); view.Focus(); };
        bColor.Click += (_, _) => { using var dlg = new ColorDialog { FullOpen = true }; if (dlg.ShowDialog(this) == DialogResult.OK) view.SetColor(dlg.Color); view.Focus(); };
        bPlain.Click += (_, _) => { view.SetColor(null); view.Focus(); };
        bar.Items.AddRange(new ToolStripItem[] { bBold, bItalic, bUnder, bStrike, new ToolStripSeparator(), bColor, bPlain });
        BuildViewMenu();
        bar.Items.AddRange(new ToolStripItem[] { new ToolStripSeparator(), bView });
        view.HeaderTitle = headerTitle; view.HeaderInfo = headerInfo;
        view.Columns = Math.Clamp(cols, 1, 4);
        view.AutoFit = true; // 처음에는 창에 맞춰 자동
        Controls.Add(view); Controls.Add(status); Controls.Add(bar);

        view.DocText = text;
        if (!string.IsNullOrEmpty(rtf)) rtfNote = view.LoadRtf(rtf) ? "서식을 불러왔어요" : "서식 보관본을 읽지 못했어요(글과 달라요)";
        view.SelectionChanged += (_, _) => UpdateStatus();
        view.DocChanged += (_, _) => { dirty = true; UpdateStatus(); };
        UpdateStatus();
        Shown += (_, _) => view.Focus();
    }

    /// <summary>쪽 보기 메뉴: 나란히 보기(1~4쪽) · 폭 맞춤 · 쪽 맞춤 · 창에 맞춰 자동 · 100%.</summary>
    private void BuildViewMenu()
    {
        void Fill()
        {
            bView.DropDownItems.Clear();
            for (int c = 1; c <= 4; c++)
            {
                int cc = c;
                bView.DropDownItems.Add(new ToolStripMenuItem(c == 1 ? "1쪽 (세로로)" : $"{c}쪽 나란히", null, (_, _) => { view.Columns = cc; UpdateStatus(); view.Focus(); }) { Checked = view.Columns == c });
            }
            bView.DropDownItems.Add(new ToolStripSeparator());
            bView.DropDownItems.Add(new ToolStripMenuItem("폭 맞춤", null, (_, _) => { view.FitWidth(); UpdateStatus(); view.Focus(); }));
            bView.DropDownItems.Add(new ToolStripMenuItem("쪽 맞춤", null, (_, _) => { view.FitPage(); UpdateStatus(); view.Focus(); }));
            bView.DropDownItems.Add(new ToolStripMenuItem("창에 맞춰 자동", null, (_, _) => { view.AutoFit = !view.AutoFit; UpdateStatus(); view.Focus(); }) { Checked = view.AutoFit });
            bView.DropDownItems.Add(new ToolStripMenuItem("100%", null, (_, _) => { view.Zoom = 1f; UpdateStatus(); view.Focus(); }));
        }
        bView.DropDownOpening += (_, _) => Fill();
        Fill();
    }

    private void UpdateStatus()
    {
        var c = view.CaretRect();
        var a = view.CurrentAttr;
        bBold.Checked = a.Bold; bItalic.Checked = a.Italic; bUnder.Checked = a.Underline; bStrike.Checked = a.Strike;
        status.Text = $"쪽 {c.Page + 1}/{view.Doc.PageCount}   커서 {view.Caret:N0}/{view.Doc.Length:N0}   선택 {view.SelLength:N0}자   배율 {view.Zoom * 100:0}%{(view.AutoFit ? "(자동)" : "")}   {view.Columns}쪽 보기   {(dirty ? "고침(저장 안 함)" : "")}{(view.IsComposing ? "   조합 중" : "")}   {rtfNote}";
    }
}
