namespace Cafeum;

/// <summary>
/// 회차 편집기(EpisodeEditor)가 쓰는 "글 화면": 새 편집 엔진(EngineView)이 내놓는다.
/// IEpisodeBox(글 · 선택 · 서식 · 되돌리기)에 쪽 놓기(용지 · 나란히 보기 · 보이는 영역)와 이름 · 상세 정보 칸 붙이기, 서식 보관본 읽기를 더한 것이다.
/// </summary>
internal interface IEpisodeSurface : IEpisodeBox
{
    /// <summary>화면에 올릴 컨트롤(자기 자신).</summary>
    Control AsControl { get; }
    /// <summary>글이 보이는 영역(스크롤 막대를 뺀, 컨트롤 안 좌표).</summary>
    Rectangle ViewportClient { get; }
    void Relayout(bool typing = false);
    int Columns { get; set; }
    /// <summary>쪽(격자 한 칸)의 폭(배율 100%일 때 px).</summary>
    int CellWidth100 { get; }
    /// <summary>쪽을 나란히 놓은 격자 전체의 폭(지금 배율의 px).</summary>
    int GridWidth { get; }
    /// <summary>용지 크기 · 위 아래 여백(모두 배율 100%일 때 px)과 책상 · 종이 가장자리 색.</summary>
    void SetPaper(int pw, int ph, int top, int bottom, Color deskColor, Color edgeColor);
    /// <summary>이름 · 상세 정보 칸을 이름 쪽(맨 앞 쪽)에 붙인다.</summary>
    void Attach(Control head);
    /// <summary>글을 연 직후: 이 글의 서식 보관본이 있고 글이 똑같으면 서식을 입힌다.</summary>
    void LoadFormatSidecar(string path, string text);
    bool ShowMarks { get; set; }
    Func<ToolStripItem[]>? SelectionMenu { get; set; }
    void EnsureCaretVisible(bool recenter = true);
    /// <summary>맞춤법: 빨간 물결 줄을 그을 곳들(자리 · 길이).</summary>
    void SetSpellMarks(IEnumerable<(int Start, int Length)> marks);
    /// <summary>마지막으로 오른쪽 단추를 누른 곳의 글자 자리(-1이면 없음).</summary>
    int ContextIndex { get; }
}
