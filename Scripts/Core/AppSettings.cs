using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cafeum;

/// <summary>같은 폴더의 마지막 파일을 다 넘겼거나(또는 첫 파일 앞으로 되돌렸을 때) 무엇을 할지. 설정창의 콤보 상자 순서와 같다.</summary>
public enum EdgeFileAction
{
    /// <summary>아무것도 하지 않는다.</summary>
    Nothing,
    /// <summary>무엇을 할지 물어본다.</summary>
    Ask,
    /// <summary>같은 폴더의 반대쪽 끝 파일로 돌아간다(마지막 → 첫 파일, 첫 → 마지막 파일).</summary>
    WrapAround,
    /// <summary>다음(이전) 폴더의 첫(마지막) 파일로 넘어간다.</summary>
    AdjacentFolder,
}

/// <summary>소설(txt · epub)을 열 때의 읽기 방식. 설정창의 콤보 상자 순서와 같다.</summary>
public enum NovelReadingMode
{
    /// <summary>전체 글을 이어서 스크롤한다.</summary>
    Scroll,
    /// <summary>화면 한 장씩, 화살표로 넘긴다.</summary>
    Page,
    /// <summary>화면 한 장씩, 화면 왼쪽 · 오른쪽을 눌러 넘긴다.</summary>
    PageTouch,
}

/// <summary>
/// 화면·낭독 설정. %LOCALAPPDATA%\Cafeum\settings.json 에 저장한다.
/// 설정 파일이 깨졌거나 없어도 앱이 멈추면 안 되므로, 읽기/쓰기 실패는 조용히 기본값으로 넘어간다.
/// </summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "카페 라이트";
    public string FontFamily { get; set; } = "맑은 고딕";
    public int FontSize { get; set; } = 11;
    /// <summary>txt: 본문 좌우 안쪽 여백 / epub: 페이지 좌우 여백(px). 예전 epub 고정값(32)과 같게 시작한다.</summary>
    public int SideMargin { get; set; } = 32;
    /// <summary>본문 상하 여백(px). txt·epub 공용.</summary>
    public int VerticalMargin { get; set; } = 12;
    /// <summary>만화(이미지) 좌우 여백(px). 그림은 이 여백을 뺀 안쪽 영역에 맞춰 보인다.</summary>
    public int ImageSideMargin { get; set; } = 0;
    /// <summary>만화(이미지) 상하 여백(px).</summary>
    public int ImageVerticalMargin { get; set; } = 0;
    /// <summary>epub 읽기 서식창의 [상][하][좌][우] 여백(px). 비어 있으면 위의 상하(VerticalMargin) · 좌우(SideMargin) 값을 쓴다.</summary>
    public int? EpubMarginTop { get; set; }
    public int? EpubMarginBottom { get; set; }
    public int? EpubMarginLeft { get; set; }
    public int? EpubMarginRight { get; set; }
    /// <summary>만화 읽기 서식창의 [상][하][좌][우] 여백(px). 비어 있으면 ImageVerticalMargin · ImageSideMargin을 쓴다.</summary>
    public int? ImageMarginTop { get; set; }
    public int? ImageMarginBottom { get; set; }
    public int? ImageMarginLeft { get; set; }
    public int? ImageMarginRight { get; set; }
    /// <summary>소설 본문 줄 간격(글자 크기 대비 %). txt·epub 공용.</summary>
    public int LineHeight { get; set; } = 170;
    /// <summary>txt 문단(줄) 사이 추가 간격(px). 빈 줄로 문단을 나누지 않은 글을 읽기 편하게.</summary>
    public int ParagraphSpacing { get; set; } = 0;
    /// <summary>읽는 txt를 문장이 끝날 때마다 줄을 바꿔서 보여줄지(글 파일은 그대로).</summary>
    public bool TxtAutoBreak { get; set; }
    /// <summary>편집 용지의 새 문서 기본값(null = 용지 없이 창 폭에 맞춤).</summary>
    public PaperSetup? Paper { get; set; }
    // ── 배경음악(BGM): 서재 · 스케줄러 · 도서관 오른쪽 위의 음표 버튼 ──
    /// <summary>재생목록(곡 파일의 경로들).</summary>
    public List<string> BgmPlaylist { get; set; } = new();
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public BgmMode BgmMode { get; set; } = BgmMode.Sequential;
    /// <summary>소리(0~100).</summary>
    public int BgmVolume { get; set; } = 60;
    /// <summary>카페움을 켜면 재생목록을 자동으로 튼다.</summary>
    public bool BgmAutoStart { get; set; } = true;
    /// <summary>마지막으로 듣던 곡의 자리(다음에 켤 때 이어서 시작).</summary>
    public int BgmLastIndex { get; set; }
    /// <summary>마지막으로 듣던 곡의 파일 경로(목록 순서가 바뀌어도 그 곡부터 이어 듣게).</summary>
    public string? BgmLastTrack { get; set; }

    /// <summary>탭 밑 서식창(편집 용지 · 글꼴 · 크기 · 줄 간격 · 정렬 …)을 글(txt · epub)에서 보일지.</summary>
    public bool ShowFormatBar { get; set; } = true;
    /// <summary>SAPI 낭독 속도(-10 ~ 10).</summary>
    public int TtsRate { get; set; } = 0;
    /// <summary>만화 자동 넘김(슬라이드쇼) 간격(초).</summary>
    public int SlideshowSeconds { get; set; } = 3;
    /// <summary>소설(txt · epub)의 자동 재생 방식: "tts"(낭독) 또는 "slide"(슬라이드쇼 — 일정 간격으로 다음 쪽).</summary>
    public string TextAutoMode { get; set; } = "tts";
    /// <summary>소설 슬라이드쇼의 넘김 간격(초).</summary>
    public int TextSlideSeconds { get; set; } = 20;
    /// <summary>뷰어 찾기 · 바꾸기 창의 마지막 자리(화면 좌표). 없으면 뷰어 오른쪽 위.</summary>
    public int? FindWindowX { get; set; }
    public int? FindWindowY { get; set; }
    public string? TtsVoice { get; set; }
    public bool PdfDarkMode { get; set; } = false;
    /// <summary>움직이는 그림(gif·webp)을 끝없이 반복할지. 끄면 한 번만 재생하고 마지막 장면에서 멈춘다.</summary>
    public bool LoopAnimations { get; set; } = true;
    /// <summary>만화(이미지)를 열 때의 읽기 방식. false = 페이지(화살표로 넘기기), true = 페이지 터치(화면 반쪽 탭으로 넘기기).</summary>
    public bool ImagePageTouch { get; set; } = false;
    /// <summary>만화 보기 방식. false = 한쪽 보기(한 번에 한 장), true = 두쪽 보기(연속한 두 장을 나란히, 읽는 방향에 따라 좌우 순서가 정해진다).</summary>
    public bool ImageDoublePage { get; set; } = false;
    /// <summary>epub 페이지 방식에서 한 화면에 두 쪽(2단)으로 보기. 기본은 한쪽.</summary>
    public bool EpubDoublePage { get; set; } = false;
    /// <summary>소설(txt · epub)을 열 때의 읽기 방식. 예전 기본 동작(스크롤)과 같게 시작한다.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public NovelReadingMode NovelReadingMode { get; set; } = NovelReadingMode.Scroll;
    /// <summary>폴더의 마지막 파일 끝(첫 파일 앞)에서 더 넘기려 할 때의 동작. 만화 zip · 소설 페이지 방식에 적용된다.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EdgeFileAction EdgeFileAction { get; set; } = EdgeFileAction.Ask;

    /// <summary>txt 본문의 자동 줄바꿈(서식 메뉴). 페이지 방식에서는 이 값과 상관없이 항상 켜진다.</summary>
    public bool TxtWordWrap { get; set; } = true;

    // ── txt 챕터 나누기(TxtChapterSplitter) ──
    /// <summary>txt를 챕터로 나누는 방식. 기본(자동)은 예전 동작과 같다.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TxtSplitMode TxtSplitMode { get; set; } = TxtSplitMode.Auto;
    /// <summary>제목으로 인식할 형식(TxtSplitOptions.Presets의 키). 기본은 "N화"만.</summary>
    public List<string> TxtHeadingPresets { get; set; } = new() { "episode" };
    /// <summary>제목 줄을 직접 정하는 정규식(줄 하나에 적용). 비우면 쓰지 않는다.</summary>
    public string? TxtHeadingCustomRegex { get; set; }
    /// <summary>한 챕터의 목표 글자 수(자동 · 글자 수 방식에서 큰 구간을 자를 때).</summary>
    public int TxtChunkSize { get; set; } = TxtSplitOptions.DefaultChunkSize;

    // ── 탐색 막대(보기 > 탐색) ──
    /// <summary>읽기 화면 아래 탐색 막대(파일 · 챕터 · 위치 막대)를 쓸지.</summary>
    public bool NavBarEnabled { get; set; } = true;
    /// <summary>탐색 막대를 늘 보이게(고정) 할지. 아니면 마우스를 화면 아래쪽에 가져갈 때만 떠오른다.
    /// 보기 > 탐색을 켤 때마다 고정된 채로 시작한다(MainForm.Nav.cs).</summary>
    public bool NavBarPinned { get; set; } = true;

    /// <summary>서식창 · 머리 막대 설정(ToolbarLeft · ToolbarHidden)이 어느 배치 기준으로 저장됐는지. 항목이 바뀌면 MigrateToolbar가 옛 설정을 새 배치에 맞춘다.</summary>
    public int ToolbarLayoutVersion { get; set; }
    public const int ToolbarLayoutCurrent = 1;

    /// <summary>읽기 화면 위쪽 머리 막대에서 뺀 버튼의 키(MainForm.ToolbarCatalog). 비어 있으면 전부 보인다.</summary>
    public List<string> ToolbarHidden { get; set; } = new();
    /// <summary>머리 막대 오른쪽 묶음의 순서(왼쪽 → 오른쪽 키). 비어 있으면 기본 순서(MainForm.ToolbarRightDefault).</summary>
    public List<string> ToolbarOrder { get; set; } = new();
    /// <summary>오른쪽 묶음에서 왼쪽(이전 파일 옆, 책 이름 앞)으로 옮겨 둔 키들. 왼쪽 → 오른쪽 순서. 구분선도 옮길 수 있다.</summary>
    public List<string> ToolbarLeft { get; set; } = new();
    /// <summary>epub · 만화용 읽기 전용 서식창 항목의 순서(MainForm.ToolbarReadDefault). 비어 있으면 기본 순서.</summary>
    public List<string> ToolbarRead { get; set; } = new();
    /// <summary>참고 파일 서식창 항목의 순서(MainForm.RefBarDefault). 비어 있으면 기본 순서.</summary>
    public List<string> ToolbarRef { get; set; } = new();
    /// <summary>참고 파일 서식창에서 뺀 항목의 키. 비어 있으면 전부 보인다(문서 종류에 안 맞는 버튼은 늘 감춘다).</summary>
    public List<string> ToolbarRefHidden { get; set; } = new();

    // ── 서재 화면(읽기 화면 설정과 따로) ──
    /// <summary>마지막으로 연 볼트 폴더(3.0). [볼트 열기]의 폴더 선택 창이 여기서 시작한다.</summary>
    public string? LastVault { get; set; }

    /// <summary>볼트 왼쪽 패널의 정렬(name, name-desc, modified, modified-asc). 폴더는 늘 파일 앞에 온다.</summary>
    public string VaultSort { get; set; } = "name";

    // ── 워크스페이스 왼쪽 아이콘 막대 ──
    /// <summary>아이콘 막대 항목 순서(WorkspaceRail.Catalog의 키, "spacer" 뒤는 아래쪽 묶음). 비어 있으면 기본 순서.</summary>
    public List<string> RailOrder { get; set; } = new();
    /// <summary>특수문자 위젯에 직접 더한 문자들("문자<탭>설명").</summary>
    public List<string> SpecialChars { get; set; } = new();
    /// <summary>특수문자 위젯의 크기: 0 작게 · 1 중간 · 2 크게.</summary>
    public int SpecialCharSize { get; set; } = 1;
    /// <summary>파일 트리를 고정했는지: 끄면(기본) 위젯 모음처럼 문서 위에 덮어 뜨고, 켜면 화면을 나눠 문서 옆에 붙는다.</summary>
    public bool TreePinned { get; set; }
    public int WidgetOverlayOpacity { get; set; } = 100; // 위젯 모음 덮개의 투명도(20~100 %)
    /// <summary>시계 위젯의 시계 위치: Windows 시간대 아이디와 위젯에 보일 도시 이름(기본 서울).</summary>
    public string ClockZoneId { get; set; } = "Korea Standard Time";
    public string ClockCity { get; set; } = "Seoul";
    /// <summary>시계 · 특수문자 위젯을 마지막으로 놓은 자리: 창 오른쪽 끝에서 얼마나 떨어졌는지(RightGap)와 위에서 얼마나 내려왔는지(Top). -1이면 아직 옮긴 적이 없다(기본 자리).</summary>
    public int ClockRightGap { get; set; } = -1;
    public int ClockTop { get; set; } = -1;
    public int SpecialRightGap { get; set; } = -1;
    public int SpecialTop { get; set; } = -1;
    /// <summary>맞춤법 검사기 위젯을 마지막으로 놓은 자리(위와 같은 기준).</summary>
    public bool NameKorean { get; set; }
    public bool NameKSurname { get; set; } = true;
    public string NameKGender { get; set; } = "";
    public string NameKStart { get; set; } = "";
    public int NameMin { get; set; } = 4;
    public int NameMax { get; set; } = 8;
    public string NameStart { get; set; } = "";
    public int NameCount { get; set; } = 10;
    public int NameRightGap { get; set; } = -1;
    public int NameTop { get; set; } = -1;
    public int SpellRightGap { get; set; } = -1;
    public int SpellTop { get; set; } = -1;
    /// <summary>아이콘 막대에서 숨긴 항목들. 볼트 파일은 처음엔 숨겨 둔다.</summary>
    public List<string> RailHidden { get; set; } = new() { "files" };
    /// <summary>처음엔 사이드바에 없는 위젯(특수문자 등)을 [위젯 모음]에서 "사이드바에 넣기"로 켠 것들.</summary>
    public List<string> RailOn { get; set; } = new();

    // ── 집필 도우미(왼쪽 아이콘 막대의 [타입라이터] · [빠른 따옴표]에서 켜고 끈다) ──
    /// <summary>타입라이터: 글을 쓰고 있는 줄이 늘 화면 가운데에 오도록 부드럽게 스크롤한다.</summary>
    public bool Typewriter { get; set; }
    /// <summary>타입라이터를 켰을 때 쓰는 문단 밖 화면을 흐리게 할지(끄면 커서 줄 띠만 남는다).</summary>
    public bool TypewriterDim { get; set; } = true;
    /// <summary>빠른 따옴표: 따옴표를 치면 한 쌍이 만들어지고, 따옴표 앞에서 Enter를 치면 따옴표를 넘어 다음 줄로 간다.</summary>
    public bool QuickQuotes { get; set; }

    // ── 사전 창(왼쪽 아이콘 막대의 [사전]) ──
    /// <summary>사전 창을 마지막으로 닫을 때의 "x,y,너비,높이,접힘(0/1),탭". 비어 있으면 처음 자리.</summary>
    public string DictWindow { get; set; } = "";

    // ── 회차 글쓰기(Muvel식 "글자 수 세기" 위젯) ──
    /// <summary>한 회차의 목표 글자 수.</summary>
    public int WriterGoalChars { get; set; } = 3000;

    /// <summary>글을 고치다가 아무것도 안 치고 이 초가 지나면 자동 저장(기본 10초).</summary>
    public int AutoSaveIdleSeconds { get; set; } = 10;
    /// <summary>계속 치고 있어도 이 초마다는 자동 저장(기본 60초 = 1분).</summary>
    public int AutoSaveMaxSeconds { get; set; } = 60;

    // ── 빠른 교정 내용(도구 > 빠른 교정 내용…) ──
    /// <summary>빠른 교정 사용자 사전: 틀린 말 → 맞는 말(띄어쓰기 · 엔터를 칠 때 바로 앞 낱말을 바꾼다).</summary>
    public List<WordPair> QuickCorrect { get; set; } = new();
    /// <summary>입력 자동 명령 사용자 사전: 입력할 말 → 바뀔 말(치는 순간 바뀐다).</summary>
    public List<WordPair> AutoCommands { get; set; } = new();
    /// <summary>환경설정 > 보기 > 문단 서식 기본값(파일에 따로 정한 게 없을 때 쓴다).</summary>
    public ParaFormat? DefaultPara { get; set; }
    // ── 글자 수 세기 위젯 설정 ──
    /// <summary>분량 계산 단위: 0 글자 수 · 1 단어 수 · 2 문장 수 · 3 용량(바이트).</summary>
    public int GoalUnit { get; set; }
    public bool GoalExcludeSpaces { get; set; } = true;
    public bool GoalExcludePunct { get; set; }
    public bool GoalExcludeSpecial { get; set; }
    /// <summary>글자 수 위젯 진행 막대의 길이: 0 짧게 · 1 보통 · 2 길게 · 3 없음(막대 없이 "현재 / 목표"만).</summary>
    public int GoalBarLength { get; set; } = 1;
    /// <summary>소설 메인 · 파일 트리 목록의 글자 수에 공백을 넣을지(기본: 공백 제외).</summary>
    public bool ListCountWithSpaces { get; set; }
    public bool AutoEllipsis { get; set; }
    /// <summary>말줄임표를 …(한 글자) 대신 가운뎃점 여섯 개(······)로.</summary>
    public bool AutoEllipsisDots { get; set; }
    public bool AutoDash { get; set; }
    public bool AutoQuotes { get; set; }
    public bool AutoOrdinal { get; set; }
    public bool AutoBrackets { get; set; }
    public bool AutoBullet { get; set; }
    public bool AutoNumber { get; set; }
    public bool AutoDate { get; set; }
    /// <summary>글자 수 위젯을 글쓰기 화면 오른쪽 아래에 띄울지(상태 줄의 글자 수 칸을 누르면 다시 켜진다).</summary>
    public bool WriterGoalWidget { get; set; } = true;
    /// <summary>목표를 공백 포함 글자 수로 셀지(끄면 공백 제외).</summary>
    public bool WriterGoalWithSpaces { get; set; } = true;
    /// <summary>회차 전용 편집기에 서식줄(글꼴 · 크기 · 정렬 …)을 붙여 둘지(위젯 모음의 [서식줄 추가]).</summary>
    public bool EpisodeFormatBar { get; set; }
    /// <summary>쪽 나눠 쓰기에서 쪽을 가로로 나란히 놓는 수(1~4).</summary>
    public int EpisodePageCols { get; set; } = 1;
    /// <summary>회차 쪽(종이)의 배경색("#RRGGBB"). 비어 있으면 테마 색.</summary>
    public string EpisodePageBack { get; set; } = "";
    /// <summary>조판 부호(쪽 모서리 ㄱ자 표시)를 보일지.</summary>
    public bool EpisodeShowMarks { get; set; } = true;
    /// <summary>회차 글에서 맞춤법이 틀린 곳 밑에 빨간 물결 줄을 그을지.</summary>
    public bool EpisodeSpellUnderline { get; set; } = true;
    /// <summary>빨간 줄에 한국어 사전으로 찾은 "사전에 없는 말"까지 보일지(끄면 되/돼 · 띄어쓰기 같은 내장 규칙만).</summary>
    public bool EpisodeSpellDictionary { get; set; } = true;
    /// <summary>서식줄 항목의 순서(키 목록, 구분선은 sep…). 비어 있으면 처음 순서.</summary>
    public List<string> EpisodeBarOrder { get; set; } = new();
    /// <summary>서식줄에서 뺀(체크를 푼) 항목의 키.</summary>
    public List<string> EpisodeBarHidden { get; set; } = new();
    /// <summary>서식줄 [글자색] 단추가 보여 주는 색 목록("#RRGGBB"). 비어 있으면 처음 색들.</summary>
    public List<string> EpisodeBarColors { get; set; } = new();
    /// <summary>서식줄 항목들을 줄의 어디에 모을지: "left" · "center" · "right".</summary>
    public string EpisodeBarAlign { get; set; } = "left";

    /// <summary>볼트(폴더 경로)별 북마크한 파일들.</summary>
    public Dictionary<string, List<string>> Bookmarks { get; set; } = new();

    /// <summary>서재만의 색 테마 이름. null이면 읽기 화면 테마를 그대로 따른다.</summary>
    public string? LibraryTheme { get; set; }
    /// <summary>서재 목록·폴더 트리의 글자 크기(pt). 열 폭도 이 크기에 맞춰 같은 비율로 늘어난다.</summary>
    public int LibraryFontSize { get; set; } = 9;
    /// <summary>같은 소설의 여러 파일(회차별·형식별)을 머리글 밑에 묶어서 보여줄지.</summary>
    public bool SeriesGrouping { get; set; } = true;
    /// <summary>묶음을 처음부터 접힌 채로 보여줄지(펼쳐서 보던 것만 펼침).</summary>
    public bool SeriesStartCollapsed { get; set; } = false;
    /// <summary>묶음 안 책 제목을 머리글보다 안쪽으로 들여쓰는 폭(px, 화면 배율 100% 기준).</summary>
    public int SeriesIndent { get; set; } = 16;

    /// <summary>
    /// 설정 · 기록 파일을 두는 폴더(%LOCALAPPDATA%\Cafeum). CAFEUM_DATA_DIR 환경 변수가 있으면 그 폴더를 쓴다(설치본의 실제 설정을 건드리지 않고 시험해볼 때).
    /// 예전 이름(CafeumOffice) 폴더가 있고 새 폴더가 아직 없으면 한 번 옮겨 온다. 옮기지 못하면(다른 창이 쓰는 중 등) 데이터를 잃지 않게 예전 폴더를 그대로 쓴다.
    /// </summary>
    internal static string DataDir { get; } = ResolveDataDir();

    private static string ResolveDataDir()
    {
        if (Environment.GetEnvironmentVariable("CAFEUM_DATA_DIR") is { Length: > 0 } custom) return custom;
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string current = Path.Combine(root, "Cafeum"), legacy = Path.Combine(root, "CafeumOffice");
        if (Directory.Exists(legacy) && !Directory.Exists(current))
        {
            try { Directory.Move(legacy, current); }
            catch { return legacy; }
        }
        return current;
    }

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 경로·글꼴 이름의 한글이 \uXXXX로 안 바뀌게
    };

    /// <summary>설정 파일이 없거나 깨졌으면(백업에서도 못 살리면) 기본값으로 시작한다. 읽기 · 쓰기 방식은 JsonFile 참고.</summary>
    public static AppSettings Load()
    {
        var s = JsonFile.Load<AppSettings>(FilePath, JsonOptions) ?? new AppSettings();
        s.MigrateToolbar();
        return s;
    }

    /// <summary>
    /// 서식창 배치가 바뀌었을 때(v1: 네비게이션 아이콘 fnav가 없어지고 기본 구분선 sepF6이 생겼다) 이미 저장해 둔 사용자의 설정을 새 배치에 맞춘다.
    /// 순서를 저장한 적이 없는 사용자(ToolbarLeft가 비어 있음)는 새 기본값을 그대로 쓰므로 건드리지 않는다. 몇 번을 불러도 결과가 같다.
    /// 저장은 다음에 설정을 저장할 때 같이 된다.
    /// </summary>
    internal void MigrateToolbar()
    {
        if (ToolbarLayoutVersion >= ToolbarLayoutCurrent) return;
        if (ToolbarLeft.Count > 0)
        {
            ToolbarLeft.Remove("fnav");
            ToolbarHidden.Remove("fnav");
            // 옛 기본 배치에서 네비게이션 아이콘 바로 뒤에 있던 구분선(sepF4)이 맨 앞에 홀로 남으면 감춘다(순서에서 빼면 기본 키가 맨 끝에 다시 붙는다).
            if (ToolbarLeft.Count > 0 && ToolbarLeft[0] == "sepF4" && !ToolbarHidden.Contains("sepF4")) ToolbarHidden.Add("sepF4");
            // 새 구분선 sepF6은 저장된 순서의 맨 끝에 덧붙으니, 기존 사용자에게는 감춰 둔다(설정에서 켤 수 있다).
            if (!ToolbarLeft.Contains("sepF6") && !ToolbarHidden.Contains("sepF6")) ToolbarHidden.Add("sepF6");
        }
        ToolbarLayoutVersion = ToolbarLayoutCurrent;
    }

    public void Save() => JsonFile.Save(FilePath, this, JsonOptions);
}
