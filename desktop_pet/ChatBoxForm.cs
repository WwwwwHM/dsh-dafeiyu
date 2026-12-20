namespace Dafeiyu.Pet;

/// <summary>桌宠的小聊天输入框：无边框、置顶，Enter 发送、Esc 收起。</summary>
internal sealed class ChatBoxForm : Form
{
    public event Action<string>? Submitted;

    private readonly TextBox _input;
    private readonly Label _hint;
    private bool _busy;
    private bool _activatedOnce;
    private long _activatedAtMs;
    private readonly System.Windows.Forms.Timer _focusTimer = new() { Interval = 120 };

    public ChatBoxForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(340, 48);
        BackColor = Color.FromArgb(64, 150, 168);
        Padding = new Padding(2);

        var inner = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(9, 32, 48) };
        Controls.Add(inner);

        _hint = new Label
        {
            Dock = DockStyle.Right,
            Width = 74,
            Text = "Enter 发送",
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(120, 165, 184),
            BackColor = Color.FromArgb(9, 32, 48),
            Font = new Font("Microsoft YaHei UI", 8f),
            Cursor = Cursors.Default,
        };
        _input = new TextBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(9, 32, 48),
            ForeColor = Color.FromArgb(236, 248, 252),
            Font = new Font("Microsoft YaHei UI", 10.5f),
            PlaceholderText = "和鱼鱼说点什么…（Esc 收起）",
            MaxLength = 800,
        };
        inner.Controls.Add(_input);
        inner.Controls.Add(_hint);
        inner.Padding = new Padding(10, 0, 0, 0);

        _input.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                Submit();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                Hide();
            }
        };
        Activated += (_, _) => { _activatedOnce = true; _activatedAtMs = Environment.TickCount64; _focusTimer.Stop(); };
        // 失焦时不自动消失（避免刚弹出就被别的置顶窗口/弹窗抢焦点后藏起来）；
        // 收起方式：Enter 发送、Esc、再点一次鱼鱼，或右键菜单再次切换。
        // 刚显示时可能被其它置顶窗口抢焦点：连续尝试几次把自己激活
        _focusTimer.Tick += (_, _) =>
        {
            if (!Visible) { _focusTimer.Stop(); return; }
            if (ContainsFocus) { _focusTimer.Stop(); return; }
            Activate();
            _input.Focus();
        };
        Shown += (_, _) =>
        {
            BeginInvoke(new Action(() =>
            {
                Activate();
                _input.Focus();
                _focusTimer.Start();
            }));
        };
    }

    public void FocusInput()
    {
        _input.Focus();
        _input.SelectAll();
    }

    public void SetBusy(bool busy)
    {
        _busy = busy;
        _input.Enabled = !busy;
    }

    private void Submit()
    {
        if (_busy) return;
        string text = _input.Text.Trim();
        if (text.Length == 0) return;
        _input.Clear();
        _focusTimer.Stop();
        _activatedOnce = false;
        Hide();
        Submitted?.Invoke(text);
    }
}
