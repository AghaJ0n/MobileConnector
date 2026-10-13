using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// Adds a direct Settings entry to the Smart Connect home screen and keeps the
/// simple view independent from Advanced mode. The 4.8.20 Settings layout is
/// implemented directly here so it does not rely on post-render polish layers.
/// </summary>
internal sealed class SmartConnectSettingsAccess : IDisposable
{
    private static readonly Color Surface = Color.FromArgb(244, 247, 252);
    private static readonly Color Ink = Color.FromArgb(20, 32, 49);
    private static readonly Color Muted = Color.FromArgb(104, 118, 139);
    private static readonly Color Border = Color.FromArgb(220, 227, 238);
    private static readonly Color Blue = Color.FromArgb(37, 99, 235);
    private static readonly Color Violet = Color.FromArgb(124, 58, 237);
    private static readonly Color Emerald = Color.FromArgb(5, 150, 105);
    private static readonly Color Amber = Color.FromArgb(217, 119, 6);
    private static readonly Color Cyan = Color.FromArgb(8, 145, 178);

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

    private void OwnerShown(object? sender, EventArgs e) => InstallButton();

    private void OwnerClosed(object? sender, FormClosedEventArgs e) => Dispose();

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
        if (ShowSettingsDialog(_owner)) ReloadOwnerSettings();
    }

    private void ReloadOwnerSettings()
    {
        try
        {
            var field = _owner.GetType().GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.FieldType == typeof(AppSettings)) field.SetValue(_owner, AppSettingsStore.Load());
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
            FormBorderStyle = FormBorderStyle.Sizable,
            MaximizeBox = true,
            MinimizeBox = true,
            ShowInTaskbar = false,
            ClientSize = new Size(960, 740),
            MinimumSize = new Size(900, 760),
            Font = new Font("Segoe UI", 10f),
            BackColor = Surface,
            ForeColor = Ink,
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = true,
            AutoScaleMode = AutoScaleMode.Dpi
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(24, 20, 24, 18),
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.No
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));

        root.Controls.Add(CreateDialogHeader(), 0, 0);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.No
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var leftStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0, 0, 6, 0),
            Padding = Padding.Empty,
            BackColor = Surface
        };
        leftStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 154));
        leftStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 10));
        leftStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var rightStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Margin = new Padding(6, 0, 0, 0),
            Padding = Padding.Empty,
            BackColor = Surface
        };
        rightStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 128));
        rightStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
        rightStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 154));
        rightStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
        rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // Quality mode card -------------------------------------------------
        var qualityCard = Card(Blue);
        var qualityLayout = CardLayout(3);
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        qualityLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        qualityLayout.Controls.Add(SectionHeader("کیفیت تصویر", "روانی و پایداری در اولویت هستند", Blue), 0, 0);

        int qualityIndex = pref.QualityMode == "Manual" ? 1 : 0;
        var qualitySegments = SegmentGroup(new[] { "خودکار — پیشنهادی", "دستی" }, qualityIndex, Blue, out var qualityButtons);
        qualityLayout.Controls.Add(qualitySegments, 0, 1);

        var autoHint = Hint(string.Empty);
        autoHint.Padding = new Padding(4, 7, 4, 0);
        qualityLayout.Controls.Add(autoHint, 0, 2);
        qualityCard.Controls.Add(qualityLayout);
        leftStack.Controls.Add(qualityCard, 0, 0);

        // Manual quality card ----------------------------------------------
        var manualCard = Card(Violet);
        var manualLayout = CardLayout(6);
        manualLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        manualLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        manualLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 144));
        manualLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        manualLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        manualLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        manualLayout.Controls.Add(SectionHeader("تنظیمات دستی", "فقط وقتی حالت دستی فعال باشد قابل تغییر است", Violet), 0, 0);

        var manualStateRow = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty };
        var manualState = Badge("قفل توسط خودکار", Color.FromArgb(242, 244, 247), Color.FromArgb(100, 116, 139));
        manualState.Width = 132;
        manualState.Dock = DockStyle.Right;
        manualStateRow.Controls.Add(manualState);
        manualLayout.Controls.Add(manualStateRow, 0, 1);

        // Keep these sources as the single source of truth for validation/save,
        // but render them through the integrated 4.8.20 editors below.
        var maxSize = Number(0, 4096, Math.Clamp(pref.MaxSize, 0, 4096), 160);
        var bitrate = Number(1, 50, Math.Clamp(pref.VideoBitRateMbps, 1, 50), 1);
        var fps = Number(15, 120, Math.Clamp(pref.MaxFps, 15, 120), 5);

        var metrics = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = new Padding(0, 1, 0, 1),
            BackColor = Color.White,
            RightToLeft = RightToLeft.No
        };
        metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        metrics.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333f));
        metrics.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333f));
        metrics.RowStyles.Add(new RowStyle(SizeType.Percent, 33.334f));
        metrics.Controls.Add(ManualMetricRow("حداکثر اندازه تصویر", "۰ = اندازه اصلی گوشی", maxSize), 0, 0);
        metrics.Controls.Add(ManualMetricRow("نرخ بیت تصویر", "واحد: Mbps", bitrate), 0, 1);
        metrics.Controls.Add(ManualMetricRow("حداکثر نرخ فریم", "واحد: FPS", fps), 0, 2);
        manualLayout.Controls.Add(metrics, 0, 2);

        var manualHint = Hint("اگر تصویر یا عملکرد به‌هم ریخت، «بازگشت به خودکار» همه تصمیم‌های کیفیت را دوباره به برنامه می‌سپارد.");
        manualHint.Padding = new Padding(4, 5, 4, 0);
        manualLayout.Controls.Add(manualHint, 0, 3);

        string[] modifierLabels = { "Right Ctrl", "Left Ctrl", "Right Alt", "Left Alt", "Right Windows", "Left Windows" };
        string[] modifierValues = { "rctrl", "lctrl", "ralt", "lalt", "rsuper", "lsuper" };
        var modifier = Choice(modifierLabels);
        int modifierIndex = Array.FindIndex(modifierValues, value => value.Equals(pref.ShortcutModifier, StringComparison.OrdinalIgnoreCase));
        modifier.SelectedIndex = modifierIndex >= 0 ? modifierIndex : 0;
        manualLayout.Controls.Add(ChoiceField("کلید میانبر scrcpy", modifier), 0, 4);

        var safety = new Label
        {
            Dock = DockStyle.Fill,
            Text = "حالت خودکار از مقادیر دستی استفاده نمی‌کند.",
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Emerald,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes,
            Padding = new Padding(4, 0, 4, 0)
        };
        manualLayout.Controls.Add(safety, 0, 5);
        manualCard.Controls.Add(manualLayout);
        leftStack.Controls.Add(manualCard, 0, 2);

        // Control profile card ---------------------------------------------
        var controlCard = Card(Cyan);
        var controlLayout = CardLayout(3);
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        controlLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        controlLayout.Controls.Add(SectionHeader("کنترل موس و کیبورد", "رفتار کنترل را مستقل از کیفیت انتخاب کنید", Cyan), 0, 0);
        int profileIndex = pref.ControlProfile switch { "Normal" => 0, "Desktop" => 2, _ => 1 };
        controlLayout.Controls.Add(SegmentGroup(new[] { "معمولی", "پیشنهادی", "دسکتاپ" }, profileIndex, Cyan, out var profileButtons), 0, 1);
        var profileHint = Hint("«پیشنهادی» برای اکثر گوشی‌ها بهترین تعادل کنترل و سازگاری را دارد.");
        profileHint.Padding = new Padding(4, 4, 4, 0);
        controlLayout.Controls.Add(profileHint, 0, 2);
        controlCard.Controls.Add(controlLayout);
        rightStack.Controls.Add(controlCard, 0, 0);

        // Display fit card --------------------------------------------------
        var displayCard = Card(Amber);
        var displayLayout = CardLayout(3);
        displayLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        displayLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        displayLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        displayLayout.Controls.Add(SectionHeader("نحوه نمایش تصویر", "تمام‌صفحه را به سبک دلخواه نمایش بدهید", Amber), 0, 0);
        int displayIndex = pref.DisplayFit switch { "Fill" => 1, "Stretch" => 2, _ => 0 };
        displayLayout.Controls.Add(SegmentGroup(new[] { "حفظ تصویر", "پر کردن", "کشیده" }, displayIndex, Amber, out var displayButtons), 0, 1);
        var displayHint = Hint(string.Empty);
        displayHint.Padding = new Padding(4, 7, 4, 0);
        displayLayout.Controls.Add(displayHint, 0, 2);
        displayCard.Controls.Add(displayLayout);
        rightStack.Controls.Add(displayCard, 0, 2);

        // Connection behavior card -----------------------------------------
        var behaviorCard = Card(Emerald);
        var behaviorLayout = CardLayout(6);
        behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        for (int i = 1; i < 6; i++) behaviorLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        behaviorLayout.Controls.Add(SectionHeader("رفتار هنگام اتصال", "گزینه‌های روزمره و قابل فهم", Emerald), 0, 0);

        var fullscreen = new ToggleSwitch { Checked = pref.Fullscreen, AccentColor = Emerald };
        var turnOff = new ToggleSwitch { Checked = pref.TurnScreenOff, AccentColor = Emerald };
        var autoReconnect = new ToggleSwitch { Checked = settings.AutoReconnect, AccentColor = Emerald };
        var stayAwake = new ToggleSwitch { Checked = pref.StayAwake, AccentColor = Emerald };
        var noAudio = new ToggleSwitch { Checked = pref.NoAudio, AccentColor = Emerald };

        behaviorLayout.Controls.Add(ToggleRow("شروع تمام‌صفحه", fullscreen), 0, 1);
        behaviorLayout.Controls.Add(ToggleRow("خاموش کردن صفحه گوشی هنگام اتصال", turnOff), 0, 2);
        behaviorLayout.Controls.Add(ToggleRow("اتصال مجدد خودکار", autoReconnect), 0, 3);
        behaviorLayout.Controls.Add(ToggleRow("بیدار ماندن گوشی هنگام اتصال", stayAwake), 0, 4);
        behaviorLayout.Controls.Add(ToggleRow("صدا منتقل نشود", noAudio), 0, 5);
        behaviorCard.Controls.Add(behaviorLayout);
        rightStack.Controls.Add(behaviorCard, 0, 4);

        content.Controls.Add(leftStack, 0, 0);
        content.Controls.Add(rightStack, 1, 0);
        root.Controls.Add(content, 0, 1);

        void RefreshQualityMode()
        {
            bool manual = qualityButtons[1].Checked;
            foreach (var input in new[] { maxSize, bitrate, fps }) input.Enabled = manual;

            modifier.Enabled = true;
            manualState.Text = manual ? "فعال" : "قفل توسط خودکار";
            manualState.BackColor = manual ? Color.FromArgb(237, 250, 245) : Color.FromArgb(242, 244, 247);
            manualState.ForeColor = manual ? Emerald : Color.FromArgb(100, 116, 139);
            manualCard.BorderColor = manual ? Color.FromArgb(196, 181, 253) : Border;
            manualCard.Invalidate();
            autoHint.Text = manual
                ? "حالت دستی فعال است؛ حداکثر اندازه، نرخ بیت و نرخ فریم مستقیماً روی اتصال بعدی اعمال می‌شوند."
                : "خودکار فعال است؛ برنامه در هر اتصال گوشی، USB/Wi‑Fi، تأخیر، نمایشگر و توان سیستم را می‌سنجد و تنظیم روان و پایدار را انتخاب می‌کند.";
            autoHint.ForeColor = manual ? Violet : Emerald;
        }

        void RefreshDisplayHint()
        {
            int selected = SelectedIndex(displayButtons);
            displayHint.Text = selected switch
            {
                1 => "پر کردن — پیشنهادی برای فیلم: بدون کشیدگی، با Crop هوشمند از لبه‌ها برای پر شدن صفحه.",
                2 => "کشیده: تمام صفحه پر می‌شود و چیزی Crop نمی‌شود، اما نسبت تصویر ممکن است کمی تغییر کند.",
                _ => "حفظ تصویر: هیچ بخشی بریده نمی‌شود؛ اگر نسبت گوشی و مانیتور متفاوت باشد ممکن است نوار سیاه ببینید."
            };
            displayHint.ForeColor = selected == 1 ? Emerald : Muted;
        }

        foreach (var button in qualityButtons) button.CheckedChanged += (_, _) => RefreshQualityMode();
        foreach (var button in displayButtons) button.CheckedChanged += (_, _) => RefreshDisplayHint();
        RefreshQualityMode();
        RefreshDisplayHint();

        // Footer ------------------------------------------------------------
        var save = ActionButton("ذخیره تغییرات", true);
        save.Width = 142;
        var safeAuto = ActionButton("بازگشت به خودکار", false);
        safeAuto.Width = 154;
        var cancel = ActionButton("انصراف", false);
        cancel.Width = 108;
        cancel.DialogResult = DialogResult.Cancel;

        safeAuto.Click += (_, _) =>
        {
            qualityButtons[0].Checked = true;
            profileButtons[1].Checked = true;
            autoReconnect.Checked = true;
            RefreshQualityMode();
        };

        save.Click += (_, _) =>
        {
            pref.QualityMode = qualityButtons[1].Checked ? "Manual" : "Auto";
            int fitIndex = SelectedIndex(displayButtons);
            pref.DisplayFit = fitIndex switch { 1 => "Fill", 2 => "Stretch", _ => "Preserve" };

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
            int selectedProfile = SelectedIndex(profileButtons);
            pref.ControlProfile = selectedProfile switch { 0 => "Normal", 2 => "Desktop", _ => "Professional" };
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
            Padding = new Padding(0, 12, 0, 0),
            BackColor = Surface,
            RightToLeft = RightToLeft.No
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        var footerHint = new Label
        {
            Dock = DockStyle.Fill,
            Text = "●  تغییرات از اتصال بعدی اعمال می‌شوند",
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 9f),
            ForeColor = Emerald,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        };
        footer.Controls.Add(footerHint, 0, 0);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = Surface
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

    private static Control CreateDialogHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.No
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));

        var text = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        };
        text.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        text.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        text.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "تنظیمات",
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 17f, FontStyle.Bold),
            ForeColor = Ink,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes
        }, 0, 0);
        text.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "هر بخش مستقل و واضح است؛ حالت خودکار همیشه مسیر امن برای برگشت به بهترین عملکرد است.",
            TextAlign = ContentAlignment.TopRight,
            Font = new Font("Segoe UI", 9.2f),
            ForeColor = Muted,
            BackColor = Surface,
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = true
        }, 0, 1);
        header.Controls.Add(text, 0, 0);

        var version = Badge("نسخه 4.8.20", Color.FromArgb(232, 240, 254), Blue);
        version.Dock = DockStyle.Top;
        version.Height = 30;
        version.Margin = new Padding(0, 5, 0, 0);
        header.Controls.Add(version, 1, 0);
        return header;
    }

    private static ModernCard Card(Color accent) => new()
    {
        Dock = DockStyle.Fill,
        BackColor = Color.White,
        BorderColor = Border,
        AccentColor = accent,
        Radius = 15,
        Padding = new Padding(16),
        Margin = Padding.Empty
    };

    private static TableLayoutPanel CardLayout(int rows) => new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        RowCount = rows,
        Margin = Padding.Empty,
        Padding = Padding.Empty,
        BackColor = Color.White,
        RightToLeft = RightToLeft.Yes
    };

    private static Control SectionHeader(string title, string subtitle, Color accent)
    {
        var host = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.White };
        var bar = new Panel { Dock = DockStyle.Right, Width = 4, BackColor = accent, Margin = Padding.Empty };
        host.Controls.Add(bar);

        var text = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = new Padding(0, 0, 12, 0),
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes
        };
        text.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        text.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        text.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = title,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 11.2f, FontStyle.Bold),
            ForeColor = Ink,
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes
        }, 0, 0);
        text.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = subtitle,
            TextAlign = ContentAlignment.TopRight,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = Muted,
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = true
        }, 0, 1);
        host.Controls.Add(text);
        text.BringToFront();
        return host;
    }

    private static TableLayoutPanel SegmentGroup(string[] labels, int selectedIndex, Color accent, out RadioButton[] buttons)
    {
        var group = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = labels.Length,
            RowCount = 1,
            Margin = new Padding(0, 2, 0, 2),
            Padding = Padding.Empty,
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes
        };
        for (int i = 0; i < labels.Length; i++)
            group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / labels.Length));

        buttons = new RadioButton[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            var radio = new SegmentOption(labels[i], accent)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(i == 0 ? 0 : 3, 0, i == labels.Length - 1 ? 0 : 3, 0),
                Checked = i == selectedIndex,
                TabStop = true
            };
            buttons[i] = radio;
            group.Controls.Add(radio, i, 0);
        }
        return group;
    }

    private static Control ManualMetricRow(string title, string subtitle, NumericUpDown source)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 1, 0, 1),
            Padding = Padding.Empty,
            BackColor = Color.White,
            RightToLeft = RightToLeft.No
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 188));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var editor = new ManualNumericEditor(source)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 4, 4, 4),
            MinimumSize = new Size(168, 38)
        };

        var text = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(4, 3, 2, 3),
            Padding = Padding.Empty,
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes
        };
        text.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
        text.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        text.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = title,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            ForeColor = Ink,
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = false
        }, 0, 0);
        text.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = subtitle,
            TextAlign = ContentAlignment.TopRight,
            Font = new Font("Segoe UI", 8.1f),
            ForeColor = Muted,
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes,
            AutoEllipsis = false
        }, 0, 1);

        row.Controls.Add(editor, 0, 0);
        row.Controls.Add(text, 1, 0);
        return row;
    }

    private static Control ToggleRow(string text, ToggleSwitch toggle)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = new Padding(2, 0, 2, 0),
            BackColor = Color.White,
            RightToLeft = RightToLeft.No
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toggle.Anchor = AnchorStyles.None;
        row.Controls.Add(toggle, 0, 0);
        row.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = text,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 9.2f),
            ForeColor = Ink,
            BackColor = Color.White,
            RightToLeft = RightToLeft.Yes,
            Cursor = Cursors.Hand
        }, 1, 0);
        row.Controls[1].Click += (_, _) => toggle.Checked = !toggle.Checked;
        return row;
    }

    private static Label Hint(string text) => new()
    {
        Dock = DockStyle.Fill,
        Text = text,
        TextAlign = ContentAlignment.TopRight,
        Font = new Font("Segoe UI", 8.8f),
        ForeColor = Muted,
        RightToLeft = RightToLeft.Yes,
        AutoEllipsis = true,
        BackColor = Color.White
    };

    private static Label Badge(string text, Color backColor, Color foreColor)
    {
        var label = new Label
        {
            Text = text,
            Height = 28,
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = backColor,
            ForeColor = foreColor,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            RightToLeft = RightToLeft.Yes,
            Margin = Padding.Empty
        };
        label.Resize += (_, _) => ApplyRoundedRegion(label, 12);
        return label;
    }

    private static NumericUpDown Number(int min, int max, int value, int increment) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = value,
        Increment = increment,
        DecimalPlaces = 0,
        ThousandsSeparator = false,
        TextAlign = HorizontalAlignment.Center,
        RightToLeft = RightToLeft.No,
        Font = new Font("Segoe UI", 10f),
        BorderStyle = BorderStyle.None,
        BackColor = Color.White,
        ForeColor = Ink,
        Visible = false,
        TabStop = false
    };

    private static ComboBox Choice(IEnumerable<string> values)
    {
        var combo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 10f),
            RightToLeft = RightToLeft.No,
            Margin = new Padding(0, 3, 0, 0)
        };
        combo.Items.AddRange(values.Cast<object>().ToArray());
        return combo;
    }

    private static Control ChoiceField(string label, ComboBox input)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 2,
            ColumnCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            RightToLeft = RightToLeft.Yes,
            BackColor = Color.White
        };
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = label,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 8.7f),
            ForeColor = Muted,
            RightToLeft = RightToLeft.Yes,
            BackColor = Color.White
        }, 0, 0);
        panel.Controls.Add(input, 0, 1);
        return panel;
    }

    private static ModernButton ActionButton(string text, bool primary)
    {
        var button = new ModernButton
        {
            Text = text,
            Width = 120,
            Height = 42,
            Margin = new Padding(6, 0, 0, 0),
            Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 9.3f, FontStyle.Bold),
            BackColor = primary ? Blue : Color.White,
            ForeColor = primary ? Color.White : Blue,
            BorderColor = primary ? Blue : Color.FromArgb(203, 213, 225),
            HoverColor = primary ? Color.FromArgb(29, 78, 216) : Color.FromArgb(239, 246, 255),
            Radius = 10
        };
        return button;
    }

    private static int SelectedIndex(RadioButton[] buttons)
    {
        int index = Array.FindIndex(buttons, b => b.Checked);
        return index < 0 ? 0 : index;
    }

    private static void ApplyRoundedRegion(Control control, int radius)
    {
        if (control.Width <= 0 || control.Height <= 0) return;
        using var path = RoundedPath(new Rectangle(0, 0, control.Width, control.Height), radius);
        control.Region?.Dispose();
        control.Region = new Region(path);
    }

    internal static GraphicsPath RoundedPath(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int diameter = Math.Max(2, radius * 2);
        var arc = new Rectangle(rect.X, rect.Y, diameter, diameter);
        path.AddArc(arc, 180, 90);
        arc.X = rect.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = rect.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = rect.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static IEnumerable<Control> EnumerateControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control nested in EnumerateControls(child)) yield return nested;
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

/// <summary>
/// A directly rendered segmented option. Selected state uses fill + checkmark +
/// a clean rounded outline only; there is deliberately no heavy bottom accent.
/// </summary>
internal sealed class SegmentOption : RadioButton
{
    private readonly string _label;
    private readonly Color _accent;
    private bool _hovered;

    public SegmentOption(string label, Color accent)
    {
        _label = label;
        _accent = accent;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Appearance = Appearance.Button;
        AutoCheck = true;
        AutoSize = false;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Text = label;
        TextAlign = ContentAlignment.MiddleCenter;
        Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        Cursor = Cursors.Hand;
        BackColor = Color.White;
        ForeColor = Color.FromArgb(71, 85, 105);
        RightToLeft = RightToLeft.Yes;
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs eventargs)
    {
        base.OnMouseEnter(eventargs);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs eventargs)
    {
        base.OnMouseLeave(eventargs);
        _hovered = false;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width <= 0 || Height <= 0) return;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(0, 0, Width, Height), 9);
        Region?.Dispose();
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 6 || Height < 6) return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        using var path = SmartConnectSettingsAccess.RoundedPath(rect, 9);

        Color fill = Checked
            ? _accent
            : _hovered
                ? Color.FromArgb(237, 242, 250)
                : Color.FromArgb(248, 250, 253);
        using (var brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, path);

        Color border = Checked ? Darken(_accent, 0.78f) : Color.FromArgb(203, 213, 225);
        using (var pen = new Pen(border, Checked ? 1.5f : 1f)) e.Graphics.DrawPath(pen, path);

        string text = Checked ? $"{_label}  ✓" : _label;
        Color textColor = Checked ? Color.White : Color.FromArgb(71, 85, 105);
        TextRenderer.DrawText(
            e.Graphics,
            text,
            Font,
            ClientRectangle,
            textColor,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis |
            TextFormatFlags.RightToLeft |
            TextFormatFlags.NoPrefix);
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
}

/// <summary>
/// Integrated +/- numeric editor used directly by the 4.8.20 manual rows.
/// The backing NumericUpDown remains the source of truth for limits, increments
/// and the Settings save closure; no reflection or post-render replacement is used.
/// </summary>
internal sealed class ManualNumericEditor : UserControl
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

    public ManualNumericEditor(NumericUpDown source)
    {
        _source = source;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        Height = 40;
        MinimumSize = new Size(168, 38);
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
            Margin = new Padding(4, 7, 4, 2),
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
        TabStop = active;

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
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(0, 0, Width, Height), 9);
        Region?.Dispose();
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 4 || Height < 4) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(1, 1, Width - 3, Height - 3), 9);
        using var pen = new Pen(_source.Enabled ? Border : DisabledBorder, _source.Enabled ? 1.35f : 1f);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _source.ValueChanged -= SourceValueChanged;
            _source.EnabledChanged -= SourceEnabledChanged;
            _source.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class ModernCard : Panel
{
    private Color _borderColor = Color.FromArgb(220, 227, 238);

    public Color BorderColor
    {
        get => _borderColor;
        set { _borderColor = value; Invalidate(); }
    }

    public Color AccentColor { get; set; } = Color.FromArgb(37, 99, 235);
    public int Radius { get; set; } = 15;

    public ModernCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        if (Width <= 0 || Height <= 0) return;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(0, 0, Width, Height), Radius);
        Region?.Dispose();
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3)), Radius);
        using var pen = new Pen(BorderColor, 1f);
        e.Graphics.DrawPath(pen, path);
    }
}

internal sealed class ModernButton : Button
{
    private Color _normalColor;
    public Color BorderColor { get; set; } = Color.FromArgb(203, 213, 225);
    public Color HoverColor { get; set; } = Color.FromArgb(239, 246, 255);
    public int Radius { get; set; } = 10;

    public ModernButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        _normalColor = BackColor;
        MouseEnter += (_, _) => { _normalColor = BackColor; BackColor = HoverColor; };
        MouseLeave += (_, _) => BackColor = _normalColor;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width <= 0 || Height <= 0) return;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(0, 0, Width, Height), Radius);
        Region?.Dispose();
        Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        base.OnPaint(pevent);
        pevent.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = SmartConnectSettingsAccess.RoundedPath(new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), Radius);
        using var pen = new Pen(BorderColor, 1f);
        pevent.Graphics.DrawPath(pen, path);
    }
}

internal sealed class ToggleSwitch : CheckBox
{
    public Color AccentColor { get; set; } = Color.FromArgb(5, 150, 105);

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        Size = new Size(46, 24);
        Cursor = Cursors.Hand;
        Text = string.Empty;
        BackColor = Color.White;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(BackColor);
        var track = new Rectangle(1, 2, Math.Max(4, Width - 2), Math.Max(4, Height - 4));
        using var trackPath = SmartConnectSettingsAccess.RoundedPath(track, track.Height / 2);
        using var trackBrush = new SolidBrush(Checked ? AccentColor : Color.FromArgb(203, 213, 225));
        e.Graphics.FillPath(trackBrush, trackPath);

        int diameter = Math.Max(8, Height - 8);
        int x = Checked ? Width - diameter - 4 : 4;
        int y = (Height - diameter) / 2;
        using var knob = new SolidBrush(Color.White);
        e.Graphics.FillEllipse(knob, x, y, diameter, diameter);
    }
}
