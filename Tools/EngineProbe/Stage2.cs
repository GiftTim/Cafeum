using System.Diagnostics;
using System.Drawing.Imaging;
using Cafeum.Engine;
using Vortice.Direct2D1;
using Vortice.DXGI;

/// <summary>2단계 시험: 바뀐 문단만 다시 배치(처음부터 배치한 것과 같은가) · 편집 · 되돌리기 · 한글 조합 · 들여쓰기 · 속도.</summary>
static class Stage2
{
    static bool SameLayout(EngineText a, EngineText b, out string why)
    {
        why = "";
        if (a.Text != b.Text) { why = "글이 다름"; return false; }
        if (a.Lines.Count != b.Lines.Count) { why = $"줄 수 {a.Lines.Count} ≠ {b.Lines.Count}"; return false; }
        for (int i = 0; i < a.Lines.Count; i++)
        {
            var x = a.Lines[i]; var y = b.Lines[i];
            if (x.Para != y.Para || x.Line != y.Line || x.Page != y.Page || Math.Abs(x.Y - y.Y) > 0.01f || x.Start != y.Start || x.Len != y.Len) { why = $"줄 {i} 다름"; return false; }
        }
        return a.PageCount == b.PageCount;
    }

    static EngineText Make(string text, ParaFmt fmt)
    {
        var d = new EngineText { Fmt = fmt };
        d.SetText(text);
        return d;
    }

    public static void Run()
    {
        var rnd = new Random(5);
        var fmt = new ParaFmt(First: 13f, Before: 2f, After: 4f);
        var sb = new System.Text.StringBuilder();
        for (int i = 1; i <= 400; i++) { sb.Append(i + "번째 문단입니다. 이곳 빌어먹을 선협 속 세상에 떨어진 지 십 년의 세월. 종족을 초월한 절대자들과 언제 다가올지 모르는 상식과 논리를 무시하는 수많은 위협들이 가득한 세계."); if (i % 9 == 0) sb.Append('\n'); sb.Append('\n'); }
        string model = sb.ToString();
        var doc = Make(model, fmt);

        // A. 무작위 편집: 글이 모델과 같고, 바뀐 문단만 다시 배치한 결과가 처음부터 배치한 것과 같다
        string[] pieces = { "가", "한글", "\n", "abc ", "그러나\n그리고", "\n\n", "…", "\U0001F600" };
        int badText = 0, badLayout = 0; string lastWhy = "";
        for (int k = 0; k < 300; k++)
        {
            int len = model.Length, at = rnd.Next(len + 1), rem = 0; string ins = "";
            int mode = rnd.Next(4);
            if (len < 30000) { mode = 3; rem = Math.Min(len - at, rnd.Next(0, 30)); ins = string.Concat(Enumerable.Range(0, 40).Select(_ => pieces[rnd.Next(pieces.Length)] + "문장을 더 넣는다 ")); }   // 글이 너무 줄지 않게 크게 채운다
            else if (mode == 0) ins = pieces[rnd.Next(pieces.Length)];
            else if (mode == 1) rem = Math.Min(len - at, rnd.Next(1, 40));
            else if (mode == 2) { rem = Math.Min(len - at, rnd.Next(100, 2500)); }          // 여러 문단 · 여러 쪽에 걸친 지우기
            else { rem = Math.Min(len - at, rnd.Next(0, 30)); ins = pieces[rnd.Next(pieces.Length)] + pieces[rnd.Next(pieces.Length)]; }
            // 서로 짝인 글자(이모지)를 반으로 가르지 않는다
            if (at > 0 && at < len && char.IsHighSurrogate(model[at - 1])) at--;
            if (at + rem < len && rem > 0 && char.IsLowSurrogate(model[at + rem])) rem++;
            model = model.Remove(at, rem).Insert(at, ins);
            doc.Replace(at, rem, ins);
            if (doc.Text != model) badText++;
            if (k % 10 == 0 || k == 299) { var fresh = Make(model, fmt); if (!SameLayout(doc, fresh, out var why)) { badLayout++; lastWhy = why; } fresh.Dispose(); }
        }
        Console.WriteLine($"[A] 무작위 편집 300번: 글 어긋남 {badText}건, 처음부터 배치한 것과 다름 {badLayout}건 {lastWhy}  (글 {model.Length}자, 문단 {doc.ParaCount}, 줄 {doc.Lines.Count}, 쪽 {doc.PageCount})");

        // B. 편집 · 되돌리기
        var v = new EngineView { Width = 900, Height = 700, UndoGroupMs = -1 };
        v.Doc.Fmt = fmt;
        v.DocText = "첫째 줄\n둘째 줄\n셋째 줄";
        var states = new List<string> { v.Doc.Text };
        void Snap() => states.Add(v.Doc.Text);
        v.Select(3, 3); v.InsertText("ABC"); Snap();                      // 커서 자리에 넣기
        v.Select(0, 4); v.InsertText("X"); Snap();                        // 선택을 바꾸기
        v.SelectAll(); v.InsertText("가나다\n라마바"); Snap();             // 전체를 바꾸기(줄바꿈 포함)
        v.Select(v.Doc.Length, v.Doc.Length); v.Backspace(false); Snap(); // Backspace
        v.Select(0, 0); v.DeleteForward(false); Snap();                   // Delete
        v.Select(0, v.Doc.Length); v.Backspace(false); Snap();            // 선택 지우기(문서 비우기)
        int bad = 0;
        for (int i = states.Count - 2; i >= 0; i--) { v.Undo(); if (v.Doc.Text != states[i]) { bad++; Console.WriteLine($"    되돌리기 {i} 어긋남: [{v.Doc.Text}] ≠ [{states[i]}]"); } }
        for (int i = 1; i < states.Count; i++) { v.Redo(); if (v.Doc.Text != states[i]) { bad++; Console.WriteLine($"    다시 실행 {i} 어긋남"); } }
        Console.WriteLine($"[B] 편집 {states.Count - 1}단계 되돌리기/다시 실행 어긋남 {bad}건");

        // C. 한글 조합 흉내: "한글"을 ㅎ→하→한→(한 확정+ㄱ)→그→글 순서로, 그 뒤 되돌리기 한 번에 모두 사라지는가
        var w = new EngineView { Width = 900, Height = 700 };      // 묶음 800ms
        w.DocText = "앞뒤";
        w.Select(1, 1);
        w.ImeStart();
        w.ImeCompose("", "ㅎ"); string s1 = w.Doc.Text;
        w.ImeCompose("", "하"); string s2 = w.Doc.Text;
        w.ImeCompose("", "한"); string s3 = w.Doc.Text;
        w.ImeCompose("한", "ㄱ"); string s4 = w.Doc.Text;                 // 한 확정 + 새 조합 ㄱ
        w.ImeCompose("", "그"); w.ImeCompose("", "글"); string s5 = w.Doc.Text;
        w.ImeCompose("글", ""); w.ImeEnd(); string s6 = w.Doc.Text;
        Console.WriteLine($"[C] 조합 흐름: {s1} / {s2} / {s3} / {s4} / {s5} / 확정 {s6}, 커서 {w.Caret}, 되돌리기 {(w.CanUndo ? "있음" : "없음")}");
        w.Undo();
        Console.WriteLine($"    되돌리기 한 번 뒤: [{w.Doc.Text}] (원래 [앞뒤])");
        // 조합 취소: ㅎ을 치고 취소하면 글이 원래대로
        w.Select(1, 1); w.ImeStart(); w.ImeCompose("", "ㅎ"); w.ImeCompose("", ""); w.ImeEnd();
        Console.WriteLine($"    조합 취소 뒤: [{w.Doc.Text}]");
        // 선택이 있을 때 조합 시작 → 선택이 지워지고 그 자리에서 조합
        w.DocText = "가나다라"; w.Select(1, 3); w.ImeStart(); w.ImeCompose("", "ㅎ"); w.ImeCompose("하", ""); w.ImeEnd();
        Console.WriteLine($"    선택 위에서 조합 뒤: [{w.Doc.Text}] (기대 [가하라])");

        // C2. 실제 입력기의 순서(로그로 확인): 스페이스로 끝낼 때는 "조합 끝"이 먼저 오고 "확정 글자"가 그 뒤에 온다. 한 번만 들어가야 한다
        var x = new EngineView { Width = 900, Height = 700 };
        x.DocText = "";
        x.ImeStart(); x.ImeCompose("", "ㄱ"); x.ImeCompose("", "그"); x.ImeCompose("", "글");
        x.ImeCompose("글", "");                                  // 글 확정 (다음 글자 시작 전 흐름)
        x.ImeCompose("", "ㅈ"); x.ImeCompose("", "자"); x.ImeCompose("", "잘");
        x.ImeEnd(deferResult: true);                              // 조합 끝(확정 글자보다 먼저)
        x.ImeCompose("자", "");                                  // 확정 글자
        x.InsertText(" ");                                        // 스페이스
        x.ImeStart(); x.ImeCompose("", "ㄹ"); x.ImeCompose("", "를");
        x.ImeEnd(deferResult: true); x.ImeCompose("를", ""); x.InsertText(" ");
        Console.WriteLine($"[C2] 실제 입력기 순서: [{x.Doc.Text}] (기대 [글자 를 ]처럼 글자가 두 번 적히지 않음), 커서 {x.Caret}");
        // 확정 글자가 안 오는 경우(조합 끝만 오고 끝)
        var y = new EngineView { Width = 900, Height = 700 };
        y.DocText = ""; y.ImeStart(); y.ImeCompose("", "한"); y.ImeEnd(deferResult: true); y.CommitComposition();
        Console.WriteLine($"     확정 글자 없이 끝: [{y.Doc.Text}] 되돌리기 {(y.CanUndo ? "있음" : "없음")}");
        // D. 들여쓰기: 첫 줄 시작 x가 들여쓰기만큼, 커서가 문단 맨 앞이면 들여쓴 자리
        var fd = Make("들여쓰기를 확인합니다. 둘째 줄이 넘어가도록 아주아주 긴 글을 적어서 한 문단이 여러 줄이 되게 만듭니다. 줄바꿈 뒤 줄은 들여쓰지 않아야 합니다 그래서 길게 길게 계속 적습니다.\n두번째", fmt);
        var c0 = fd.CaretPos(0); var l1 = fd.Lines[1];
        float xLine2 = fd.CaretPos(l1.Start).X;
        int hit0 = fd.HitTest(c0.Page, c0.X + 0.3f, c0.Y + c0.H / 2);
        Console.WriteLine($"[D] 첫 줄 시작 x={c0.X:0.0} (왼쪽 여백 {fd.MLeft:0.0} + 들여쓰기 {fmt.First}), 둘째 줄 시작 x={xLine2:0.0}, 첫 줄 글 시작 {fd.Lines[0].Start} 길이 {fd.Lines[0].Len}, 클릭→번호 {hit0}");
        Console.WriteLine($"    문단 앞 {fmt.Before} · 뒤 {fmt.After}: 두 문단 첫 줄 사이 {(fd.Lines[^1].Y - fd.Lines[^2].Y):0.0} (줄 높이 {fd.Lines[0].Height:0.0})");

        // E. 속도: 24만 자 문서 가운데에 글자 하나 넣기 · 엔터 · 지우기
        var sb2 = new System.Text.StringBuilder();
        for (int i = 1; i <= 4500; i++) sb2.Append(i + "번째 문단입니다. 배율을 바꿔도 줄바꿈이 같은지 속도를 재기 위한 아주 긴 글입니다.\n");
        var big = Make(sb2.ToString(), fmt);
        var sw = Stopwatch.StartNew();
        for (int k = 0; k < 200; k++) big.Replace(big.Length / 2, 0, "가");
        double insMs = sw.Elapsed.TotalMilliseconds / 200;
        sw.Restart();
        for (int k = 0; k < 200; k++) big.Replace(big.Length / 2, 0, "\n");
        double enterMs = sw.Elapsed.TotalMilliseconds / 200;
        sw.Restart();
        for (int k = 0; k < 200; k++) big.Replace(big.Length / 3, 1, "");
        double delMs = sw.Elapsed.TotalMilliseconds / 200;
        Console.WriteLine($"[E] 글 {big.Length}자(줄 {big.Lines.Count}개): 글자 넣기 {insMs:0.00}ms, 엔터 {enterMs:0.00}ms, 지우기 {delMs:0.00}ms (한 번 평균)");

        // F. 그림: 들여쓰기 · 조합 밑줄 · 선택
        var pv = new EngineView { Width = 900, Height = 700 };
        pv.Doc.Fmt = fmt;
        pv.DocText = "첫 문단입니다. 들여쓰기가 적용되어 첫 줄만 안으로 들어가고 나머지 줄은 왼쪽 여백에서 시작합니다. 그 아래 문단은 문단 앞뒤 간격이 있습니다. 아주 긴 글을 이어서 적습니다.\n둘째 문단입니다. 이 문단도 같은 서식입니다. 한글을 조합하는 중인 글자에는 밑줄이 보입니다.\n";
        pv.Select(pv.Doc.Length, pv.Doc.Length);
        pv.ImeStart(); pv.ImeCompose("", "한");
        using var bmp = new Bitmap(900, 700, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr hdc = g.GetHdc();
            try
            {
                using var d2d = D2D1.D2D1CreateFactory<ID2D1Factory>();
                var props = new RenderTargetProperties(RenderTargetType.Default, new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f, RenderTargetUsage.None, FeatureLevel.Default);
                using var rt = d2d.CreateDCRenderTarget(props);
                rt.BindDC(hdc, new Vortice.RawRect(0, 0, 900, 700));
                rt.BeginDraw(); pv.Draw(rt, 900, 700, 0, 0); rt.EndDraw();
            }
            finally { g.ReleaseHdc(hdc); }
        }
        string path = Path.Combine(AppContext.BaseDirectory, "stage2.png");
        bmp.Save(path, ImageFormat.Png);
        Console.WriteLine($"[F] 그림 {path}");
    }
}
