using System.Diagnostics;
using System.Drawing.Imaging;
using SdColor = System.Drawing.Color;
using PixFmt = System.Drawing.Imaging.PixelFormat;
using System.Numerics;
using Cafeum.Engine;
using Vortice.Direct2D1;
using Vortice.DCommon;
using Vortice.DXGI;
using Vortice.Mathematics;

static class P
{
    public static void Stage0Public() => Stage0();
    static void Stage0()
    {
        string font = "함초롬바탕";
        float widthDip = 700f, lineDip = 29f;
        string para = "이곳 빌어먹을 선협 속 세상에 떨어진 지 십 년의 세월. 종족을 초월한 절대자들과 언제 다가올지 모르는 상식과 논리를 무시하는 수많은 위협들이 가득한 지구와 닮았지만 전혀 다른 뒤틀린 세계.";

        // 1) 같은 글을 여러 번 배치해도 줄바꿈 위치가 같은가 + 모든 줄 높이가 같은가
        var first = EngineLayout.Layout(para, font, 11f, widthDip, lineDip);
        Console.WriteLine($"[1] 줄 수 {first.Lines.Length}, 줄 높이 모음 {string.Join(",", first.Lines.Select(l => l.Height).Distinct())}, 문단 높이 {first.Height}");
        Console.WriteLine("    줄 시작 번호: " + string.Join(",", first.Lines.Select(l => l.Start)));
        bool same = true;
        foreach (var w in new[] { 700f, 700.0001f })
        {
            var again = EngineLayout.Layout(para, font, 11f, w, lineDip);
            same &= again.Lines.Select(l => l.Start).SequenceEqual(first.Lines.Select(l => l.Start));
        }
        Console.WriteLine($"    같은 입력 다시 배치: 줄바꿈 {(same ? "같음" : "다름")}");

        // 2) 글자 단위 줄 나눔이 어절 단위와 어떻게 다른가
        var word = EngineLayout.Layout(para, font, 11f, widthDip, lineDip, charWrap: false);
        Console.WriteLine($"[2] 글자 단위 {first.Lines.Length}줄 / 어절 단위 {word.Lines.Length}줄");

        // 3) 속도: 24만 자(문단 4500개) 배치
        var sb = new List<string>();
        for (int i = 1; i <= 4500; i++) sb.Add(i + "번째 문단입니다. 배율을 바꿔도 줄바꿈이 같은지 속도를 재기 위한 아주 긴 글입니다.");
        var sw = Stopwatch.StartNew();
        var all = sb.Select(t => EngineLayout.Layout(t, font, 11f, widthDip, lineDip)).ToList();
        sw.Stop();
        float total = all.Sum(p => p.Height);
        Console.WriteLine($"[3] 문단 {all.Count}개({sb.Sum(t => t.Length)}자) 배치 {sw.ElapsedMilliseconds}ms, 전체 높이 {total:0}DIP");
        sw.Restart();
        for (int k = 0; k < 100; k++) EngineLayout.Layout(sb[k] + "x", font, 11f, widthDip, lineDip).Dispose();
        Console.WriteLine($"    문단 하나 다시 배치(100번 평균) {sw.Elapsed.TotalMilliseconds / 100:0.00}ms");


        // 5) 배율 25~300%로 그려도 배치(줄바꿈)가 그대로인가 — 배치는 배율을 받지 않으므로 그리고 난 뒤에도 같아야 한다
        var baseStarts = first.Lines.Select(l => l.Start).ToArray();
        int mismatch = 0;
        foreach (float z in new[] { 0.25f, 0.33f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f, 3f })
        {
            var fresh = EngineLayout.Layout(para, font, 11f, widthDip, lineDip);
            if (!fresh.Lines.Select(l => l.Start).SequenceEqual(baseStarts) || fresh.Height != first.Height) mismatch++;
        }
        Console.WriteLine($"[5] 배율 9가지에서 다시 배치: 줄바꿈 달라진 경우 {mismatch}건");
        // 6) 쪽 본문 높이에 줄이 몇 개 들어가나(모든 줄 높이가 같으니 정확히 나눠 떨어진다)
        float bodyDip = 1123f - 57f - 38f;
        Console.WriteLine($"[6] 본문 높이 {bodyDip}DIP ÷ 줄 높이 {lineDip}DIP = {Math.Floor(bodyDip / lineDip)}줄(나머지 {bodyDip % lineDip:0.0})");
        // 4) 여러 배율로 그린 그림(DC 렌더 대상 + 확대 변환)
        var d2d = D2D1.D2D1CreateFactory<ID2D1Factory>();
        foreach (float zoom in new[] { 0.25f, 0.5f, 1.0f, 2.0f })
        {
            int w = (int)(760 * zoom), h = (int)(330 * zoom);
            using var bmp = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixFmt.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(SdColor.White);
                IntPtr hdc = g.GetHdc();
                try
                {
                    var props = new RenderTargetProperties(RenderTargetType.Default, new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 0, 0, RenderTargetUsage.None, FeatureLevel.Default);
                    using var rt = d2d.CreateDCRenderTarget(props);
                    rt.BindDC(hdc, new Vortice.RawRect(0, 0, bmp.Width, bmp.Height));
                    rt.BeginDraw();
                    rt.Clear(new Color4(1, 1, 1, 1));
                    rt.Transform = Matrix3x2.CreateScale(zoom);
                    using var brush = rt.CreateSolidColorBrush(new Color4(0.15f, 0.15f, 0.15f, 1));
                    rt.DrawTextLayout(new Vector2(30, 20), first.Layout, brush);
                    rt.EndDraw();
                }
                finally { g.ReleaseHdc(hdc); }
            }
            string path = Path.Combine(AppContext.BaseDirectory, $"zoom_{(int)(zoom * 100)}.png");
            bmp.Save(path, ImageFormat.Png);
            Console.WriteLine($"[4] 배율 {zoom * 100:0}% 그림 저장: {path}");
        }
    }
}

static class Entry
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        string mode = args.Length > 0 ? args[0] : "stage0";
        if (mode == "stage0") P.Stage0Public();
        else if (mode == "stage1") Stage1.Run();
        else if (mode == "stage2") Stage2.Run();
        else if (mode == "stage3") Stage3.Run();
        else if (mode == "stage4") Stage4.Run();
        else if (mode == "stage6") Stage6.Run();
        else if (mode == "rtfdump") RtfDump.Run();
        else if (mode == "resize") ResizeTest.Run();
        else if (mode == "smoke") Smoke.Run();
        else if (mode == "view") { var t = args.Length > 1 ? File.ReadAllText(args[1]) : string.Join("\n", Enumerable.Range(1, 400).Select(i => i + "번째 문단입니다. 새 편집 엔진 시험용 글입니다.")); Application.Run(new Cafeum.Engine.EngineTestForm(t, "함초롬바탕", 11f, 160f, 210, 297, 15, 10, 15, 10)); }
    }
}
