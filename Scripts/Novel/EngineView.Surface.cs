#pragma warning disable WFO1000
using System.Text;

namespace Cafeum.Engine;

/// <summary>
/// 새 편집 엔진을 회차 편집기(EpisodeEditor)에 붙이는 층(5단계): 지금 편집기(PagedEditor)와 같은 겉모습(IEpisodeSurface)을 내놓는다.
/// 편집기는 쪽 크기 · 글꼴 · 문단 서식 · 여백을 px(배율 100%)와 ParaFormat으로 넘기고, 엔진은 이를 논리 크기(DIP)로 바꿔 받는다.
/// 설정을 바꾸는 호출이 여러 번 이어져도 글 전체를 그때마다 다시 배치하지 않도록 "다시 배치할 일"만 표시해 두고 Relayout()에서 한 번에 한다.
/// </summary>
internal sealed partial class EngineView : IEpisodeSurface
{
    private float PxToDip(int px) => px * 96f / Math.Max(1, DeviceDpi);
    private int DipToPx(float dip) => (int)Math.Round(dip * Math.Max(1, DeviceDpi) / 96f);

    Control IEpisodeSurface.AsControl => this;
    public Rectangle ViewportClient => new(0, 0, ViewW, ViewH);

    public void Relayout(bool typing = false) { FlushLayout(); UpdateScroll(); PlaceHeader(); Invalidate(); }

    // ───────── 글 · 색 · 글꼴 ─────────

    public override string Text { get => Doc.Text; set => DocText = value ?? ""; }
    public int TextLength => Doc.Length;
    public override Color ForeColor { get => InkColor; set { InkColor = value; Invalidate(); } }
    public override Color BackColor { get => PaperColor; set { PaperColor = value; Invalidate(); } }

    public override Font Font
    {
        get => base.Font;
        set
        {
            base.Font = value;
            if (Doc.Font != value.Name || Math.Abs(Doc.SizePt - value.SizeInPoints) > 0.01f) { Doc.Font = value.Name; Doc.SizePt = value.SizeInPoints; layoutDirty = true; }
            Invalidate();
        }
    }

    public float ZoomFactor { get => zoom; set => Zoom = value; }

    public string? Rtf { get => ExportRtf(); set { } }

    void IEpisodeBox.Select(int start, int length) => Select(start, start + Math.Max(0, length));
    public int SelectionStart { get => SelStart; set => Select(value, value); }
    public int SelectionLength { get => SelLength; set => Select(SelStart, SelStart + Math.Max(0, value)); }

    public Color SelectionColor
    {
        get { int c = CurrentAttr.Color; return c == 0 ? InkColor : Color.FromArgb(c); }
        set => SetColor(value);
    }

    public Font? SelectionFont
    {
        get
        {
            var a = CurrentAttr;
            var st = FontStyle.Regular;
            if (a.Bold) st |= FontStyle.Bold; if (a.Italic) st |= FontStyle.Italic; if (a.Underline) st |= FontStyle.Underline; if (a.Strike) st |= FontStyle.Strikeout;
            return new Font(Doc.Font, Doc.SizePt, st);
        }
        set
        {
            if (value == null) return;
            ApplyAttr(a => a with { Bold = value.Bold, Italic = value.Italic, Underline = value.Underline, Strike = value.Strikeout });
        }
    }

    public void ClearUndo() => ResetUndo();

    /// <summary>글자색을 바꾼다. 기본 글자색과 같은 색은 "기본색"으로 둔다(서식 보관본에 색을 따로 남기지 않는다).</summary>
    public void ApplyColor(Color c) => SetColor(c.ToArgb() == InkColor.ToArgb() ? null : c);

    public void ToggleStyle(FontStyle style)
    {
        if ((style & FontStyle.Bold) != 0) ToggleBold();
        else if ((style & FontStyle.Italic) != 0) ToggleItalic();
        else if ((style & FontStyle.Underline) != 0) ToggleUnderline();
        else if ((style & FontStyle.Strikeout) != 0) ToggleStrike();
    }

    public bool HasStyle(FontStyle style)
    {
        var a = CurrentAttr;
        return ((style & FontStyle.Bold) != 0 && a.Bold) || ((style & FontStyle.Italic) != 0 && a.Italic) || ((style & FontStyle.Underline) != 0 && a.Underline) || ((style & FontStyle.Strikeout) != 0 && a.Strike);
    }

    /// <summary>문단 서식(ParaFormat)을 엔진의 문단 서식으로 옮긴다(들여쓰기 · 앞뒤 간격 · 정렬 · 줄 간격 · 줄 나눔 단위). 내어쓰기는 아직 지원하지 않는다.</summary>
    public void ApplyParaFormat(ParaFormat p, bool force = false)
    {
        const float ptDip = 96f / 72f;
        Doc.Fmt = new ParaFmt(
            First: p.FirstMode == 1 ? (float)(p.FirstPt * ptDip) : 0f, Left: (float)(p.Left * ptDip), Right: (float)(p.Right * ptDip),
            Before: (float)(p.Before * ptDip), After: (float)(p.After * ptDip),
            Align: p.Align switch { "center" => 1, "right" => 2, "justify" or "distribute" or "divide" => 3, _ => 0 });
        Doc.LinePercent = p.LineMode == 1 ? (float)(p.LinePt / Math.Max(1f, Doc.SizePt) * 100) : p.LinePercent;
        Doc.CharWrap = p.KoUnit == "char";
        layoutDirty = true;
    }

    // ───────── 겉모습 설정 ─────────

    public bool QuickQuotes { get; set; }
    public bool TypewriterMode { get => typewriterOn; set { if (typewriterOn == value) return; typewriterOn = value; if (value) EnsureCaretVisible(true); Invalidate(); } }
    public bool TypewriterDim { get; set; }

    public void SetSideMargins(int m, int right = -1)
    {
        Doc.MLeft = PxToDip(m); Doc.MRight = PxToDip(right < 0 ? m : right);
        layoutDirty = true;
    }

    public int TopInset { get => DipToPx(Doc.MTop); set { Doc.MTop = PxToDip(value); layoutDirty = true; } }
    public int BottomInset { get => DipToPx(Doc.MBottom); set { Doc.MBottom = PxToDip(value); layoutDirty = true; } }
    public Color PageLineColor { get => MarkColor; set { MarkColor = value; Invalidate(); } }

    public int CellWidth100 => DipToPx(Doc.PageW);
    public int GridWidth => (int)Math.Round(GridW * Scale);

    public void SetPaper(int pw, int ph, int top, int bottom, Color deskColor, Color edgeColor)
    {
        Doc.PageW = Math.Max(50f, PxToDip(pw)); Doc.PageH = Math.Max(50f, PxToDip(ph));
        Doc.MTop = PxToDip(top); Doc.MBottom = PxToDip(bottom);
        DeskColor = deskColor; EdgeColor = edgeColor;
        layoutDirty = true;
    }

    // ───────── 서식 보관본(.rtf) ─────────

    /// <summary>글을 연 직후: 이 글의 서식 보관본(.rtf)이 있고 글이 똑같으면 서식을 입힌다(글이 다르면 서식은 버린다).</summary>
    public void LoadFormatSidecar(string path, string text)
    {
        string? p = EpisodeText.FormatSidecarPath(path);
        if (p == null || !File.Exists(p)) return;
        try
        {
            if (!LoadRtf(File.ReadAllText(p, Encoding.ASCII))) EngineLog.Write("서식 보관본이 글과 달라 서식은 입히지 않았어요: " + p);
        }
        catch (Exception ex) { EngineLog.Write("서식 보관본을 읽지 못했어요: " + p, ex); }
    }
}
