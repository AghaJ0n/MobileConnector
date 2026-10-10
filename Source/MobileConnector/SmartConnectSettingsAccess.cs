using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// Adds a direct Settings entry to the Smart Connect home screen and keeps the
/// simple view independent from Advanced mode.
/// </summary>
internal sealed class SmartConnectSettingsAccess : IDisposable
{
    private readonly Form _owner;
    private Button? _button;
    private bool _disposed;

    private SmartConnectSettingsAccess(Form owner)
    {
        _owner = owner;
        _owner.Shown += OwnerShown;
        _owner.FormClosed += OwnerClosed;
    }

    public static SmartConnectSettingsAccess Attach(Form owner) => new(owner);

    private void OwnerShown(object? sender, EventArgs e)
    {
        InstallButton();
    }

    private void OwnerClosed(object? sender, FormClosedEventArgs e)
    {
        Dispose();
    }

    private void InstallButton()
    {
        if (_disposed || _owner.IsDisposed || _button is not null) return;

        var headerGrid = EnumerateControls(_owner)
            .OfType<TableLayoutPanel>()
            .FirstOrDefault(grid => grid.Controls.OfType<Label>()
                .Any(label => label.Text.Equals("MOBILE CONNECTOR", StringComparison.OrdinalIgnoreCase)));
        if (headerGrid is null) return;

        if (headerGrid.Controls.OfType<Button>().Any(button => button.Name == "SmartConnectSettingsButton")) return;

        headerGrid.SuspendLayout();
        try
        {
            headerGrid.ColumnCount = 3;
            headerGrid.ColumnStyles.Clear();
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
            headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15));

            _button = new Button
            {
                Name = "SmartConnectSettingsButton",
                Text = "⚙  تنظیمات",
                Dock = DockStyle.Fill,
                Margin = new Padding(8, 18, 0, 18),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(31, 55, 84),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                TabStop = true,
                RightToLeft = RightToLeft.Yes
            };
            _button.FlatAppearance.BorderSize = 1;
            _button.FlatAppearance.BorderColor = Color.FromArgb(64, 88, 116);
            _button.FlatAppearance.MouseOverBackColor = Color.FromArgb(42, 70, 103);
            _button.FlatAppearance.MouseDownBackColor = Color.FromArgb(50, 79, 113);
            _button.Click += SettingsClicked;
            headerGrid.Controls.Add(_button, 2, 0);
        }
        finally
        {
            headerGrid.ResumeLayout(true);
        }
    }

    private void SettingsClicked(object? sender, EventArgs e)
    {
        if (_disposed || _owner.IsDisposed) return;
        if (ShowSettingsDialog(_owner))
            ReloadOwnerSettings();
    }

    private void ReloadOwnerSettings()
    {
        try
        {
            var field = _owner.GetType().GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.FieldType == typeof(AppSettings))
                field.SetValue(_owner, AppSettingsStore.Load());
        }
        catch
        {
            // Settings are persisted even if a future form implementation renames the cache field.
        }
    }

    private static bool ShowSettingsDialog(IWin32Window owner)
    {
        var settings = AppSettingsStore.Load();
        var pref = settings.Scrcpy;

        using var dialog = new Form
        {
            Text = "MobileConnector | تنظیمات",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(900, 650),
            Font = new Font("Segoe UI", 10f),
            BackColor = Color.FromArgb(246, 248, 252),
            ForeColor = Color.FromArgb(20, 32, 49),
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = true
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(24, 20, 24, 18),
            Margin = Padding.Empty,
            BackColor = dialog.BackColor,
            RightToLeft = RightToLeft.Yes
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        header.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "تنظیمات",
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            ForeColor = Color.FromArgb(20, 32, 49),
            RightToLeft = RightToLeft.Yes
        }, 0, 0);
        header.Controls.Add(Hint("حالت خودکار برای روانی، پایداری و تأخیر کم طراحی شده است؛ حالت دستی برای کنترل کامل در دسترس می‌ماند."), 0, 1);
        root.Controls.Add(header, 0, 0);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes,
            BackColor = dialog.BackColor
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var behavior = Card();
        behavior.Margin = new Padding(6, 0, 0, 0);
        var behaviorLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
        behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        behaviorLayout.Controls.Add(Heading("رفتار اتصال و نمایش"), 0, 0);

        var profileArea = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty, RightToLeft = RightToLeft.Yes };
        profileArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        profileArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        profileArea.Controls.Add(Hint("کنترل موس و کیبورد"), 0, 0);
        var profile = Choice(new[] { "معمولی", "پیشنهادی", "دسکتاپ" });
        profile.SelectedIndex = pref.ControlProfile switch { "Normal" => 0, "Desktop" => 2, _ => 1 };
        profileArea.Controls.Add(profile, 0, 1);
        behaviorLayout.Controls.Add(profileArea, 0, 1);

        var fitArea = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty, RightToLeft = RightToLeft.Yes };
        fitArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        fitArea.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        fitArea.Controls.Add(Hint("نحوه نمایش تمام‌صفحه"), 0, 0);
        var displayFit = Choice(new[]
        {
            "حفظ کامل تصویر",
            "پر کردن صفحه — پیشنهادی",
            "کشیده روی کل صفحه"
        });
        displayFit.SelectedIndex = pref.DisplayFit switch { "Fill" => 1, "Stretch" => 2, _ => 0 };
        fitArea.Controls.Add(displayFit, 0, 1);
        behaviorLayout.Controls.Add(fitArea, 0, 2);

        var options = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = false,
            Margin = Padding.Empty,
            Padding = new Padding(0, 6, 0, 0),
            RightToLeft = RightToLeft.Yes
        };
        var fullscreen = Option("شروع تمام‌صفحه", pref.Fullscreen);
        var turnOff = Option("صفحه گوشی هنگام شروع اتصال خاموش شود", pref.TurnScreenOff);
        var stayAwake = Option("گوشی هنگام اتصال بیدار بماند", pref.StayAwake);
        var noAudio = Option("صدا منتقل نشود", pref.NoAudio);
        var autoReconnect = Option("اتصال مجدد خودکار", settings.AutoReconnect);
        options.Controls.Add(fullscreen);
        options.Controls.Add(turnOff);
        options.Controls.Add(autoReconnect);
        options.Controls.Add(stayAwake);
        options.Controls.Add(noAudio);
        behaviorLayout.Controls.Add(options, 0, 3);
        behavior.Controls.Add(behaviorLayout);
        content.Controls.Add(behavior, 0, 0);

        var quality = Card();
        quality.Margin = new Padding(0, 0, 6, 0);
        var qualityLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 7,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.Yes
        };
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        qualityLayout.Controls.Add(Heading("کیفیت تصویر"), 0, 0);

        var qualityMode = Choice(new[] { "خودکار — روان و پیشنهادی", "دستی" });
        qualityMode.SelectedIndex = pref.QualityMode == "Manual" ? 1 : 0;
        qualityLayout.Controls.Add(ChoiceField("حالت کیفیت", qualityMode), 0, 1);

        var autoHint = Hint("در حالت خودکار، برنامه در شروع هر اتصال گوشی، USB/Wi‑Fi، تأخیر ارتباط، نمایشگر و توان سیستم را می‌سنجد و تنظیمات امن را خودش انتخاب می‌کند.");
        autoHint.Padding = new Padding(8, 0, 8, 0);
        qualityLayout.Controls.Add(autoHint, 0, 2);

        var maxSize = Number(0, 4096, Math.Clamp(pref.MaxSize, 0, 4096), 160);
        var bitrate = Number(1, 50, Math.Clamp(pref.VideoBitRateMbps, 1, 50), 1);
        var fps = Number(15, 120, Math.Clamp(pref.MaxFps, 15, 120), 5);
        qualityLayout.Controls.Add(NumberField("حداکثر اندازه تصویر — صفر یعنی پیش‌فرض", maxSize), 0, 3);
        qualityLayout.Controls.Add(NumberField("Bitrate تصویر (Mbps)", bitrate), 0, 4);
        qualityLayout.Controls.Add(NumberField("حداکثر FPS", fps), 0, 5);

        string[] modifierLabels = { "Right Ctrl", "Left Ctrl", "Right Alt", "Left Alt", "Right Windows", "Left Windows" };
        string[] modifierValues = { "rctrl", "lctrl", "ralt", "lalt", "rsuper", "lsuper" };
        var modifier = Choice(modifierLabels);
        int modifierIndex = Array.FindIndex(modifierValues, value => value.Equals(pref.ShortcutModifier, StringComparison.OrdinalIgnoreCase));
        modifier.SelectedIndex = modifierIndex >= 0 ? modifierIndex : 0;
        qualityLayout.Controls.Add(ChoiceField("کلید میانبر scrcpy", modifier), 0, 6);

        void RefreshQualityMode()
        {
            bool manual = qualityMode.SelectedIndex == 1;
            foreach (var input in new[] { maxSize, bitrate, fps })
            {
                input.Enabled = manual;
                input.BackColor = manual ? Color.White : Color.FromArgb(238, 242, 247);
            }
            autoHint.ForeColor = manual ? Color.FromArgb(130, 140, 155) : Color.FromArgb(16, 122, 92);
            autoHint.Text = manual
                ? "حالت دستی فعال است؛ مقادیر زیر مستقیماً روی اتصال بعدی اعمال می‌شوند."
                : "حالت خودکار فعال است؛ مقادیر دستی قفل‌اند و در شروع هر اتصال بهترین تنظیم پایدار و روان دوباره محاسبه می‌شود.";
        }

        qualityMode.SelectedIndexChanged += (_, _) => RefreshQualityMode();
        RefreshQualityMode();
        quality.Controls.Add(qualityLayout);
        content.Controls.Add(quality, 1, 0);

        root.Controls.Add(content, 0, 1);

        var save = ActionButton("ذخیره", true);
        var safeAuto = ActionButton("بازگشت به خودکار", false);
        safeAuto.Width = 155;
        var cancel = ActionButton("انصراف", false);
        cancel.DialogResult = DialogResult.Cancel;

        safeAuto.Click += (_, _) =>
        {
            qualityMode.SelectedIndex = 0;
            profile.SelectedIndex = 1;
            modifier.SelectedIndex = 0;
            autoReconnect.Checked = true;
            RefreshQualityMode();
        };

        save.Click += (_, _) =>
        {
            pref.QualityMode = qualityMode.SelectedIndex == 1 ? "Manual" : "Auto";
            pref.DisplayFit = displayFit.SelectedIndex switch { 1 => "Fill", 2 => "Stretch", _ => "Preserve" };

            // Manual values are preserved separately. Auto never consumes user-edited values.
            if (pref.QualityMode == "Manual")
            {
                pref.MaxSize = Decimal.ToInt32(maxSize.Value);
                pref.VideoBitRateMbps = Decimal.ToInt32(bitrate.Value);
                pref.MaxFps = Decimal.ToInt32(fps.Value);
            }

            pref.Fullscreen = fullscreen.Checked;
            pref.TurnScreenOff = turnOff.Checked;
            pref.StayAwake = stayAwake.Checked;
            pref.NoAudio = noAudio.Checked;
            pref.ControlProfile = profile.SelectedIndex switch { 0 => "Normal", 2 => "Desktop", _ => "Professional" };
            pref.ShortcutModifier = modifierValues[Math.Max(0, modifier.SelectedIndex)];
            settings.AutoReconnect = autoReconnect.Checked;
            pref.Normalize();
            AppSettingsStore.Save(settings);
            dialog.DialogResult = DialogResult.OK;
        };

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            RightToLeft = RightToLeft.No
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        footer.Controls.Add(Hint("پر کردن صفحه بخشی از لبه‌های تصویر را بدون کشیدگی Crop می‌کند."), 0, 0);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = new Padding(0, 10, 0, 0)
        };
        actions.Controls.Add(save);
        actions.Controls.Add(safeAuto);
        actions.Controls.Add(cancel);
        footer.Controls.Add(actions, 1, 0);
        root.Controls.Add(footer, 0, 2);

        dialog.Controls.Add(root);
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(owner) == DialogResult.OK;
    }

    private static Panel Card() => new()
    {
        Dock = DockStyle.Fill,
        BackColor = Color.White,
        Padding = new Padding(18),
        BorderStyle = BorderStyle.FixedSingle
    };

    private static Label Heading(string text) => new()
    {
        Dock = DockStyle.Fill,
        Text = text,
        TextAlign = ContentAlignment.MiddleRight,
        Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
        ForeColor = Color.FromArgb(20, 32, 49),
        RightToLeft = RightToLeft.Yes
    };

    private static Label Hint(string text) => new()
    {
        Dock = DockStyle.Fill,
        Text = text,
        TextAlign = ContentAlignment.MiddleRight,
        Font = new Font("Segoe UI", 9f),
        ForeColor = Color.FromArgb(103, 116, 135),
        RightToLeft = RightToLeft.Yes,
        AutoEllipsis = true
    };

    private static CheckBox Option(string text, bool value) => new()
    {
        Text = text,
        Checked = value,
        AutoSize = true,
        Font = new Font("Segoe UI", 9.5f),
        ForeColor = Color.FromArgb(20, 32, 49),
        RightToLeft = RightToLeft.Yes,
        Margin = new Padding(6, 4, 6, 4)
    };

    private static NumericUpDown Number(int min, int max, int value, int increment) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = value,
        Increment = increment,
        Dock = DockStyle.Fill,
        TextAlign = HorizontalAlignment.Left,
        RightToLeft = RightToLeft.No,
        Font = new Font("Segoe UI", 10f)
    };

    private static ComboBox Choice(IEnumerable<string> values)
    {
        var combo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(20, 32, 49),
            Font = new Font("Segoe UI", 10f),
            RightToLeft = RightToLeft.No
        };
        combo.Items.AddRange(values.Cast<object>().ToArray());
        return combo;
    }

    private static Control NumberField(string label, NumericUpDown input)
    {
        var panel = FieldShell(label);
        panel.Controls.Add(input, 0, 1);
        return panel;
    }

    private static Control ChoiceField(string label, ComboBox input)
    {
        var panel = FieldShell(label);
        panel.Controls.Add(input, 0, 1);
        return panel;
    }

    private static TableLayoutPanel FieldShell(string label)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Margin = new Padding(0, 3, 0, 3),
            RightToLeft = RightToLeft.Yes
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(Hint(label), 0, 0);
        return panel;
    }

    private static Button ActionButton(string text, bool primary)
    {
        var button = new Button
        {
            Text = text,
            Width = 120,
            Height = 38,
            Margin = new Padding(6, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            BackColor = primary ? Color.FromArgb(37, 99, 235) : Color.White,
            ForeColor = primary ? Color.White : Color.FromArgb(37, 99, 235)
        };
        button.FlatAppearance.BorderColor = primary ? Color.FromArgb(37, 99, 235) : Color.FromArgb(205, 215, 229);
        button.FlatAppearance.BorderSize = 1;
        return button;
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
        _owner.Shown -= OwnerShown;
        _owner.FormClosed -= OwnerClosed;
        if (_button is not null) _button.Click -= SettingsClicked;
    }
}
