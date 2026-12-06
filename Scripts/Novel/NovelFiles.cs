namespace Cafeum;

/// <summary>
/// 작품 폴더 안에 두는 숨김 파일들의 이름과 경로.
/// </summary>
internal static class NovelFiles
{
    /// <summary>회차 순서 · 작품 소개 · 상태 · 그룹 · 속성 …</summary>
    public const string MetaFileName = ".cafeum.json";
    public const string MemoFileName = ".cafeum-memo.json";
    public const string MemoGroupFileName = ".cafeum-memo-groups.json";
    /// <summary>메모 휴지통(버린 메모들).</summary>
    public const string MemoTrashFileName = ".cafeum-memo-trash.json";
    /// <summary>글자 서식을 담은 .rtf 보관 폴더.</summary>
    public const string FormatDirName = ".cafeum-fmt";

    /// <summary>작품 폴더 안의 숨김 파일/폴더 경로.</summary>
    public static string PathOf(string dir, string name) => System.IO.Path.Combine(dir, name);
}
