namespace Cafeum;

/// <summary>
/// 도서관 서가: 작품과 상관없이 볼트의 숨은 폴더(.도서관)에 모아 두는 소설 · 그림들과 그 목록(폴더).
/// 서가 맨 위(목록 밖)에 파일이 놓이고, [목록]은 그 안의 하위 폴더 하나다(목록 안에 목록은 두지 않는다).
/// 소설 · 그림은 작품 동그라미에 "대여"할 수 있다 — 파일이 그 작품의 [참고 자료]로 옮겨지고 어느 목록에서 왔는지가 작품 기록에 남는다(RefLoans).
/// 빌려 간 작품에서 그 자료를 지우거나 작품을 지우면 휴지통으로 가지 않고 원래 목록으로 돌아온다.
/// </summary>
internal static class LibraryShelf
{
    public const string FolderName = ".도서관";

    public static string RootOf(string vault) => Path.Combine(vault, FolderName);
    private static string VaultOf(string novelDir) => Path.GetDirectoryName(novelDir.TrimEnd('\\', '/')) ?? novelDir;

    private static bool Usable(string path) =>
        NovelStore.ReferenceExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) && !Path.GetFileName(path).StartsWith('.');

    /// <summary>목록(하위 폴더)들의 전체 경로(이름 순).</summary>
    public static List<string> Lists(string vault)
    {
        try
        {
            string root = RootOf(vault);
            if (!Directory.Exists(root)) return new();
            return new DirectoryInfo(root).EnumerateDirectories().Where(d => !d.Name.StartsWith('.'))
                .OrderBy(d => d.Name, NaturalStringComparer.Instance).Select(d => d.FullName).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>폴더 바로 아래의 쓸 수 있는 파일들(소설 · 만화 · PDF · 이미지).</summary>
    public static List<string> FilesIn(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return new();
            return new DirectoryInfo(dir).EnumerateFiles().Where(f => Usable(f.FullName)).OrderBy(f => f.Name, NaturalStringComparer.Instance).Select(f => f.FullName).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }

    private static string CleanName(string name)
    {
        name = name.Trim();
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        name = name.Trim().TrimEnd('.');
        if (name.Length == 0 || name.StartsWith('.')) throw new IOException("목록 이름을 적어 주세요(점으로 시작할 수 없어요).");
        return name;
    }

    /// <summary>새 목록(폴더)을 만든다. 같은 이름이 있으면 IOException.</summary>
    public static string CreateList(string vault, string name)
    {
        string dir = Path.Combine(RootOf(vault), CleanName(name));
        if (Directory.Exists(dir)) throw new IOException($"같은 이름의 목록이 이미 있어요: {Path.GetFileName(dir)}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string RenameList(string listDir, string newName)
    {
        string target = Path.Combine(Path.GetDirectoryName(listDir)!, CleanName(newName));
        if (string.Equals(target, listDir, StringComparison.OrdinalIgnoreCase)) return listDir;
        if (Directory.Exists(target)) throw new IOException($"같은 이름의 목록이 이미 있어요: {Path.GetFileName(target)}");
        Directory.Move(listDir, target);
        return target;
    }

    /// <summary>빈 목록만 지운다(안에 자료가 있으면 IOException — 자료를 잃지 않게).</summary>
    public static void DeleteList(string listDir)
    {
        if (Directory.EnumerateFileSystemEntries(listDir).Any()) throw new IOException("목록 안에 자료가 있어요. 먼저 자료를 다른 곳으로 옮겨 주세요.");
        Directory.Delete(listDir);
    }

    private static string UniqueFile(string dir, string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName), ext = Path.GetExtension(fileName);
        string path = Path.Combine(dir, name + ext);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{name} ({i}){ext}");
        return path;
    }

    /// <summary>파일들을 이 폴더로 복사해 넣는다(같은 이름이 있으면 뒤에 숫자). 넣은 경로들을 돌려준다.</summary>
    public static List<string> AddFiles(string destDir, IEnumerable<string> files)
    {
        Directory.CreateDirectory(destDir);
        var added = new List<string>();
        foreach (var f in files)
        {
            if (!File.Exists(f) || !Usable(f)) continue;
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(f)), Path.GetFullPath(destDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue; // 이미 들어 있다
            string target = UniqueFile(destDir, Path.GetFileName(f));
            File.Copy(f, target);
            added.Add(target);
        }
        return added;
    }

    /// <summary>파일들을 이 폴더로 옮긴다. 옮긴 새 경로들을 돌려준다.</summary>
    public static List<string> Move(IEnumerable<string> files, string destDir)
    {
        Directory.CreateDirectory(destDir);
        var moved = new List<string>();
        foreach (var f in files)
        {
            if (!File.Exists(f)) continue;
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(f)), Path.GetFullPath(destDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue; // 같은 폴더
            string target = UniqueFile(destDir, Path.GetFileName(f));
            File.Move(f, target);
            moved.Add(target);
        }
        return moved;
    }

    /// <summary>도서관 서가 안(맨 위 또는 목록)의 파일인가.</summary>
    public static bool IsInShelf(string vault, string path) => IsUnder(path, RootOf(vault));

    /// <summary>서가의 목록(하위 폴더) 안의 파일인가(맨 위가 아니라).</summary>
    public static bool IsInList(string vault, string path) =>
        IsUnder(path, RootOf(vault)) && !string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(RootOf(vault)).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static string UniqueDir(string parent, string name)
    {
        string dir = Path.Combine(parent, name);
        for (int i = 2; Directory.Exists(dir); i++) dir = Path.Combine(parent, $"{name} ({i})");
        return dir;
    }

    /// <summary>외부의 파일 · 폴더를 한꺼번에 도서관에 넣는다. 파일은 destDir(서가 맨 위 또는 한 목록)로 복사하고,
    /// 폴더는 같은 이름의 새 목록이 되어 안(하위 폴더 포함)의 소설 · 그림이 복사된다(쓸 파일이 없는 폴더는 목록을 만들지 않는다).
    /// 넣은 파일 개수와 새로 만든 목록 개수를 돌려준다.</summary>
    public static (int Files, int Lists) ImportExternal(string vault, string destDir, IEnumerable<string> paths)
    {
        int files = 0, lists = 0;
        var loose = new List<string>();
        foreach (var p in paths)
        {
            if (File.Exists(p)) { loose.Add(p); continue; }
            if (!Directory.Exists(p)) continue;
            var found = new DirectoryInfo(p).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System })
                .Where(f => Usable(f.FullName)).OrderBy(f => f.FullName, NaturalStringComparer.Instance).Select(f => f.FullName).ToList();
            if (found.Count == 0) continue;
            string name = Path.GetFileName(p.TrimEnd('\\', '/'));
            string list = UniqueDir(RootOf(vault), CleanName(name.Length > 0 ? name : "새 목록"));
            Directory.CreateDirectory(list);
            files += AddFiles(list, found).Count;
            lists++;
        }
        files += AddFiles(destDir, loose).Count;
        return (files, lists);
    }

    // ───────── 즐겨찾기(서가의 자료) ─────────

    private static string FavFile(string vault) => Path.Combine(RootOf(vault), ".즐겨찾기.txt");

    private static string Rel(string vault, string path) => Path.GetRelativePath(RootOf(vault), path);

    public static HashSet<string> Favorites(string vault)
    {
        try { return File.Exists(FavFile(vault)) ? new HashSet<string>(File.ReadAllLines(FavFile(vault)).Where(l => l.Length > 0), StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(StringComparer.OrdinalIgnoreCase); }
    }

    public static bool ToggleFavorite(string vault, string path)
    {
        var favs = Favorites(vault);
        string rel = Rel(vault, path);
        bool on = !favs.Remove(rel);
        if (on) favs.Add(rel);
        Directory.CreateDirectory(RootOf(vault));
        SafeFile.WriteAllText(FavFile(vault), string.Join("\r\n", favs), new System.Text.UTF8Encoding(false));
        return on;
    }

    // ───────── 검색용: 글쓴이 · 내용 ─────────

    private static readonly System.Text.RegularExpressions.Regex AuthorLine = new(@"^\s*(저자|글쓴이|작가|지은이|글)\s*[:：]\s*(.+?)\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>자료의 글쓴이: epub은 책 정보(dc:creator), 글 파일은 첫머리의 "저자: ○○" 같은 줄. 알 수 없으면 빈 글자.</summary>
    public static string AuthorOf(string path)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".epub")
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(path);
                var container = zip.GetEntry("META-INF/container.xml");
                if (container == null) return "";
                string? opfPath;
                using (var cs = container.Open()) opfPath = System.Xml.Linq.XDocument.Load(cs).Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
                if (opfPath == null || zip.GetEntry(opfPath) is not { } opf) return "";
                using var os = opf.Open();
                return System.Xml.Linq.XDocument.Load(os).Descendants().FirstOrDefault(e => e.Name.LocalName == "creator")?.Value.Trim() ?? "";
            }
            if (ext is ".txt" or ".md" or ".markdown")
            {
                string head = ReadText(path, 4096);
                var m = AuthorLine.Match(head);
                return m.Success ? m.Groups[2].Value : "";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException) { }
        return "";
    }

    /// <summary>글 파일(txt · md)의 내용(앞 maxChars글자까지). 글이 아닌 자료나 읽을 수 없는 파일은 빈 글자. UTF-8 · UTF-16이 아니면 한글 윈도 기본 인코딩(949)으로 읽는다.</summary>
    public static string ReadText(string path, int maxChars = 2_000_000)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".txt" or ".md" or ".markdown")) return "";
            var fi = new FileInfo(path);
            if (fi.Length > 6L * 1024 * 1024) return "";
            byte[] bytes = File.ReadAllBytes(path);
            string text;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) text = new System.Text.UTF8Encoding(true).GetString(bytes);
            else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) text = new System.Text.UnicodeEncoding(false, true).GetString(bytes);
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) text = new System.Text.UnicodeEncoding(true, true).GetString(bytes);
            else
            {
                text = new System.Text.UTF8Encoding(false).GetString(bytes);
                if (text.Contains('\uFFFD') && System.Text.CodePagesEncodingProvider.Instance.GetEncoding(949) is { } kr) text = kr.GetString(bytes);
            }
            return text.Length > maxChars ? text[..maxChars] : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    // ───────── 대여 ─────────

    private static bool IsUnder(string path, string dir) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>파일들을 이 작품의 [참고 자료]로 옮겨 빌려 준다. 서가에서 온 파일(또는 다른 작품이 빌린 파일)은 어느 목록에서 왔는지 기록해 둔다.
    /// 옮긴 개수를 돌려준다.</summary>
    public static int Lend(string novelDir, IEnumerable<string> files)
    {
        string vault = VaultOf(novelDir), root = RootOf(vault), refDir = NovelStore.ReferenceDir(novelDir);
        Directory.CreateDirectory(refDir);
        int n = 0;
        foreach (var f in files)
        {
            if (!File.Exists(f) || !Usable(f)) continue;
            string full = Path.GetFullPath(f);
            if (string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(refDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue; // 이미 이 작품 것
            string? origin = null; // null = 기록하지 않는다
            if (IsUnder(full, root))
            {
                string rel = Path.GetRelativePath(root, Path.GetDirectoryName(full)!);
                origin = rel == "." ? "" : rel;
            }
            else if (Path.GetDirectoryName(Path.GetDirectoryName(full)) is string novelOfFile && string.Equals(Path.GetFileName(Path.GetDirectoryName(full)), NovelStore.ReferenceFolder, StringComparison.OrdinalIgnoreCase)
                     && NovelStore.LoanOrigin(novelOfFile, Path.GetFileName(full)) is string carried)
            {
                origin = carried; // 다른 작품이 빌린 자료를 이 작품으로 넘기면 빌린 기록도 같이 간다
                NovelStore.ClearLoan(novelOfFile, Path.GetFileName(full));
            }
            string target = UniqueFile(refDir, Path.GetFileName(full));
            string name = Path.GetFileName(target);
            NovelStore.ReleaseReference(novelDir, name); // 같은 이름으로 남은 옛 독서상태 · 즐겨찾기가 붙지 않게
            File.Move(full, target);
            if (origin != null) NovelStore.SetLoan(novelDir, name, origin);
            n++;
        }
        return n;
    }

    /// <summary>빌린 자료인가(작품의 참고 자료 파일).</summary>
    public static bool IsLoan(string novelDir, string path) => NovelStore.LoanOrigin(novelDir, Path.GetFileName(path)) != null;

    /// <summary>빌린 자료를 원래 목록(없어졌으면 새로 만든다)으로 돌려보낸다. 돌려보냈으면 true.</summary>
    public static bool ReturnLoan(string novelDir, string path)
    {
        string name = Path.GetFileName(path);
        if (NovelStore.LoanOrigin(novelDir, name) is not string origin || !File.Exists(path)) return false;
        string dest = origin.Length == 0 ? RootOf(VaultOf(novelDir)) : Path.Combine(RootOf(VaultOf(novelDir)), origin);
        Directory.CreateDirectory(dest);
        File.Move(path, UniqueFile(dest, name));
        NovelStore.ClearLoan(novelDir, name);
        NovelStore.ReleaseReference(novelDir, name);
        return true;
    }

    /// <summary>도서관 동그라미에 놓은 자료들을 반납한다: 빌린 자료는 원래 목록으로, 그 밖의 자료(작품의 다른 참고 자료 · 이미 도서관에 있는 것)는 도서관 맨 위로 옮긴다.
    /// 옮긴 개수를 돌려준다(이미 도서관 맨 위에 있는 자료는 그대로 둔다).</summary>
    public static int ReturnToLibrary(string vault, IEnumerable<string> paths)
    {
        string root = RootOf(vault);
        int n = 0;
        foreach (var f in paths)
        {
            if (!File.Exists(f)) continue;
            if (NovelStore.IsReferencePath(f) && Path.GetDirectoryName(Path.GetDirectoryName(f)) is string novel)
            {
                if (IsLoan(novel, f)) { if (ReturnLoan(novel, f)) n++; continue; }
                NovelStore.ReleaseReference(novel, Path.GetFileName(f)); // 작품 기록(독서상태 · 즐겨찾기)은 자료와 함께 떠난다
                n += Move(new[] { f }, root).Count;
                continue;
            }
            if (IsUnder(f, root) && string.Equals(Path.GetDirectoryName(Path.GetFullPath(f)), Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue; // 이미 맨 위
            n += Move(new[] { f }, root).Count;
        }
        return n;
    }

    /// <summary>작품을 지우기 전: 이 작품의 참고 자료를 모두 도서관으로 돌려보낸다 — 빌린 자료는 원래 목록으로, 작품에 직접 넣어 둔 자료는 도서관 맨 위로.
    /// 모든 자료는 결국 도서관 것이라 작품과 함께 휴지통으로 가지 않는다. 옮긴 개수를 돌려준다.</summary>
    public static int ReturnAll(string novelDir)
    {
        try { return ReturnToLibrary(VaultOf(novelDir), NovelStore.References(novelDir).ToList()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("참고 자료를 도서관으로 돌려보내지 못했어요", ex); return 0; }
    }
}
