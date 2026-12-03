using System.Runtime.InteropServices;
using System.Text;

namespace Cafeum;

/// <summary>배경음악 재생 방식.</summary>
public enum BgmMode
{
    /// <summary>재생목록 순서대로(끝나면 처음부터 다시).</summary>
    Sequential,
    /// <summary>재생목록에서 무작위로.</summary>
    Shuffle,
    /// <summary>지금 곡 한 개만 되풀이.</summary>
    Single,
}

/// <summary>
/// 배경음악(BGM). 윈도 기본 MCI(winmm)로 mp3 · wav · wma · m4a 등을 재생하므로 따로 넣을 부품이 없다.
/// 재생목록 · 재생 방식 · 소리는 설정(AppSettings.Bgm*)에 저장된다. 서재 · 스케줄러 · 도서관의 음표 버튼이 같은 상태를 보여 준다(Changed).
/// 모두 화면 스레드에서만 부른다.
/// </summary>
internal static class BgmPlayer
{
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string command, StringBuilder? returnValue, int returnLength, IntPtr callback);

    private const string Alias = "cafeumbgm";
    /// <summary>볼트 안에 만들어 두는 음악 폴더 이름. 재생목록에 넣는 곡은 여기에 복사해 둔다.</summary>
    public const string FolderName = "Mp3";
    private static string? mp3Dir;
    public static readonly string[] Extensions = { ".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".mid" };

    private static AppSettings S => AppShared.Settings;
    private static System.Windows.Forms.Timer? timer;
    private static bool opened, exitHooked;
    private static int failures;

    /// <summary>켜져 있다(재생 중이거나 일시 정지).</summary>
    public static bool Active { get; private set; }
    public static bool Paused { get; private set; }
    public static bool Playing => Active && !Paused;
    /// <summary>재생목록에서 지금 곡의 자리(없으면 -1).</summary>
    public static int Index { get; private set; } = -1;

    public static event Action? Changed;

    public static IReadOnlyList<string> Playlist => S.BgmPlaylist;
    public static string? CurrentPath => Index >= 0 && Index < S.BgmPlaylist.Count ? S.BgmPlaylist[Index] : null;
    public static string CurrentName => CurrentPath is { } p ? Path.GetFileNameWithoutExtension(p) : "";

    public static BgmMode Mode
    {
        get => S.BgmMode;
        set { if (S.BgmMode == value) return; S.BgmMode = value; S.Save(); Changed?.Invoke(); }
    }

    /// <summary>소리(0~100).</summary>
    public static int Volume
    {
        get => Math.Clamp(S.BgmVolume, 0, 100);
        set { value = Math.Clamp(value, 0, 100); if (S.BgmVolume == value) return; S.BgmVolume = value; S.Save(); ApplyVolume(); Changed?.Invoke(); }
    }

    public static bool AutoStartEnabled
    {
        get => S.BgmAutoStart;
        set { if (S.BgmAutoStart == value) return; S.BgmAutoStart = value; S.Save(); }
    }

    /// <summary>볼트를 열 때: 볼트 안에 Mp3 폴더를 만든다(이미 있으면 그대로).</summary>
    public static void UseVault(string vaultPath)
    {
        try { mp3Dir = Path.Combine(vaultPath, FolderName); Directory.CreateDirectory(mp3Dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { mp3Dir = null; }
    }

    /// <summary>곡 파일을 Mp3 폴더에 복사해 두고 그 경로를 돌려준다(이미 그 폴더 안이거나 폴더를 쓸 수 없으면 원래 경로).</summary>
    private static string Store(string file)
    {
        if (mp3Dir == null) return file;
        try
        {
            string full = Path.GetFullPath(file), dirFull = Path.GetFullPath(mp3Dir).TrimEnd('\\') + "\\";
            if (full.StartsWith(dirFull, StringComparison.OrdinalIgnoreCase)) return full;
            string name = Path.GetFileNameWithoutExtension(full), ext = Path.GetExtension(full), dest = Path.Combine(mp3Dir, name + ext);
            long len = new FileInfo(full).Length;
            for (int n = 2; File.Exists(dest); n++)
            {
                if (new FileInfo(dest).Length == len) return dest; // 같은 곡이 이미 있다
                dest = Path.Combine(mp3Dir, $"{name} ({n}){ext}");
            }
            File.Copy(full, dest);
            return dest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return file; }
    }

    // ───────── 켜기 · 끄기 ─────────

    /// <summary>카페움을 열 때: 재생목록에 곡이 있고 자동 재생이 켜져 있으면 바로 튼다.</summary>
    public static void AutoStart()
    {
        if (Active || !S.BgmAutoStart || S.BgmPlaylist.Count == 0) return;
        Start(LastIndex());
    }

    /// <summary>마지막으로 듣던 곡의 자리(그 곡이 목록에 있으면 경로로, 아니면 저장해 둔 번호로).</summary>
    public static int ResumeIndex => LastIndex();
    private static int LastIndex()
    {
        if (S.BgmLastTrack is { Length: > 0 } t)
        {
            int i = S.BgmPlaylist.FindIndex(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) return i;
        }
        return Math.Clamp(S.BgmLastIndex, 0, Math.Max(0, S.BgmPlaylist.Count - 1));
    }

    /// <summary>음표를 한 번 눌렀을 때: 꺼져 있으면 켜서 틀고, 재생 중이면 일시 정지, 정지 중이면 이어서. 틀 곡이 없으면 false.</summary>
    public static bool Toggle()
    {
        if (Pomodoro.MusicPlaying) return true; // 뽀모도로 음악이 우선
        if (!Active) { if (S.BgmPlaylist.Count == 0) return false; Start(Index < 0 ? LastIndex() : Math.Clamp(Index, 0, S.BgmPlaylist.Count - 1)); return true; }
        if (Paused) Resume(); else Pause();
        return true;
    }

    public static void Start(int index)
    {
        if (S.BgmPlaylist.Count == 0 || Pomodoro.MusicPlaying) return; // 뽀모도로 음악이 도는 동안에는 배경음악을 켜지 않는다(뽀모도로 우선)
        index = Math.Clamp(index, 0, S.BgmPlaylist.Count - 1);
        HookExit();
        Active = true; Paused = false; failures = 0;
        PlayAt(index);
    }

    public static void Pause()
    {
        if (!Active || Paused) return;
        mciSendString($"pause {Alias}", null, 0, IntPtr.Zero);
        Paused = true; Changed?.Invoke();
    }

    public static void Resume()
    {
        if (!Active || !Paused || Pomodoro.MusicPlaying) return;
        mciSendString($"resume {Alias}", null, 0, IntPtr.Zero);
        Paused = false; Changed?.Invoke();
    }

    /// <summary>완전히 끈다(음표가 꺼진 모양으로 돌아간다).</summary>
    public static void Stop()
    {
        Active = false; Paused = false;
        timer?.Stop();
        CloseTrack();
        Changed?.Invoke();
    }

    public static void Next() { if (!Active) return; PlayAt(NextIndex(manual: true)); }

    public static void Previous()
    {
        if (!Active || S.BgmPlaylist.Count == 0) return;
        PlayAt(S.BgmMode == BgmMode.Shuffle ? NextIndex(true) : (Index - 1 + S.BgmPlaylist.Count) % S.BgmPlaylist.Count);
    }

    // ───────── 재생목록 ─────────

    public static int Add(IEnumerable<string> files)
    {
        int n = 0;
        foreach (var f in files)
        {
            if (!Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
            string stored = Store(f);
            if (S.BgmPlaylist.Any(x => string.Equals(x, stored, StringComparison.OrdinalIgnoreCase))) continue;
            S.BgmPlaylist.Add(stored); n++;
        }
        if (n > 0) { S.Save(); Changed?.Invoke(); }
        return n;
    }

    public static void RemoveAt(int i)
    {
        if (i < 0 || i >= S.BgmPlaylist.Count) return;
        bool wasCurrent = i == Index;
        S.BgmPlaylist.RemoveAt(i);
        if (i < Index) Index--;
        S.Save();
        if (wasCurrent)
        {
            if (S.BgmPlaylist.Count == 0) { Index = -1; Stop(); return; }
            if (Active && !Paused) { PlayAt(Math.Min(i, S.BgmPlaylist.Count - 1)); return; }
            Index = Math.Min(i, S.BgmPlaylist.Count - 1);
            if (Active) CloseTrack();
        }
        Changed?.Invoke();
    }

    public static void Move(int i, int delta)
    {
        int j = i + delta;
        if (i < 0 || j < 0 || i >= S.BgmPlaylist.Count || j >= S.BgmPlaylist.Count) return;
        (S.BgmPlaylist[i], S.BgmPlaylist[j]) = (S.BgmPlaylist[j], S.BgmPlaylist[i]);
        if (Index == i) Index = j; else if (Index == j) Index = i;
        S.Save(); Changed?.Invoke();
    }

    /// <summary>목록에서 고른 곡을 바로 튼다(꺼져 있어도 켠다).</summary>
    public static void PlayIndex(int i)
    {
        if (i < 0 || i >= S.BgmPlaylist.Count) return;
        if (!Active) Start(i); else { Paused = false; PlayAt(i); }
    }

    // ───────── 재생 위치 · 곡 길이 ─────────

    private static readonly Dictionary<string, int> durations = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> measuring = new(StringComparer.OrdinalIgnoreCase);
    private static int measureSeq;
    /// <summary>곡 길이를 새로 알아냈다(재생목록 전체 시간 표시용).</summary>
    public static event Action? DurationsChanged;

    private static int Query(string alias, string what)
    {
        var sb = new StringBuilder(64);
        if (mciSendString($"status {alias} {what}", sb, sb.Capacity, IntPtr.Zero) != 0) return -1;
        return int.TryParse(sb.ToString().Trim(), out int v) ? v : -1;
    }

    /// <summary>지금 곡의 재생 위치(밀리초). 틀고 있지 않으면 0.</summary>
    public static int PositionMs => opened ? Math.Max(0, Query(Alias, "position")) : 0;

    /// <summary>지금 곡의 길이(밀리초). 모르면 0.</summary>
    public static int LengthMs => opened ? Math.Max(0, Query(Alias, "length")) : 0;

    /// <summary>지금 곡의 이 위치로 건너뛴다(일시 정지 중이면 그 자리에서 멈춘 채로).</summary>
    public static void SeekMs(int ms)
    {
        if (!opened) return;
        ms = Math.Clamp(ms, 0, Math.Max(0, LengthMs - 50));
        mciSendString($"seek {Alias} to {ms}", null, 0, IntPtr.Zero);
        mciSendString($"play {Alias}", null, 0, IntPtr.Zero);
        if (Paused) mciSendString($"pause {Alias}", null, 0, IntPtr.Zero);
    }

    /// <summary>곡의 길이(밀리초). 아직 안 재 봤으면 -1을 돌려주고 뒤에서 재서 DurationsChanged로 알린다.</summary>
    public static int DurationOf(string path)
    {
        if (durations.TryGetValue(path, out int d)) return d;
        if (measuring.Add(path))
        {
            var ctx = SynchronizationContext.Current;
            string alias = "cafeumlen" + Interlocked.Increment(ref measureSeq);
            Task.Run(() =>
            {
                int len = 0;
                try
                {
                    if (File.Exists(path) && mciSendString($"open \"{path}\" alias {alias}", null, 0, IntPtr.Zero) == 0)
                    {
                        mciSendString($"set {alias} time format milliseconds", null, 0, IntPtr.Zero);
                        len = Math.Max(0, Query(alias, "length"));
                        mciSendString($"close {alias}", null, 0, IntPtr.Zero);
                    }
                }
                catch { len = 0; }
                void Done() { durations[path] = len; measuring.Remove(path); DurationsChanged?.Invoke(); }
                if (ctx != null) ctx.Post(_ => Done(), null); else Done();
            });
        }
        return -1;
    }

    // ───────── 안쪽 ─────────

    private static int NextIndex(bool manual)
    {
        int n = S.BgmPlaylist.Count;
        if (n <= 1) return 0;
        if (S.BgmMode == BgmMode.Single && !manual) return Index;
        if (S.BgmMode == BgmMode.Shuffle)
        {
            int r; do { r = Random.Shared.Next(n); } while (r == Index);
            return r;
        }
        return (Index + 1) % n;
    }

    private static void PlayAt(int index)
    {
        if (S.BgmPlaylist.Count == 0) { Stop(); return; }
        index = Math.Clamp(index, 0, S.BgmPlaylist.Count - 1);
        Index = index;
        if (S.BgmLastIndex != index || !string.Equals(S.BgmLastTrack, S.BgmPlaylist[index], StringComparison.OrdinalIgnoreCase))
        {
            S.BgmLastIndex = index; S.BgmLastTrack = S.BgmPlaylist[index];
            S.Save(); // 껐다 켜도 마지막으로 듣던 곡을 기억한다
        }
        CloseTrack();
        string path = S.BgmPlaylist[index];
        bool ok = File.Exists(path)
            && mciSendString($"open \"{path}\" alias {Alias}", null, 0, IntPtr.Zero) == 0;
        if (ok)
        {
            opened = true;
            ApplyVolume();
            ok = mciSendString($"play {Alias}", null, 0, IntPtr.Zero) == 0;
        }
        if (!ok)
        {
            CloseTrack();
            // 없어졌거나 못 여는 곡은 건너뛴다. 목록 전체가 그러면 멈춘다.
            if (++failures >= S.BgmPlaylist.Count) { failures = 0; Active = false; Paused = false; timer?.Stop(); Changed?.Invoke(); return; }
            PlayAt((index + 1) % S.BgmPlaylist.Count);
            return;
        }
        failures = 0;
        if (Paused) { Paused = false; }
        EnsureTimer();
        timer!.Start();
        Changed?.Invoke();
    }

    private static void EnsureTimer()
    {
        if (timer != null) return;
        timer = new System.Windows.Forms.Timer { Interval = 700 };
        timer.Tick += (_, _) =>
        {
            if (!Active || Paused || !opened) return;
            var sb = new StringBuilder(64);
            if (mciSendString($"status {Alias} mode", sb, sb.Capacity, IntPtr.Zero) != 0) return;
            if (sb.ToString().Equals("stopped", StringComparison.OrdinalIgnoreCase)) PlayAt(NextIndex(manual: false)); // 곡이 끝났다
        };
    }

    private static void ApplyVolume()
    {
        if (!opened) return;
        mciSendString($"setaudio {Alias} volume to {Volume * 10}", null, 0, IntPtr.Zero);
    }

    private static void CloseTrack()
    {
        if (!opened) return;
        mciSendString($"stop {Alias}", null, 0, IntPtr.Zero);
        mciSendString($"close {Alias}", null, 0, IntPtr.Zero);
        opened = false;
    }

    private static void HookExit()
    {
        if (exitHooked) return;
        exitHooked = true;
        Application.ApplicationExit += (_, _) => CloseTrack();
    }
}
