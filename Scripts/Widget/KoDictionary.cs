using WeCantSpell.Hunspell;

namespace Cafeum;

/// <summary>
/// 한국어 맞춤법 사전(Hunspell 엔진 WeCantSpell.Hunspell + hunspell-dict-ko 사전). 앱 입력 칸들이 쓰는 것과 같은 방식으로
/// 어절이 사전에 있는 말인지 보고(조사 · 어미가 붙은 꼴까지), 없으면 비슷한 말을 추천한다.
/// 사전은 exe 안에 넣어 두었고(ko.aff · ko.dic), 읽는 데 2~3초 · 메모리 50MB쯤 들어서 처음 쓸 때 뒤에서 한 번만 읽는다.
/// 작품 인물 이름 같은 말은 사전에 없으니, [사전에 추가]한 말(설정 폴더의 user-words.txt)과 부른 쪽이 넘긴 말(위키 문서 이름)은 맞는 말로 친다.
/// </summary>
internal static class KoDictionary
{
    private static WordList? dic;
    private static Task? loading;
    private static HashSet<string>? userWords;
    private static readonly object gate = new();

    /// <summary>사전을 다 읽었다(UI 스레드에서 알린다). 열려 있는 화면이 다시 검사하라고.</summary>
    public static event Action? Loaded;

    public static bool Ready => dic != null;

    /// <summary>사전을 아직 안 읽었으면 뒤에서 읽기 시작한다(여러 번 불러도 한 번만).</summary>
    public static void EnsureLoading()
    {
        if (loading != null) return;
        var ui = SynchronizationContext.Current;
        loading = Task.Run(() =>
        {
            try
            {
                var asm = typeof(KoDictionary).Assembly;
                using var d = asm.GetManifestResourceStream("ko.dic");
                using var a = asm.GetManifestResourceStream("ko.aff");
                if (d == null || a == null) { AppLog.Write("맞춤법 사전(ko.dic · ko.aff)을 찾지 못했어요"); return; }
                dic = WordList.CreateFromStreams(d, a);
            }
            catch (Exception ex) { AppLog.Write("맞춤법 사전을 읽지 못했어요", ex); }
        }).ContinueWith(_ => { if (dic != null) { if (ui != null) ui.Post(_ => Loaded?.Invoke(), null); else Loaded?.Invoke(); } });
    }

    private static string UserFile => Path.Combine(AppSettings.DataDir, "user-words.txt");

    private static HashSet<string> UserWords
    {
        get
        {
            if (userWords != null) return userWords;
            userWords = new HashSet<string>(StringComparer.Ordinal);
            try { if (File.Exists(UserFile)) foreach (var l in File.ReadAllLines(UserFile)) if (l.Trim().Length > 0) userWords.Add(l.Trim()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return userWords;
        }
    }

    /// <summary>[사전에 추가]: 이 말을 맞는 말로 기억한다(설정 폴더의 user-words.txt).</summary>
    public static void AddUserWord(string word)
    {
        word = word.Trim();
        if (word.Length == 0 || !UserWords.Add(word)) return;
        try { File.AppendAllLines(UserFile, new[] { word }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("사전에 추가하지 못했어요", ex); }
    }

    /// <summary>어절이 맞는 말인가. 사전을 아직 안 읽었으면 늘 맞다고 본다.</summary>
    public static bool Check(string word, IReadOnlyCollection<string>? known = null) => Analyze(word, known).Ok;

    /// <summary>
    /// 어절을 살핀다. Ok = 맞는 말로 친다. Spaced = 띄어 써야 할 것 같은 꼴이면 띄운 글("모습이보였다" → "모습이 보였다"), 아니면 null.
    /// 사전을 아직 안 읽었으면 늘 맞다고 본다.
    /// </summary>
    public static (bool Ok, string? Spaced) Analyze(string word, IReadOnlyCollection<string>? known = null)
    {
        if (dic == null || word.Length == 0) return (true, null);
        if (UserWords.Contains(word)) return (true, null);
        // 사전에 추가한 말 · 넘겨받은 말(인물 이름 등) 뒤에 조사가 붙은 꼴: "서동철이" · "서동철에게"
        foreach (var w in UserWords) if (IsNamePlusParticle(word, w)) return (true, null);
        if (known != null) foreach (var w in known) if (IsNamePlusParticle(word, w)) return (true, null);
        lock (gate) // 빨간 줄 · 위젯이 뒤에서 동시에 쓸 수 있어 한 번에 하나씩
        {
            if (dic.Check(word)) return (true, null);
            if (CompoundSplit(word, 0) is not { } split) return (false, null);
            // 조사로 끝나는 말 뒤에 다른 말이 붙었다: 띄어쓰기를 빠뜨린 것("모습이보였다" · "문을열고")
            if (split.Left.Length >= 2 && EndsWithParticle(split.Left)) return (false, split.Left + " " + split.Right);
            return (true, null); // 합성어 · 고유명사 · 전문 용어처럼 붙여 써도 되는 꼴
        }
    }

    /// <summary>사전에 그대로 있는 말인가(합성어로 나눠 보지 않는다). 띄어 쓴 두 어절을 붙인 꼴을 볼 때 쓴다.</summary>
    public static bool IsWord(string word)
    {
        if (dic == null) return false;
        lock (gate) return dic.Check(word);
    }

    /// <summary>조사(이 · 가 · 을 · 를 · 은 · 는 · 에 · 의 · 도 · 와 · 과 · 로 · 에서 · 에게 …)로 끝나는 말인가.</summary>
    public static bool EndsWithParticle(string w) =>
        w.EndsWith("에서") || w.EndsWith("에게") || w.EndsWith("한테") || w.EndsWith("까지") || w.EndsWith("부터") || w.EndsWith("처럼") ||
        "이가을를은는에의도와과로".IndexOf(w[^1]) >= 0;

    /// <summary>
    /// 사전에 있는 말 둘 이상을 붙여 쓴 꼴이면 첫 갈림(앞 조각, 나머지)을 돌려준다: "전자상가"(전자 + 상가) · "용산전자상가"(용산 + 전자상가).
    /// 합성어 · 고유명사 · 전문 용어는 붙여 써도 되는데(한글 맞춤법 제49 · 50항) 사전에는 붙인 꼴이 다 들어 있지 않아서다.
    /// 오타를 놓치지 않게 조각은 둘 다 두 글자 이상이어야 한다("갓다가" = 갓 + 다가는 안 된다). 세 조각까지만 본다. gate를 잡은 채로 부른다.
    /// </summary>
    private static (string Left, string Right)? CompoundSplit(string word, int depth)
    {
        if (dic == null || depth > 2 || word.Length < 4) return null;
        for (int i = 2; i <= word.Length - 2; i++)
        {
            string left = word[..i], right = word[i..];
            if (!dic.Check(left)) continue;
            if (dic.Check(right) || CompoundSplit(right, depth + 1) != null) return (left, right);
        }
        return null;
    }

    private static bool IsNamePlusParticle(string word, string name) =>
        name.Length > 0 && word.StartsWith(name, StringComparison.Ordinal) && (word.Length == name.Length || word.Length - name.Length <= 4);

    private static string? namesDir;
    private static List<string> names = new();
    private static DateTime namesAt;

    /// <summary>회차 파일이 든 작품의 위키 문서 이름 · 다른 이름(인물 이름 등 — 맞는 말로 친다). 작품마다 1분 동안 기억한다.</summary>
    public static IReadOnlyCollection<string> KnownNamesFor(string? episodePath)
    {
        string? dir = episodePath == null ? null : Path.GetDirectoryName(episodePath);
        if (dir == null) return Array.Empty<string>();
        if (string.Equals(dir, namesDir, StringComparison.OrdinalIgnoreCase) && DateTime.Now - namesAt < TimeSpan.FromMinutes(1)) return names;
        var list = new List<string>();
        try { foreach (var d in WikiStore.List(dir)) { list.Add(d.Title); list.AddRange(d.Aliases.Where(a => a.Length > 0)); } }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        namesDir = dir; names = list; namesAt = DateTime.Now;
        return names;
    }

    /// <summary>비슷한 말(많아야 max개). 낱말 하나에 0.5초까지 걸릴 수 있어 필요할 때만 부른다(오른쪽 클릭).</summary>
    public static List<string> Suggest(string word, int max = 5)
    {
        if (dic == null) return new();
        try { lock (gate) return dic.Suggest(word).Take(max).ToList(); }
        catch (Exception ex) { AppLog.Write("맞춤법 추천을 만들지 못했어요", ex); return new(); }
    }
}
