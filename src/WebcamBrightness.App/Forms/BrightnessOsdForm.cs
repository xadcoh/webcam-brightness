namespace WebcamBrightness.App.Forms;

/// <summary>A small, non-activating brightness overlay shown while a gesture changes brightness.</summary>
public sealed class BrightnessOsdForm : Form
{
    private readonly Label _valueLabel;
    private readonly Panel _barTrack;
    private readonly Panel _barFill;
    private readonly System.Windows.Forms.Timer _hideTimer;
    private int _percent;

    public BrightnessOsdForm()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(22, 27, 35);
        ClientSize = new Size(352, 96);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Opacity = 0.94;
        Padding = new Padding(16, 11, 16, 11);
        DoubleBuffered = true;

        var caption = new Label
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            Dock = DockStyle.Top,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(169, 181, 196),
            Text = "MONITOR BRIGHTNESS",
        };

        _valueLabel = new Label
        {
            AutoSize = false,
            BackColor = Color.Transparent,
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 20F, FontStyle.Bold),
            ForeColor = Color.FromArgb(255, 205, 101),
            Text = "50%",
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _barTrack = new Panel
        {
            BackColor = Color.FromArgb(54, 64, 79),
            Dock = DockStyle.Bottom,
            Height = 6,
            Margin = new Padding(0),
        };
        _barFill = new Panel
        {
            BackColor = Color.FromArgb(255, 193, 72),
            Location = new Point(0, 0),
            Height = 6,
            Width = 0,
        };
        _barTrack.Controls.Add(_barFill);
        _barTrack.Resize += (_, _) => UpdateBar();

        Controls.Add(_valueLabel);
        Controls.Add(caption);
        Controls.Add(_barTrack);

        _hideTimer = new System.Windows.Forms.Timer { Interval = 1100 };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int WsExNoActivate = 0x08000000;
            const int WsExToolWindow = 0x00000080;
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    public void ShowBrightness(int percent)
    {
        _percent = Math.Clamp(percent, 0, 100);
        _valueLabel.Text = $"{_percent}%";
        UpdateBar();

        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(
            screen.Left + ((screen.Width - Width) / 2),
            screen.Bottom - Height - 72);

        _hideTimer.Stop();
        if (!Visible)
        {
            Show();
        }

        Invalidate();
        _hideTimer.Start();
    }

    public void HideNow()
    {
        _hideTimer.Stop();
        Hide();
    }

    private void UpdateBar()
    {
        var usable = Math.Max(0, _barTrack.ClientSize.Width);
        _barFill.Width = (int)Math.Round(usable * (_percent / 100.0));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hideTimer.Dispose();
        }

        base.Dispose(disposing);
    }
}
