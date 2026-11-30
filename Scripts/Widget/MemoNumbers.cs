namespace Cafeum;

/// <summary>
/// "소설메모N" 번호. 메인 창의 메모 목록은 작품마다 그 작품의 메모를 "소설메모N" 그룹으로 묶어 보여 주는데, N은 작품을 만든 순서(1부터)다.
/// 번호는 처음 필요할 때 작품 폴더의 .cafeum.json(Meta.MemoNo)에 적어 두고 그 뒤로는 바뀌지 않는다(작품을 지워도 다른 작품의 번호가 밀리지 않게).
/// 번호가 아직 없는 작품들은 폴더를 만든 시각 순서로, 이미 있는 가장 큰 번호 다음부터 매긴다.
/// 볼트(메인) 폴더 자체는 작품이 아니라서 번호가 없고, "기본그룹"이라는 이름을 쓴다(RegisterMain으로 알려 둔다).
/// </summary>
internal static class MemoNumbers
{
    private static readonly object gate = new();
    private static readonly Dictionary<string, int> cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> mainDirs = new(StringComparer.OrdinalIgnoreCase);

    public const string MainLabel = "기본그룹";

    private static string Full(string dir) => Path.GetFullPath(dir).TrimEnd('\\', '/');

    /// <summary>이 폴더가 볼트(메인 창의 메모가 저장되는 곳)임을 알려 둔다.</summary>
    public static void RegisterMain(string vaultDir) { lock (gate) mainDirs.Add(Full(vaultDir)); }

    public static bool IsMain(string dir) { lock (gate) return mainDirs.Contains(Full(dir)); }

    /// <summary>이 작품의 번호. 아직 없으면 같은 볼트의 번호 없는 작품들과 함께 매긴다. 알 수 없으면 0.</summary>
    public static int NumberOf(string novelDir)
    {
        string key = Full(novelDir);
        lock (gate) { if (cache.TryGetValue(key, out int c)) return c; }
        int n = NovelStore.LoadMeta(novelDir).MemoNo ?? 0;
        if (n <= 0 && Path.GetDirectoryName(key) is { Length: > 0 } vault) { AssignAll(vault); n = NovelStore.LoadMeta(novelDir).MemoNo ?? 0; }
        if (n > 0) lock (gate) cache[key] = n;
        return n;
    }

    /// <summary>메인 창의 목록과 작품 안의 목록이 쓰는 그룹 이름: "소설메모3". 번호를 모르면 "소설메모".</summary>
    public static string LabelOf(string novelDir)
    {
        int n = NumberOf(novelDir);
        return n > 0 ? $"소설메모{n}" : "소설메모";
    }

    /// <summary>폴더 하나의 "기본(그룹 없는 메모)" 그룹 이름: 볼트면 "기본그룹", 작품이면 "소설메모N".</summary>
    public static string DefaultLabelOf(string dir) => string.IsNullOrEmpty(dir) || IsMain(dir) ? MainLabel : LabelOf(dir);

    /// <summary>볼트 안의 번호 없는 작품들에 번호를 매긴다(폴더를 만든 시각 순서, 이미 있는 가장 큰 번호 다음부터).</summary>
    public static void AssignAll(string vault)
    {
        lock (gate)
        {
            List<string> dirs;
            try { dirs = NovelStore.ListNovels(vault); } catch { return; }
            var metas = new Dictionary<string, NovelStore.Meta>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in dirs) metas[d] = NovelStore.LoadMeta(d);
            int max = metas.Values.Select(m => m.MemoNo ?? 0).DefaultIfEmpty(0).Max();
            foreach (var d in dirs.Where(d => (metas[d].MemoNo ?? 0) <= 0).OrderBy(CreatedOf).ThenBy(d => d, StringComparer.OrdinalIgnoreCase).ToList())
            {
                metas[d].MemoNo = ++max;
                NovelStore.SaveMeta(d, metas[d]);
            }
            foreach (var d in dirs) if ((metas[d].MemoNo ?? 0) > 0) cache[Full(d)] = metas[d].MemoNo!.Value;
        }
    }

    private static DateTime CreatedOf(string dir)
    {
        try { return Directory.GetCreationTimeUtc(dir); } catch { return DateTime.MaxValue; }
    }
}
