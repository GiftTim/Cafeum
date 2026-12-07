using System.Diagnostics;
using System.Drawing.Imaging;
using Cafeum.Engine;
using Vortice.Direct2D1;
using Vortice.DXGI;

/// <summary>3단계 시험: 서식 구간 · 글을 고칠 때 서식이 같이 움직이는가 · 서식 되돌리기 · RTF 왕복 · RichEdit와의 호환 · 속도 · 그림.</summary>
static class Stage3
{
    static Attr A(bool b = false, bool i = false, bool u = false, bool s = false, int c = 0) => new(b, i, u, s, c);

    public static void Run()
    {
        var rnd = new Random(21);
        // A. 서식 구간을 글자마다 적은 단순한 모델과 견준다
        {
            int len = 300; var model = new List<Attr>(Enumerable.Repeat(Attr.Default, len));
            var runs = new FormatRuns(len); int bad = 0; int ops = 0;
            Attr RandAttr() => A(rnd.Next(2) == 0, rnd.Next(3) == 0, rnd.Next(4) == 0, rnd.Next(5) == 0, rnd.Next(3) == 0 ? unchecked((int)0xFFC03030) : 0);
            for (int k = 0; k < 4000; k++, ops++)
            {
                int op = rnd.Next(5), n = model.Count;
                if (op == 0 && n < 5000) { int at = rnd.Next(n + 1), l = rnd.Next(1, 40); var a = runs.Inherit(at); runs.Insert(at, l, a); model.InsertRange(at, Enumerable.Repeat(n == 0 ? Attr.Default : model[at > 0 ? at - 1 : 0], l)); }
                else if (op == 1 && n > 5) { int at = rnd.Next(n), l = Math.Min(n - at, rnd.Next(1, 60)); runs.Delete(at, l); model.RemoveRange(at, l); }
                else if (op == 2 && n > 0) { int at = rnd.Next(n), l = Math.Min(n - at, rnd.Next(1, 80)); var a = RandAttr(); runs.Apply(at, l, _ => a); for (int j = at; j < at + l; j++) model[j] = a; }
                else if (op == 3 && n > 0) { int at = rnd.Next(n), l = Math.Min(n - at, rnd.Next(1, 80)); var snap = runs.Snapshot(at, l); var a = RandAttr(); runs.Apply(at, l, _ => a); runs.SetRegion(at, l, snap); } // 떠 둔 서식으로 되돌리기: 아무 변화가 없어야 한다
                else if (op == 4 && n > 0) { int at = rnd.Next(n), l = Math.Min(n - at, rnd.Next(1, 80)); bool on = !runs.All(at, l, x => x.Bold); runs.Apply(at, l, x => x with { Bold = on }); for (int j = at; j < at + l; j++) model[j] = model[j] with { Bold = on }; }
                if (runs.Length != model.Count) { bad++; continue; }
                for (int j = 0; j < model.Count; j += 7) if (!runs.AttrAt(j).Equals(model[j])) { bad++; break; }
            }
            // 이웃한 구간이 모두 달라야 한다(합쳐져 있어야 한다)
            int unmerged = 0; Attr? prev = null; foreach (var (_, a) in runs.All()) { if (prev is { } p && p.Equals(a)) unmerged++; prev = a; }
            Console.WriteLine($"[A] 서식 구간 {ops}번 연산 어긋남 {bad}건, 합쳐지지 않은 이웃 {unmerged}건, 구간 {runs.RunCount}개 (글 {runs.Length}자)");
        }

        // B. 글 + 서식을 무작위로 고쳐도 바뀐 문단만 다시 배치한 결과가 처음부터 배치한 것과 같다(굵게는 글자 폭이 달라 줄바꿈이 변한다)
        {
            var fmt = new ParaFmt(First: 13f, After: 3f);
            var sb = new System.Text.StringBuilder();
            for (int i = 1; i <= 300; i++) sb.Append(i + "번째 문단입니다. 이곳 빌어먹을 선협 속 세상에 떨어진 지 십 년의 세월. 종족을 초월한 절대자들과 언제 다가올지 모르는 상식과 논리를 무시하는 수많은 위협들이 가득한 세계.\n");
            var doc = new EngineText { Fmt = fmt }; doc.SetText(sb.ToString());
            string[] pieces = { "가나다", "\n", "abc ", "굵은 글씨" };
            int bad = 0; string why = "";
            for (int k = 0; k < 200; k++)
            {
                int len = doc.Length, at = rnd.Next(len + 1);
                int op = rnd.Next(3);
                if (op == 0) doc.Replace(at, 0, pieces[rnd.Next(pieces.Length)]);
                else if (op == 1) doc.Replace(at, Math.Min(len - at, rnd.Next(1, 1500)), "");
                else { int l = Math.Min(len - at, rnd.Next(1, 600)); bool on = rnd.Next(2) == 0; int col = rnd.Next(3) == 0 ? unchecked((int)0xFF2060C0) : 0; doc.ApplyFormat(at, l, x => x with { Bold = on, Color = col, Underline = rnd.Next(4) == 0 }); }
                if (doc.Length < 20000) doc.Replace(doc.Length, 0, string.Concat(Enumerable.Repeat("문장을 더 넣는다.\n", 300)));
                if (k % 8 == 0)
                {
                    var fresh = new EngineText { Fmt = fmt }; fresh.SetText(doc.Text);
                    var r2 = new FormatRuns(doc.Length); r2.SetRegion(0, doc.Length, doc.Runs.Snapshot(0, doc.Length)); fresh.SetRuns(r2);
                    if (fresh.Lines.Count != doc.Lines.Count || fresh.PageCount != doc.PageCount) { bad++; why = $"줄 {doc.Lines.Count}/{fresh.Lines.Count} 쪽 {doc.PageCount}/{fresh.PageCount}"; }
                    else for (int i = 0; i < doc.Lines.Count; i++) { var x = doc.Lines[i]; var y = fresh.Lines[i]; if (x.Start != y.Start || x.Len != y.Len || x.Page != y.Page || Math.Abs(x.Y - y.Y) > 0.01f) { bad++; why = $"줄 {i}"; break; } }
                    fresh.Dispose();
                }
            }
            Console.WriteLine($"[B] 글 · 서식 무작위 편집 200번: 처음부터 배치한 것과 다름 {bad}건 {why} (글 {doc.Length}자, 구간 {doc.Runs.RunCount}개, 줄 {doc.Lines.Count})");
        }

        // C. 편집기 수준: 글 치기 · 굵게 · 색 · 되돌리기/다시 실행에서 글과 서식이 모두 돌아오는가
        {
            var v = new EngineView { Width = 900, Height = 700, UndoGroupMs = -1 };
            v.DocText = "서식을 시험하는 글입니다";
            string St() => v.Doc.Text + "|" + string.Join(",", v.Doc.Runs.Snapshot(0, v.Doc.Length).Select(r => $"{r.Len}:{(r.A.Bold ? 'B' : '-')}{(r.A.Italic ? 'I' : '-')}{(r.A.Underline ? 'U' : '-')}{(r.A.Strike ? 'S' : '-')}{r.A.Color:X}"));
            var states = new List<string> { St() };
            v.Select(0, 3); v.ToggleBold(); states.Add(St());                      // 굵게
            v.Select(2, 6); v.SetColor(System.Drawing.Color.Red); states.Add(St()); // 색
            v.Select(3, 6); v.ToggleUnderline(); states.Add(St());                 // 밑줄
            v.Select(v.Doc.Length, v.Doc.Length); v.InsertText("끝 글자"); states.Add(St()); // 이어 치기(앞 글자의 서식을 이어받는다)
            v.Select(0, 4); v.InsertText("새"); states.Add(St());                  // 서식 있는 글을 다른 글로 덮어쓰기
            v.Select(1, 5); v.ToggleStrike(); states.Add(St());
            v.ToggleItalic(); states.Add(St());
            int bad = 0;
            for (int i = states.Count - 2; i >= 0; i--) { v.Undo(); if (St() != states[i]) { bad++; Console.WriteLine($"    되돌리기 {i}: {St()} ≠ {states[i]}"); } }
            for (int i = 1; i < states.Count; i++) { v.Redo(); if (St() != states[i]) { bad++; Console.WriteLine($"    다시 실행 {i} 어긋남"); } }
            Console.WriteLine($"[C] 글 · 서식 {states.Count - 1}단계 되돌리기/다시 실행 어긋남 {bad}건");
            // 선택 없이 굵게를 켜고 치면 그 글만 굵다
            var w = new EngineView { Width = 900, Height = 700 }; w.DocText = "가나"; w.Select(2, 2); w.ToggleBold(); w.InsertText("다"); w.Select(0, 0);
            Console.WriteLine($"    선택 없이 굵게 켜고 입력: 가(굵게={w.Doc.Runs.AttrAt(0).Bold}) 다(굵게={w.Doc.Runs.AttrAt(2).Bold})");
        }

        // D. 굵은 글은 더 넓다(배치가 서식을 반영한다)
        {
            var d = new EngineText(); d.SetText("WWWWWWWWWWiiiiiiiiii");
            float w0 = d.CaretPos(20).X - d.CaretPos(0).X;
            d.ApplyFormat(0, 20, x => x with { Bold = true });
            float w1 = d.CaretPos(20).X - d.CaretPos(0).X;
            Console.WriteLine($"[D] 영어 20글자 폭: 보통 {w0:0.0} → 굵게 {w1:0.0}");
        }

        // E. RTF
        {
            var v = new EngineView { Width = 900, Height = 700 };
            v.DocText = "굵은 글, 기울인 글, 밑줄, 취소선, 빨간 글, 그리고 보통 글.\n둘째 문단 { } \\ 특수문자와 English와 \U0001F600 이모지.";
            string t = v.Doc.Text;
            void Mark(string s, Func<Attr, Attr> f) { int i = t.IndexOf(s); v.Doc.ApplyFormat(i, s.Length, f); }
            Mark("굵은 글", a => a with { Bold = true }); Mark("기울인 글", a => a with { Italic = true }); Mark("밑줄", a => a with { Underline = true });
            Mark("취소선", a => a with { Strike = true }); Mark("빨간 글", a => a with { Color = unchecked((int)0xFFC00000) }); Mark("English", a => a with { Bold = true, Italic = true });
            string rtf = v.ExportRtf();
            var back = EngineRtf.Read(rtf, v.InkColor.ToArgb())!.Value;
            bool sameText = back.Text == t; bool sameRuns = back.Runs.Snapshot(0, t.Length).SequenceEqual(v.Doc.Runs.Snapshot(0, t.Length));
            Console.WriteLine($"[E] 내보낸 RTF {rtf.Length}자, 다시 읽기: 글 {(sameText ? "같음" : "다름")}, 서식 {(sameRuns ? "같음" : "다름")}");
            // RichEdit가 우리 RTF를 읽는가
            using var rb = new RichTextBox { Width = 400, Height = 300 }; var _ = rb.Handle;
            rb.Rtf = rtf;
            bool rbText = rb.Text.TrimEnd('\n') == t.TrimEnd('\n') || rb.Text.Replace("\n", "") == t.Replace("\n", "");
            rb.Select(t.IndexOf("굵은 글") + 1, 1); bool rbBold = rb.SelectionFont!.Bold;
            rb.Select(t.IndexOf("기울인 글") + 1, 1); bool rbItalic = rb.SelectionFont!.Italic;
            rb.Select(t.IndexOf("밑줄") + 1, 1); bool rbUl = rb.SelectionFont!.Underline;
            rb.Select(t.IndexOf("취소선") + 1, 1); bool rbSt = rb.SelectionFont!.Strikeout;
            rb.Select(t.IndexOf("빨간 글") + 1, 1); var rbCol = rb.SelectionColor;
            rb.Select(t.IndexOf("보통 글") + 1, 1); bool rbPlain = !rb.SelectionFont!.Bold && !rb.SelectionFont.Italic;
            Console.WriteLine($"    RichEdit가 읽은 결과: 글 {(rbText ? "같음" : "다름")}, 굵게 {rbBold}, 기울임 {rbItalic}, 밑줄 {rbUl}, 취소선 {rbSt}, 빨강 {rbCol.R},{rbCol.G},{rbCol.B}, 보통 글 보통 {rbPlain}");
            // RichEdit가 만든 RTF를 우리가 읽는가(지금 앱의 서식 보관본과 같은 방식)
            using var rb2 = new RichTextBox { Width = 400, Height = 300, ForeColor = System.Drawing.Color.FromArgb(40, 40, 40) }; var _2 = rb2.Handle;
            rb2.Text = "일반 굵게 기울임 밑줄 색 취소 끝\n둘째 줄 한글 가나다";
            void RbMark(string s, Action act) { int i = rb2.Text.IndexOf(s); rb2.Select(i, s.Length); act(); }
            RbMark("굵게", () => rb2.SelectionFont = new Font(rb2.Font, FontStyle.Bold));
            RbMark("기울임", () => rb2.SelectionFont = new Font(rb2.Font, FontStyle.Italic));
            RbMark("밑줄", () => rb2.SelectionFont = new Font(rb2.Font, FontStyle.Underline));
            RbMark("취소", () => rb2.SelectionFont = new Font(rb2.Font, FontStyle.Strikeout));
            RbMark("색", () => rb2.SelectionColor = System.Drawing.Color.FromArgb(0, 128, 255));
            RbMark("가나다", () => { rb2.SelectionFont = new Font(rb2.Font, FontStyle.Bold | FontStyle.Italic); rb2.SelectionColor = System.Drawing.Color.Green; });
            string rtf2 = rb2.Rtf!;
            var r2 = EngineRtf.Read(rtf2, System.Drawing.Color.FromArgb(40, 40, 40).ToArgb())!.Value;
            string rt = rb2.Text;
            bool okText = r2.Text == rt || r2.Text.TrimEnd('\n') == rt;
            Attr At(string s, int off = 1) => r2.Runs.AttrAt(rt.IndexOf(s) + off);
            Console.WriteLine($"    RichEdit RTF를 읽은 결과: 글 {(okText ? "같음" : "다름: [" + r2.Text.Replace("\n", "\\n") + "]")}, 굵게 {At("굵게").Bold}, 기울임 {At("기울임").Italic}, 밑줄 {At("밑줄").Underline}, 취소 {At("취소").Strike}, 색 {At("색", 0).Color:X}, 굵게+기울임+초록 {At("가나다").Bold}/{At("가나다").Italic}/{At("가나다").Color:X}, 일반은 기본 {At("일반").IsDefault}");
        }

        // F. 속도: 24만 자 + 서식 2000곳, RTF 쓰기 · 읽기, 서식 있는 글 한 글자 넣기
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 1; i <= 4500; i++) sb.Append(i + "번째 문단입니다. 배율을 바꿔도 줄바꿈이 같은지 속도를 재기 위한 아주 긴 글입니다.\n");
            var v = new EngineView { Width = 900, Height = 700 }; v.DocText = sb.ToString();
            for (int k = 0; k < 2000; k++) { int at = rnd.Next(v.Doc.Length - 30); int l = rnd.Next(2, 20); bool b = k % 2 == 0; v.Doc.Runs.Apply(at, l, x => b ? x with { Bold = true } : x with { Color = unchecked((int)0xFFC03030) }); }
            var sw = Stopwatch.StartNew(); v.Doc.Relayout(); double lay = sw.Elapsed.TotalMilliseconds;
            sw.Restart(); string rtf = v.ExportRtf(); double wr = sw.Elapsed.TotalMilliseconds;
            sw.Restart(); var back = EngineRtf.Read(rtf, v.InkColor.ToArgb()); double rd = sw.Elapsed.TotalMilliseconds;
            sw.Restart(); for (int k = 0; k < 100; k++) v.InsertText("가"); double ins = sw.Elapsed.TotalMilliseconds / 100;
            sw.Restart(); for (int k = 0; k < 100; k++) v.Doc.Replace(v.Doc.Length / 2, 0, "가"); double insDoc = sw.Elapsed.TotalMilliseconds / 100;
            Console.WriteLine($"[F] 글 {v.Doc.Length}자, 서식 구간 {v.Doc.Runs.RunCount}개: 전체 배치 {lay:0}ms, RTF 쓰기 {wr:0}ms({rtf.Length / 1024}KB), 읽기 {rd:0}ms, 글자 넣기 {ins:0.00}ms (그중 배치만 {insDoc:0.00}ms)");
            { var rr = v.Doc.Runs; var sw2 = Stopwatch.StartNew(); for (int k = 0; k < 100; k++) rr.Snapshot(0, v.Doc.Length); double snap = sw2.Elapsed.TotalMilliseconds / 100;
              string a = v.Doc.Text, b = "가" + a; sw2.Restart(); for (int k = 0; k < 100; k++) { int p = a.AsSpan().CommonPrefixLength(b.AsSpan()); int max = Math.Min(a.Length, b.Length) - p, s2 = 0; while (s2 < max && a[a.Length - 1 - s2] == b[b.Length - 1 - s2]) s2++; } double diff = sw2.Elapsed.TotalMilliseconds / 100;
              sw2.Restart(); for (int k = 0; k < 100; k++) rr.Inherit(0); double inh = sw2.Elapsed.TotalMilliseconds / 100;
              Console.WriteLine($"    (측정) 서식 구간 {rr.RunCount}개 전체 떠 두기 {snap:0.000}ms, 글 비교 {diff:0.000}ms, 이어받기 {inh:0.000}ms"); }
        }

        // G. 그림
        {
            var pv = new EngineView { Width = 900, Height = 500 };
            pv.Doc.Fmt = new ParaFmt(First: 13f, After: 4f);
            pv.DocText = "서식 시험: 굵게, 기울임, 밑줄, 취소선, 빨간 글자, 파란 굵은 밑줄 글자, 그리고 보통 글자입니다. 서식이 있어도 줄바꿈은 글자 폭에 맞게 정해지고 쪽 경계를 넘어도 같습니다.\n둘째 문단: 서식 있는 글을 선택한 모습입니다.";
            string t = pv.Doc.Text; int at(string s) => t.IndexOf(s);
            pv.Doc.ApplyFormat(at("굵게"), 2, a => a with { Bold = true }); pv.Doc.ApplyFormat(at("기울임"), 3, a => a with { Italic = true });
            pv.Doc.ApplyFormat(at("밑줄,"), 2, a => a with { Underline = true }); pv.Doc.ApplyFormat(at("취소선"), 3, a => a with { Strike = true });
            pv.Doc.ApplyFormat(at("빨간 글자"), 5, a => a with { Color = unchecked((int)0xFFD02020) });
            pv.Doc.ApplyFormat(at("파란 굵은 밑줄 글자"), 11, a => a with { Color = unchecked((int)0xFF2050D0), Bold = true, Underline = true });
            pv.Select(at("서식 있는 글"), at("서식 있는 글") + 8);
            using var bmp = new Bitmap(900, 500, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    using var d2d = D2D1.D2D1CreateFactory<ID2D1Factory>();
                    var props = new RenderTargetProperties(RenderTargetType.Default, new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f, RenderTargetUsage.None, FeatureLevel.Default);
                    using var rt = d2d.CreateDCRenderTarget(props);
                    rt.BindDC(hdc, new Vortice.RawRect(0, 0, 900, 500));
                    rt.BeginDraw(); pv.Draw(rt, 900, 500, 0, 0); rt.EndDraw();
                }
                finally { g.ReleaseHdc(hdc); }
            }
            string path = Path.Combine(AppContext.BaseDirectory, "stage3.png");
            bmp.Save(path, ImageFormat.Png);
            Console.WriteLine($"[G] 그림 {path}");
        }
    }
}
