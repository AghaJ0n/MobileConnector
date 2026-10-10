using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// 4.8.20 follow-up polish after physical testing of 4.8.19.
/// Removes the heavy selected-option underline and rebuilds the manual quality
/// area as three readable rows with complete Persian labels and a larger,
/// cohesive +/- editor. The original NumericUpDown instances remain the source
/// of truth, so save, Auto/Manual and validation behavior stay unchanged.
/// </summary>
internal sealed class SettingsPolishV4820 : IDisposable
{
    private readonly Form _owner;
    private readonly HashSet<Form> _polished = new();
    private bool _disposed;

    private SettingsPolishV4820(Form owner)
    {
        _owner = owner;
        Application.Idle += ApplicationIdle;
        _owner.FormClosed += OwnerClosed;
    }

    public static SettingsPolishV4820 Attach(Form owner) => new(owner);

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
        dialog.SuspendLayout();
        try
        {
            var controls = EnumerateControls(dialog).ToArray();

            foreach (var label in controls.OfType<Label>())
            {
                if (label.Text is "نسخه 4.8.17" or "نسخه 4.8.18" or "نسخه 4.8.19")
                    label.Text = "نسخه 4.8.20";
            }

            // 4.8.19 drew a strong short accent under the selected item. Physical
            // testing showed that the selected fill + checkmark + outline is already
            // clear enough, so paint over that accent and keep only a clean outline.
            foreach (var radio in controls.OfType<RadioButton>().Where(r => r.Appearance == Appearance.Button))
            {
                radio.Paint += CleanSegmentPaint;
                radio.CheckedChanged += (_, _) => radio.Invalidate();
                radio.MouseEnter += (_, _) => radio.Invalidate();
                radio.MouseLeave += (_, _) => radio.Invalidate();
            }

            RebuildManualMetrics(dialog);
        }
        finally
        {
            dialog.ResumeLayout(true);
        }
    }

    private static void CleanSegmentPaint(object? sender, PaintEventArgs e)
    {
        if (sender is not RadioButton radio || radio.Width < 8 || radio.Height < 8) return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        // Erase only the old bottom accent. Do not repaint the whole button or the
        // WinForms text/checkmark would be lost.
        int eraseTop = Math.Max(2, radio.Height - 8);
        using (var erase = new SolidBrush(radio.BackColor))
        {
            e.Graphics.FillRectangle(erase, 5, eraseTop, Math.Max(1, radio.Width - 10), 6);
        }

        var rect = new Rectangle(1, 1, radio.Width - 3, radio.Height - 3);
        using var path = SmartConnectSettingsAccess.RoundedPath(rect, 9);
        Color border = radio.Checked
            ? Darken(radio.BackColor, 0.72f)
            : Color.FromArgb(197, 207, 221);
        using var pen = new Pen(border, radio.Checked ? 1.8f : 1.15f);
        e.Graphics.DrawPath(pen, path);
    }

    private static void RebuildManualMetrics(Form dialog)
    {
        var oldEditors = EnumerateControls(dialog).OfType<ModernNumericEditor>().ToArray();
        if (oldEditors.Length < 3) return;

        var rows = new List<MetricRowInfo>();
        TableLayoutPanel? metricsHost = null;
        TableLayoutPanel? manualLayout = null;

        foreach (var oldEditor in oldEditors)
        {
            if (oldEditor.Parent is not TableLayoutPanel fieldPanel) continue;
            if (fieldPanel.Parent is not TableLayoutPanel candidateHost) continue;

            var source = ExtractNumericSource(oldEditor);
            if (source is null) continue;

            metricsHost ??= candidateHost;
            if (!ReferenceEquals(metricsHost, candidateHost)) continue;
            manualLayout ??= candidateHost.Parent as TableLayoutPanel;

            var definition = Describe(source);
            var premium = new PremiumNumericEditor(source)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(8, 5, 4, 5),
                MinimumSize = new Size(168, 40)
            };

            candidateHost.SuspendLayout();
            fieldPanel.SuspendLayout();
            try
            {
                fieldPanel.Controls.Remove(oldEditor);
                oldEditor.Dispose();

                foreach (Control child in fieldPanel.Controls.Cast<Control>().ToArray())
                {
                    fieldPanel.Controls.Remove(child);
                    child.Dispose();
                }

                fieldPanel.ColumnStyles.Clear();
                fieldPanel.RowStyles.Clear();
                fieldPanel.ColumnCount = 2;
                fieldPanel.RowCount = 1;
                fieldPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 188));
                fieldPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                fieldPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                fieldPanel.Margin = new Padding(0, 2, 0, 2);
                fieldPanel.Padding = Padding.Empty;
                fieldPanel.BackColor = Color.White;
                fieldPanel.RightToLeft = RightToLeft.No;

                var text = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    RowCount = 2,
                    Margin = new Padding(4, 4, 2, 4),
                    Padding = Padding.Empty,
                    BackColor = Color.White,
                    RightToLeft = RightToLeft.Yes
                };
                text.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
                text.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                text.Controls.Add(new Label
                {
                    Dock = DockStyle.Fill,
                    Text = definition.Title,
                    TextAlign = ContentAlignment.MiddleRight,
                    Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(30, 41, 59),
                    BackColor = Color.White,
                    RightToLeft = RightToLeft.Yes,
                    AutoEllipsis = false
                }, 0, 0);
                text.Controls.Add(new Label
                {
                    Dock = DockStyle.Fill,
                    Text = definition.Subtitle,
                    TextAlign = ContentAlignment.TopRight,
                    Font = new Font("Segoe UI", 8.1f),
                    ForeColor = Color.FromArgb(100, 116, 139),
                    BackColor = Color.White,
                    RightToLeft = RightToLeft.Yes,
                    AutoEllipsis = false
                }, 0, 1);

                fieldPanel.Controls.Add(premium, 0, 0);
                fieldPanel.Controls.Add(text, 1, 0);
                rows.Add(new MetricRowInfo(definition.Order, fieldPanel));
            }
            finally
            {
                fieldPanel.ResumeLayout(true);
                candidateHost.ResumeLayout(true);
            }
        }

        if (metricsHost is null || rows.Count != 3) return;

        metricsHost.SuspendLayout();
        try
        {
            foreach (var row in rows) metricsHost.Controls.Remove(row.Control);
            metricsHost.ColumnStyles.Clear();
            metricsHost.RowStyles.Clear();
            metricsHost.ColumnCount = 1;
            metricsHost.RowCount = 3;
            metricsHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            metricsHost.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333f));
            metricsHost.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333f));
            metricsHost.RowStyles.Add(new RowStyle(SizeType.Percent, 33.334f));
            metricsHost.Padding = new Padding(0, 2, 0, 2);
            metricsHost.Margin = Padding.Empty;
            metricsHost.RightToLeft = RightToLeft.No;

            int rowIndex = 0;
            foreach (var row in rows.OrderBy(r => r.Order))
                metricsHost.Controls.Add(row.Control, 0, rowIndex++);
        }
        finally
        {
            metricsHost.ResumeLayout(true);
        }

        // Give the three readable rows enough vertical room without changing the
        // overall page architecture or the right-side cards.
        if (manualLayout is not null && manualLayout.RowStyles.Count >= 6)
        {
            manualLayout.RowStyles[2] = new RowStyle(SizeType.Absolute, 162);
            manualLayout.RowStyles[3] = new RowStyle(SizeType.Absolute, 42);
            manualLayout.RowStyles[4] = new RowStyle(SizeType.Absolute, 64);
            manualLayout.RowStyles[5] = new RowStyle(SizeType.Percent, 100);
        }
    }

    private static NumericUpDown? ExtractNumericSource(ModernNumericEditor editor)
    {
        var field = typeof(ModernNumericEditor).GetField("_source", BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(editor) as NumericUpDown;
    }

    private static MetricDefinition Describe(NumericUpDown source)
    {
        if (source.Minimum == 0 && source.Maximum >= 4096)
            return new MetricDefinition(0, "حداکثر اندازه تصویر", "۰ = اندازه اصلی گوشی");
        if (source.Minimum == 1 && source.Maximum == 50)
            return new MetricDefinition(1, "نرخ بیت تصویر", "واحد: Mbps");
        return new MetricDefinition(2, "حداکثر نرخ فریم", "واحد: FPS");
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

    private sealed record MetricDefinition(int Order, string Title, string Subtitle);
    private sealed record MetricRowInfo(int Order, TableLayoutPanel Control);
}

/// <summary>
/// Larger integrated numeric editor used by the redesigned 4.8.20 manual rows.
/// The backing NumericUpDown is deliberately retained because the existing save
/// closure reads it directly.
/// </summary>
internal sealed class PremiumNumericEditor : UserControl
{
    private static readonly Color Ink = Color.FromArgb(30, 41, 59);
    private static readonly Color Muted = Color.FromArgb(126, 140, 160);
    private static readonly Color Accent = Color.FromArgb(109, 40, 217);
    private static readonly Color AccentSoft = Color.FromArgb(245, 243, 255);
    private static readonly Color Border = Color.FromArgb(196, 181, 253);
    private static readonly Color DisabledBorder = Color.FromArgb(218, 226, 237);
    private static readonly Color DisabledSurface = Color.FromArgb(245, 247, 250);

    private readonly NumericUpDown _source;
    private readonly Button _minus;
    private readonly Button _plus;
    private readonly TextBox _value;
    private bool _syncing;

    public PremiumNumericEditor(NumericUpDown source)
    {
        _source = source;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        Height = 42;
        MinimumSize = new Size(168, 40);
        BackColor = Color.White;
        Padding = new Padding(2);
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
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));

        _minus = StepButton("−");
        _plus = StepButton("+");
        _value = new TextBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            TextAlign = HorizontalAlignment.Center,
            Font = new Font("Segoe UI", 10.8f, FontStyle.Bold),
            ForeColor = Ink,
            BackColor = Color.White,
            Margin = new Padding(4, 8, 4, 2),
            RightToLeft = RightToLeft.No,
            ShortcutsEnabled = true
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

    private static Button StepButton(string text)
    {
        var button = new Button
        {
            Text = text,
            Dock = DockStyle.Fill,
            Margin = new Padding(1),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            TabStop = false,
            BackColor = AccentSoft,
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
            button.BackColor = active ? AccentSoft : DisabledSurface;
            button.ForeColor = active ? Accent : Muted;
            button.Cursor = active ? Cursors.Hand : Cursors.Default;
        }

        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width <= 0 || Height <= 0) return;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(0, 0, Width, Height), 10);
        Region?.Dispose();
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 4 || Height < 4) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(1, 1, Width - 3, Height - 3), 10);
        using var pen = new Pen(_source.Enabled ? Border : DisabledBorder, _source.Enabled ? 1.35f : 1f);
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
