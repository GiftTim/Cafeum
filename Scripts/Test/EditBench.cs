using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace Cafeum;

// 개발용 타이핑 측정. Debug 빌드에서만 들어가고, 배포용(Release) exe에는 포함되지 않는다.
#if DEBUG
static partial class Program
{
    /// <summary>개발용 쪽 나눔 점검: 회차 편집기를 띄워 글자 · 엔터 · 붙여넣기를 자동으로 넣고, 걸린 시간과 붙여넣은 글이 정확한지 · 최종 쪽 나눔 서명을 파일로 남긴다.
    /// CAFEUM_BENCH=결과 파일 경로. 줄이는 환경 변수: CAFEUM_BENCH_SIZE=글자 수(문서 하나만), CAFEUM_BENCH_PASTE_ONLY / _ENTER_ONLY / _NOPASTE / _ONLYEND=1(붙여넣기만 · 엔터만 · 붙여넣기 빼고 · 맨 끝만),
    /// CAFEUM_BENCH_JUMP=1(앞에서 글을 친 직후 중간 · 끝으로 이동하는 시간), CAFEUM_BENCH_SHOT=그림 폴더(엔터 뒤 화면 저장).
    /// 진짜 설정 · 글을 건드리지 않게 임시 데이터 폴더에서만 돈다.</summary>
    private static void EditBench(string outFile)
    {
        var res = new StringBuilder();
        void Say(string s) { res.AppendLine(s); AppLog.Write("[벤치] " + s); }
        var bfl = BindingFlags.NonPublic | BindingFlags.Instance;
        var work = Path.Combine(Path.GetTempPath(), "cafeum_bench_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            bool pasteOnly = Environment.GetEnvironmentVariable("CAFEUM_BENCH_PASTE_ONLY") == "1", enterOnly = Environment.GetEnvironmentVariable("CAFEUM_BENCH_ENTER_ONLY") == "1";
            foreach (int chars in int.TryParse(Environment.GetEnvironmentVariable("CAFEUM_BENCH_SIZE"), out int oneSize) ? new[] { oneSize } : pasteOnly ? new[] { 100_000, 300_000 } : enterOnly ? new[] { 5_000, 300_000 } : new[] { 5_000, 100_000, 300_000 })
            {
                string file = Path.Combine(work, $"bench_{chars}.txt");
                File.WriteAllText(file, MakeNovel(chars), new UTF8Encoding(true));
                var host = new Form { Size = new Size(1300, 900), StartPosition = FormStartPosition.Manual, Location = new Point(20, 20) };
                var ed = new EpisodeEditor(file) { TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill };
                host.Controls.Add(ed);
                var sw = Stopwatch.StartNew();
                host.Show(); ed.Show(); Pump(300);
                var box = (IEpisodeBox)typeof(EpisodeEditor).GetField("editor", bfl)!.GetValue(ed)!;
                int pages = ((System.Collections.ICollection)typeof(PagedEditor).GetField("pages", bfl)!.GetValue(box)!).Count;
                Say($"=== {chars}자 문서 열기 {sw.ElapsedMilliseconds}ms → {pages}쪽 ===");
                { var l0 = (List<PageLockTextBox>)typeof(PagedEditor).GetField("pages", bfl)!.GetValue(box)!; long h0 = 17; foreach (var pg in l0) h0 = unchecked(h0 * 31 + pg.CachedLength); Say($"열기 직후 쪽 길이 서명 {h0:X} (글 {box.TextLength}자)"); }
                box.Focus(); Pump(100);

                if (Environment.GetEnvironmentVariable("CAFEUM_BENCH_JUMP") == "1")
                {
                    // 앞에서 글을 친 직후(또는 잠깐 쉰 뒤) 문서 중간 · 끝으로 이동할 때 걸리는 시간
                    string expected = box.Text;
                    foreach (var (jname, target, waitMs) in new[] { ("바로 중간으로", box.TextLength / 2, 0), ("바로 끝으로", box.TextLength, 0), ("2초 쉬고 끝으로", box.TextLength, 2000) })
                    {
                        box.Select(20, 0); Pump(100);
                        for (int c = 0; c < 50; c++) { box.SelectedText = "가"; Application.DoEvents(); }
                        expected = expected.Insert(20, new string('가', 50));
                        if (waitMs > 0) Pump(waitMs);
                        var sj = Stopwatch.StartNew();
                        box.Select(Math.Min(target, box.TextLength), 0);
                        ((PagedEditor)box).EnsureCaretVisible(true); // 커서 자리가 화면에 오도록 스크롤(실제 이동처럼)
                        long jump = sj.ElapsedMilliseconds;
                        WaitIdle(box);
                        Say($"{chars}자 문서, 앞에서 50자 친 뒤 {jname} 이동: 이동 호출 {jump}ms, 연쇄가 다 끝날 때까지 {sj.ElapsedMilliseconds}ms, 글 검사 {(box.Text == expected ? "정확" : "달라짐!")}");
                    }
                    ed.Close(); host.Close(); host.Dispose();
                    continue;
                }
                foreach (var (name, at) in pasteOnly ? Array.Empty<(string, int)>() : Environment.GetEnvironmentVariable("CAFEUM_BENCH_ONLYEND") == "1" ? new[] { ("맨 끝", box.TextLength) } : new[] { ("맨 앞", 20), ("중간", box.TextLength / 2), ("맨 끝", box.TextLength) })
                {
                    box.Select(at, 0); Pump(50);
                    if (!enterOnly) TypeChars(box, "가나다라마바사아자차카타파하 ", 200, name + " 글자 200개", Say);
                    box.Select(Math.Min(at, box.TextLength), 0); Pump(50);
                    TypeChars(box, "\n", 30, name + " 엔터 30번", Say);
                    if (Environment.GetEnvironmentVariable("CAFEUM_BENCH_SHOT") is { Length: > 0 } shot && name == "중간")
                    {
                        Pump(300);
                        using var bmp = new Bitmap(host.Width, host.Height);
                        host.DrawToBitmap(bmp, new Rectangle(Point.Empty, host.Size));
                        bmp.Save(Path.Combine(shot, $"enter_{chars}.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                // 붙여넣기(작은 것 / 큰 것): 미뤄진 쪽 나눔까지 끝나는 데 걸린 전체 시간
                foreach (int n in enterOnly || Environment.GetEnvironmentVariable("CAFEUM_BENCH_NOPASTE") == "1" ? Array.Empty<int>() : new[] { 500, 5000, 30000 })
                {
                    box.Select(box.TextLength / 2, 0); Pump(50);
                    string paste = MakeNovel(n); string beforeAll = box.Text; int pastePos = box.SelectionStart;
                    AppLog.Write($"[벤치] 붙여넣기 {n}자 시작");
                    var s2 = Stopwatch.StartNew();
                    box.SelectedText = paste;
                    long first = s2.ElapsedMilliseconds;
                    WaitIdle(box);
                    bool same = box.Text == beforeAll.Insert(pastePos, paste);
                    Say($"{chars}자 문서 중간에 {n}자 붙여넣기: 호출 {first}ms, 쪽 나눔이 끝날 때까지 {s2.ElapsedMilliseconds}ms, 글 검사 {(same ? "정확" : "달라짐!")}");
                }
                WaitIdle(box); Pump(200);
                {   // 쪽 나눔이 켬/끔에서 같은지 비교하려는 서명: 쪽마다 글자 수를 이어서 해시한다
                    var list = (List<PageLockTextBox>)typeof(PagedEditor).GetField("pages", bfl)!.GetValue(box)!;
                    long hc = 17; foreach (var pg in list) hc = unchecked(hc * 31 + pg.CachedLength);
                    // 불변 조건: 쪽 나눔이 어떤 순서로 이뤄졌든 모든 쪽은 쪽 안에 들어가야 한다(넘치는 쪽이 없어야 한다)
                    var ovf = typeof(PagedEditor).GetMethod("OverflowOfText", bfl)!;
                    int bad = 0; foreach (var pg in list) if ((int)ovf.Invoke(box, new object[] { pg.CachedText, 0, 3000 })! >= 0) bad++;
                    Say($"쪽 검사: 쪽 안에 안 들어가는 쪽 {bad}개 / {list.Count}쪽");
                    Say($"{chars}자 문서 최종 쪽 수 {list.Count}, 쪽 길이 서명 {hc:X}, 글 길이 {box.TextLength}" + (list.Count <= 60 ? ", 쪽 길이 " + string.Join(",", list.Select(pg => pg.CachedLength)) : ""));
                }
                ed.Close(); host.Close(); host.Dispose();
            }
        }
        catch (Exception ex) { Say("오류: " + ex); }
        try { res.AppendLine().AppendLine("──── cafeum.log ([측정]/[벤치]) ────"); foreach (var l in File.ReadLines(AppLog.FilePath)) if (l.Contains("[측정]") || l.Contains("[벤치]") || l.Contains("쪽 나눔")) res.AppendLine(l); } catch { }
        File.WriteAllText(outFile, res.ToString());
        try { Directory.Delete(work, true); } catch { }
    }

    private static void TypeChars(IEpisodeBox box, string sample, int count, string label, Action<string> say)
    {
        var all = Stopwatch.StartNew();
        double max = 0; var each = new List<double>();
        for (int i = 0; i < count; i++)
        {
            var t = Stopwatch.StartNew();
            box.SelectedText = sample.Length == 1 ? sample : sample[i % sample.Length].ToString();
            Application.DoEvents(); // 실제 키 입력처럼 한 글자마다 메시지(타이머 포함)를 처리한다
            double ms = t.Elapsed.TotalMilliseconds; each.Add(ms); max = Math.Max(max, ms);
        }
        each.Sort();
        say($"{label}: 평균 {each.Average():F1}ms · 중앙값 {each[each.Count / 2]:F1}ms · 95% {each[(int)(each.Count * 0.95)]:F1}ms · 최대 {max:F1}ms (전체 {all.ElapsedMilliseconds}ms)");
    }

    /// <summary>미뤄 둔 쪽 나눔(contTimer)이 모두 끝날 때까지 메시지를 처리한다(최대 3분).</summary>
    private static void WaitIdle(IEpisodeBox box)
    {
        var bfl = BindingFlags.NonPublic | BindingFlags.Instance;
        var cf = typeof(PagedEditor).GetField("contFrom", bfl)!;
        var ct = (System.Windows.Forms.Timer)typeof(PagedEditor).GetField("contTimer", bfl)!.GetValue(box)!;
        var sw = Stopwatch.StartNew();
        Application.DoEvents();
        while (sw.ElapsedMilliseconds < 180_000 && ((int)cf.GetValue(box)! >= 0 || ct.Enabled)) { Application.DoEvents(); Thread.Sleep(1); }
        Application.DoEvents();
    }

    private static void Pump(int ms, bool untilIdle = false)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); }
        if (untilIdle) for (int i = 0; i < 400; i++) { Application.DoEvents(); Thread.Sleep(5); } // 미뤄 둔 쪽 나눔(타이머)이 끝날 때까지 넉넉히
    }

    private static string MakeNovel(int chars)
    {
        string[] lines =
        {
            "그는 오래된 창가에 기대어 서서 비 내리는 골목을 한참 내려다보았다. 젖은 지붕 위로 가로등 빛이 길게 번졌다.",
            "\"정말 올 거라고 생각했어?\" 그녀가 낮게 물었다.",
            "대답 대신 그는 식어 버린 찻잔을 만지작거렸다. 말하지 못한 이야기가 목 끝까지 차올랐지만 끝내 삼키고 말았다.",
            "\"…아니. 사실은 오지 않기를 바랐는지도 몰라.\"",
            "바람이 불어 창틀이 덜컹거렸다. 멀리서 기차가 지나가는 소리가 들렸고, 그 소리는 오래도록 방 안에 남았다.",
            "그녀는 대꾸하지 않고 고개를 돌렸다. 어깨 위로 흘러내린 머리카락이 희미하게 떨리고 있었다.",
        };
        var sb = new StringBuilder(chars + 200);
        int i = 0;
        while (sb.Length < chars) { sb.Append(lines[i++ % lines.Length]).Append('\n'); if (i % 5 == 0) sb.Append('\n'); }
        return sb.ToString(0, Math.Min(chars, sb.Length));
    }
}
#endif
