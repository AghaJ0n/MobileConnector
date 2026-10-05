using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal static class ApprovedUiBootstrap
{
    private static bool _applied;

    [ModuleInitializer]
    internal static void Initialize() => Application.Idle += ApplyWhenReady;

    private static void ApplyWhenReady(object? sender, EventArgs e)
    {
        if (_applied) return;
        var form = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        if (form is null) return;

        _applied = true;
        Application.Idle -= ApplyWhenReady;
        ApprovedUiHost.Apply(form);
    }
}

internal static class ApprovedUiHost
{
    internal static void Apply(MainForm form)
    {
        form.SuspendLayout();
        try
        {
            form.Text = "MobileConnector  •  v4.8.3";
            form.AutoScaleMode = AutoScaleMode.None;
            form.BackColor = Color.FromArgb(239, 247, 255);

            var work = Screen.FromControl(form).WorkingArea;
            const double aspect = 1298d / 919d;
            int width = Math.Min(1140, Math.Max(980, work.Width - 70));
            int height = (int)Math.Round(width / aspect);
            int maxHeight = Math.Max(680, work.Height - 45);
            if (height > maxHeight)
            {
                height = maxHeight;
                width = (int)Math.Round(height * aspect);
            }

            form.ClientSize = new Size(width, height);
            form.MinimumSize = new Size(Math.Min(930, work.Width), Math.Min(680, work.Height));

            HideLegacyChrome(form);

            var pageHost = GetField<Panel>(form, "_pageHost");
            if (pageHost is null) return;

            pageHost.SuspendLayout();
            pageHost.Controls.Clear();
            pageHost.Padding = Padding.Empty;
            pageHost.Margin = Padding.Empty;
            pageHost.BackColor = Color.FromArgb(239, 247, 255);
            pageHost.Controls.Add(new ApprovedDashboardCanvas(form));
            pageHost.ResumeLayout(true);
        }
        finally
        {
            form.ResumeLayout(true);
        }
    }

    private static void HideLegacyChrome(MainForm form)
    {
        var shell = form.Controls.OfType<TableLayoutPanel>().FirstOrDefault();
        if (shell is null) return;

        if (shell.RowCount > 0)
        {
            var header = shell.GetControlFromPosition(0, 0);
            if (header is not null) header.Visible = false;
            shell.RowStyles[0].SizeType = SizeType.Absolute;
            shell.RowStyles[0].Height = 0;
        }

        if (shell.RowCount > 2)
        {
            var footer = shell.GetControlFromPosition(0, 2);
            if (footer is not null) footer.Visible = false;
            shell.RowStyles[2].SizeType = SizeType.Absolute;
            shell.RowStyles[2].Height = 0;
        }

        if (shell.RowCount > 1)
        {
            shell.RowStyles[1].SizeType = SizeType.Percent;
            shell.RowStyles[1].Height = 100;

            if (shell.GetControlFromPosition(0, 1) is TableLayoutPanel content && content.RowCount > 1)
            {
                var logArea = content.GetControlFromPosition(0, 1);
                if (logArea is not null) logArea.Visible = false;
                content.RowStyles[0].SizeType = SizeType.Percent;
                content.RowStyles[0].Height = 100;
                content.RowStyles[1].SizeType = SizeType.Absolute;
                content.RowStyles[1].Height = 0;
            }
        }
    }

    internal static T? GetField<T>(object target, string name) where T : class =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target) as T;
}
