using Cafeum.Engine;

/// <summary>창 크기 · 배율을 바꿔도 줄바꿈(한 줄에 들어가는 글자)이 그대로인지 본다.</summary>
static class ResizeTest
{
    public static void Run()
    {
        var text = string.Join("\n", Enumerable.Range(1, 300).Select(i => i + "번째 문단입니다. 새 편집 엔진 시험용 글입니다. 쪽을 넘어가는 선택과 이동을 확인합니다."));
        var form = new EngineTestForm(text, "함초롬바탕", 11f, 160f, 210, 297, 15, 10, 15, 10, new ParaFmt(First: 13f));
        var viewField = typeof(EngineTestForm).GetField("view", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var t = new System.Windows.Forms.Timer { Interval = 300 }; int s = 0;
        EngineView v = null!; string baseSig = "";
        string Sig() => string.Join(",", v.Doc.Lines.Take(200).Select(l => $"{l.Start}:{l.Len}:{l.Page}"));
        int mismatch = 0;
        t.Tick += (_, _) =>
        {
            s++;
            if (s == 1) { v = (EngineView)viewField.GetValue(form)!; baseSig = Sig(); Console.WriteLine($"기준: 줄 {v.Doc.Lines.Count}, 쪽 {v.Doc.PageCount}, 첫 줄 글자 {v.Doc.Lines[0].Len}, 창 {form.Width}x{form.Height}"); form.Width = 700; }
            else if (s == 2) { if (Sig() != baseSig) mismatch++; Console.WriteLine($"창 폭 700: 첫 줄 글자 {v.Doc.Lines[0].Len}, 줄 {v.Doc.Lines.Count}, 보기 폭 {v.Width}"); form.Width = 1500; form.Height = 500; }
            else if (s == 3) { if (Sig() != baseSig) mismatch++; Console.WriteLine($"창 1500x500: 첫 줄 글자 {v.Doc.Lines[0].Len}, 줄 {v.Doc.Lines.Count}"); v.Zoom = 0.3f; }
            else if (s == 4) { if (Sig() != baseSig) mismatch++; Console.WriteLine($"배율 30%: 첫 줄 글자 {v.Doc.Lines[0].Len}"); v.Zoom = 3f; }
            else if (s == 5) { if (Sig() != baseSig) mismatch++; Console.WriteLine($"배율 300%: 첫 줄 글자 {v.Doc.Lines[0].Len}, 줄바꿈이 달라진 경우 {mismatch}건"); t.Stop(); form.Close(); }
        };
        form.Shown += (_, _) => t.Start();
        Application.Run(form);
    }
}
