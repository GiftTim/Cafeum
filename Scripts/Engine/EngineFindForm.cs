namespace Cafeum.Engine;

/// <summary>찾기 · 바꾸기 창(떠 있는 작은 창): 다음 찾기 · 이전 찾기 · 바꾸기 · 모두 바꾸기.</summary>
internal sealed class EngineFindForm : Form
{
    private readonly EngineView view;
    private readonly TextBox find = new() { Left = 82, Top = 10, Width = 250 };
    private readonly TextBox repl = new() { Left = 82, Top = 40, Width = 250 };
    private readonly CheckBox matchCase = new() { Left = 82, Top = 70, Width = 200, Text = "대소문자 구분" };
    private readonly Label info = new() { Left = 12, Top = 98, Width = 520, Height = 20 };
    private readonly Button next = new() { Left = 345, Top = 9, Width = 90, Height = 26, Text = "다음 찾기" };
    private readonly Button prev = new() { Left = 345, Top = 39, Width = 90, Height = 26, Text = "이전 찾기" };
    private readonly Button one = new() { Left = 440, Top = 9, Width = 90, Height = 26, Text = "바꾸기" };
    private readonly Button all = new() { Left = 440, Top = 39, Width = 90, Height = 26, Text = "모두 바꾸기" };

    public EngineFindForm(EngineView owner)
    {
        view = owner;
        Text = "찾기 · 바꾸기";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; TopMost = false;
        ClientSize = new Size(545, 125);
        Controls.AddRange(new Control[] { new Label { Left = 12, Top = 13, Width = 66, Text = "찾을 글" }, new Label { Left = 12, Top = 43, Width = 66, Text = "바꿀 글" }, find, repl, matchCase, info, next, prev, one, all });
        KeyPreview = true;
        next.Click += (_, _) => Go(true);
        prev.Click += (_, _) => Go(false);
        one.Click += (_, _) => { bool did = view.ReplaceCurrent(find.Text, repl.Text, matchCase.Checked); info.Text = did ? "바꿨어요" : "먼저 찾은 글을 골라 주세요(다음 찾기)"; };
        all.Click += (_, _) => { int n = view.ReplaceAll(find.Text, repl.Text, matchCase.Checked); info.Text = n > 0 ? $"{n}곳을 바꿨어요(Ctrl+Z로 한 번에 되돌려요)" : "찾지 못했어요"; };
        find.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Go(!e.Shift); e.SuppressKeyPress = true; } };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { Close(); view.Focus(); } };
    }

    private void Go(bool forward)
    {
        if (find.Text.Length == 0) { info.Text = "찾을 글을 적어 주세요"; return; }
        info.Text = view.FindNext(find.Text, matchCase.Checked, forward) ? "" : "찾지 못했어요";
    }

    public void Prepare(string seed, bool replace)
    {
        if (seed.Length > 0) find.Text = seed;
        one.Enabled = all.Enabled = repl.Enabled = !view.ReadOnly;
        Activate();
        (replace ? repl : find).Focus();
        find.SelectAll();
    }
}
