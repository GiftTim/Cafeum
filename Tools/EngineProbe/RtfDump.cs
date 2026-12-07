using Cafeum.Engine;

static class RtfDump
{
    public static void Run()
    {
        var v = new EngineView { Width = 900, Height = 700 };
        v.DocText = "가나다\n라마바\n\n사아자";
        v.Doc.ApplyFormat(1, 3, a => a with { Bold = true });
        string rtf = v.ExportRtf();
        Console.WriteLine("RTF: " + rtf.Replace("\n", "<LF>"));
        using var rb = new RichTextBox(); var _ = rb.Handle; rb.Rtf = rtf;
        Console.WriteLine("RichEdit 글 코드: " + string.Join(" ", rb.Text.Select(c => ((int)c).ToString("X"))));
        Console.WriteLine("기대   글 코드: " + string.Join(" ", v.Doc.Text.Select(c => ((int)c).ToString("X"))));
    }
}
