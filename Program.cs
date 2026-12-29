using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace NetTray
{
    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [STAThread]
        static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--self-test", StringComparison.OrdinalIgnoreCase))
                    {
                        return RunSelfTest(null);
                    }
                    if (args[i].StartsWith("--self-test=", StringComparison.OrdinalIgnoreCase))
                    {
                        string outPath = args[i].Substring("--self-test=".Length).Trim('"');
                        return RunSelfTest(outPath);
                    }
                }
            }

            EnableDpiAwareness();

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Global\NetTray_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "NetTray уже запущен и находится в системном трее.",
                        "NetTray",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return 0;
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    string msg = e.Exception != null ? e.Exception.Message : "Неизвестная ошибка";
                    MessageBox.Show(
                        "Произошла ошибка в интерфейсе NetTray:\r\n\r\n" + msg,
                        "NetTray — Ошибка",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                };

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApplicationContext());
            }
            return 0;
        }

        private static void EnableDpiAwareness()
        {
            try
            {
                SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                try
                {
                    SetProcessDPIAware();
                }
                catch
                {
                }
            }
        }

        private static int RunSelfTest(string outputPath)
        {
            StringBuilder log = new StringBuilder();
            int passed = 0;
            int failed = 0;

            Action<string, bool, string> check = delegate(string name, bool condition, string detail)
            {
                if (condition)
                {
                    passed++;
                    log.AppendLine(string.Format("[PASS] {0}{1}", name, string.IsNullOrEmpty(detail) ? "" : " — " + detail));
                }
                else
                {
                    failed++;
                    log.AppendLine(string.Format("[FAIL] {0}{1}", name, string.IsNullOrEmpty(detail) ? "" : " — " + detail));
                }
            };

            try
            {
                log.AppendLine("=== NetTray Self-Test ===");
                log.AppendLine("Timestamp: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                log.AppendLine();

                // 1. IPv4 / CIDR / Mask validation
                check("IsValidIpv4 valid", IpHelpers.IsValidIpv4("192.168.100.87"), null);
                check("IsValidIpv4 invalid octet", !IpHelpers.IsValidIpv4("192.168.300.1"), null);
                check("IsValidIpv4 shorthand rejected", !IpHelpers.IsValidIpv4("10.1"), null);

                string mask;
                check("CIDR /24", IpHelpers.TryParseMaskOrCidr("/24", out mask) && mask == "255.255.255.0", mask);
                check("CIDR 23", IpHelpers.TryParseMaskOrCidr("23", out mask) && mask == "255.255.254.0", mask);
                check("Dotted mask valid", IpHelpers.TryParseMaskOrCidr("255.255.252.0", out mask) && mask == "255.255.252.0", mask);
                check("Dotted mask non-contiguous rejected", !IpHelpers.TryParseMaskOrCidr("255.0.255.0", out mask), null);
                check("MaskToCidr 255.255.254.0", IpHelpers.MaskToCidr("255.255.254.0") == 23, null);

                List<ExtraIpEntry> extras;
                string extraErr;
                bool extraOk = IpHelpers.ParseExtraAddressesText("10.0.0.2/24\r\n172.16.5.10 255.255.255.0", out extras, out extraErr);
                check("ParseExtraAddressesText", extraOk && extras.Count == 2 && extras[0].Mask == "255.255.255.0", extraErr);

                // 2. JSON round-trip with Cyrillic names
                string tempConfig = Path.Combine(Path.GetTempPath(), "nettray_selftest_" + Guid.NewGuid().ToString("N") + ".json");
                try
                {
                    AppConfig srcCfg = new AppConfig();
                    srcCfg.ShowVirtualAdapters = true;
                    srcCfg.ShowNotifications = false;
                    NetworkProfile p1 = new NetworkProfile();
                    p1.Name = "Офис — Статика";
                    p1.TargetAdapterName = "Ethernet";
                    p1.UseDhcp = false;
                    p1.IpAddress = "192.168.10.50";
                    p1.SubnetMask = "255.255.255.0";
                    p1.Gateway = "192.168.10.1";
                    p1.ExtraAddresses.Add(new ExtraIpEntry("10.10.0.2", "255.255.255.0"));
                    p1.DnsMode = "static";
                    p1.DnsPrimary = "1.1.1.1";
                    p1.DnsSecondary = "8.8.8.8";
                    p1.InterfaceMetric = 15;
                    srcCfg.Profiles.Add(p1);

                    ConfigStore.Save(srcCfg, tempConfig);
                    AppConfig loaded = ConfigStore.Load(tempConfig);
                    check("JSON round-trip count", loaded.Profiles.Count == 1, null);
                    check("JSON round-trip Cyrillic name", loaded.Profiles.Count == 1 && loaded.Profiles[0].Name == "Офис — Статика", null);
                    check("JSON round-trip extra IP", loaded.Profiles.Count == 1 && loaded.Profiles[0].ExtraAddresses.Count == 1 && loaded.Profiles[0].ExtraAddresses[0].Address == "10.10.0.2", null);
                    check("JSON round-trip metric", loaded.Profiles.Count == 1 && loaded.Profiles[0].InterfaceMetric == 15, null);
                }
                finally
                {
                    if (File.Exists(tempConfig))
                    {
                        File.Delete(tempConfig);
                    }
                }

                // 3. Dry-run netsh command generation
                AdapterInfo fakeAdapter = new AdapterInfo();
                fakeAdapter.InterfaceIndex = 8;
                fakeAdapter.Name = "Ethernet";
                fakeAdapter.IsEnabled = true;

                NetworkProfile dhcpProf = new NetworkProfile();
                dhcpProf.UseDhcp = true;
                dhcpProf.DnsMode = "dhcp";
                List<NetshCommand> dhcpCmds = NetworkService.BuildApplyCommands(fakeAdapter, dhcpProf);
                check("BuildApplyCommands DHCP count", dhcpCmds.Count == 2, null);
                check("BuildApplyCommands DHCP address", dhcpCmds[0].Arguments == "interface ipv4 set address name=8 source=dhcp" && dhcpCmds[0].AllowAlreadyDhcp, dhcpCmds[0].ToString());
                check("BuildApplyCommands DHCP dns", dhcpCmds[1].Arguments == "interface ipv4 set dnsservers name=8 source=dhcp" && dhcpCmds[1].AllowAlreadyDhcp, dhcpCmds[1].ToString());

                NetworkProfile staticProf = new NetworkProfile();
                staticProf.UseDhcp = false;
                staticProf.IpAddress = "192.168.1.10";
                staticProf.SubnetMask = "255.255.255.0";
                staticProf.Gateway = "192.168.1.1";
                staticProf.ExtraAddresses.Add(new ExtraIpEntry("10.0.0.5", "255.255.255.0"));
                staticProf.DnsMode = "static";
                staticProf.DnsPrimary = "8.8.8.8";
                staticProf.DnsSecondary = "1.1.1.1";
                staticProf.InterfaceMetric = 10;
                List<NetshCommand> staticCmds = NetworkService.BuildApplyCommands(fakeAdapter, staticProf);
                check("BuildApplyCommands Static+GW+Extra+DNS+Metric count", staticCmds.Count == 5, staticCmds.Count.ToString());
                check("BuildApplyCommands Static primary", staticCmds[0].Arguments == "interface ipv4 set address name=8 source=static address=192.168.1.10 mask=255.255.255.0 gateway=192.168.1.1", staticCmds[0].ToString());
                check("BuildApplyCommands Static extra", staticCmds[1].Arguments == "interface ipv4 add address name=8 address=10.0.0.5 mask=255.255.255.0", staticCmds[1].ToString());
                check("BuildApplyCommands Static dns1", staticCmds[2].Arguments == "interface ipv4 set dnsservers name=8 source=static address=8.8.8.8 register=primary validate=no", staticCmds[2].ToString());
                check("BuildApplyCommands Static dns2", staticCmds[3].Arguments == "interface ipv4 add dnsservers name=8 address=1.1.1.1 index=2 validate=no", staticCmds[3].ToString());
                check("BuildApplyCommands Static metric", staticCmds[4].Arguments == "interface ipv4 set interface 8 metric=10", staticCmds[4].ToString());

                NetworkProfile noGwProf = new NetworkProfile();
                noGwProf.UseDhcp = false;
                noGwProf.IpAddress = "192.168.88.2";
                noGwProf.SubnetMask = "255.255.255.0";
                noGwProf.Gateway = "";
                noGwProf.DnsMode = "dhcp"; // Should safely fall back to none on static IP
                List<NetshCommand> noGwCmds = NetworkService.BuildApplyCommands(fakeAdapter, noGwProf);
                check("BuildApplyCommands Static-NoGW", noGwCmds[0].Arguments == "interface ipv4 set address name=8 source=static address=192.168.88.2 mask=255.255.255.0 gateway=none", noGwCmds[0].ToString());
                check("BuildApplyCommands Static-NoDNS fallback", noGwCmds[1].Arguments == "interface ipv4 set dnsservers name=8 source=static address=none validate=no", noGwCmds[1].ToString());

                // 4. Icon creation smoke test
                using (System.Drawing.Icon ic1 = IconHelper.CreateTrayIcon(32, false))
                using (System.Drawing.Icon ic2 = IconHelper.CreateTrayIcon(32, true))
                {
                    check("IconHelper creates idle & busy icons", ic1.Width == 32 && ic2.Width == 32, null);
                }

                // 5. Live read-only adapter enumeration
                List<AdapterInfo> physicalAdapters = NetworkService.GetAdapters(false);
                List<AdapterInfo> allAdapters = NetworkService.GetAdapters(true);
                check("Live physical adapters detected", physicalAdapters.Count >= 1, string.Format("physical={0}, total={1}", physicalAdapters.Count, allAdapters.Count));

                log.AppendLine();
                log.AppendLine("Detected Physical Adapters:");
                for (int i = 0; i < physicalAdapters.Count; i++)
                {
                    AdapterInfo a = physicalAdapters[i];
                    log.AppendLine(string.Format("  - [{0}] {1} ({2}) | StaticDNS={3} | {4}",
                        a.InterfaceIndex, a.Name, a.Description, a.HasStaticDns, a.GetDetailsSummary()));

                    NetworkProfile snap = NetworkService.CreateProfileFromAdapter(a, "Snapshot " + a.Name, true);
                    bool matched = NetworkService.IsProfileActiveOnAdapter(a, snap);
                    check("Snapshot matches live adapter: " + a.Name, matched, snap.GetShortSummary());
                }

                // 6. Real WinForms UI lifecycle & threading checks
                log.AppendLine();
                log.AppendLine("UI Lifecycle & Threading Checks:");
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                int uiThreadId = Thread.CurrentThread.ManagedThreadId;
                using (TrayApplicationContext testCtx = new TrayApplicationContext(true))
                {
                    // Test menu rebuild (twice to also exercise ClearAndDisposeMenuItems)
                    testCtx.RebuildContextMenu();
                    int firstCount = testCtx.MenuItemCount;
                    testCtx.Config.Profiles.Add(staticProf);
                    testCtx.RebuildContextMenu();
                    int secondCount = testCtx.MenuItemCount;
                    check("Tray menu rebuild", firstCount > 0 && secondCount > 0, string.Format("items={0}->{1}", firstCount, secondCount));

                    // Verify quick-toggle submenu and per-adapter disable/enable items
                    ToolStripMenuItem quickToggleMenu = null;
                    int adapterToggleButtonsFound = 0;
                    for (int i = 0; i < testCtx.ContextMenu.Items.Count; i++)
                    {
                        ToolStripMenuItem topItem = testCtx.ContextMenu.Items[i] as ToolStripMenuItem;
                        if (topItem == null)
                        {
                            continue;
                        }
                        if (topItem.Text == "Вкл / Выкл сетевые карты")
                        {
                            quickToggleMenu = topItem;
                            continue;
                        }
                        for (int j = 0; j < topItem.DropDownItems.Count; j++)
                        {
                            string subText = topItem.DropDownItems[j].Text;
                            if (subText == "Выключить карту" || subText == "Включить карту")
                            {
                                adapterToggleButtonsFound++;
                                break;
                            }
                        }
                    }
                    check("Quick-toggle menu exists with all adapters",
                        quickToggleMenu != null && quickToggleMenu.DropDownItems.Count >= physicalAdapters.Count,
                        quickToggleMenu != null ? quickToggleMenu.DropDownItems.Count.ToString() : "missing");
                    check("Per-adapter menu has enable/disable item",
                        adapterToggleButtonsFound >= physicalAdapters.Count,
                        string.Format("found={0}, physical={1}", adapterToggleButtonsFound, physicalAdapters.Count));

                    // Test PostToUi marshaling from ThreadPool worker to UI thread
                    bool marshaledOk = false;
                    bool callbackRan = false;
                    int callbackThreadId = -1;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        testCtx.PostToUi(delegate
                        {
                            callbackThreadId = Thread.CurrentThread.ManagedThreadId;
                            callbackRan = true;
                        });
                    });
                    DateTime deadline = DateTime.UtcNow.AddSeconds(2);
                    while (!callbackRan && DateTime.UtcNow < deadline)
                    {
                        Application.DoEvents();
                        Thread.Sleep(15);
                    }
                    marshaledOk = callbackRan && callbackThreadId == uiThreadId;
                    check("PostToUi marshals to UI thread", marshaledOk, string.Format("ui={0}, cb={1}, ran={2}", uiThreadId, callbackThreadId, callbackRan));

                    // Test ManagerForm show / resize / minimize / restore / close
                    using (ManagerForm mgr = new ManagerForm(testCtx))
                    {
                        mgr.Show();
                        Application.DoEvents();
                        mgr.Size = mgr.MinimumSize;
                        Application.DoEvents();
                        mgr.WindowState = FormWindowState.Minimized;
                        Application.DoEvents();
                        mgr.WindowState = FormWindowState.Normal;
                        Application.DoEvents();
                        mgr.Close();
                    }
                    check("ManagerForm show/resize/min/restore/close", true, null);

                    // Test ProfileEditorForm (new + edit static)
                    AdapterInfo sampleAdapter = physicalAdapters.Count > 0 ? physicalAdapters[0] : fakeAdapter;
                    using (ProfileEditorForm edNew = new ProfileEditorForm(null, allAdapters, sampleAdapter, true))
                    {
                        edNew.Show();
                        Application.DoEvents();
                        edNew.Close();
                    }
                    using (ProfileEditorForm edEdit = new ProfileEditorForm(staticProf, allAdapters, null, false))
                    {
                        edEdit.Show();
                        Application.DoEvents();
                        edEdit.Close();
                    }
                    check("ProfileEditorForm new/edit show/close", true, null);

                    // Test QuickSaveForm
                    using (QuickSaveForm qs = new QuickSaveForm(sampleAdapter))
                    {
                        qs.Show();
                        Application.DoEvents();
                        qs.Close();
                    }
                    check("QuickSaveForm show/close", true, null);
                }
                check("TrayApplicationContext(true) disposed cleanly", true, null);

                log.AppendLine();
                log.AppendLine(string.Format("Summary: PASSED={0}, FAILED={1}", passed, failed));
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[EXCEPTION] " + ex.ToString());
            }

            string report = log.ToString();
            if (!string.IsNullOrEmpty(outputPath))
            {
                try
                {
                    File.WriteAllText(outputPath, report, new UTF8Encoding(false));
                }
                catch
                {
                }
            }
            return failed == 0 ? 0 : 1;
        }
    }
}
