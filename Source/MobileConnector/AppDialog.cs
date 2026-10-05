using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal enum AppDialogKind
{
    Information,
    Warning,
    Error,
    Success
}

internal sealed record AppDialogHelpLink(string Text, string HelpTitle, string HelpMessage);

internal static class AppDialog
{
    private static readonly Color Ink = Color.FromArgb(19, 35, 58);
    private static readonly Color Muted = Color.FromArgb(63, 78, 99);
    private static readonly Color Border = Color.FromArgb(209, 217, 229);
    private static readonly Color Surface = Color.White;
    private static readonly Color Footer = Color.FromArgb(248, 250, 253);
    private static readonly Color Accent = Color.FromArgb(37, 99, 235);

    public static DialogResult Show(
        IWin32Window owner,
        string title,
        string message,
        AppDialogKind kind = AppDialogKind.Information,
        string primaryText = "باشه",
        string? secondaryText = null,
        DialogResult primaryResult = DialogResult.OK,
        DialogResult secondaryResult = DialogResult.Cancel,
        IReadOnlyList<AppDialogHelpLink>? helpLinks = null)
    {
        var (tone, soft, glyph) = Palette(kind);
        int lineCount = Math.Max(1, message.Replace("\r", string.Empty).Split('\n').Length);
        int linkCount = helpLinks?.Count ?? 0;
        int height = Math.Clamp(318 + (lineCount * 25) + (linkCount * 38), 420, 590);

        using var dialog = new ShadowDialogForm
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(660, height),
            BackColor = Color.FromArgb(184, 193, 207),
            Padding = new Padding(2),
            ForeColor = Ink,
            Font = new Font("Segoe UI", 10.5f),
            AutoScaleMode = AutoScaleMode.Dpi,
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = true,
            KeyPreview = true
        };
        Round(dialog, 18);
        PaintBorder(dialog, 18);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 3,
            ColumnCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.No
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 7));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));

        root.Controls.Add(new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = tone,
            Margin = Padding.Empty
        }, 0, 0);

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(34, 28, 34, 22),
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.No
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));

        var textArea = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            RightToLeft = RightToLeft.Yes,
            BackColor = Surface
        };
        textArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        textArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        textArea.Controls.Add(new Label
        {
            Text = title,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight,
            RightToLeft = RightToLeft.Yes,
            ForeColor = Ink,
            Font = new Font("Tahoma", 14.5f, FontStyle.Bold),
            AutoEllipsis = true,
            Padding = Padding.Empty,
            Margin = Padding.Empty,
            UseCompatibleTextRendering = true
        }, 0, 0);

        // Render the message line-by-line instead of as one low-contrast block.
        // This gives Persian text a larger, darker typeface and predictable
        // spacing across Windows DPI/scaling settings.
        var messageHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(248, 250, 253),
            Padding = new Padding(16, 12, 16, 12),
            Margin = new Padding(0, 4, 0, 0)
        };
        Round(messageHost, 10);
        PaintSoftBorder(messageHost, 10, Color.FromArgb(229, 234, 242));
        messageHost.Controls.Add(BuildReadableMessage(message, helpLinks, dialog));
        textArea.Controls.Add(messageHost, 0, 1);

        var iconOuter = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Surface
        };
        iconOuter.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        iconOuter.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var iconHost = new Panel
        {
            Width = 64,
            Height = 64,
            BackColor = soft,
            Margin = new Padding(7, 4, 7, 0),
            Anchor = AnchorStyles.Top
        };
        Round(iconHost, 32);
        iconHost.Controls.Add(new Label
        {
            Text = glyph,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = tone,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI Symbol", 23f, FontStyle.Bold),
            Margin = Padding.Empty
        });
        iconOuter.Controls.Add(iconHost, 0, 0);

        body.Controls.Add(textArea, 0, 0);
        body.Controls.Add(iconOuter, 1, 0);
        root.Controls.Add(body, 0, 1);

        var footer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Footer,
            Padding = new Padding(26, 15, 26, 15),
            Margin = Padding.Empty
        };
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(225, 230, 238), 1f);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            RightToLeft = RightToLeft.No,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Footer
        };

        var primary = MakeButton(primaryText, tone, Color.White, true);
        primary.Click += (_, _) => { dialog.DialogResult = primaryResult; dialog.Close(); };
        actions.Controls.Add(primary);
        dialog.AcceptButton = primary;

        if (!string.IsNullOrWhiteSpace(secondaryText))
        {
            var secondary = MakeButton(secondaryText!, Color.FromArgb(232, 237, 245), Ink, false);
            secondary.Click += (_, _) => { dialog.DialogResult = secondaryResult; dialog.Close(); };
            actions.Controls.Add(secondary);
            dialog.CancelButton = secondary;
        }

        footer.Controls.Add(actions);
        root.Controls.Add(footer, 0, 2);
        dialog.Controls.Add(root);

        dialog.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            dialog.DialogResult = !string.IsNullOrWhiteSpace(secondaryText) ? secondaryResult : DialogResult.Cancel;
            dialog.Close();
        };

        Form? ownerForm = owner as Form ?? Control.FromHandle(owner.Handle)?.FindForm();
        if (ownerForm is null || ownerForm.IsDisposed || !ownerForm.Visible)
            return dialog.ShowDialog(owner);

        using var overlay = new DimOverlayForm(ownerForm);
        try
        {
            overlay.Show(ownerForm);
            overlay.BringToFront();
            return dialog.ShowDialog(overlay);
        }
        finally
        {
            if (!overlay.IsDisposed) overlay.Close();
            if (!ownerForm.IsDisposed) ownerForm.Activate();
        }
    }

    private static Control BuildReadableMessage(
        string message,
        IReadOnlyList<AppDialogHelpLink>? helpLinks,
        IWin32Window helpOwner)
    {
        var lines = message.Replace("\r", string.Empty).Split('\n');
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            ColumnCount = 1,
            RowCount = 0,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Color.FromArgb(248, 250, 253),
            RightToLeft = RightToLeft.Yes
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, 10));
                table.Controls.Add(new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, table.RowCount++);
                continue;
            }

            bool bullet = line.StartsWith("•", StringComparison.Ordinal) || line.StartsWith("-", StringComparison.Ordinal);
            bool section = line.EndsWith(":", StringComparison.Ordinal) || line.EndsWith("：", StringComparison.Ordinal);
            string text = bullet ? "•  " + line.TrimStart('•', '-', ' ') : line;
            var font = new Font("Tahoma", section ? 11.3f : 10.9f, section ? FontStyle.Bold : FontStyle.Regular);

            var label = new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                RightToLeft = RightToLeft.Yes,
                ForeColor = section ? Ink : Color.FromArgb(35, 50, 72),
                BackColor = Color.Transparent,
                Font = font,
                Padding = new Padding(0, 2, 0, 2),
                Margin = Padding.Empty,
                UseCompatibleTextRendering = true
            };

            var measured = TextRenderer.MeasureText(
                text,
                font,
                new Size(470, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
            int rowHeight = Math.Max(section ? 31 : 29, measured.Height + 8);
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
            table.Controls.Add(label, 0, table.RowCount++);
        }

        if (helpLinks is { Count: > 0 })
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 8));
            table.Controls.Add(new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, table.RowCount++);

            foreach (var help in helpLinks)
            {
                var link = new LinkLabel
                {
                    Text = "↗  " + help.Text,
                    Dock = DockStyle.Fill,
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleRight,
                    RightToLeft = RightToLeft.Yes,
                    LinkColor = Accent,
                    ActiveLinkColor = Color.FromArgb(29, 78, 216),
                    VisitedLinkColor = Accent,
                    Font = new Font("Tahoma", 10.4f, FontStyle.Bold),
                    BackColor = Color.Transparent,
                    Cursor = Cursors.Hand,
                    Margin = Padding.Empty,
                    Padding = new Padding(0, 2, 0, 2),
                    TabStop = true
                };
                link.LinkClicked += (_, _) => Show(
                    helpOwner,
                    help.HelpTitle,
                    help.HelpMessage,
                    AppDialogKind.Information,
                    "بستن");

                table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
                table.Controls.Add(link, 0, table.RowCount++);
            }
        }

        return table;
    }

    private static void PaintSoftBorder(Control control, int radius, Color color)
    {
        control.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius);
            using var pen = new Pen(color, 1f);
            e.Graphics.DrawPath(pen, path);
        };
    }

    private static Button MakeButton(string text, Color back, Color fore, bool primary)
    {
        var button = new Button
        {
            Text = text,
            Width = primary ? 146 : 122,
            Height = 44,
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Font = new Font("Tahoma", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(8, 0, 0, 0),
            TabStop = true,
            TextAlign = ContentAlignment.MiddleCenter
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Blend(back, Color.White, primary ? 0.10 : 0.28);
        button.FlatAppearance.MouseDownBackColor = Blend(back, Color.Black, primary ? 0.10 : 0.05);
        Round(button, 10);
        return button;
    }

    private static (Color Tone, Color Soft, string Glyph) Palette(AppDialogKind kind) => kind switch
    {
        AppDialogKind.Error => (Color.FromArgb(211, 61, 70), Color.FromArgb(255, 236, 238), "!"),
        AppDialogKind.Warning => (Color.FromArgb(218, 139, 29), Color.FromArgb(255, 245, 225), "!"),
        AppDialogKind.Success => (Color.FromArgb(15, 145, 104), Color.FromArgb(230, 248, 240), "✓"),
        _ => (Accent, Color.FromArgb(235, 241, 255), "i")
    };

    private static Color Blend(Color a, Color b, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(
            (int)(a.R + (b.R - a.R) * amount),
            (int)(a.G + (b.G - a.G) * amount),
            (int)(a.B + (b.B - a.B) * amount));
    }

    private static void Round(Control control, int radius)
    {
        void Apply()
        {
            if (control.Width <= 0 || control.Height <= 0) return;
            using var path = RoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius);
            var old = control.Region;
            control.Region = new Region(path);
            old?.Dispose();
        }
        control.SizeChanged += (_, _) => Apply();
        Apply();
    }

    private static GraphicsPath RoundedPath(Rectangle bounds, int radius)
    {
        int d = Math.Max(2, radius * 2);
        int right = bounds.Right - 1;
        int bottom = bounds.Bottom - 1;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(right - d, bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void PaintBorder(Control control, int radius)
    {
        control.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = RoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius);
            using var pen = new Pen(Border, 1.2f);
            e.Graphics.DrawPath(pen, path);
        };
    }

    private sealed class DimOverlayForm : Form
    {
        public DimOverlayForm(Form owner)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = owner.Bounds;
            BackColor = Color.Black;
            Opacity = 0.48;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int WsExNoActivate = 0x08000000;
                var cp = base.CreateParams;
                cp.ExStyle |= WsExNoActivate;
                return cp;
            }
        }
    }

    private sealed class ShadowDialogForm : Form
    {
        private const int CsDropShadow = 0x00020000;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= CsDropShadow;
                return cp;
            }
        }
    }
}
