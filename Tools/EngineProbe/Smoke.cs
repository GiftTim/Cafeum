using System.Runtime.InteropServices;
using Cafeum.Engine;

/// <summary>창에 실제로 그려 보고(HwndRenderTarget) 이 창 하나에만 글자 · 키 메시지를 보내 본다(다른 프로그램에는 아무것도 보내지 않는다).</summary>
static class Smoke
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    const int WM_CHAR = 0x0102, WM_KEYDOWN = 0x0100, VK_BACK = 0x08, VK_RETURN = 0x0D;

    public static void Run()
    {
        var text = string.Join("\n", Enumerable.Range(1, 300).Select(i => i + "번째 문단입니다. 새 편집 엔진 시험용 글입니다. 쪽을 넘어가는 선택과 이동을 확인합니다."));
        var form = new EngineTestForm(text, "함초롬바탕", 11f, 160f, 210, 297, 15, 10, 15, 10, new ParaFmt(First: 13f, Before: 2f, After: 4f));
        var t = new System.Windows.Forms.Timer { Interval = 300 }; int s = 0;
        var viewField = typeof(EngineTestForm).GetField("view", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        EngineView v = null!;
        string before = "";
        t.Tick += (_, _) =>
        {
            s++;
            if (s == 1)
            {
                v = (EngineView)viewField.GetValue(form)!; before = v.Doc.Text;
                Console.WriteLine($"창 그리기 시작: 쪽 {v.Doc.PageCount}, 크기 {v.Width}x{v.Height}");
                v.Select(10, 10);
                foreach (char c in "Hi 한글") SendMessage(v.Handle, WM_CHAR, c, IntPtr.Zero);   // 이 창에만 보내는 글자 메시지
                SendMessage(v.Handle, WM_CHAR, VK_RETURN, IntPtr.Zero);
                Console.WriteLine($"글자 6개 + 엔터 후 길이 {v.Doc.Length - before.Length}, 커서 {v.Caret}");
            }
            if (s == 2) { SendMessage(v.Handle, WM_KEYDOWN, VK_BACK, IntPtr.Zero); SendMessage(v.Handle, WM_KEYDOWN, VK_BACK, IntPtr.Zero); Console.WriteLine($"Backspace 2번 뒤 길이 {v.Doc.Length - before.Length}"); }
            if (s == 3) { v.Undo(); Console.WriteLine($"되돌리기 뒤 길이 {v.Doc.Length - before.Length}, 원래와 같음={v.Doc.Text == before}"); v.Zoom = 0.5f; }
            if (s == 4) { v.Select(100, 5000); v.Cut(); Console.WriteLine($"여러 쪽 선택 잘라내기 뒤 쪽 {v.Doc.PageCount}"); v.Undo(); Console.WriteLine($"되돌리기 뒤 같음={v.Doc.Text == before}"); }
            if (s == 5) { Console.WriteLine("끝"); t.Stop(); form.Close(); }
        };
        form.Shown += (_, _) => t.Start();
        Application.Run(form);
    }
}
