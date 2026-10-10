using System;
using System.Linq;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Any(x => x.Equals("--driver-broker-service", StringComparison.OrdinalIgnoreCase)))
        {
            DriverBrokerService.Run();
            return;
        }

        if (args.Any(x => x.Equals("--install-driver-broker", StringComparison.OrdinalIgnoreCase)))
        {
            Environment.ExitCode = DriverBrokerService.InstallOrUpdate();
            return;
        }

        if (args.Any(x => x.Equals("--uninstall-driver-broker", StringComparison.OrdinalIgnoreCase)))
        {
            Environment.ExitCode = DriverBrokerService.Uninstall();
            return;
        }

        ApplicationConfiguration.Initialize();
        var main = new SmartConnectVisualForm
        {
            Text = "MobileConnector 4.8.20 — Smart Connect",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath)
                   ?? System.Drawing.SystemIcons.Application
        };
        SmartConnectWifiFlowV489.Attach(main);
        SettingsBehaviorLayoutFix.Attach(main);
        SmartConnectSettingsAccess.Attach(main);
        SettingsPolishV4818.Attach(main);
        SettingsPolishV4819.Attach(main);
        SettingsPolishV4820.Attach(main);
        GitHubUpdateControllerV4811.Attach(main);
        Application.Run(main);
    }
}