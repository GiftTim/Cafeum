using System.Drawing.Imaging;
using System.Numerics;
using Cafeum.Engine;
using Vortice.Direct2D1;
using Vortice.DXGI;

/// <summary>1단계 시험: 쪽 나눔 · 글 번호 ↔ 화면 자리 · 이동 · 선택 사각형 · 그림.</summary>
static class Stage1
{
    public static void Run()
    {
        var rnd = new Random(11);
        var doc = new EngineText();
        var sb = new System.Text.StringBuilder();
        for (int i = 1; i <= 1500; i++)
        {
            sb.Append(i + "번째 문단입니다. 이곳 빌어먹을 선협 속 세상에 떨어진 지 십 년의 세월. 종족을 초월한 절대자들과 언제 다가올지 모르는 상식과 논리를 무시하는 수많은 위협들이 가득한 세계.");
            if (i % 7 == 0) sb.Append('\n');   // 빈 문단
            sb.Append('\n');
        }
        string text = sb.ToString();
        doc.SetText(text);
        Console.WriteLine($"[A] 글 {text.Length}자, 문단 {doc.ParaCount}, 줄 {doc.Lines.Count}, 쪽 {doc.PageCount}");

        // A. 쪽 나눔: 쪽마다 줄 수가 본문에 들어가는 만큼 이하이고, 줄이 쪽 안에서 위에서 아래로 쌓인다
        int cap = (int)Math.Floor(doc.BodyH / doc.LineDip), bad = 0;
        for (int pg = 0; pg < doc.PageCount; pg++)
        {
            var (f, l) = doc.PageLines(pg);
            if (f < 0) { bad++; continue; }
            if (l - f + 1 > cap) bad++;
            for (int i = f + 1; i <= l; i++) if (doc.Lines[i].Y < doc.Lines[i - 1].Y + doc.Lines[i - 1].Height - 0.01f) bad++;
            float bottom = doc.Lines[l].Y + doc.Lines[l].Height;
            if (bottom > doc.PageH - doc.MBottom + 0.02f) bad++;
        }
        Console.WriteLine($"    쪽 규칙 어긋남 {bad}건 (쪽당 줄 {cap}줄 이하, 마지막 줄 아래가 본문 끝 {doc.PageH - doc.MBottom:0.0} 이하)");
        int sumLines = 0; for (int pg = 0; pg < doc.PageCount; pg++) { var (f, l) = doc.PageLines(pg); sumLines += l - f + 1; }
        Console.WriteLine($"    줄 합계 {sumLines} = 전체 줄 {doc.Lines.Count}: {(sumLines == doc.Lines.Count ? "맞음" : "다름")}");

        // B. 글 번호 → 커서 자리 → 그 자리를 눌렀을 때 글 번호
        int miss = 0, tries = 3000;
        for (int k = 0; k < tries; k++)
        {
            int idx = rnd.Next(doc.Length + 1);
            var c = doc.CaretPos(idx);
            int back = doc.HitTest(c.Page, c.X + 0.4f, c.Y + c.H * 0.5f);
            if (back != idx)
            {
                // 문단 끝(줄바꿈 앞) · 줄 끝은 같은 자리에 닿을 수 있다 → 다시 같은 자리인지 본다
                var c2 = doc.CaretPos(back);
                if (Math.Abs(c2.X - c.X) > 0.6f || c2.Page != c.Page || Math.Abs(c2.Y - c.Y) > 0.1f) miss++;
            }
        }
        Console.WriteLine($"[B] 글 번호 → 자리 → 글 번호 왕복 {tries}번 중 어긋남 {miss}건");

        // C. 이동
        int steps = 0, p = 0; while (p < doc.Length) { int q = doc.Right(p); if (q <= p) break; p = q; steps++; }
        int back2 = 0, pp = doc.Length; while (pp > 0) { int q = doc.Left(pp); if (q >= pp) break; pp = q; back2++; }
        Console.WriteLine($"[C] 오른쪽으로 끝까지 {steps}번(글 {doc.Length}자), 왼쪽으로 처음까지 {back2}번");
        // 아래로 한 줄씩: 줄 번호가 하나씩 늘어야 한다
        int cur = 0; float px = doc.CaretPos(0).X; int downs = 0, stuck = 0;
        for (int i = 0; i < doc.Lines.Count + 5; i++)
        {
            int nxt = doc.LineMove(cur, +1, px);
            if (nxt == cur) break;
            if (doc.LineOf(nxt) != doc.LineOf(cur) + 1 && nxt != doc.Length) stuck++;
            cur = nxt; downs++;
        }
        Console.WriteLine($"    아래로 {downs}번(줄 {doc.Lines.Count}개) 줄 건너뜀 {stuck}건, 마지막 번호 {cur}/{doc.Length}");
        int ups = 0; for (int i = 0; i < doc.Lines.Count + 5; i++) { int nxt = doc.LineMove(cur, -1, px); if (nxt == cur) break; cur = nxt; ups++; }
        Console.WriteLine($"    위로 {ups}번, 처음 번호 {cur}");
        // Home / End
        int hm = 0; for (int k = 0; k < 500; k++) { int idx = rnd.Next(doc.Length); int s = doc.LineStart(idx), e = doc.LineEnd(idx); if (!(s <= idx && idx <= e)) hm++; }
        Console.WriteLine($"    Home/End 범위 어긋남 {hm}건");

        // D. 선택 사각형: 1쪽 가운데 ~ 3쪽 가운데
        var (f0, l0) = doc.PageLines(0); var (f2, l2) = doc.PageLines(2);
        int lo = doc.Lines[(f0 + l0) / 2].Start + 3, hi = doc.Lines[(f2 + l2) / 2].Start + 5;
        var rects = doc.SelectionRects(lo, hi);
        var perPage = rects.GroupBy(r => r.Page).OrderBy(g => g.Key).Select(g => $"{g.Key}쪽:{g.Count()}").ToList();
        Console.WriteLine($"[D] 선택 {hi - lo}자 → 사각형 {rects.Count}개 ({string.Join(" ", perPage)})");
        bool pagesOk = rects.Select(r => r.Page).Distinct().OrderBy(x => x).SequenceEqual(new[] { 0, 1, 2 });
        Console.WriteLine($"    세 쪽에 걸쳐 칠해짐: {(pagesOk ? "예" : "아니오")}");

        // E. 그림: 100% · 50%로 1~2쪽을 그린다(선택 포함)
        var view = new EngineView { Width = 900, Height = 1000 };
        view.Doc.SetText(text);
        view.Select(lo, hi);
        foreach (float z in new[] { 1f, 0.5f })
        {
            view.Zoom = z;
            using var bmp = new Bitmap(900, 1000, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    using var d2d = D2D1.D2D1CreateFactory<ID2D1Factory>();
                    var props = new RenderTargetProperties(RenderTargetType.Default, new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f, RenderTargetUsage.None, FeatureLevel.Default);
                    using var rt = d2d.CreateDCRenderTarget(props);
                    rt.BindDC(hdc, new Vortice.RawRect(0, 0, 900, 1000));
                    rt.BeginDraw();
                    view.Draw(rt, 900, 1000, 0, z >= 1f ? 1050 * 0f + 0f : 0f);
                    rt.EndDraw();
                }
                finally { g.ReleaseHdc(hdc); }
            }
            string path = Path.Combine(AppContext.BaseDirectory, $"stage1_{(int)(z * 100)}.png");
            bmp.Save(path, ImageFormat.Png);
            Console.WriteLine($"[E] 그림 {path}");
        }
    }
}
