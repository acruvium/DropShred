using DropWipe.App.Controls;
using DropWipe.App.Theme;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;

namespace DropWipe.App.Views;

/// <summary>
/// Single-line failure/notice bar shown only when items failed or had non-guaranteed notices (FR-06).
/// Clicking opens a concise details list dialog.
/// </summary>
public sealed class ResultView : Control
{
    private IReadOnlyList<WipeItemIssue> _issues = [];
    private string _labelText = "";
    private bool _hovered;

    public event EventHandler? Dismissed;

    public ResultView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.Link;
    }

    public bool HasIssues => _issues.Count > 0;

    public void SetResult(WipeResult result)
    {
        _issues = result.Issues;
        if (_issues.Count == 0)
        {
            _labelText = "";
            Visible = false;
            return;
        }

        int hardCount = _issues.Count(i => i.IsHardFailure);
        int warnCount = _issues.Count - hardCount;
        _labelText = hardCount > 0
            ? AppLocalizer.T($"실패 {hardCount}개 보기", $"View {hardCount} failed", $"查看 {hardCount} 个失败项", $"檢視 {hardCount} 個失敗項目", $"失敗 {hardCount}件を表示", $"{hardCount} fehlgeschlagen")
              + (warnCount > 0 ? AppLocalizer.T($" (주의 {warnCount}개)", $" ({warnCount} notices)", $" ({warnCount} 条提示)", $" ({warnCount} 項提示)", $" (注意 {warnCount}件)", $" ({warnCount} Hinweise)") : "")
            : AppLocalizer.T($"알림 {_issues.Count}개 보기", $"View {_issues.Count} notices", $"查看 {_issues.Count} 条提示", $"檢視 {_issues.Count} 項提示", $"通知 {_issues.Count}件を表示", $"{_issues.Count} Hinweise anzeigen");

        AccessibleName = _labelText;
        Visible = true;
        Invalidate();
    }

    public void Clear()
    {
        _issues = [];
        _labelText = "";
        Visible = false;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && _issues.Count > 0)
        {
            ShowIssuesDialog();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space && _issues.Count > 0)
        {
            ShowIssuesDialog();
            e.Handled = true;
        }
    }

    private void ShowIssuesDialog()
    {
        var theme = ThemeManager.Current;
        using var dlg = new Form
        {
            Text = AppLocalizer.T("처리 결과 상세", "Wipe Result Details", "处理结果详情", "處理結果詳情", "処理結果の詳細", "Ergebnisdetails"),
            Size = new Size(UiScale.Px(this, 420f), UiScale.Px(this, 300f)),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = theme.Background,
            ForeColor = theme.TextPrimary,
            ShowInTaskbar = false
        };

        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            BackColor = theme.Surface,
            ForeColor = theme.TextPrimary,
            Font = ThemeManager.CreateFont(UiScale.PxF(this, 12f))
        };
        list.Columns.Add(AppLocalizer.T("항목", "Item", "项目", "項目", "項目", "Element"), UiScale.Px(this, 140f));
        list.Columns.Add(AppLocalizer.T("사유", "Reason", "原因", "原因", "理由", "Grund"), UiScale.Px(this, 240f));

        foreach (var issue in _issues)
        {
            var lvi = new ListViewItem(issue.DisplayName);
            lvi.SubItems.Add(AppLocalizer.GetFailureMessage(issue.Reason));
            list.Items.Add(lvi);
        }

        var btnPanel = new Panel { Dock = DockStyle.Bottom, Height = UiScale.Px(this, 42f), Padding = new Padding(8) };
        var btnClose = new Button
        {
            Text = AppLocalizer.T("확인", "OK", "确定", "確定", "OK", "OK"),
            DialogResult = DialogResult.OK,
            Dock = DockStyle.Right,
            Width = UiScale.Px(this, 80f)
        };
        btnPanel.Controls.Add(btnClose);
        dlg.Controls.Add(list);
        dlg.Controls.Add(btnPanel);
        dlg.AcceptButton = btnClose;

        dlg.ShowDialog(FindForm());
        Clear();
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;
        using (var bg = new SolidBrush(theme.Background))
            g.FillRectangle(bg, ClientRectangle);

        if (string.IsNullOrEmpty(_labelText)) return;

        using var font = ThemeManager.CreateFont(UiScale.PxF(this, 11.5f), _hovered ? FontStyle.Underline | FontStyle.Bold : FontStyle.Bold);
        TextRenderer.DrawText(
            g,
            $"⚠ {_labelText}",
            font,
            ClientRectangle,
            theme.Warning,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

