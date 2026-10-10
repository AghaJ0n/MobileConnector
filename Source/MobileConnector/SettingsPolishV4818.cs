using System.Drawing;
using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// Final UI polish for the 4.8.18 Settings window. Keeps the 4.8.17 card layout,
/// while making the dialog resizable, selected segmented choices unmistakable,
/// and manual quality labels fully Persian.
/// </summary>
internal sealed class SettingsPolishV4818 : IDisposable
{
    private readonly Form _owner;
    private readonly HashSet<Form> _polished = new();
    private bool _disposed;

    private SettingsPolishV4818(Form owner)
    {
        _owner = owner;
        Application.Idle += ApplicationIdle;
        _owner.FormClosed += OwnerClosed;
    }

    public static SettingsPolishV4818 Attach(Form owner) => new(owner);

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
        // The Settings page should behave like a normal desktop window.
        dialog.FormBorderStyle = FormBorderStyle.Sizable;
        dialog.MaximizeBox = true;
        dialog.MinimizeBox = true;
        dialog.MinimumSize = new Size(900, 680);

        foreach (var control in EnumerateControls(dialog))
        {
            if (control is Label label)
            {
                label.Text = label.Text switch
                {
                    "Max Size" => "حداکثر اندازه تصویر",
                    "Bitrate" => "نرخ بیت تصویر",
                    "FPS" => "حداکثر نرخ فریم",
                    "0 = پیش‌فرض" => "۰ = پیش‌فرض",
                    "نسخه 4.8.17" => "نسخه 4.8.18",
                    _ when label.Text.Contains("Max Size، Bitrate و FPS", StringComparison.Ordinal) =>
                        label.Text.Replace("Max Size، Bitrate و FPS", "حداکثر اندازه، نرخ بیت و نرخ فریم", StringComparison.Ordinal),
                    _ => label.Text
                };
            }

            if (control is RadioButton radio && radio.Appearance == Appearance.Button)
            {
                var baseText = radio.Text.Replace("  ✓", string.Empty, StringComparison.Ordinal).Trim();

                void RefreshSelectedState()
                {
                    radio.Text = radio.Checked ? $"{baseText}  ✓" : baseText;
                    radio.FlatAppearance.BorderSize = radio.Checked ? 2 : 1;
                    radio.Font = new Font("Segoe UI", radio.Checked ? 9.2f : 9f, FontStyle.Bold);
                    radio.Padding = radio.Checked ? new Padding(3, 0, 3, 0) : Padding.Empty;
                }

                radio.CheckedChanged += (_, _) => RefreshSelectedState();
                RefreshSelectedState();
            }

            if (control is NumericUpDown number && !number.Enabled)
            {
                number.BackColor = Color.FromArgb(242, 245, 249);
                number.ForeColor = Color.FromArgb(125, 139, 158);
            }
        }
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
