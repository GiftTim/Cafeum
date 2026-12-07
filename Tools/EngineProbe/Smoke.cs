using Cafeum.Engine;

/// <summary>창에 실제로 그려 보고(HwndRenderTarget) 키 · 마우스 입력을 흉내내 본다. 오류가 나면 EngineLog로 찍힌다.</summary>
static class Smoke
{
    public static void Run()
    {
        var text = string.Join("\n", Enumerable.Range(1, 300).Select(i => i + "번째 문단입니다. 새 편집 엔진 시험용 글입니다. 쪽을 넘어가는 선택과 이동을 확인합니다."));
        var form = new EngineTestForm(text, "함초롬바탕", 11f, 160f, 210, 297, 15, 10, 15, 10);
        var t = new System.Windows.Forms.Timer { Interval = 300 }; int s = 0;
        var viewField = typeof(EngineTestForm).GetField("view", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        EngineView v = null!;
        t.Tick += (_, _) =>
        {
            s++;
            if (s == 1) { v = (EngineView)viewField.GetValue(form)!; Console.WriteLine($"창 그리기 시작: 쪽 {v.Doc.PageCount}, 크기 {v.Width}x{v.Height}"); v.Select(100, 4000); Console.WriteLine($"선택 {v.SelStart}~{v.SelStart + v.SelLength}"); }
            if (s == 2) { v.Zoom = 0.5f; Console.WriteLine("배율 50%"); }
            if (s == 3) { v.Select(5000, 5000); Console.WriteLine($"커서 5000, 자리 {v.CaretRect()}"); }
            if (s == 4) { v.Zoom = 2f; v.Select(v.Doc.Length, v.Doc.Length); Console.WriteLine("배율 200%, 글 끝으로"); }
            if (s == 5) { Console.WriteLine("끝"); t.Stop(); form.Close(); }
        };
        form.Shown += (_, _) => t.Start();
        Application.Run(form);
    }
}
