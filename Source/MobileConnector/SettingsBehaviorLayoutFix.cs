using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// Keeps the compact Advanced Settings behavior card readable at common Windows DPI scales.
/// The TurnScreenOff option already existed and was wired to scrcpy, but it could be clipped
/// below the visible area of the card. This helper tightens checkbox spacing and moves the
/// screen-off option next to Fullscreen when the Settings dialog is opened.
/// </summary>
internal sealed class SettingsBehaviorLayoutFix : IDisposable
{
    private static SettingsBehaviorLayoutFix? _instance;

    private readonly Form _owner;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private readonly HashSet<IntPtr> _patchedDialogs = new();
    private bool _disposed;

    private SettingsBehaviorLayoutFix(Form owner)
    {
        _owner = owner;
        _timer.Tick += (_, _) => PatchOpenSettingsDialogs();
        _owner.Shown += (_, _) => _timer.Start();
        _owner.FormClosed += (_, _) => Dispose();
    }

    public static void Attach(Form owner)
    {
        _instance?.Dispose();
        _instance = new SettingsBehaviorLayoutFix(owner);
    }

    private void PatchOpenSettingsDialogs()
    {
        if (_disposed || _owner.IsDisposed) return;

        foreach (Form dialog in Application.OpenForms.Cast<Form>().ToArray())
        {
            if (dialog.IsDisposed || !dialog.Visible ||
                !dialog.Text.Contains("تنظیمات", StringComparison.OrdinalIgnoreCase))
                continue;

            if (_patchedDialogs.Contains(dialog.Handle)) continue;

            var checkBoxes = EnumerateControls(dialog).OfType<CheckBox>().ToList();
            var turnScreenOff = checkBoxes.FirstOrDefault(c =>
                c.Text.Contains("صفحه گوشی", StringComparison.OrdinalIgnoreCase) &&
                c.Text.Contains("خاموش", StringComparison.OrdinalIgnoreCase));

            if (turnScreenOff?.Parent is not FlowLayoutPanel options) continue;

            options.SuspendLayout();
            try
            {
                foreach (Control control in options.Controls)
                {
                    if (control is not CheckBox checkBox) continue;
                    checkBox.AutoSize = true;
                    checkBox.Margin = new Padding(6, 2, 6, 2);
                }

                var fullscreen = checkBoxes.FirstOrDefault(c =>
                    c.Parent == options && c.Text.Contains("تمام‌صفحه", StringComparison.OrdinalIgnoreCase));

                int targetIndex = fullscreen is null
                    ? Math.Min(1, Math.Max(0, options.Controls.Count - 1))
                    : Math.Min(options.Controls.GetChildIndex(fullscreen) + 1, Math.Max(0, options.Controls.Count - 1));

                options.Controls.SetChildIndex(turnScreenOff, targetIndex);
                options.WrapContents = false;
                options.FlowDirection = FlowDirection.TopDown;
                options.PerformLayout();
                _patchedDialogs.Add(dialog.Handle);
            }
            finally
            {
                options.ResumeLayout(true);
            }
        }
    }

    private static IEnumerable<Control> EnumerateControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control nested in EnumerateControls(child))
                yield return nested;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Dispose();
        _patchedDialogs.Clear();
        if (ReferenceEquals(_instance, this)) _instance = null;
    }
}
