namespace Cafeum;

/// <summary>
/// 회차 글 상자의 "겉모습": 글 상자 하나(PageLockTextBox)와 쪽마다 글 상자를 따로 둔 편집기(PagedEditor)가 같이 내놓는다.
/// 회차 편집기 · 위젯은 이 겉모습만 보고 일해서 어느 쪽이든 똑같이 쓸 수 있다.
/// </summary>
internal interface IEpisodeBox
{
    bool ReadOnly { get; set; }
    bool Focus();
    string Text { get; set; }
    int TextLength { get; }
    Color ForeColor { get; set; }
    Color BackColor { get; set; }
    Font Font { get; set; }
    Size ClientSize { get; }
    bool IsHandleCreated { get; }
    void Invalidate();
    float ZoomFactor { get; set; }
    string? Rtf { get; set; }
    void Select(int start, int length);
    int SelectionStart { get; set; }
    int SelectionLength { get; set; }
    string SelectedText { get; set; }
    Color SelectionColor { get; set; }
    Font? SelectionFont { get; set; }
    void Undo();
    void Redo();
    bool CanUndo { get; }
    bool CanRedo { get; }
    void ClearUndo();
    void ApplyColor(Color c);
    void ToggleStyle(FontStyle style);
    bool HasStyle(FontStyle style);
    void ApplyParaFormat(ParaFormat p, bool force = false);
    bool QuickQuotes { get; set; }
    bool TypewriterMode { get; set; }
    bool TypewriterDim { get; set; }
    string? Placeholder { get; set; }
    Color PlaceholderColor { get; set; }
    Point PlaceholderAt { get; set; }
    void SetSideMargins(int m, int right = -1);
    int TopInset { get; set; }
    int BottomInset { get; set; }
    Color PageLineColor { get; set; }
    bool IsComposing { get; }
    event EventHandler TextChanged;
    event EventHandler SizeChanged;
    event EventHandler SelectionChanged;
    event MouseEventHandler MouseWheel;
    event KeyEventHandler KeyUp;
}
