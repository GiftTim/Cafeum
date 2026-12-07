using System.Drawing.Imaging;
using Cafeum.Engine;
using Vortice.Direct2D1;
using Vortice.DXGI;

/// <summary>4단계 시험: 나란히 보기(1~4칸) · 이름 · 상세 정보 쪽 · 폭 맞춤 · 쪽 맞춤 · 창에 맞춰 자동 · 쪽이 어디 놓여도 클릭이 같은 글자를 가리키는가.</summary>
static class Stage4
{
    static string Sig(EngineText d) => string.Join(",", d.Lines.Take(300).Select(l => $"{l.Start}:{l.Len}:{l.Page}"));

    static EngineView Make(int w, int h)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 1; i <= 1200; i++) sb.Append(i + "번째 문단입니다. 이곳 빌어먹을 선협 속 세상에 떨어진 지 십 년의 세월. 종족을 초월한 절대자들과 언제 다가올지 모르는 상식과 논리를 무시하는 수많은 위협들이 가득한 세계.\n");
        var v = new EngineView { Width = w, Height = h, HeaderTitle = "범인(凡人), 범부(凡夫)", HeaderInfo = "초고 · 쓰는 중" };
        v.Doc.Fmt = new ParaFmt(First: 13f, After: 3f);
        v.DocText = sb.ToString();
        return v;
    }

    public static void Run()
    {
        var rnd = new Random(31);
        var v = Make(1100, 800);
        string baseSig = Sig(v.Doc);

        // A. 칸 수를 바꿔도 글 배치는 그대로(쪽 나눔은 쪽 크기만으로 정해진다) + 쪽이 격자에 맞게 놓인다
        int bad = 0;
        foreach (int cols in new[] { 1, 2, 3, 4 })
        {
            v.Columns = cols;
            if (Sig(v.Doc) != baseSig) bad++;
            var p0 = v.PageOriginForTest(0); var p1 = v.PageOriginForTest(1); var h = v.HeaderOriginForTest();
            string where = cols == 1 ? $"이름 쪽 위, 본문 1쪽은 그 아래(y 차 {p0.Y - h.Y:0})" : $"이름 쪽이 첫 칸, 본문 1쪽은 둘째 칸(x 차 {p0.X - h.X:0}, y 차 {p0.Y - h.Y:0})";
            Console.WriteLine($"[A] {cols}칸: {where}, 2쪽 위치 ({p1.X:0},{p1.Y:0}) 세계 크기 {v.WorldSizeForTest().W:0}x{v.WorldSizeForTest().H:0}");
        }
        Console.WriteLine($"    칸 수를 바꿀 때 글 배치가 달라진 경우 {bad}건");

        // B. 칸 수 · 배율 · 스크롤 위치가 달라도 "글 번호 → 화면 점 → 글 번호"가 맞는다
        int miss = 0, tries = 0;
        foreach (int cols in new[] { 1, 2, 3, 4 })
            foreach (float z in new[] { 0.5f, 0.75f, 1f, 1.5f })
            {
                v.Columns = cols; v.Zoom = z;
                for (int k = 0; k < 150; k++)
                {
                    v.SetScrollForTest(rnd.Next(0, 300), rnd.Next(0, 800));
                    int idx = rnd.Next(v.Doc.Length); var pt = v.CaretClientPoint(idx);
                    int back = v.IndexAtPoint(pt); tries++;
                    var c1 = v.Doc.CaretPos(idx); var c2 = v.Doc.CaretPos(back);
                    if (c1.Page != c2.Page || Math.Abs(c1.X - c2.X) > 2.5f / (z * 1.5f) || Math.Abs(c1.Y - c2.Y) > 0.1f) miss++;
                }
            }
        Console.WriteLine($"[B] 4가지 칸 수 × 4가지 배율 × 스크롤 임의: 클릭 왕복 {tries}번 중 어긋남 {miss}건");

        // C. 폭 맞춤 · 쪽 맞춤 · 창에 맞춰 자동
        v.SetScrollForTest(0, 0);
        foreach (int cols in new[] { 1, 2, 3, 4 })
        {
            v.Columns = cols; v.Zoom = 1f;
            v.FitWidth(); var ww = v.WorldSizeForTest();
            float fw = v.Zoom;
            v.FitPage(); float fp = v.Zoom;
            v.AutoFit = true; float af = v.Zoom;
            Console.WriteLine($"[C] {cols}칸: 폭 맞춤 {fw * 100:0}% (격자 폭 {ww.W:0} / 창 {v.Width}), 쪽 맞춤 {fp * 100:0}%, 자동 {af * 100:0}%");
        }
        // 창 크기를 바꾸면 자동은 다시 맞는다. 맞춤은 늘 25~100%, 격자 폭이 창 안
        int ok = 0, total = 0;
        foreach (int cols in new[] { 1, 2, 3, 4 })
        {
            v.Columns = cols; v.AutoFit = true;
            foreach (int w in new[] { 500, 700, 900, 1200, 1600, 2400 })
            {
                v.Width = w; v.Height = 700; total++;
                var ws = v.WorldSizeForTest();
                bool inRange = v.Zoom >= 0.249f && v.Zoom <= 1.001f;
                bool fits = ws.W <= v.Width + 1f || v.Zoom <= 0.2501f; // 25%에서도 안 들어가면 어쩔 수 없다
                if (inRange && fits) ok++; else Console.WriteLine($"    어긋남: {cols}칸 창폭 {w}: 배율 {v.Zoom * 100:0}% 격자 폭 {ws.W:0}");
            }
        }
        Console.WriteLine($"    창에 맞춰 자동: {total}가지 중 맞음 {ok}가지");
        // 직접 배율을 바꾸면 자동이 풀린다
        v.AutoFit = true; v.Zoom = 0.8f;
        Console.WriteLine($"    직접 배율을 바꾸면 자동 해제: {(v.AutoFit ? "안 풀림" : "풀림")}");

        // D. 그림: 2칸(이름 쪽이 첫 칸) · 3칸
        foreach (int cols in new[] { 2, 3 })
        {
            var pv = Make(1000, 620);
            pv.Columns = cols; pv.Doc.Fmt = new ParaFmt(First: 13f, After: 3f);
            pv.AutoFit = true; // 창에 맞춘다
            pv.Select(pv.Doc.Lines[40].Start, pv.Doc.Lines[130].Start);
            using var bmp = new Bitmap(1000, 620, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    using var d2d = D2D1.D2D1CreateFactory<ID2D1Factory>();
                    var props = new RenderTargetProperties(RenderTargetType.Default, new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f, RenderTargetUsage.None, FeatureLevel.Default);
                    using var rt = d2d.CreateDCRenderTarget(props);
                    rt.BindDC(hdc, new Vortice.RawRect(0, 0, 1000, 620));
                    rt.BeginDraw(); pv.Draw(rt, 1000, 620, 0, 0); rt.EndDraw();
                }
                finally { g.ReleaseHdc(hdc); }
            }
            string path = Path.Combine(AppContext.BaseDirectory, $"stage4_{cols}.png");
            bmp.Save(path, ImageFormat.Png);
            Console.WriteLine($"[D] {cols}칸 그림 (배율 {pv.Zoom * 100:0}%): {path}");
        }
    }
}
