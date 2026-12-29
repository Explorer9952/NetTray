using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web.Script.Serialization;

namespace NetTray
{
    public class ExtraIpEntry
    {
        public string Address { get; set; }
        public string Mask { get; set; }

        public ExtraIpEntry()
        {
            Address = string.Empty;
            Mask = "255.255.255.0";
        }

        public ExtraIpEntry(string address, string mask)
        {
            Address = address ?? string.Empty;
            Mask = string.IsNullOrEmpty(mask) ? "255.255.255.0" : mask;
        }

        public ExtraIpEntry Clone()
        {
            return new ExtraIpEntry(Address, Mask);
        }

        public string ToDisplayString()
        {
            int cidr = IpHelpers.MaskToCidr(Mask);
            if (cidr >= 0)
            {
                return string.Format("{0}/{1}", Address, cidr);
            }
            return string.Format("{0} {1}", Address, Mask);
        }
    }

    public class NetworkProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string TargetAdapterName { get; set; }
        public string TargetAdapterGuid { get; set; }
        public bool UseDhcp { get; set; }
        public string IpAddress { get; set; }
        public string SubnetMask { get; set; }
        public string Gateway { get; set; }
        public List<ExtraIpEntry> ExtraAddresses { get; set; }
        public string DnsMode { get; set; }
        public string DnsPrimary { get; set; }
        public string DnsSecondary { get; set; }
        public int? InterfaceMetric { get; set; }

        public NetworkProfile()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = string.Empty;
            TargetAdapterName = string.Empty;
            TargetAdapterGuid = string.Empty;
            UseDhcp = true;
            IpAddress = string.Empty;
            SubnetMask = "255.255.255.0";
            Gateway = string.Empty;
            ExtraAddresses = new List<ExtraIpEntry>();
            DnsMode = "dhcp";
            DnsPrimary = string.Empty;
            DnsSecondary = string.Empty;
            InterfaceMetric = null;
        }

        public bool IsUniversal
        {
            get
            {
                return string.IsNullOrWhiteSpace(TargetAdapterName) &&
                       string.IsNullOrWhiteSpace(TargetAdapterGuid);
            }
        }

        public NetworkProfile Clone()
        {
            NetworkProfile copy = new NetworkProfile();
            copy.Id = string.IsNullOrEmpty(Id) ? Guid.NewGuid().ToString("N") : Id;
            copy.Name = Name ?? string.Empty;
            copy.TargetAdapterName = TargetAdapterName ?? string.Empty;
            copy.TargetAdapterGuid = TargetAdapterGuid ?? string.Empty;
            copy.UseDhcp = UseDhcp;
            copy.IpAddress = IpAddress ?? string.Empty;
            copy.SubnetMask = SubnetMask ?? "255.255.255.0";
            copy.Gateway = Gateway ?? string.Empty;
            copy.DnsMode = string.IsNullOrEmpty(DnsMode) ? (UseDhcp ? "dhcp" : "none") : DnsMode;
            copy.DnsPrimary = DnsPrimary ?? string.Empty;
            copy.DnsSecondary = DnsSecondary ?? string.Empty;
            copy.InterfaceMetric = InterfaceMetric;
            copy.ExtraAddresses = new List<ExtraIpEntry>();
            if (ExtraAddresses != null)
            {
                for (int i = 0; i < ExtraAddresses.Count; i++)
                {
                    if (ExtraAddresses[i] != null)
                    {
                        copy.ExtraAddresses.Add(ExtraAddresses[i].Clone());
                    }
                }
            }
            return copy;
        }

        public bool MatchesAdapter(AdapterInfo adapter)
        {
            if (adapter == null)
            {
                return false;
            }
            if (IsUniversal)
            {
                return true;
            }
            if (!string.IsNullOrWhiteSpace(TargetAdapterGuid) &&
                !string.IsNullOrWhiteSpace(adapter.Guid) &&
                string.Equals(TargetAdapterGuid.Trim(), adapter.Guid.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.IsNullOrWhiteSpace(TargetAdapterName) &&
                !string.IsNullOrWhiteSpace(adapter.Name) &&
                string.Equals(TargetAdapterName.Trim(), adapter.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        public bool IsBoundToAdapter(AdapterInfo adapter)
        {
            return !IsUniversal && MatchesAdapter(adapter);
        }

        public string GetShortSummary()
        {
            if (UseDhcp)
            {
                if (string.Equals(DnsMode, "static", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(DnsPrimary))
                {
                    return string.Format("DHCP (DNS: {0})", DnsPrimary);
                }
                return "DHCP";
            }

            string ipText = string.IsNullOrWhiteSpace(IpAddress) ? "—" : IpAddress.Trim();
            int cidr = IpHelpers.MaskToCidr(SubnetMask);
            if (cidr >= 0 && !string.IsNullOrWhiteSpace(IpAddress))
            {
                ipText = string.Format("{0}/{1}", ipText, cidr);
            }
            if (ExtraAddresses != null && ExtraAddresses.Count > 0)
            {
                ipText = string.Format("{0} (+{1})", ipText, ExtraAddresses.Count);
            }
            return ipText;
        }

        public string GetDnsSummary()
        {
            string mode = (DnsMode ?? string.Empty).ToLowerInvariant();
            if (mode == "dhcp" && UseDhcp)
            {
                return "DHCP";
            }
            if (mode == "static")
            {
                List<string> servers = new List<string>();
                if (!string.IsNullOrWhiteSpace(DnsPrimary))
                {
                    servers.Add(DnsPrimary.Trim());
                }
                if (!string.IsNullOrWhiteSpace(DnsSecondary))
                {
                    servers.Add(DnsSecondary.Trim());
                }
                if (servers.Count > 0)
                {
                    return string.Join(", ", servers.ToArray());
                }
            }
            return "—";
        }
    }

    public class AppConfig
    {
        public bool ShowVirtualAdapters { get; set; }
        public bool ShowNotifications { get; set; }
        public List<NetworkProfile> Profiles { get; set; }

        public AppConfig()
        {
            ShowVirtualAdapters = false;
            ShowNotifications = true;
            Profiles = new List<NetworkProfile>();
        }

        public void Normalize()
        {
            if (Profiles == null)
            {
                Profiles = new List<NetworkProfile>();
            }
            for (int i = 0; i < Profiles.Count; i++)
            {
                NetworkProfile p = Profiles[i];
                if (p == null)
                {
                    Profiles.RemoveAt(i);
                    i--;
                    continue;
                }
                if (string.IsNullOrWhiteSpace(p.Id))
                {
                    p.Id = Guid.NewGuid().ToString("N");
                }
                if (p.ExtraAddresses == null)
                {
                    p.ExtraAddresses = new List<ExtraIpEntry>();
                }
                if (string.IsNullOrWhiteSpace(p.DnsMode))
                {
                    p.DnsMode = p.UseDhcp ? "dhcp" : (!string.IsNullOrWhiteSpace(p.DnsPrimary) ? "static" : "none");
                }
                if (!p.UseDhcp && string.Equals(p.DnsMode, "dhcp", StringComparison.OrdinalIgnoreCase))
                {
                    p.DnsMode = !string.IsNullOrWhiteSpace(p.DnsPrimary) ? "static" : "none";
                }
                if (p.TargetAdapterName == null)
                {
                    p.TargetAdapterName = string.Empty;
                }
                if (p.TargetAdapterGuid == null)
                {
                    p.TargetAdapterGuid = string.Empty;
                }
                if (p.Name == null)
                {
                    p.Name = string.Empty;
                }
                if (p.IpAddress == null)
                {
                    p.IpAddress = string.Empty;
                }
                if (string.IsNullOrWhiteSpace(p.SubnetMask))
                {
                    p.SubnetMask = "255.255.255.0";
                }
                if (p.Gateway == null)
                {
                    p.Gateway = string.Empty;
                }
                if (p.DnsPrimary == null)
                {
                    p.DnsPrimary = string.Empty;
                }
                if (p.DnsSecondary == null)
                {
                    p.DnsSecondary = string.Empty;
                }
            }
        }
    }

    public class AdapterInfo
    {
        public int InterfaceIndex { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Guid { get; set; }
        public string MacAddress { get; set; }
        public bool IsPhysical { get; set; }
        public bool IsEnabled { get; set; }
        public bool IsConnected { get; set; }
        public int ConnectionStatus { get; set; }
        public bool DhcpEnabled { get; set; }
        public List<ExtraIpEntry> IpAddresses { get; set; }
        public List<string> Gateways { get; set; }
        public List<string> DnsServers { get; set; }
        public bool HasStaticDns { get; set; }
        public int InterfaceMetric { get; set; }

        public AdapterInfo()
        {
            Name = string.Empty;
            Description = string.Empty;
            Guid = string.Empty;
            MacAddress = string.Empty;
            IpAddresses = new List<ExtraIpEntry>();
            Gateways = new List<string>();
            DnsServers = new List<string>();
        }

        public string GetStatusSymbol()
        {
            if (!IsEnabled)
            {
                return "\u25CB"; // ○
            }
            if (IsConnected)
            {
                return "\u25CF"; // ●
            }
            return "\u25D0"; // ◐
        }

        public string GetStatusText()
        {
            if (!IsEnabled)
            {
                return "Отключён";
            }
            if (IsConnected)
            {
                return "Подключён";
            }
            if (ConnectionStatus == 7)
            {
                return "Кабель не подключён";
            }
            return "Нет сети";
        }

        public string GetPrimaryIpDisplay()
        {
            if (!IsEnabled)
            {
                return "Отключён";
            }
            if (IpAddresses != null && IpAddresses.Count > 0)
            {
                string first = IpAddresses[0].Address;
                if (IpAddresses.Count > 1)
                {
                    return string.Format("{0} (+{1})", first, IpAddresses.Count - 1);
                }
                return first;
            }
            if (!IsConnected)
            {
                return "Нет кабеля";
            }
            return DhcpEnabled ? "DHCP (нет IP)" : "Нет IP";
        }

        public string GetIpWithMaskDisplay()
        {
            if (IpAddresses == null || IpAddresses.Count == 0)
            {
                return "—";
            }
            List<string> parts = new List<string>();
            for (int i = 0; i < IpAddresses.Count; i++)
            {
                parts.Add(IpAddresses[i].ToDisplayString());
            }
            return string.Join(", ", parts.ToArray());
        }

        public string GetGatewayDisplay()
        {
            if (Gateways == null || Gateways.Count == 0)
            {
                return "—";
            }
            return string.Join(", ", Gateways.ToArray());
        }

        public string GetDnsDisplay()
        {
            if (DnsServers == null || DnsServers.Count == 0)
            {
                return "—";
            }
            return string.Join(", ", DnsServers.ToArray());
        }

        public string GetDetailsSummary()
        {
            string mode = DhcpEnabled ? "DHCP" : "Статика";
            string ip = GetIpWithMaskDisplay();
            string gw = GetGatewayDisplay();
            string dns = GetDnsDisplay();
            return string.Format("{0} | IP: {1} | Шлюз: {2} | DNS: {3}", mode, ip, gw, dns);
        }
    }

    public static class ConfigStore
    {
        private const string ConfigFileName = "nettray_config.json";
        private static string _cachedConfigPath;

        public static string GetConfigPath()
        {
            if (!string.IsNullOrEmpty(_cachedConfigPath))
            {
                return _cachedConfigPath;
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string portablePath = Path.Combine(baseDir, ConfigFileName);
            if (File.Exists(portablePath) && CanWriteFile(portablePath))
            {
                _cachedConfigPath = portablePath;
                return _cachedConfigPath;
            }
            if (CanWriteDirectory(baseDir))
            {
                _cachedConfigPath = portablePath;
                return _cachedConfigPath;
            }

            string appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "NetTray");
            _cachedConfigPath = Path.Combine(appDataDir, ConfigFileName);
            return _cachedConfigPath;
        }

        private static bool CanWriteDirectory(string directory)
        {
            try
            {
                if (!Directory.Exists(directory))
                {
                    return false;
                }
                string probe = Path.Combine(directory, ".nettray_write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool CanWriteFile(string filePath)
        {
            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (fi.IsReadOnly)
                {
                    return false;
                }
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    return fs.CanWrite;
                }
            }
            catch
            {
                return false;
            }
        }

        public static AppConfig Load(string overridePath)
        {
            string path = string.IsNullOrEmpty(overridePath) ? GetConfigPath() : overridePath;
            try
            {
                if (!File.Exists(path))
                {
                    return new AppConfig();
                }
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new AppConfig();
                }
                JavaScriptSerializer serializer = CreateSerializer();
                AppConfig cfg = serializer.Deserialize<AppConfig>(json);
                if (cfg == null)
                {
                    cfg = new AppConfig();
                }
                cfg.Normalize();
                return cfg;
            }
            catch
            {
                return new AppConfig();
            }
        }

        public static void Save(AppConfig config, string overridePath)
        {
            if (config == null)
            {
                throw new ArgumentNullException("config");
            }
            config.Normalize();

            string path = string.IsNullOrEmpty(overridePath) ? GetConfigPath() : overridePath;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            JavaScriptSerializer serializer = CreateSerializer();
            string rawJson = serializer.Serialize(config);
            string formatted = FormatJson(rawJson);

            string tempPath = path + ".tmp";
            File.WriteAllText(tempPath, formatted, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                File.Replace(tempPath, path, null);
            }
            else
            {
                File.Move(tempPath, path);
            }
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 10 * 1024 * 1024;
            return serializer;
        }

        public static string FormatJson(string rawJson)
        {
            if (string.IsNullOrEmpty(rawJson))
            {
                return rawJson;
            }
            StringBuilder sb = new StringBuilder(rawJson.Length * 2);
            int indent = 0;
            bool inString = false;
            bool escaped = false;

            for (int i = 0; i < rawJson.Length; i++)
            {
                char ch = rawJson[i];
                if (inString)
                {
                    sb.Append(ch);
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (ch == '\\')
                    {
                        escaped = true;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }
                    continue;
                }

                switch (ch)
                {
                    case '"':
                        inString = true;
                        sb.Append(ch);
                        break;
                    case '{':
                    case '[':
                        sb.Append(ch);
                        if (i + 1 < rawJson.Length && (rawJson[i + 1] == '}' || rawJson[i + 1] == ']'))
                        {
                            sb.Append(rawJson[i + 1]);
                            i++;
                        }
                        else
                        {
                            indent++;
                            sb.Append(Environment.NewLine);
                            AppendIndent(sb, indent);
                        }
                        break;
                    case '}':
                    case ']':
                        indent--;
                        if (indent < 0)
                        {
                            indent = 0;
                        }
                        sb.Append(Environment.NewLine);
                        AppendIndent(sb, indent);
                        sb.Append(ch);
                        break;
                    case ',':
                        sb.Append(ch);
                        sb.Append(Environment.NewLine);
                        AppendIndent(sb, indent);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(ch))
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            return sb.ToString();
        }

        private static void AppendIndent(StringBuilder sb, int indent)
        {
            for (int i = 0; i < indent; i++)
            {
                sb.Append("  ");
            }
        }
    }

    public static class IpHelpers
    {
        public static bool IsValidIpv4(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }
            string s = value.Trim();
            string[] parts = s.Split('.');
            if (parts.Length != 4)
            {
                return false;
            }
            for (int i = 0; i < 4; i++)
            {
                if (parts[i].Length == 0 || parts[i].Length > 3)
                {
                    return false;
                }
                int octet;
                if (!int.TryParse(parts[i], out octet) || octet < 0 || octet > 255)
                {
                    return false;
                }
                for (int j = 0; j < parts[i].Length; j++)
                {
                    if (!char.IsDigit(parts[i][j]))
                    {
                        return false;
                    }
                }
            }
            IPAddress parsed;
            return IPAddress.TryParse(s, out parsed) && parsed.AddressFamily == AddressFamily.InterNetwork;
        }

        public static bool TryParseMaskOrCidr(string input, out string dottedMask)
        {
            dottedMask = string.Empty;
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }
            string s = input.Trim();
            if (s.StartsWith("/"))
            {
                s = s.Substring(1).Trim();
            }

            int cidr;
            if (int.TryParse(s, out cidr) && s.IndexOf('.') < 0)
            {
                if (cidr < 0 || cidr > 32)
                {
                    return false;
                }
                uint maskVal = cidr == 0 ? 0u : (0xFFFFFFFFu << (32 - cidr));
                dottedMask = string.Format(
                    "{0}.{1}.{2}.{3}",
                    (maskVal >> 24) & 0xFF,
                    (maskVal >> 16) & 0xFF,
                    (maskVal >> 8) & 0xFF,
                    maskVal & 0xFF);
                return true;
            }

            if (!IsValidIpv4(s))
            {
                return false;
            }
            if (MaskToCidr(s) < 0)
            {
                return false;
            }
            dottedMask = s;
            return true;
        }

        public static int MaskToCidr(string dottedMask)
        {
            if (!IsValidIpv4(dottedMask))
            {
                return -1;
            }
            string[] parts = dottedMask.Trim().Split('.');
            uint value =
                (uint.Parse(parts[0]) << 24) |
                (uint.Parse(parts[1]) << 16) |
                (uint.Parse(parts[2]) << 8) |
                uint.Parse(parts[3]);

            bool seenZero = false;
            int ones = 0;
            for (int bit = 31; bit >= 0; bit--)
            {
                bool isOne = (value & (1u << bit)) != 0;
                if (isOne)
                {
                    if (seenZero)
                    {
                        return -1;
                    }
                    ones++;
                }
                else
                {
                    seenZero = true;
                }
            }
            return ones;
        }

        public static bool ParseExtraAddressesText(string text, out List<ExtraIpEntry> entries, out string error)
        {
            entries = new List<ExtraIpEntry>();
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#"))
                {
                    continue;
                }

                string ipPart;
                string maskPart;
                int slashIdx = line.IndexOf('/');
                if (slashIdx > 0)
                {
                    ipPart = line.Substring(0, slashIdx).Trim();
                    maskPart = line.Substring(slashIdx + 1).Trim();
                }
                else
                {
                    string[] tokens = line.Split(new char[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length != 2)
                    {
                        error = string.Format("Строка {0}: неверный формат «{1}». Используйте IP/CIDR или IP МАСКА.", i + 1, line);
                        return false;
                    }
                    ipPart = tokens[0].Trim();
                    maskPart = tokens[1].Trim();
                }

                if (!IsValidIpv4(ipPart))
                {
                    error = string.Format("Строка {0}: неверный IPv4-адрес «{1}».", i + 1, ipPart);
                    return false;
                }

                string dottedMask;
                if (!TryParseMaskOrCidr(maskPart, out dottedMask))
                {
                    error = string.Format("Строка {0}: неверная маска или CIDR «{1}».", i + 1, maskPart);
                    return false;
                }

                entries.Add(new ExtraIpEntry(ipPart, dottedMask));
            }
            return true;
        }

        public static string FormatExtraAddressesText(List<ExtraIpEntry> entries)
        {
            if (entries == null || entries.Count == 0)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] == null || string.IsNullOrWhiteSpace(entries[i].Address))
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append(Environment.NewLine);
                }
                sb.Append(entries[i].ToDisplayString());
            }
            return sb.ToString();
        }
    }
}
