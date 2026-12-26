using System.Text.RegularExpressions;

namespace Cafeum;

/// <summary>맞춤법 검사에서 찾은 한 곳: 글 안의 자리, 틀린 말, 추천하는 말, 이유.</summary>
internal sealed record SpellIssue(int Start, int Length, string Wrong, string Suggest, string Note);

/// <summary>
/// 내장 맞춤법 사전(인터넷 없이 바로 동작): 자주 틀리는 낱말 · 활용 · 띄어쓰기를 규칙으로 찾는다.
/// 오탐을 줄이려고 "거의 틀림없는" 것만 담았다 — 문맥이 필요한 것(되/돼 대부분, 띄어쓰기 전반 등)은 담지 않는다. 문장 끝의 "되"처럼 꼴만 봐도 틀린 것은 담는다.
/// </summary>
internal static class SpellRules
{
    private sealed record Word(string Wrong, string Right, string Note);

    /// <summary>자주 틀리는 낱말(틀린 말 → 맞는 말). 낱말 안에서도 찾으므로 활용형은 어간 꼴로 적었다.</summary>
    private static readonly Word[] Words =
    {
        new("몇일", "며칠", "'몇 일'이 아니라 '며칠'"), new("몇 일", "며칠", "'며칠'이 맞아요"),
        new("웬지", "왠지", "'왠지'(왜인지)가 맞아요"), new("왠일", "웬일", "'웬일'이 맞아요"), new("왠만", "웬만", "'웬만하다'가 맞아요"),
        new("어떻해", "어떡해", "'어떡해'(어떻게 해)가 맞아요"), new("어떡게", "어떻게", "'어떻게'가 맞아요"),
        new("금새", "금세", "'금세'(금시에)가 맞아요"), new("일일히", "일일이", "'일일이'가 맞아요"), new("오랫만", "오랜만", "'오랜만'이 맞아요"),
        new("설레임", "설렘", "'설렘'이 맞아요"), new("바램", "바람", "'바람'(바라는 일)이 맞아요"), new("희안", "희한", "'희한하다'가 맞아요"),
        new("어의없", "어이없", "'어이없다'가 맞아요"), new("역활", "역할", "'역할'이 맞아요"), new("궂이", "굳이", "'굳이'가 맞아요"),
        new("뵈요", "봬요", "'봬요'(뵈어요)가 맞아요"), new("뵈서", "봬서", "'봬서'(뵈어서)가 맞아요"),
        new("되요", "돼요", "'돼요'(되어요)가 맞아요"), new("되서", "돼서", "'돼서'(되어서)가 맞아요"), new("됬", "됐", "'됐'(되었)이 맞아요"),
        new("않되", "안 돼", "'안 돼'가 맞아요"), new("않돼", "안 돼", "'안 돼'가 맞아요"),
        new("가르켜", "가르쳐", "'가르쳐'(가르치다)가 맞아요"), new("가르켰", "가르쳤", "'가르쳤'(가르치다)이 맞아요"),
        new("삼가하", "삼가", "'삼가다'가 맞아요(삼가하다 ×)"), new("알아맞추", "알아맞히", "'알아맞히다'가 맞아요"),
        new("윗어른", "웃어른", "'웃어른'이 맞아요"), new("윗쪽", "위쪽", "'위쪽'이 맞아요"), new("아랫쪽", "아래쪽", "'아래쪽'이 맞아요"), new("뒷쪽", "뒤쪽", "'뒤쪽'이 맞아요"),
        new("넓다랗", "널따랗", "'널따랗다'가 맞아요"), new("깨끗히", "깨끗이", "'깨끗이'가 맞아요"), new("꼼꼼이", "꼼꼼히", "'꼼꼼히'가 맞아요"),
        new("열심이", "열심히", "'열심히'가 맞아요"), new("간단이", "간단히", "'간단히'가 맞아요"), new("분명이", "분명히", "'분명히'가 맞아요"),
        new("곰곰히", "곰곰이", "'곰곰이'가 맞아요"), new("번번히", "번번이", "'번번이'가 맞아요"),
        new("뒷풀이", "뒤풀이", "'뒤풀이'가 맞아요"), new("웃옷", "윗옷", "'윗옷'이 맞아요"),
        new("치루", "치르", "'치르다'가 맞아요"), new("치뤘", "치렀", "'치렀'(치르다)이 맞아요"), new("치뤄", "치러", "'치러'(치르다)가 맞아요"),
        new("잠궈", "잠가", "'잠가'(잠그다)가 맞아요"), new("잠궜", "잠갔", "'잠갔'(잠그다)이 맞아요"), new("담궈", "담가", "'담가'(담그다)가 맞아요"),
        new("햇갈리", "헷갈리", "'헷갈리다'가 맞아요"), new("어짜피", "어차피", "'어차피'가 맞아요"), new("어줍잖", "어쭙잖", "'어쭙잖다'가 맞아요"),
        new("쌩뚱맞", "생뚱맞", "'생뚱맞다'가 맞아요"), new("제작년", "재작년", "'재작년'이 맞아요"), new("내노라", "내로라", "'내로라하다'가 맞아요"),
        new("비로서", "비로소", "'비로소'가 맞아요"), new("무릎쓰", "무릅쓰", "'무릅쓰다'가 맞아요"), new("무릎쓴", "무릅쓴", "'무릅쓰다'가 맞아요"),
        new("눈꼽", "눈곱", "'눈곱'이 맞아요"), new("설겆이", "설거지", "'설거지'가 맞아요"), new("곱배기", "곱빼기", "'곱빼기'가 맞아요"),
        new("이래뵈", "이래 봬", "'이래 봬도'가 맞아요"),
        new("아니예요", "아니에요", "'아니에요'가 맞아요"),
        new("것같", "것 같", "'것 같다'는 띄어 써요"), new("수 밖에", "수밖에", "'수밖에'는 붙여 써요"),

        // ── 되 / 돼 (돼 = 되어) ──
        new("되야", "돼야", "'돼야'(되어야)가 맞아요"), new("되버리", "돼버리", "'돼 버리다'(되어 버리다)가 맞아요"), new("되버렸", "돼버렸", "'돼 버렸다'가 맞아요"),
        new("되줘", "돼 줘", "'돼 줘'(되어 줘)가 맞아요"), new("되봐", "돼 봐", "'돼 봐'(되어 봐)가 맞아요"), new("되있", "돼 있", "'돼 있다'(되어 있다)가 맞아요"),
        new("돼고", "되고", "'되고'가 맞아요(되 + 고)"), new("돼는", "되는", "'되는'이 맞아요"), new("돼면", "되면", "'되면'이 맞아요"),
        new("돼어", "되어", "'되어'가 맞아요(돼 = 되어)"), new("돼었", "되었", "'되었'이 맞아요"), new("뵜", "뵀", "'뵀'(뵈었)이 맞아요"),
        // ── 활용 · 어미 ──
        new("할려고", "하려고", "'-려고'가 맞아요(할려고 ×)"), new("할려면", "하려면", "'-려면'이 맞아요"), new("할려는", "하려는", "'-려는'이 맞아요"),
        new("갈려고", "가려고", "'-려고'가 맞아요"), new("볼려고", "보려고", "'-려고'가 맞아요"), new("먹을려고", "먹으려고", "'-으려고'가 맞아요"), new("줄려고", "주려고", "'-려고'가 맞아요"),
        new("읍니다", "습니다", "'-습니다'가 맞아요(읍니다 ×)"), new("아니였", "아니었", "'아니었다'가 맞아요"),
        new("알맞는", "알맞은", "'알맞은'이 맞아요(형용사)"), new("걸맞는", "걸맞은", "'걸맞은'이 맞아요(형용사)"),
        new("설레이", "설레", "'설레다'가 맞아요(설레이다 ×)"), new("헤매이", "헤매", "'헤매다'가 맞아요"), new("목메이", "목메", "'목메다'가 맞아요"), new("되뇌이", "되뇌", "'되뇌다'가 맞아요"),
        new("추스리", "추스르", "'추스르다'가 맞아요"), new("추스려", "추슬러", "'추슬러'(추스르다)가 맞아요"), new("놀래키", "놀래", "'놀래다'가 맞아요(놀래키다 ×)"),
        new("끼여들", "끼어들", "'끼어들다'가 맞아요"), new("널부러", "널브러", "'널브러지다'가 맞아요"), new("맞딱뜨", "맞닥뜨", "'맞닥뜨리다'가 맞아요"),
        new("서슴치", "서슴지", "'서슴지'(서슴다)가 맞아요"), new("익숙치", "익숙지", "'익숙지'가 맞아요"), new("섭섭치", "섭섭지", "'섭섭지'가 맞아요"),
        new("넉넉치", "넉넉지", "'넉넉지'가 맞아요"), new("탐탁치", "탐탁지", "'탐탁지'가 맞아요"), new("생각컨대", "생각건대", "'생각건대'가 맞아요"),
        new("안절부절하", "안절부절못하", "'안절부절못하다'가 맞아요"), new("그리고나서", "그러고 나서", "'그러고 나서'가 맞아요"),
        new("만듬", "만듦", "'만듦'(만들다 + ㅁ)이 맞아요"), new("베품", "베풂", "'베풂'이 맞아요"), new("이끔", "이끎", "'이끎'이 맞아요"),
        // ── -이 / -히 ──
        new("솔직이", "솔직히", "'솔직히'가 맞아요"), new("가만이", "가만히", "'가만히'가 맞아요"), new("꾸준이", "꾸준히", "'꾸준히'가 맞아요"),
        new("정확이", "정확히", "'정확히'가 맞아요"), new("확실이", "확실히", "'확실히'가 맞아요"), new("철저이", "철저히", "'철저히'가 맞아요"),
        new("따뜻히", "따뜻이", "'따뜻이'가 맞아요"), new("버젓히", "버젓이", "'버젓이'가 맞아요"), new("느긋히", "느긋이", "'느긋이'가 맞아요"),
        new("반듯히", "반듯이", "'반듯이'가 맞아요"), new("번듯히", "번듯이", "'번듯이'가 맞아요"), new("의젓히", "의젓이", "'의젓이'가 맞아요"),
        new("일찌기", "일찍이", "'일찍이'가 맞아요"), new("더우기", "더욱이", "'더욱이'가 맞아요"),
        new("나즈막", "나지막", "'나지막하다'가 맞아요"), new("느즈막", "느지막", "'느지막하다'가 맞아요"), new("괜시리", "괜스레", "'괜스레'가 맞아요"),
        // ── 낱말 ──
        new("쉽상", "십상", "'십상'이 맞아요"), new("왠걸", "웬걸", "'웬걸'이 맞아요"), new("어떻하", "어떡하", "'어떡하다'(어떻게 하다)가 맞아요"),
        new("숫가락", "숟가락", "'숟가락'이 맞아요"), new("숫갈", "숟갈", "'숟갈'이 맞아요"), new("깍뚜기", "깍두기", "'깍두기'가 맞아요"),
        new("뒤치닥거리", "뒤치다꺼리", "'뒤치다꺼리'가 맞아요"), new("치닥거리", "치다꺼리", "'치다꺼리'가 맞아요"), new("오랜동안", "오랫동안", "'오랫동안'이 맞아요"),
        new("통채로", "통째로", "'통째로'가 맞아요"), new("송두리채", "송두리째", "'송두리째'가 맞아요"), new("뿌리채", "뿌리째", "'뿌리째'가 맞아요"), new("껍질채", "껍질째", "'껍질째'가 맞아요"),
        new("돌맹이", "돌멩이", "'돌멩이'가 맞아요"), new("애띠", "앳되", "'앳되다'가 맞아요"), new("애띤", "앳된", "'앳된'이 맞아요"), new("닥달", "닦달", "'닦달'이 맞아요"),
        new("개구장이", "개구쟁이", "'개구쟁이'가 맞아요(사람은 -쟁이)"), new("멋장이", "멋쟁이", "'멋쟁이'가 맞아요"), new("욕심장이", "욕심쟁이", "'욕심쟁이'가 맞아요"), new("겁장이", "겁쟁이", "'겁쟁이'가 맞아요"),
        new("짜집기", "짜깁기", "'짜깁기'가 맞아요"), new("눈쌀", "눈살", "'눈살'이 맞아요"), new("떡볶기", "떡볶이", "'떡볶이'가 맞아요"), new("육계장", "육개장", "'육개장'이 맞아요"),
        new("김치찌게", "김치찌개", "'찌개'가 맞아요"), new("된장찌게", "된장찌개", "'찌개'가 맞아요"), new("부대찌게", "부대찌개", "'찌개'가 맞아요"), new("순두부찌게", "순두부찌개", "'찌개'가 맞아요"),
        new("내꺼", "내 거", "'내 거'(내 것)가 맞아요"), new("니꺼", "네 거", "'네 거'(네 것)가 맞아요"), new("제꺼", "제 거", "'제 거'(제 것)가 맞아요"), new("너꺼", "너 거", "'너 거'가 맞아요"),
        new("댓가", "대가", "'대가'가 맞아요(사이시옷 ×)"), new("갯수", "개수", "'개수'가 맞아요"), new("촛점", "초점", "'초점'이 맞아요"), new("햇님", "해님", "'해님'이 맞아요"),
        new("뒷처리", "뒤처리", "'뒤처리'가 맞아요(된소리 앞에는 사이시옷 ×)"), new("뒷편", "뒤편", "'뒤편'이 맞아요"), new("윗층", "위층", "'위층'이 맞아요"), new("아랫층", "아래층", "'아래층'이 맞아요"), new("뒷꿈치", "뒤꿈치", "'뒤꿈치'가 맞아요"),
        new("나무가지", "나뭇가지", "'나뭇가지'가 맞아요"),
        new("비쳐지는", "비치는", "'비치다'가 맞아요(비쳐지다는 이중 피동)"), new("비쳐졌", "비쳤", "'비쳤다'가 맞아요(비쳐지다는 이중 피동)"),
        new("비쳐진", "비친", "'비친'이 맞아요(비쳐지다는 이중 피동)"), new("비쳐지고", "비치고", "'비치고'가 맞아요(비쳐지다는 이중 피동)"),
        new("가르키", "가리키", "방향을 짚을 때는 '가리키다'(지식을 전할 때는 '가르치다')"), new("관경", "광경", "눈에 보이는 모습은 '광경(光景)'이에요"),
        new("동시 다발", "동시다발", "'동시다발'은 한 낱말이라 붙여 써요"),
        // ── 외래어 ──
        new("티비", "텔레비전", "표준어는 '텔레비전'(또는 TV · 티브이)이에요"),
        new("메세지", "메시지", "'메시지'가 맞아요"), new("악세사리", "액세서리", "'액세서리'가 맞아요"), new("쥬스", "주스", "'주스'가 맞아요"), new("컨셉", "콘셉트", "'콘셉트'가 맞아요"),
        new("리더쉽", "리더십", "'리더십'이 맞아요"), new("멤버쉽", "멤버십", "'멤버십'이 맞아요"), new("화이팅", "파이팅", "'파이팅'이 맞아요"), new("부페", "뷔페", "'뷔페'가 맞아요"),
        new("써비스", "서비스", "'서비스'가 맞아요"), new("초콜렛", "초콜릿", "'초콜릿'이 맞아요"), new("바베큐", "바비큐", "'바비큐'가 맞아요"), new("돈까스", "돈가스", "'돈가스'가 맞아요"),
        new("후라이", "프라이", "'프라이'가 맞아요"), new("로보트", "로봇", "'로봇'이 맞아요"), new("넌센스", "난센스", "'난센스'가 맞아요"), new("알콜", "알코올", "'알코올'이 맞아요"),
        new("렌트카", "렌터카", "'렌터카'가 맞아요"), new("케익", "케이크", "'케이크'가 맞아요"), new("앙케이트", "앙케트", "'앙케트'가 맞아요"),
    };

    /// <summary>ㄹ 받침으로 끝나는 글자인가(할 · 갈 · 먹을 …).</summary>
    private static bool EndsWithRieul(char c) => c is >= '가' and <= '힣' && (c - 0xAC00) % 28 == 8;

    private static bool IsHangul(char c) => c is >= '가' and <= '힣';

    private sealed record Pattern(Regex Rx, Func<Match, (string Suggest, string Note)?> Make);

    /// <summary>활용을 보는 규칙(앞 글자가 ㄹ 받침일 때만 틀린 것).</summary>
    private static readonly Pattern[] Patterns =
    {
        // 할께 · 갈께요 → 할게 · 갈게요
        new(new Regex(@"([가-힣])께(?=요|[\s.,!?…""”’』」~]|$)"), m => EndsWithRieul(m.Groups[1].Value[0]) ? (m.Groups[1].Value + "게", "'-ㄹ게'가 맞아요(할께 ×)") : null),
        // 할껄 → 할걸
        new(new Regex(@"([가-힣])껄(?!껄)"), m => EndsWithRieul(m.Groups[1].Value[0]) ? (m.Groups[1].Value + "걸", "'-ㄹ걸'이 맞아요(할껄 ×)") : null),
        // 할수있다 · 갈수없다 → 할 수 있다 · 갈 수 없다 ('수없이'는 멀쩡한 낱말이라 뺀다)
        new(new Regex(@"([가-힣])수(있|없)(?!이)"), m => EndsWithRieul(m.Groups[1].Value[0]) ? (m.Groups[1].Value + " 수 " + m.Groups[2].Value, "'수 있다 · 수 없다'는 띄어 써요") : null),
        // 학생이예요 → 학생이에요 (받침 있는 말 뒤의 '이에요'. '아이예요'처럼 받침이 없으면 '예요'가 맞다)
        new(new Regex(@"([가-힣])이예요"), m => (m.Groups[1].Value[0] - 0xAC00) % 28 != 0 ? (m.Groups[1].Value + "이에요", "받침 있는 말 뒤에는 '이에요'") : null),
        // 문장 끝의 '되' → '돼': "버티면 되!!" · "이제 되." (되 + 어 = 돼. '되'라는 글자를 따옴표로 가리킬 때는 뺀다)
        new(new Regex(@"(?<=[가-힣\s])되(?=[.!?…~""”’』」')]|\r|\n|$)", RegexOptions.Multiline), _ => ("돼", "문장 끝에는 '돼'(되어)가 맞아요 — '해'가 어울리면 '돼', '하'가 어울리면 '되'")),
        // 영업중 · 회의중 → 영업 중 · 회의 중 ('-하는 동안'의 '중'은 의존 명사라 띄어 쓴다. '도중' · '와중'처럼 한 낱말인 것은 목록에 없다)
        new(new Regex(@"(?<![가-힣])(영업|회의|수업|공사|통화|식사|근무|운행|진행|조사|검토|준비|작업|이동|사용|대기|휴가|출장|방송|공연|운전|면접|촬영|녹화|연습|훈련|치료|수리|점검|협상|전투|교전|추격|탐색|수색|비행|항해|여행|외출|입원|상영|판매|공부|통신|접속|로딩|고민|토론|논의|시험|회의|산책|대화|작전|수술|임무|정비|업무|휴식|조회|검색|설치|업데이트|다운로드|충전)중(?=[이은을에의도으]|[\s.,!?…""”’』」~]|$)"),
            m => (m.Groups[1].Value + " 중", "'~하는 동안'의 '중'은 띄어 써요")),
        // 되도 → 돼도 ('되도록'은 멀쩡한 낱말이라 뺀다)
        new(new Regex(@"되도(?!록)"), _ => ("돼도", "'돼도'(되어도)가 맞아요")),
        // 학생이였다 → 학생이었다 (받침 있는 말 뒤. '아이였다'처럼 받침이 없으면 '였다'가 맞다)
        new(new Regex(@"([가-힣])이였"), m => (m.Groups[1].Value[0] - 0xAC00) % 28 != 0 ? (m.Groups[1].Value + "이었", "받침 있는 말 뒤에는 '이었'이 맞아요") : null),
        // 그렇구요 · 했구요 → 그렇고요 · 했고요
        new(new Regex(@"([했있없같렇좋싶봤갔았었겠])구요"), m => (m.Groups[1].Value + "고요", "'-고요'가 맞아요(구요 ×)")),
        // 할꺼야 → 할 거야
        new(new Regex(@"([가-힣]) ?꺼(야|예요|에요|라|다|니|지|죠)"), m => EndsWithRieul(m.Groups[1].Value[0]) ? (m.Groups[1].Value + " 거" + m.Groups[2].Value, "'-ㄹ 거'로 적어요(꺼 ×)") : null),
    };

    private static readonly Regex HangulWord = new(@"[가-힣]+");
    private const string DictionaryNote = "사전에 없는 말이에요";
    /// <summary>한국어 사전으로 찾은 곳인가(추천 말이 정해져 있지 않아 한꺼번에 고치지 않는다).</summary>
    public static bool IsDictionaryIssue(SpellIssue i) => i.Note == DictionaryNote || i.Note == SpaceNote || i.Note.EndsWith("처럼 붙여 써요");

    /// <summary>
    /// 한국어 사전(KoDictionary)에 없는 어절을 찾는다(사전을 다 읽은 뒤에만). 추천하는 말은 비워 둔다(Suggest = "") —
    /// 추천은 오래 걸려서 오른쪽 클릭할 때 KoDictionary.Suggest로 만든다. 규칙이 이미 짚은 곳과 겹치는 어절은 뺀다.
    /// known: 맞는 말로 칠 이름들(작품의 위키 문서 이름 · 다른 이름).
    /// </summary>
    public static List<SpellIssue> FindByDictionary(string text, IReadOnlyCollection<string> known, IReadOnlyList<SpellIssue> already)
    {
        var res = new List<SpellIssue>();
        if (!KoDictionary.Ready) return res;
        var words = HangulWord.Matches(text).Cast<Match>().ToList();
        bool Taken(int s, int e) => already.Any(a => a.Start < e && s < a.Start + a.Length) || res.Any(a => a.Start < e && s < a.Start + a.Length);
        // ① 띄어 쓴 두 어절을 붙인 꼴이 사전에 있다: "홍보 하듯" → "홍보하듯" · "지직 거림" → "지직거림" (붙이면 틀리는 "다시 했다"는 사전이 걸러 준다)
        for (int i = 0; i + 1 < words.Count; i++)
        {
            Match a = words[i], b = words[i + 1];
            if (b.Index != a.Index + a.Length + 1 || text[a.Index + a.Length] != ' ') continue; // 빈칸 하나로만 떨어진 두 어절
            if (a.Length < 2 || KoDictionary.EndsWithParticle(a.Value) || !JoinsWithNext(b.Value)) continue;
            string joined = a.Value + b.Value;
            // 사전에 없는 소리 · 모양 흉내 말 + '-거리다'("지직 거림" · "꿈틀 거렸다")도 붙여 쓴다(앞말이 사전에 있는 "먼 거리"는 건드리지 않는다)
            bool mimetic = b.Value.StartsWith("거리") || b.Value.StartsWith("거림") || b.Value.StartsWith("거렸") || b.Value.StartsWith("거린");
            if (!KoDictionary.IsWord(joined) && !(mimetic && !KoDictionary.IsWord(a.Value))) continue;
            int s = a.Index, e = b.Index + b.Length;
            if (Taken(s, e)) continue;
            res.Add(new SpellIssue(s, e - s, text.Substring(s, e - s), joined, $"'{joined}'처럼 붙여 써요"));
        }
        // ② 어절 하나씩: 사전에 없는 말 · 띄어쓰기를 빠뜨린 꼴("모습이보였다")
        // 사전에 없는 말이 글에 두 번 이상 나오면 짚지 않는다: 일부러 되풀이해 쓴 말은 대부분 인물 · 지명 · 작품 속 말이지 오타가 아니다.
        // (조사가 붙은 꼴도 같은 말로 센다 — "서동철은" · "서동철이"의 앞 두세 글자가 같으면)
        var unknown = new List<Match>();
        foreach (var m in words)
        {
            int s = m.Index, e = m.Index + m.Length;
            if (Taken(s, e)) continue;
            var (ok, spaced) = KoDictionary.Analyze(m.Value, known);
            if (spaced != null) res.Add(new SpellIssue(s, m.Length, m.Value, spaced, SpaceNote));
            else if (!ok) unknown.Add(m);
        }
        // 같은 말: 똑같거나, 앞 두 글자 이상이 같고 다른 데는 끝의 조사 · 어미(두 글자 안쪽)뿐인 꼴
        static bool SameWord(string a, string b)
        {
            int cp = 0, n = Math.Min(a.Length, b.Length);
            while (cp < n && a[cp] == b[cp]) cp++;
            return a == b || (cp >= 2 && cp >= n - 2);
        }
        foreach (var m in unknown)
            if (!unknown.Any(o => o.Index != m.Index && SameWord(m.Value, o.Value))) res.Add(new SpellIssue(m.Index, m.Length, m.Value, "", DictionaryNote));
        res.Sort((x, y) => x.Start.CompareTo(y.Start));
        return res;
    }

    private const string SpaceNote = "띄어 써야 할 것 같아요(조사 뒤에 말이 붙었어요)";

    /// <summary>앞말에 붙여 쓰는 말로 시작하는가: -하다(하 · 했 · 한 · 합 · 해) · -거리다 · -스럽다 · -다발.</summary>
    private static bool JoinsWithNext(string w) =>
        w.Length > 0 && ("하했한합해".IndexOf(w[0]) >= 0 || w.StartsWith("거리") || w.StartsWith("거림") || w.StartsWith("거렸") || w.StartsWith("거린") || w.StartsWith("스러") || w.StartsWith("스럽") || w.StartsWith("다발"));

    /// <summary>글 전체에서 틀린 곳을 찾는다(앞에서부터, 겹치면 앞의 것만).</summary>
    public static List<SpellIssue> Find(string text)
    {
        var found = new List<SpellIssue>();
        foreach (var w in Words)
        {
            int i = 0;
            while ((i = text.IndexOf(w.Wrong, i, StringComparison.Ordinal)) >= 0)
            {
                // '빛바램'처럼 낱말의 일부로 멀쩡히 쓰이는 경우는 건드리지 않는다
                if (w.Wrong == "바램" && i > 0 && text[i - 1] == '빛') { i += w.Wrong.Length; continue; }
                found.Add(new SpellIssue(i, w.Wrong.Length, w.Wrong, w.Right, w.Note));
                i += w.Wrong.Length;
            }
        }
        foreach (var p in Patterns)
            foreach (Match m in p.Rx.Matches(text))
                if (p.Make(m) is { } r) found.Add(new SpellIssue(m.Index, m.Length, m.Value, r.Suggest, r.Note));
        found.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.Length.CompareTo(a.Length));
        var result = new List<SpellIssue>();
        int end = -1;
        foreach (var f in found)
        {
            if (f.Start < end) continue; // 앞의 것과 겹친다
            result.Add(f);
            end = f.Start + f.Length;
        }
        return result;
    }
}
