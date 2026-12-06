using System.Text;
using System.Text.RegularExpressions;

namespace Cafeum;

/// <summary>
/// 회차 txt를 읽고 쓰는 공용 도구. 뷰어(MainForm)와 회차 전용 편집기(EpisodeEditor)가 함께 쓴다.
///  · 글자 형식(UTF-8 · UTF-8 BOM · UTF-16 · 한글 CP949)을 알아내서 읽기
///  · 글 상자의 줄바꿈(\n)을 파일의 줄바꿈(\r\n)으로
///  · 글 파일이 아닌 것(압축 · 문서 · 실행 파일) 가려내기
///  · 글자 서식 보관: 글(.txt)은 순수한 글로 두고, 서식은 옆 숨김 폴더(.cafeum-fmt)의 .rtf에 따로 둔다
/// </summary>
internal static class EpisodeText
{
    /// <summary>글 상자 안의 줄바꿈(\n)을 파일에 쓰는 줄바꿈(\r\n)으로.</summary>
    public static string ToCrlf(string s) => s.Replace("\r\n", "\n").Replace("\n", "\r\n");

    /// <summary>파일 앞부분에 NUL(0) 바이트가 있으면 글 파일이 아니다(압축 · 문서 · 실행 파일 등). UTF-16 글은 BOM으로 알아본다.</summary>
    public static bool LooksLikeText(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buf = new byte[8192];
            int n = fs.Read(buf, 0, buf.Length);
            if (n >= 2 && ((buf[0] == 0xFF && buf[1] == 0xFE) || (buf[0] == 0xFE && buf[1] == 0xFF))) return true;
            for (int i = 0; i < n; i++) if (buf[i] == 0) return false;
            return true;
        }
        catch { return true; } // 못 읽는 이유는 불러올 때 알려 준다
    }

    /// <summary>파일 맨 앞의 BOM과 글자 모양으로 인코딩을 고른다. BOM이 없고 UTF-8로 읽으면 깨지면 한글 윈도우 기본(CP949)으로 본다.</summary>
    public static (string Text, Encoding Encoding) ReadDetectEncoding(string path, IProgress<double>? progress, CancellationToken ct)
    {
        byte[] head = new byte[4];
        int n;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) n = fs.Read(head, 0, 4);
        Encoding enc;
        if (n >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) enc = new UTF8Encoding(true);
        else if (n >= 2 && head[0] == 0xFF && head[1] == 0xFE) enc = new UnicodeEncoding(false, true);
        else if (n >= 2 && head[0] == 0xFE && head[1] == 0xFF) enc = new UnicodeEncoding(true, true);
        else
        {
            enc = new UTF8Encoding(false);
            string probe = ReadAllTextWithProgress(path, progress, ct);
            if (!probe.Contains('�')) return (probe, enc);
            enc = CodePagesEncodingProvider.Instance.GetEncoding(949) ?? enc;
            return (enc.GetString(File.ReadAllBytes(path)), enc);
        }
        return (ReadAllTextWithProgress(path, progress, ct), enc);
    }

    public static string ReadAllTextWithProgress(string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1 << 20, FileOptions.SequentialScan);
        long total = fs.Length;
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var sb = new StringBuilder(total > 0 ? (int)Math.Min(total, int.MaxValue) : 0);
        char[] buffer = new char[1 << 16];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sb.Append(buffer, 0, read);
            // fs.Position은 StreamReader 내부 버퍼링 때문에 실제 디코딩 진행과 정확히 비례하진 않지만,
            // 게이지용 대략치로는 충분하다.
            if (total > 0) progress?.Report((double)fs.Position / total);
        }
        return sb.ToString();
    }

    // ───────── 서식 보관 ─────────

    /// <summary>이 글의 서식 보관 파일 경로(작품 폴더\.cafeum-fmt\이름.txt.rtf).</summary>
    public static string? FormatSidecarPath(string? textPath)
    {
        if (string.IsNullOrEmpty(textPath) || Path.GetDirectoryName(textPath) is not string dir) return null;
        return Path.Combine(NovelFiles.PathOf(dir, NovelFiles.FormatDirName), Path.GetFileName(textPath) + ".rtf");
    }

    private static readonly Regex HasFormatRegex = new(@"\\(b|i|ul|strike)(?![a-z0-9\-])|\\cf[1-9]", RegexOptions.Compiled);

    /// <summary>이 RTF에 글자 서식(굵게 · 기울임 · 밑줄 · 취소선 · 글자색)이 하나라도 있는가.</summary>
    public static bool HasFormat(string rtf)
    {
        // 글자색 표에는 테마 글자색이 늘 한 칸 들어 있다 — 칠해 둔 색이 따로 있을 때(색이 둘 이상)만 서식으로 본다.
        if (System.Text.RegularExpressions.Regex.IsMatch(rtf, @"\\(b|i|ul|strike)(?![a-z0-9\-])")) return true;
        return System.Text.RegularExpressions.Regex.Matches(rtf, @"\\red\d+").Count > 1;
    }

    /// <summary>서식이 하나라도 있으면 옆 .rtf에 저장하고, 없으면 있던 서식 파일을 지운다. 실패하면 예외를 그대로 던진다.</summary>
    public static void SaveFormatSidecar(string? textPath, string rtf)
    {
        string? p = FormatSidecarPath(textPath);
        if (p == null) return;
        if (HasFormatRegex.IsMatch(rtf))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            var di = new DirectoryInfo(Path.GetDirectoryName(p)!);
            if ((di.Attributes & FileAttributes.Hidden) == 0) di.Attributes |= FileAttributes.Hidden;
            SafeFile.WriteAllText(p, rtf, Encoding.ASCII);
        }
        else if (File.Exists(p)) File.Delete(p);
    }

    /// <summary>글을 연 직후: 이 파일의 서식 보관본이 있고 글자가 똑같으면 서식을 입힌다(글이 밖에서 바뀌었으면 서식은 버린다).</summary>
    public static void TryLoadFormatSidecar(string? textPath, RichTextBox box, string plainText)
    {
        string? p = FormatSidecarPath(textPath);
        if (p == null || !File.Exists(p)) return;
        try
        {
            box.Rtf = File.ReadAllText(p, Encoding.ASCII);
            if (box.Text != plainText) box.Text = plainText; // 글이 달라졌다 — 서식 없이
        }
        catch { box.Text = plainText; }
    }
}
