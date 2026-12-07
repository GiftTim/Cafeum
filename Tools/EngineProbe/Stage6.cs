using System.Diagnostics;
using System.Drawing.Imaging;
using Cafeum.Engine;
using Vortice.Direct2D1;
using Vortice.DXGI;

/// <summary>6단계 시험: 빠른 따옴표 · 찾기/바꾸기 · 타입라이터 흐리게 · 접근성 · RTF 글꼴 이름.</summary>
static class Stage6
{
    static string Show(string s) => s.Replace("\n", "\\n");

    public static void Run()
    {
        // A. 빠른 따옴표
        {
            var v = new EngineView { Width = 900, Height = 700, QuickQuotes = true };
            v.DocText = "";
            bool h1 = v.QuickQuote('"'); string a1 = v.Doc.Text; int c1 = v.Caret;
            bool h2 = v.QuickQuote('"'); string a2 = v.Doc.Text; int c2 = v.Caret;          // 닫는 따옴표를 치면 건너뜀
            v.DocText = ""; v.QuickQuote('“'); string b1 = v.Doc.Text;
            v.DocText = "abc"; v.Select(0, 3); v.QuickQuote('"'); string d1 = v.Doc.Text; int dSel = v.SelLength;   // 골라 둔 글을 감싼다
            v.DocText = "it"; v.Select(2, 2); bool ap = v.QuickQuote('\'');                                           // 아포스트로피: 처리하지 않음
            v.DocText = "\"hi\""; v.Select(3, 3); bool en = v.QuickEnter(); string e1 = v.Doc.Text; int ec = v.Caret; // 닫는 따옴표 앞 Enter
            v.QuickQuotes = false; v.DocText = ""; bool off = v.QuickQuote('"');
            Console.WriteLine($"[A] 따옴표 쌍 [{a1}] 커서 {c1} / 닫는 따옴표 건너뜀 {(h2 ? "예" : "아니오")} [{a2}] 커서 {c2} / 여는 큰따옴표 [{b1}] / 선택 감싸기 [{d1}] 선택 {dSel}자 / 아포스트로피 처리 {(ap ? "함(잘못)" : "안 함")} / 따옴표 앞 Enter {(en ? "처리" : "안 함")} [{Show(e1)}] 커서 {ec} / 꺼 두면 처리 {(off ? "함(잘못)" : "안 함")}");
        }

        // B. 찾기 · 바꾸기
        {
            var v = new EngineView { Width = 900, Height = 700 };
            v.DocText = "abc Abc ABC\nxyz abc";
            int f1 = v.FindIndex("abc", 0, false, true), f2 = v.FindIndex("abc", 1, false, true), f3 = v.FindIndex("abc", 0, true, true);
            v.Select(0, 0);
            var seq = new List<int>(); for (int k = 0; k < 5; k++) { v.FindNext("abc", false, true); seq.Add(v.SelStart); }                 // 앞으로: 0 4 8 16 (그리고 처음으로 돌아옴)
            var back = new List<int>(); v.Select(v.Doc.Length, v.Doc.Length); for (int k = 0; k < 4; k++) { v.FindNext("abc", false, false); back.Add(v.SelStart); }
            int n = v.ReplaceAll("abc", "가", false); string r1 = v.Doc.Text;
            v.Undo(); string u1 = v.Doc.Text;
            Console.WriteLine($"[B] 찾기: 처음 {f1}, 둘째 {f2}, 대소문자 구분 {f3} / 앞으로 {string.Join(",", seq)} / 뒤로 {string.Join(",", back)} / 모두 바꾸기 {n}곳 [{Show(r1)}] / 되돌리기 한 번 [{Show(u1)}]");
            // 큰 글에서 모두 바꾸기와 한 번에 되돌리기
            var sb = new System.Text.StringBuilder();
            for (int i = 1; i <= 3000; i++) sb.Append(i + "번째 문단입니다. 바꾸기를 시험하는 아주 긴 글입니다.\n");
            string big = sb.ToString();
            var w = new EngineView { Width = 900, Height = 700 }; w.DocText = big;
            var sw = Stopwatch.StartNew(); int cnt = w.ReplaceAll("번째", "째", true); double ms = sw.Elapsed.TotalMilliseconds;
            bool okRep = w.Doc.Text == big.Replace("번째", "째");
            w.Undo(); bool okUndo = w.Doc.Text == big;
            w.Redo(); bool okRedo = w.Doc.Text == big.Replace("번째", "째");
            Console.WriteLine($"    큰 글({big.Length}자) {cnt}곳 바꾸기 {ms:0}ms: 결과 {(okRep ? "맞음" : "다름")}, 되돌리기 {(okUndo ? "맞음" : "다름")}, 다시 실행 {(okRedo ? "맞음" : "다름")}");
        }

        // C. 타입라이터 띠 · 흐리게 그림
        {
            var pv = new EngineView { Width = 900, Height = 520, TypewriterDim = Environment.GetEnvironmentVariable("NODIM") == null, ShowHeader = false };
            pv.Doc.Fmt = new ParaFmt(First: 13f, After: 3f);
            pv.DocText = string.Join("\n", Enumerable.Range(1, 40).Select(i => i + "번째 문단입니다. 타입라이터를 켜면 커서가 있는 문단만 또렷하고 나머지는 흐려집니다."));
            pv.TypewriterMode = true;
            pv.Select(pv.Doc.Lines[20].Start + 6, pv.Doc.Lines[20].Start + 6);
            using var bmp = new Bitmap(900, 520, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    using var d2d = D2D1.D2D1CreateFactory<ID2D1Factory>();
                    var props = new RenderTargetProperties(RenderTargetType.Default, new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f, RenderTargetUsage.None, FeatureLevel.Default);
                    using var rt = d2d.CreateDCRenderTarget(props);
                    rt.BindDC(hdc, new Vortice.RawRect(0, 0, 900, 520));
                    rt.BeginDraw(); pv.Draw(rt, 900, 520, 0, 0); rt.EndDraw();
                }
                finally { g.ReleaseHdc(hdc); }
            }
            string path = Path.Combine(AppContext.BaseDirectory, "stage6.png");
            bmp.Save(path, ImageFormat.Png);
            Console.WriteLine($"[C] 타입라이터 흐리게 그림: {path}");
        }

        // D. 접근성 · RTF 글꼴 이름
        {
            var v = new EngineView { Width = 900, Height = 700 };
            v.DocText = "스크린 리더가 읽을 글";
            var acc = v.AccessibilityObject;
            Console.WriteLine($"[D] 접근성: 역할 {acc.Role}, 이름 [{acc.Name}], 값 [{acc.Value}], 상태에 포커스 가능 {(acc.State.HasFlag(AccessibleStates.Focusable) ? "예" : "아니오")}");
            v.Doc.Font = "함초롬바탕";
            v.Doc.ApplyFormat(0, 3, a => a with { Bold = true });
            string rtf = v.ExportRtf();
            int ft = rtf.IndexOf("\\fonttbl", StringComparison.Ordinal);
            Console.WriteLine($"    RTF 글꼴 표: {rtf.Substring(ft, Math.Min(70, rtf.Length - ft))}");
            using var rb = new RichTextBox(); var _ = rb.Handle; rb.Rtf = rtf; rb.Select(1, 1);
            Console.WriteLine($"    RichEdit가 읽은 글 {(rb.Text.TrimEnd('\n') == v.Doc.Text ? "같음" : "다름")}, 굵게 {rb.SelectionFont!.Bold}, 글꼴 {rb.SelectionFont!.Name}");
        }
    }
}
