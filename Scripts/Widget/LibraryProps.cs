using System.Text.Json;

namespace Cafeum;

/// <summary>책의 속성(표지 사진 · 태그 · 글쓴이 · 현재 상태). 도서관에 있든 작품에 빌려 가 있든 같은 책이면 같은 속성이라, 볼트 숨은 폴더(.도서관)의 파일 하나에 파일 이름으로 모아 둔다.</summary>
internal static class LibraryProps
{
    public static readonly string[] Statuses = { "연재중", "연재 중단", "완결" };
    public const int CoverW = 400, CoverH = 600;

    public sealed class Props
    {
        public string Author { get; set; } = "";
        public List<string> Tags { get; set; } = new();
        /// <summary>"", 연재중, 연재 중단, 완결.</summary>
        public string Status { get; set; } = "";
        /// <summary>표지 사진 파일 이름(.도서관\.표지 안). 없으면 빈 글자.</summary>
        public string Cover { get; set; } = "";
        public bool IsEmpty => Author.Length == 0 && Tags.Count == 0 && Status.Length == 0 && Cover.Length == 0;
    }

    private static string FileOf(string vault) => Path.Combine(LibraryShelf.RootOf(vault), ".속성.json");
    private static string CoverDir(string vault) => Path.Combine(LibraryShelf.RootOf(vault), ".표지");
    public static string CoverPath(string vault, Props p) => p.Cover.Length == 0 ? "" : Path.Combine(CoverDir(vault), p.Cover);

    public static Dictionary<string, Props> LoadAll(string vault)
    {
        var map = new Dictionary<string, Props>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string f = FileOf(vault);
            if (!File.Exists(f)) return map;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, Props>>(File.ReadAllText(f), AppSettings.JsonOptions);
            if (loaded != null) foreach (var kv in loaded) map[kv.Key] = kv.Value ?? new Props();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return map;
    }

    /// <summary>책 이름이 바뀌었을 때 속성을 새 이름 밑으로 옮긴다.</summary>
    public static void Rename(string vault, string oldName, string newName)
    {
        var all = LoadAll(vault);
        if (!all.Remove(oldName, out var pr)) return;
        all[newName] = pr;
        Directory.CreateDirectory(LibraryShelf.RootOf(vault));
        SafeFile.WriteAllText(FileOf(vault), JsonSerializer.Serialize(all, AppSettings.JsonOptions), new System.Text.UTF8Encoding(false));
    }

    public static Props Get(string vault, string fileName) => LoadAll(vault).TryGetValue(fileName, out var p) ? p : new Props();

    /// <summary>속성을 저장한다(다 비었으면 기록을 지운다). 바뀐 표지 사진은 호출하는 쪽이 SaveCover로 먼저 만들어 이름만 넘긴다.</summary>
    public static void Set(string vault, string fileName, Props p)
    {
        var all = LoadAll(vault);
        string oldCover = all.TryGetValue(fileName, out var old) ? old.Cover : "";
        if (p.IsEmpty) all.Remove(fileName); else all[fileName] = p;
        Directory.CreateDirectory(LibraryShelf.RootOf(vault));
        SafeFile.WriteAllText(FileOf(vault), JsonSerializer.Serialize(all, AppSettings.JsonOptions), new System.Text.UTF8Encoding(false));
        if (oldCover.Length > 0 && oldCover != p.Cover && !all.Values.Any(v => v.Cover == oldCover))
        {
            try { File.Delete(Path.Combine(CoverDir(vault), oldCover)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>고른 사진을 400×600 표지로 맞춰(꽉 채우고 넘치는 곳은 자름) 저장하고 파일 이름을 돌려준다.</summary>
    public static string SaveCover(string vault, Image source)
    {
        Directory.CreateDirectory(CoverDir(vault));
        string name = Guid.NewGuid().ToString("N") + ".jpg";
        using var bmp = FitCover(source);
        var jpg = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using var ep = new System.Drawing.Imaging.EncoderParameters(1);
        ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
        bmp.Save(Path.Combine(CoverDir(vault), name), jpg, ep);
        return name;
    }

    /// <summary>400×600에 맞춘 그림(비율은 그대로, 칸을 꽉 채우고 넘친 곳은 가운데 기준으로 자른다).</summary>
    public static Bitmap FitCover(Image source)
    {
        var bmp = new Bitmap(CoverW, CoverH);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        float k = Math.Max((float)CoverW / source.Width, (float)CoverH / source.Height);
        float w = source.Width * k, h = source.Height * k;
        g.DrawImage(source, (CoverW - w) / 2, (CoverH - h) / 2, w, h);
        return bmp;
    }

    /// <summary>"태그1, 태그2 #태그3"처럼 적은 글을 태그 목록으로(앞의 #은 떼고, 같은 태그는 한 번만).</summary>
    public static List<string> ParseTags(string text) =>
        text.Split(new[] { ',', '，', ';', '\n', '\r', '\t', '#' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(20).ToList();

    public static string TagsText(IEnumerable<string> tags) => string.Join(", ", tags);
}
