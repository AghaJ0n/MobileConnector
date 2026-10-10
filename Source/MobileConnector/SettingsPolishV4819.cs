using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// Focused 4.8.19 Settings polish requested after physical testing of 4.8.18:
/// segmented choices get a complete, unmistakable outline/selection accent and
/// the three manual quality values no longer expose the raw WinForms spinner UI.
/// The underlying NumericUpDown controls remain the source of truth so existing
/// save/auto-mode behavior is unchanged.
/// </summary>
internal sealed class SettingsPolishV4819 : IDisposable
{
    private readonly Form _owner;
    private readonly HashSet<Form> _polished = new();
    private bool _disposed;

    private SettingsPolishV4819(Form owner)
    {
        _owner = owner;
        Application.Idle += ApplicationIdle;
        _owner.FormClosed += OwnerClosed;
    }

    public static SettingsPolishV4819 Attach(Form owner) => new(owner);

    private void ApplicationIdle(object? sender, EventArgs e)
    {
        if (_disposed) return;

        foreach (Form form in Application.OpenForms)
        {
            if (ReferenceEquals(form, _owner) || _polished.Contains(form)) continue;
            if (!form.Text.Equals("MobileConnector | تنظیمات", StringComparison.OrdinalIgnoreCase)) continue;

            Polish(form);
            _polished.Add(form);
            form.FormClosed += (_, _) => _polished.Remove(form);
        }
    }

    private static void Polish(Form dialog)
    {
        // Keep the normal desktop-window behavior introduced in 4.8.18.
        dialog.FormBorderStyle = FormBorderStyle.Sizable;
        dialog.MaximizeBox = true;
        dialog.MinimizeBox = true;
        dialog.MinimumSize = new Size(900, 680);

        var controls = EnumerateControls(dialog).ToArray();

        // Make the selected segmented option visibly complete on all four edges.
        // The border is painted *inside* the rounded region, so Windows cannot clip
        // the bottom edge as it did with FlatAppearance on the 4.8.18 buttons.
        foreach (var radio in controls.OfType<RadioButton>().Where(r => r.Appearance == Appearance.Button))
        {
            radio.FlatAppearance.BorderSize = 0;
            radio.Margin = new Padding(radio.Margin.Left, 2, radio.Margin.Right, 4);

            radio.Paint += SegmentedOptionPaint;
            radio.CheckedChanged += (_, _) =>
            {
                // SettingsPolishV4818 also reacts to CheckedChanged. Reassert the
                // custom-paint contract after its handler has refreshed the text.
                radio.FlatAppearance.BorderSize = 0;
                radio.Invalidate();
            };
            radio.MouseEnter += (_, _) => radio.Invalidate();
            radio.MouseLeave += (_, _) => radio.Invalidate();
            radio.Invalidate();
        }

        // Persian labels are applied here as well so 4.8.19 is self-consistent even
        // if this polish layer is reused independently later.
        foreach (var label in controls.OfType<Label>())
        {
            label.Text = label.Text switch
            {
                "Max Size" => "حداکثر اندازه تصویر",
                "Bitrate" => "نرخ بیت تصویر",
                "FPS" => "حداکثر نرخ فریم",
                "نسخه 4.8.17" or "نسخه 4.8.18" => "نسخه 4.8.19",
                _ => label.Text
            };
        }

        // Replace only the visual editor. The original NumericUpDown remains alive
        // and is still read by the existing save handler, preserving all semantics.
        foreach (var number in controls.OfType<NumericUpDown>())
        {
            if (number.Parent is not TableLayoutPanel parent) continue;
            var position = parent.GetPositionFromControl(number);
            if (position.Row < 0 || position.Column < 0) continue;

            parent.SuspendLayout();
            try
            {
                parent.Controls.Remove(number);
                number.Visible = false;

                var editor = new ModernNumericEditor(number)
                {
                    Dock = DockStyle.Fill,
                    Margin = new Padding(0, 3, 0, 0)
                };
                parent.Controls.Add(editor, position.Column, position.Row);
            }
            finally
            {
                parent.ResumeLayout(true);
            }
        }
    }

    private static void SegmentedOptionPaint(object? sender, PaintEventArgs e)
    {
        if (sender is not RadioButton radio || radio.Width < 8 || radio.Height < 8) return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(1, 1, radio.Width - 3, radio.Height - 3);
        using var path = SmartConnectSettingsAccess.RoundedPath(rect, 9);

        Color border = radio.Checked
            ? Darken(radio.BackColor, 0.72f)
            : Color.FromArgb(197, 207, 221);
        float width = radio.Checked ? 2.1f : 1.25f;
        using var pen = new Pen(border, width);
        e.Graphics.DrawPath(pen, path);

        if (radio.Checked)
        {
            // A short bottom accent makes the active choice obvious even at a glance.
            int y = Math.Max(3, radio.Height - 4);
            int inset = Math.Max(12, radio.Width / 8);
            using var accent = new Pen(Darken(radio.BackColor, 0.58f), 3f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            e.Graphics.DrawLine(accent, inset, y, Math.Max(inset + 1, radio.Width - inset), y);
        }
    }

    private static Color Darken(Color color, float factor)
    {
        factor = Math.Clamp(factor, 0f, 1f);
        return Color.FromArgb(
            color.A,
            (int)Math.Round(color.R * factor),
            (int)Math.Round(color.G * factor),
            (int)Math.Round(color.B * factor));
    }

    private static IEnumerable<Control> EnumerateControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control nested in EnumerateControls(child)) yield return nested;
        }
    }

    private void OwnerClosed(object? sender, FormClosedEventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Application.Idle -= ApplicationIdle;
        _owner.FormClosed -= OwnerClosed;
        _polished.Clear();
    }
}

/// <summary>
/// Modern +/- numeric editor backed by the original NumericUpDown instance.
/// It deliberately does not own or dispose the source control because the
/// Settings dialog's existing save closure keeps using that source instance.
/// </summary>
internal sealed class ModernNumericEditor : UserControl
{
    private static readonly Color Ink = Color.FromArgb(30, 41, 59);
    private static readonly Color Muted = Color.FromArgb(126, 140, 160);
    private static readonly Color Accent = Color.FromArgb(124, 58, 237);
    private static readonly Color Border = Color.FromArgb(203, 213, 225);
    private static readonly Color DisabledBorder = Color.FromArgb(226, 232, 240);
    private static readonly Color DisabledSurface = Color.FromArgb(242, 245, 249);

    private readonly NumericUpDown _source;
    private readonly Button _minus;
    private readonly Button _plus;
    private readonly TextBox _value;
    private bool _syncing;

    public ModernNumericEditor(NumericUpDown source)
    {
        _source = source;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
        Padding = new Padding(2);
        MinimumSize = new Size(80, 34);
        RightToLeft = RightToLeft.No;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Color.Transparent,
            RightToLeft = RightToLeft.No
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));

        _minus = MakeStepButton("−");
        _plus = MakeStepButton("+");
        _value = new TextBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            TextAlign = HorizontalAlignment.Center,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = Ink,
            BackColor = Color.White,
            Margin = new Padding(2, 8, 2, 2),
            RightToLeft = RightToLeft.No
        };

        layout.Controls.Add(_minus, 0, 0);
        layout.Controls.Add(_value, 1, 0);
        layout.Controls.Add(_plus, 2, 0);
        Controls.Add(layout);

        _minus.Click += (_, _) => Step(-1);
        _plus.Click += (_, _) => Step(+1);
        _value.KeyDown += ValueKeyDown;
        _value.Leave += (_, _) => CommitText();
        _value.Enter += (_, _) => _value.SelectAll();

        _source.ValueChanged += SourceValueChanged;
        _source.EnabledChanged += SourceEnabledChanged;

        SyncFromSource();
        RefreshEnabledState();
    }

    private static Button MakeStepButton(string text)
    {
        var button = new Button
        {
            Text = text,
            Dock = DockStyle.Fill,
            Margin = new Padding(1),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            TabStop = false,
            BackColor = Color.FromArgb(246, 243, 255),
            ForeColor = Accent,
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(237, 233, 254);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(221, 214, 254);
        return button;
    }

    private void Step(int direction)
    {
        if (!_source.Enabled) return;
        decimal candidate = _source.Value + (_source.Increment * direction);
        _source.Value = Math.Clamp(candidate, _source.Minimum, _source.Maximum);
    }

    private void ValueKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            CommitText();
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Up)
        {
            Step(+1);
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Down)
        {
            Step(-1);
            e.SuppressKeyPress = true;
        }
    }

    private void CommitText()
    {
        if (!_source.Enabled)
        {
            SyncFromSource();
            return;
        }

        if (decimal.TryParse(_value.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var parsed) ||
            decimal.TryParse(_value.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
        {
            _source.Value = Math.Clamp(parsed, _source.Minimum, _source.Maximum);
        }
        SyncFromSource();
    }

    private void SourceValueChanged(object? sender, EventArgs e) => SyncFromSource();

    private void SourceEnabledChanged(object? sender, EventArgs e) => RefreshEnabledState();

    private void SyncFromSource()
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            _value.Text = decimal.Truncate(_source.Value).ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshEnabledState()
    {
        bool active = _source.Enabled;
        _minus.Enabled = active;
        _plus.Enabled = active;
        _value.ReadOnly = !active;

        BackColor = active ? Color.White : DisabledSurface;
        _value.BackColor = BackColor;
        _value.ForeColor = active ? Ink : Muted;

        foreach (var button in new[] { _minus, _plus })
        {
            button.BackColor = active ? Color.FromArgb(246, 243, 255) : DisabledSurface;
            button.ForeColor = active ? Accent : Muted;
            button.Cursor = active ? Cursors.Hand : Cursors.Default;
        }

        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width <= 0 || Height <= 0) return;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(0, 0, Width, Height), 8);
        Region?.Dispose();
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 4 || Height < 4) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(1, 1, Width - 3, Height - 3), 8);
        using var pen = new Pen(_source.Enabled ? Border : DisabledBorder, _source.Enabled ? 1.4f : 1f);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _source.ValueChanged -= SourceValueChanged;
            _source.EnabledChanged -= SourceEnabledChanged;
        }
        base.Dispose(disposing);
    }
}
