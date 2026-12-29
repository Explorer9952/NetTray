using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace NetTray
{
    public class NetshCommand
    {
        public string Arguments { get; set; }
        public bool AllowAlreadyDhcp { get; set; }

        public NetshCommand(string arguments, bool allowAlreadyDhcp)
        {
            Arguments = arguments ?? string.Empty;
            AllowAlreadyDhcp = allowAlreadyDhcp;
        }

        public override string ToString()
        {
            return "netsh.exe " + Arguments;
        }
    }

    public static class NetworkService
    {
        private const string AutostartTaskName = "NetTray";

        private static readonly string[] VirtualKeywords = new string[]
        {
            "hyper-v", "vethernet", "vmware", "virtualbox", "vbox",
            "tap-windows", "tap-provider", "wireguard", "wintun",
            "zerotier", "tailscale", "radmin", "loopback", "virtual",
            "vpn", "wsl", "hamachi", "npcap", "miniport", "teredo", "isatap"
        };

        private class WmiIpConfig
        {
            public bool DhcpEnabled;
            public List<ExtraIpEntry> IpAddresses;
            public List<string> Gateways;
            public List<string> DnsServers;

            public WmiIpConfig()
            {
                IpAddresses = new List<ExtraIpEntry>();
                Gateways = new List<string>();
                DnsServers = new List<string>();
            }
        }

        public static List<AdapterInfo> GetAdapters(bool includeVirtual)
        {
            List<AdapterInfo> result = new List<AdapterInfo>();
            Dictionary<int, WmiIpConfig> ipConfigs = LoadWmiIpConfigs();
            Dictionary<int, NetworkInterface> managedByIndex = LoadManagedInterfacesByIndex();
            Dictionary<int, int> adminStates = LoadMsftNetAdapterAdminStates();

            try
            {
                string query = "SELECT InterfaceIndex, NetConnectionID, Name, GUID, PhysicalAdapter, NetEnabled, NetConnectionStatus, MACAddress, ConfigManagerErrorCode FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL";
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        AdapterInfo info = new AdapterInfo();
                        info.InterfaceIndex = ConvertToInt(obj["InterfaceIndex"], -1);
                        info.Name = ConvertToString(obj["NetConnectionID"]);
                        info.Description = ConvertToString(obj["Name"]);
                        info.Guid = ConvertToString(obj["GUID"]);
                        info.MacAddress = ConvertToString(obj["MACAddress"]);
                        info.ConnectionStatus = ConvertToInt(obj["NetConnectionStatus"], 0);
                        info.IsConnected = info.ConnectionStatus == 2;

                        int cmErrorCode = ConvertToInt(obj["ConfigManagerErrorCode"], 0);
                        int adminStatus;
                        if (cmErrorCode == 22)
                        {
                            info.IsEnabled = false;
                        }
                        else if (info.InterfaceIndex > 0 && adminStates.TryGetValue(info.InterfaceIndex, out adminStatus))
                        {
                            // MSFT_NetAdapter.InterfaceAdminStatus: 1 = Up (Enabled), 2 = Down (Disabled)
                            info.IsEnabled = (adminStatus != 2);
                        }
                        else if (info.ConnectionStatus == 7)
                        {
                            // Media disconnected means adapter is enabled, just no cable/link
                            info.IsEnabled = true;
                        }
                        else
                        {
                            object netEnabledObj = obj["NetEnabled"];
                            if (netEnabledObj != null)
                            {
                                info.IsEnabled = ConvertToBool(netEnabledObj);
                            }
                            else
                            {
                                info.IsEnabled = info.ConnectionStatus != 0;
                            }
                        }

                        bool physicalFlag = ConvertToBool(obj["PhysicalAdapter"]);
                        info.IsPhysical = physicalFlag && !LooksVirtual(info.Name, info.Description);

                        if (info.InterfaceIndex <= 0 || string.IsNullOrWhiteSpace(info.Name))
                        {
                            continue;
                        }

                        WmiIpConfig wmiCfg;
                        if (ipConfigs.TryGetValue(info.InterfaceIndex, out wmiCfg))
                        {
                            info.DhcpEnabled = wmiCfg.DhcpEnabled;
                            info.IpAddresses.AddRange(wmiCfg.IpAddresses);
                            info.Gateways.AddRange(wmiCfg.Gateways);
                            info.DnsServers.AddRange(wmiCfg.DnsServers);
                        }

                        NetworkInterface ni;
                        if (managedByIndex.TryGetValue(info.InterfaceIndex, out ni))
                        {
                            SupplementFromManagedInterface(info, ni);
                        }

                        info.HasStaticDns = ReadRegistryHasStaticDns(info.Guid);

                        if (includeVirtual || info.IsPhysical)
                        {
                            result.Add(info);
                        }
                    }
                }
            }
            catch
            {
                // Fallback to managed NetworkInterface enumeration if WMI fails
                if (result.Count == 0)
                {
                    foreach (KeyValuePair<int, NetworkInterface> kv in managedByIndex)
                    {
                        NetworkInterface ni = kv.Value;
                        AdapterInfo info = new AdapterInfo();
                        info.InterfaceIndex = kv.Key;
                        info.Name = ni.Name;
                        info.Description = ni.Description;
                        info.Guid = ni.Id;
                        info.IsEnabled = ni.OperationalStatus != OperationalStatus.NotPresent;
                        info.IsConnected = ni.OperationalStatus == OperationalStatus.Up;
                        info.ConnectionStatus = info.IsConnected ? 2 : 7;
                        info.IsPhysical = !LooksVirtual(info.Name, info.Description);
                        SupplementFromManagedInterface(info, ni);
                        info.HasStaticDns = ReadRegistryHasStaticDns(info.Guid);
                        if (includeVirtual || info.IsPhysical)
                        {
                            result.Add(info);
                        }
                    }
                }
            }

            result.Sort(CompareAdapters);
            return result;
        }

        private static int CompareAdapters(AdapterInfo a, AdapterInfo b)
        {
            int rankA = GetAdapterSortRank(a);
            int rankB = GetAdapterSortRank(b);
            if (rankA != rankB)
            {
                return rankA.CompareTo(rankB);
            }
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        }

        private static int GetAdapterSortRank(AdapterInfo a)
        {
            if (a.IsPhysical && a.IsEnabled && a.IsConnected) return 0;
            if (a.IsPhysical && a.IsEnabled) return 1;
            if (a.IsPhysical) return 2;
            if (a.IsEnabled && a.IsConnected) return 3;
            return 4;
        }

        private static bool LooksVirtual(string name, string description)
        {
            string combined = ((name ?? string.Empty) + " " + (description ?? string.Empty)).ToLowerInvariant();
            for (int i = 0; i < VirtualKeywords.Length; i++)
            {
                if (combined.Contains(VirtualKeywords[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static Dictionary<int, WmiIpConfig> LoadWmiIpConfigs()
        {
            Dictionary<int, WmiIpConfig> map = new Dictionary<int, WmiIpConfig>();
            try
            {
                string query = "SELECT InterfaceIndex, DHCPEnabled, IPAddress, IPSubnet, DefaultIPGateway, DNSServerSearchOrder FROM Win32_NetworkAdapterConfiguration";
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        int ifIndex = ConvertToInt(obj["InterfaceIndex"], -1);
                        if (ifIndex <= 0)
                        {
                            continue;
                        }
                        WmiIpConfig cfg = new WmiIpConfig();
                        cfg.DhcpEnabled = ConvertToBool(obj["DHCPEnabled"]);

                        string[] ips = obj["IPAddress"] as string[];
                        string[] masks = obj["IPSubnet"] as string[];
                        if (ips != null)
                        {
                            for (int i = 0; i < ips.Length; i++)
                            {
                                string ip = ips[i];
                                if (!IpHelpers.IsValidIpv4(ip))
                                {
                                    continue;
                                }
                                string mask = (masks != null && i < masks.Length && IpHelpers.IsValidIpv4(masks[i]))
                                    ? masks[i]
                                    : "255.255.255.0";
                                cfg.IpAddresses.Add(new ExtraIpEntry(ip.Trim(), mask.Trim()));
                            }
                        }

                        string[] gws = obj["DefaultIPGateway"] as string[];
                        if (gws != null)
                        {
                            for (int i = 0; i < gws.Length; i++)
                            {
                                if (IpHelpers.IsValidIpv4(gws[i]))
                                {
                                    cfg.Gateways.Add(gws[i].Trim());
                                }
                            }
                        }

                        string[] dns = obj["DNSServerSearchOrder"] as string[];
                        if (dns != null)
                        {
                            for (int i = 0; i < dns.Length; i++)
                            {
                                if (IpHelpers.IsValidIpv4(dns[i]))
                                {
                                    cfg.DnsServers.Add(dns[i].Trim());
                                }
                            }
                        }

                        map[ifIndex] = cfg;
                    }
                }
            }
            catch
            {
            }
            return map;
        }

        private static Dictionary<int, NetworkInterface> LoadManagedInterfacesByIndex()
        {
            Dictionary<int, NetworkInterface> map = new Dictionary<int, NetworkInterface>();
            try
            {
                NetworkInterface[] all = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < all.Length; i++)
                {
                    NetworkInterface ni = all[i];
                    try
                    {
                        IPInterfaceProperties props = ni.GetIPProperties();
                        if (props == null)
                        {
                            continue;
                        }
                        IPv4InterfaceProperties ipv4 = props.GetIPv4Properties();
                        if (ipv4 != null && ipv4.Index > 0)
                        {
                            map[ipv4.Index] = ni;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return map;
        }

        private static void SupplementFromManagedInterface(AdapterInfo info, NetworkInterface ni)
        {
            try
            {
                IPInterfaceProperties props = ni.GetIPProperties();
                if (props == null)
                {
                    return;
                }
                try
                {
                    IPv4InterfaceProperties ipv4 = props.GetIPv4Properties();
                    if (ipv4 != null)
                    {
                        info.DhcpEnabled = ipv4.IsDhcpEnabled;
                        info.InterfaceMetric = ipv4.Index > 0 ? 0 : 0;
                    }
                }
                catch
                {
                }

                if (info.IpAddresses.Count == 0)
                {
                    foreach (UnicastIPAddressInformation uni in props.UnicastAddresses)
                    {
                        if (uni.Address != null && uni.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string ip = uni.Address.ToString();
                            string mask = uni.IPv4Mask != null ? uni.IPv4Mask.ToString() : "255.255.255.0";
                            if (IpHelpers.IsValidIpv4(ip) && IpHelpers.IsValidIpv4(mask))
                            {
                                info.IpAddresses.Add(new ExtraIpEntry(ip, mask));
                            }
                        }
                    }
                }

                if (info.Gateways.Count == 0)
                {
                    foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
                    {
                        if (gw.Address != null && gw.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string gwStr = gw.Address.ToString();
                            if (IpHelpers.IsValidIpv4(gwStr) && gwStr != "0.0.0.0")
                            {
                                info.Gateways.Add(gwStr);
                            }
                        }
                    }
                }

                if (info.DnsServers.Count == 0)
                {
                    foreach (System.Net.IPAddress dns in props.DnsAddresses)
                    {
                        if (dns != null && dns.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string dnsStr = dns.ToString();
                            if (IpHelpers.IsValidIpv4(dnsStr))
                            {
                                info.DnsServers.Add(dnsStr);
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static bool ReadRegistryHasStaticDns(string guid)
        {
            if (string.IsNullOrWhiteSpace(guid))
            {
                return false;
            }
            string normalizedGuid = guid.Trim();
            if (!normalizedGuid.StartsWith("{"))
            {
                normalizedGuid = "{" + normalizedGuid + "}";
            }
            try
            {
                string keyPath = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + normalizedGuid;
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(keyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    object val = key.GetValue("NameServer");
                    string ns = val as string;
                    return !string.IsNullOrWhiteSpace(ns);
                }
            }
            catch
            {
                return false;
            }
        }

        public static List<NetshCommand> BuildApplyCommands(AdapterInfo adapter, NetworkProfile profile)
        {
            if (adapter == null)
            {
                throw new ArgumentNullException("adapter");
            }
            if (profile == null)
            {
                throw new ArgumentNullException("profile");
            }

            List<NetshCommand> commands = new List<NetshCommand>();
            string target = adapter.InterfaceIndex.ToString();

            if (profile.UseDhcp)
            {
                commands.Add(new NetshCommand(
                    string.Format("interface ipv4 set address name={0} source=dhcp", target),
                    true));
            }
            else
            {
                string ip = (profile.IpAddress ?? string.Empty).Trim();
                string mask = (profile.SubnetMask ?? string.Empty).Trim();
                string gw = (profile.Gateway ?? string.Empty).Trim();

                if (string.IsNullOrEmpty(gw))
                {
                    commands.Add(new NetshCommand(
                        string.Format("interface ipv4 set address name={0} source=static address={1} mask={2} gateway=none", target, ip, mask),
                        false));
                }
                else
                {
                    commands.Add(new NetshCommand(
                        string.Format("interface ipv4 set address name={0} source=static address={1} mask={2} gateway={3}", target, ip, mask, gw),
                        false));
                }

                if (profile.ExtraAddresses != null)
                {
                    for (int i = 0; i < profile.ExtraAddresses.Count; i++)
                    {
                        ExtraIpEntry extra = profile.ExtraAddresses[i];
                        if (extra != null && IpHelpers.IsValidIpv4(extra.Address) && IpHelpers.IsValidIpv4(extra.Mask))
                        {
                            commands.Add(new NetshCommand(
                                string.Format("interface ipv4 add address name={0} address={1} mask={2}", target, extra.Address.Trim(), extra.Mask.Trim()),
                                false));
                        }
                    }
                }
            }

            string dnsMode = (profile.DnsMode ?? string.Empty).Trim().ToLowerInvariant();
            if (dnsMode == "dhcp" && profile.UseDhcp)
            {
                commands.Add(new NetshCommand(
                    string.Format("interface ipv4 set dnsservers name={0} source=dhcp", target),
                    true));
            }
            else if (dnsMode == "static" && !string.IsNullOrWhiteSpace(profile.DnsPrimary))
            {
                string dns1 = profile.DnsPrimary.Trim();
                commands.Add(new NetshCommand(
                    string.Format("interface ipv4 set dnsservers name={0} source=static address={1} register=primary validate=no", target, dns1),
                    false));

                if (!string.IsNullOrWhiteSpace(profile.DnsSecondary))
                {
                    string dns2 = profile.DnsSecondary.Trim();
                    commands.Add(new NetshCommand(
                        string.Format("interface ipv4 add dnsservers name={0} address={1} index=2 validate=no", target, dns2),
                        false));
                }
            }
            else
            {
                commands.Add(new NetshCommand(
                    string.Format("interface ipv4 set dnsservers name={0} source=static address=none validate=no", target),
                    false));
            }

            if (profile.InterfaceMetric.HasValue && profile.InterfaceMetric.Value > 0)
            {
                commands.Add(new NetshCommand(
                    string.Format("interface ipv4 set interface {0} metric={1}", target, profile.InterfaceMetric.Value),
                    false));
            }

            return commands;
        }

        public static bool ApplyProfile(AdapterInfo adapter, NetworkProfile profile, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (adapter == null)
            {
                errorMessage = "Не выбрана сетевая карта.";
                return false;
            }
            if (profile == null)
            {
                errorMessage = "Не выбран профиль.";
                return false;
            }
            if (!adapter.IsEnabled)
            {
                errorMessage = string.Format("Сетевая карта «{0}» отключена. Сначала включите её.", adapter.Name);
                return false;
            }

            List<NetshCommand> commands = BuildApplyCommands(adapter, profile);
            for (int i = 0; i < commands.Count; i++)
            {
                NetshCommand cmd = commands[i];
                string output;
                int exitCode;
                if (!RunProcess("netsh.exe", cmd.Arguments, 15000, out exitCode, out output))
                {
                    errorMessage = string.Format("Не удалось выполнить netsh: {0}", output);
                    return false;
                }

                if (exitCode != 0)
                {
                    if (cmd.AllowAlreadyDhcp && IsAlreadyDhcpError(adapter, cmd.Arguments, output))
                    {
                        continue;
                    }
                    string detail = string.IsNullOrWhiteSpace(output)
                        ? string.Format("код выхода {0}", exitCode)
                        : output.Trim();
                    errorMessage = string.Format("Ошибка применения настроек к «{0}»: {1}", adapter.Name, detail);
                    return false;
                }
            }
            return true;
        }

        private static bool IsAlreadyDhcpError(AdapterInfo adapter, string args, string output)
        {
            string lower = (output ?? string.Empty).ToLowerInvariant();
            if (lower.Contains("already enabled") ||
                lower.Contains("уже включен") ||
                lower.Contains("уже включён"))
            {
                return true;
            }
            if (args.Contains("set address") && args.Contains("source=dhcp"))
            {
                if (adapter != null && adapter.DhcpEnabled)
                {
                    return true;
                }
            }
            if (args.Contains("set dnsservers") && args.Contains("source=dhcp"))
            {
                if (adapter != null && !adapter.HasStaticDns)
                {
                    return true;
                }
            }
            return false;
        }

        public static bool ApplyDhcpQuick(AdapterInfo adapter, out string errorMessage)
        {
            NetworkProfile dhcp = new NetworkProfile();
            dhcp.Name = "DHCP (Автоматически)";
            dhcp.UseDhcp = true;
            dhcp.DnsMode = "dhcp";
            return ApplyProfile(adapter, dhcp, out errorMessage);
        }

        public static NetworkProfile CreateProfileFromAdapter(AdapterInfo adapter, string profileName, bool bindToAdapter)
        {
            NetworkProfile p = new NetworkProfile();
            p.Id = Guid.NewGuid().ToString("N");
            p.Name = profileName ?? string.Empty;
            if (bindToAdapter && adapter != null)
            {
                p.TargetAdapterName = adapter.Name;
                p.TargetAdapterGuid = adapter.Guid;
            }

            if (adapter == null)
            {
                return p;
            }

            p.UseDhcp = adapter.DhcpEnabled;
            if (!adapter.DhcpEnabled && adapter.IpAddresses != null && adapter.IpAddresses.Count > 0)
            {
                p.IpAddress = adapter.IpAddresses[0].Address;
                p.SubnetMask = adapter.IpAddresses[0].Mask;
                if (adapter.IpAddresses.Count > 1)
                {
                    for (int i = 1; i < adapter.IpAddresses.Count; i++)
                    {
                        p.ExtraAddresses.Add(adapter.IpAddresses[i].Clone());
                    }
                }
                if (adapter.Gateways != null && adapter.Gateways.Count > 0)
                {
                    p.Gateway = adapter.Gateways[0];
                }
            }

            if (adapter.HasStaticDns && adapter.DnsServers != null && adapter.DnsServers.Count > 0)
            {
                p.DnsMode = "static";
                p.DnsPrimary = adapter.DnsServers[0];
                if (adapter.DnsServers.Count > 1)
                {
                    p.DnsSecondary = adapter.DnsServers[1];
                }
            }
            else if (p.UseDhcp)
            {
                p.DnsMode = "dhcp";
            }
            else
            {
                p.DnsMode = "none";
            }
            return p;
        }

        public static bool IsProfileActiveOnAdapter(AdapterInfo adapter, NetworkProfile profile)
        {
            if (adapter == null || profile == null || !adapter.IsEnabled)
            {
                return false;
            }

            if (profile.UseDhcp)
            {
                if (!adapter.DhcpEnabled)
                {
                    return false;
                }
                string dnsMode = (profile.DnsMode ?? "dhcp").ToLowerInvariant();
                if (dnsMode == "static" && !string.IsNullOrWhiteSpace(profile.DnsPrimary))
                {
                    if (!adapter.HasStaticDns || adapter.DnsServers.Count == 0)
                    {
                        return false;
                    }
                    if (!string.Equals(adapter.DnsServers[0], profile.DnsPrimary.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    string dns2 = (profile.DnsSecondary ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(dns2))
                    {
                        return adapter.DnsServers.Count > 1 &&
                               string.Equals(adapter.DnsServers[1], dns2, StringComparison.OrdinalIgnoreCase);
                    }
                    return true;
                }
                return !adapter.HasStaticDns;
            }

            if (adapter.DhcpEnabled)
            {
                return false;
            }

            int expectedCount = 1 + (profile.ExtraAddresses != null ? profile.ExtraAddresses.Count : 0);
            if (adapter.IpAddresses == null || adapter.IpAddresses.Count != expectedCount)
            {
                return false;
            }

            if (!ContainsIpAndMask(adapter.IpAddresses, profile.IpAddress, profile.SubnetMask))
            {
                return false;
            }

            if (profile.ExtraAddresses != null)
            {
                for (int i = 0; i < profile.ExtraAddresses.Count; i++)
                {
                    ExtraIpEntry extra = profile.ExtraAddresses[i];
                    if (extra == null || !ContainsIpAndMask(adapter.IpAddresses, extra.Address, extra.Mask))
                    {
                        return false;
                    }
                }
            }

            string expectedGw = (profile.Gateway ?? string.Empty).Trim();
            string actualGw = (adapter.Gateways != null && adapter.Gateways.Count > 0) ? adapter.Gateways[0].Trim() : string.Empty;
            if (!string.Equals(expectedGw, actualGw, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        private static bool ContainsIpAndMask(List<ExtraIpEntry> list, string ip, string mask)
        {
            string targetIp = (ip ?? string.Empty).Trim();
            string targetMask = (mask ?? string.Empty).Trim();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Address, targetIp, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(list[i].Mask, targetMask, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static Dictionary<int, int> LoadMsftNetAdapterAdminStates()
        {
            Dictionary<int, int> map = new Dictionary<int, int>();
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\StandardCimv2");
                ObjectQuery query = new ObjectQuery("SELECT InterfaceIndex, InterfaceAdminStatus FROM MSFT_NetAdapter");
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        int ifIndex = ConvertToInt(obj["InterfaceIndex"], -1);
                        int adminStatus = ConvertToInt(obj["InterfaceAdminStatus"], -1);
                        if (ifIndex > 0 && adminStatus > 0)
                        {
                            map[ifIndex] = adminStatus;
                        }
                    }
                }
            }
            catch
            {
            }
            return map;
        }

        public static bool SetAdapterEnabled(AdapterInfo adapter, bool enable, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (adapter == null)
            {
                errorMessage = "Не выбрана сетевая карта.";
                return false;
            }

            string actionWord = enable ? "включить" : "выключить";
            string msftError;
            if (TrySetAdapterEnabledMsft(adapter, enable, out msftError))
            {
                return true;
            }

            string wmiError;
            if (TrySetAdapterEnabledWin32(adapter, enable, out wmiError))
            {
                return true;
            }

            string netshError;
            if (TrySetAdapterEnabledNetsh(adapter, enable, out netshError))
            {
                return true;
            }

            errorMessage = string.Format(
                "Не удалось {0} карту «{1}» ({2}).",
                actionWord,
                adapter.Name,
                !string.IsNullOrWhiteSpace(msftError) ? msftError :
                (!string.IsNullOrWhiteSpace(wmiError) ? wmiError : netshError));
            return false;
        }

        private static bool TrySetAdapterEnabledMsft(AdapterInfo adapter, bool enable, out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\StandardCimv2");
                string q = string.Format("SELECT * FROM MSFT_NetAdapter WHERE InterfaceIndex = {0}", adapter.InterfaceIndex);
                ObjectQuery query = new ObjectQuery(q);
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string methodName = enable ? "Enable" : "Disable";
                        ManagementBaseObject outParams = obj.InvokeMethod(methodName, null, null);
                        uint code = (outParams != null && outParams["ReturnValue"] != null)
                            ? Convert.ToUInt32(outParams["ReturnValue"])
                            : 0u;
                        if (code == 0u)
                        {
                            return true;
                        }
                        errorMessage = string.Format("MSFT_NetAdapter.{0} код {1}", methodName, code);
                        return false;
                    }
                }
                errorMessage = "адаптер не найден в MSFT_NetAdapter";
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static bool TrySetAdapterEnabledWin32(AdapterInfo adapter, bool enable, out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                string query = string.Format("SELECT * FROM Win32_NetworkAdapter WHERE InterfaceIndex = {0}", adapter.InterfaceIndex);
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string methodName = enable ? "Enable" : "Disable";
                        object ret = obj.InvokeMethod(methodName, null);
                        uint code = ret != null ? Convert.ToUInt32(ret) : 1u;
                        if (code == 0u)
                        {
                            return true;
                        }
                        errorMessage = string.Format("Win32_NetworkAdapter.{0} код {1}", methodName, code);
                        return false;
                    }
                }
                errorMessage = "адаптер не найден в Win32_NetworkAdapter";
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static bool TrySetAdapterEnabledNetsh(AdapterInfo adapter, bool enable, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (string.IsNullOrWhiteSpace(adapter.Name))
            {
                errorMessage = "пустое имя адаптера";
                return false;
            }
            string state = enable ? "ENABLED" : "DISABLED";
            string args = string.Format("interface set interface name=\"{0}\" admin={1}", adapter.Name.Replace("\"", ""), state);
            int exitCode;
            string output;
            if (!RunProcess("netsh.exe", args, 15000, out exitCode, out output))
            {
                errorMessage = output;
                return false;
            }
            if (exitCode == 0)
            {
                return true;
            }
            errorMessage = string.IsNullOrWhiteSpace(output)
                ? string.Format("netsh код {0}", exitCode)
                : output.Trim();
            return false;
        }

        public static bool RestartAdapter(AdapterInfo adapter, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (adapter == null)
            {
                errorMessage = "Не выбрана сетевая карта.";
                return false;
            }

            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\StandardCimv2");
                string q = string.Format("SELECT * FROM MSFT_NetAdapter WHERE InterfaceIndex = {0}", adapter.InterfaceIndex);
                ObjectQuery query = new ObjectQuery(q);
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        ManagementBaseObject outParams = obj.InvokeMethod("Restart", null, null);
                        uint code = (outParams != null && outParams["ReturnValue"] != null)
                            ? Convert.ToUInt32(outParams["ReturnValue"])
                            : 0u;
                        if (code == 0u)
                        {
                            return true;
                        }
                    }
                }
            }
            catch
            {
            }

            // Fallback: Disable -> wait -> Enable
            string err;
            if (!SetAdapterEnabled(adapter, false, out err))
            {
                errorMessage = err;
                return false;
            }
            Thread.Sleep(600);
            if (!SetAdapterEnabled(adapter, true, out err))
            {
                errorMessage = err;
                return false;
            }
            return true;
        }

        public static bool RenewDhcp(AdapterInfo adapter, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (adapter == null)
            {
                errorMessage = "Не выбрана сетевая карта.";
                return false;
            }
            try
            {
                string query = string.Format("SELECT * FROM Win32_NetworkAdapterConfiguration WHERE InterfaceIndex = {0}", adapter.InterfaceIndex);
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        object ret = obj.InvokeMethod("RenewDHCPLease", null);
                        uint code = ret != null ? Convert.ToUInt32(ret) : 1u;
                        if (code == 0u)
                        {
                            return true;
                        }
                        errorMessage = string.Format("Не удалось обновить DHCP на «{0}» (код {1}).", adapter.Name, code);
                        return false;
                    }
                }
                errorMessage = string.Format("Конфигурация адаптера «{0}» не найдена.", adapter.Name);
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = string.Format("Ошибка обновления DHCP на «{0}»: {1}", adapter.Name, ex.Message);
                return false;
            }
        }

        public static bool IsAutostartEnabled()
        {
            int exitCode;
            string output;
            if (RunProcess("schtasks.exe", string.Format("/query /tn \"{0}\"", AutostartTaskName), 5000, out exitCode, out output))
            {
                return exitCode == 0;
            }
            return false;
        }

        public static bool SetAutostart(bool enable, string exePath, out string errorMessage)
        {
            errorMessage = string.Empty;
            int exitCode;
            string output;
            string args;
            if (enable)
            {
                args = string.Format("/create /tn \"{0}\" /tr \"\\\"{1}\\\"\" /sc onlogon /rl highest /f", AutostartTaskName, exePath);
            }
            else
            {
                args = string.Format("/delete /tn \"{0}\" /f", AutostartTaskName);
            }

            if (!RunProcess("schtasks.exe", args, 8000, out exitCode, out output))
            {
                errorMessage = string.Format("Не удалось запустить schtasks: {0}", output);
                return false;
            }
            if (exitCode != 0)
            {
                errorMessage = string.IsNullOrWhiteSpace(output)
                    ? string.Format("Ошибка schtasks (код {0}).", exitCode)
                    : output.Trim();
                return false;
            }
            return true;
        }

        private static bool RunProcess(string fileName, string arguments, int timeoutMs, out int exitCode, out string combinedOutput)
        {
            exitCode = -1;
            combinedOutput = string.Empty;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                Encoding oemEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                psi.StandardOutputEncoding = oemEncoding;
                psi.StandardErrorEncoding = oemEncoding;

                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        combinedOutput = "Процесс не запущен.";
                        return false;
                    }
                    string stdOut = p.StandardOutput.ReadToEnd();
                    string stdErr = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        combinedOutput = "Превышено время ожидания команды.";
                        return false;
                    }
                    exitCode = p.ExitCode;
                    combinedOutput = ((stdOut ?? string.Empty) + Environment.NewLine + (stdErr ?? string.Empty)).Trim();
                    return true;
                }
            }
            catch (Exception ex)
            {
                combinedOutput = ex.Message;
                return false;
            }
        }

        private static string ConvertToString(object value)
        {
            return value == null ? string.Empty : Convert.ToString(value).Trim();
        }

        private static int ConvertToInt(object value, int fallback)
        {
            if (value == null)
            {
                return fallback;
            }
            try
            {
                return Convert.ToInt32(value);
            }
            catch
            {
                return fallback;
            }
        }

        private static bool ConvertToBool(object value)
        {
            if (value == null)
            {
                return false;
            }
            try
            {
                return Convert.ToBoolean(value);
            }
            catch
            {
                return false;
            }
        }
    }
}
