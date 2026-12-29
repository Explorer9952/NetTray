using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace NetTray
{
    public class ProfileEditorForm : Form
    {
        private class AdapterComboItem
        {
            public string DisplayText { get; set; }
            public string AdapterName { get; set; }
            public string AdapterGuid { get; set; }

            public AdapterComboItem(string display, string name, string guid)
            {
                DisplayText = display;
                AdapterName = name ?? string.Empty;
                AdapterGuid = guid ?? string.Empty;
            }

            public override string ToString()
            {
                return DisplayText;
            }
        }

        private readonly NetworkProfile _editingProfile;
        private readonly List<AdapterInfo> _adapters;

        private TextBox _txtName;
        private ComboBox _cmbAdapter;
        private RadioButton _rbDhcp;
        private RadioButton _rbStatic;
        private TextBox _txtIp;
        private TextBox _txtMask;
        private TextBox _txtGateway;
        private TextBox _txtExtraIps;
        private ComboBox _cmbDnsMode;
        private TextBox _txtDns1;
        private TextBox _txtDns2;
        private Button _btnDnsGoogle;
        private Button _btnDnsCf;
        private Button _btnDnsClear;
        private TextBox _txtMetric;
        private bool _isLoading;

        public NetworkProfile ResultProfile
        {
            get { return _editingProfile; }
        }

        public ProfileEditorForm(NetworkProfile profile, List<AdapterInfo> adapters, AdapterInfo preselectedAdapter, bool isNew)
        {
            _editingProfile = profile != null ? profile.Clone() : new NetworkProfile();
            _adapters = adapters ?? new List<AdapterInfo>();

            if (isNew && preselectedAdapter != null && _editingProfile.IsUniversal)
            {
                _editingProfile.TargetAdapterName = preselectedAdapter.Name;
                _editingProfile.TargetAdapterGuid = preselectedAdapter.Guid;
            }

            InitializeLayout(isNew);
            PopulateAdapters();
            _isLoading = true;
            try
            {
                LoadProfileToControls();
            }
            finally
            {
                _isLoading = false;
            }
            UpdateControlStates();
        }

        private void InitializeLayout(bool isNew)
        {
            Text = isNew ? "Новый профиль" : "Редактирование профиля";
            Font = new Font("Segoe UI", 9F);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(496, 520);
            Icon = IconHelper.CreateTrayIcon(32, false);

            int lblX = 16;
            int inpX = 152;
            int inpW = 326;
            int y = 16;

            AddLabel("Название профиля:", lblX, y + 3);
            _txtName = new TextBox();
            _txtName.Location = new Point(inpX, y);
            _txtName.Size = new Size(inpW, 23);
            Controls.Add(_txtName);
            y += 32;

            AddLabel("Сетевая карта:", lblX, y + 3);
            _cmbAdapter = new ComboBox();
            _cmbAdapter.Location = new Point(inpX, y);
            _cmbAdapter.Size = new Size(inpW, 23);
            _cmbAdapter.DropDownStyle = ComboBoxStyle.DropDownList;
            Controls.Add(_cmbAdapter);
            y += 36;

            GroupBox grpIp = new GroupBox();
            grpIp.Text = "Настройки IPv4";
            grpIp.Location = new Point(14, y);
            grpIp.Size = new Size(468, 224);

            _rbDhcp = new RadioButton();
            _rbDhcp.Text = "Получать IP-адрес автоматически (DHCP)";
            _rbDhcp.Location = new Point(14, 24);
            _rbDhcp.AutoSize = true;
            _rbDhcp.CheckedChanged += ModeRadio_CheckedChanged;
            grpIp.Controls.Add(_rbDhcp);

            _rbStatic = new RadioButton();
            _rbStatic.Text = "Использовать следующий IP-адрес:";
            _rbStatic.Location = new Point(14, 48);
            _rbStatic.AutoSize = true;
            _rbStatic.CheckedChanged += ModeRadio_CheckedChanged;
            grpIp.Controls.Add(_rbStatic);

            grpIp.Controls.Add(MakeLabel("IP-адрес:", 32, 79));
            _txtIp = new TextBox();
            _txtIp.Location = new Point(138, 76);
            _txtIp.Size = new Size(180, 23);
            grpIp.Controls.Add(_txtIp);

            grpIp.Controls.Add(MakeLabel("Маска подсети:", 32, 109));
            _txtMask = new TextBox();
            _txtMask.Location = new Point(138, 106);
            _txtMask.Size = new Size(180, 23);
            grpIp.Controls.Add(_txtMask);

            Label lblMaskHint = MakeLabel("или /24", 324, 109);
            lblMaskHint.ForeColor = SystemColors.GrayText;
            grpIp.Controls.Add(lblMaskHint);

            grpIp.Controls.Add(MakeLabel("Основной шлюз:", 32, 139));
            _txtGateway = new TextBox();
            _txtGateway.Location = new Point(138, 136);
            _txtGateway.Size = new Size(180, 23);
            grpIp.Controls.Add(_txtGateway);

            Label lblGwHint = MakeLabel("(необязательно)", 324, 139);
            lblGwHint.ForeColor = SystemColors.GrayText;
            grpIp.Controls.Add(lblGwHint);

            grpIp.Controls.Add(MakeLabel("Доп. IP-адреса:", 32, 169));
            _txtExtraIps = new TextBox();
            _txtExtraIps.Location = new Point(138, 166);
            _txtExtraIps.Size = new Size(312, 46);
            _txtExtraIps.Multiline = true;
            _txtExtraIps.ScrollBars = ScrollBars.Vertical;
            grpIp.Controls.Add(_txtExtraIps);

            Label lblExtraHint = MakeLabel("по одному:\r\nIP/CIDR", 32, 185);
            lblExtraHint.ForeColor = SystemColors.GrayText;
            lblExtraHint.Font = new Font("Segoe UI", 8F);
            grpIp.Controls.Add(lblExtraHint);

            Controls.Add(grpIp);
            y += grpIp.Height + 12;

            GroupBox grpDns = new GroupBox();
            grpDns.Text = "DNS-серверы и дополнительно";
            grpDns.Location = new Point(14, y);
            grpDns.Size = new Size(468, 148);

            grpDns.Controls.Add(MakeLabel("Режим DNS:", 14, 27));
            _cmbDnsMode = new ComboBox();
            _cmbDnsMode.Location = new Point(138, 24);
            _cmbDnsMode.Size = new Size(220, 23);
            _cmbDnsMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbDnsMode.Items.Add("Автоматически (DHCP)");
            _cmbDnsMode.Items.Add("Вручную (Статический)");
            _cmbDnsMode.Items.Add("Очистить (Без DNS)");
            _cmbDnsMode.SelectedIndexChanged += delegate { UpdateControlStates(); };
            grpDns.Controls.Add(_cmbDnsMode);

            grpDns.Controls.Add(MakeLabel("Основной DNS:", 14, 58));
            _txtDns1 = new TextBox();
            _txtDns1.Location = new Point(138, 55);
            _txtDns1.Size = new Size(155, 23);
            grpDns.Controls.Add(_txtDns1);

            _btnDnsGoogle = new Button();
            _btnDnsGoogle.Text = "8.8.8.8";
            _btnDnsGoogle.Location = new Point(300, 54);
            _btnDnsGoogle.Size = new Size(52, 24);
            _btnDnsGoogle.Click += delegate
            {
                _cmbDnsMode.SelectedIndex = 1;
                _txtDns1.Text = "8.8.8.8";
                _txtDns2.Text = "8.8.4.4";
            };
            grpDns.Controls.Add(_btnDnsGoogle);

            _btnDnsCf = new Button();
            _btnDnsCf.Text = "1.1.1.1";
            _btnDnsCf.Location = new Point(355, 54);
            _btnDnsCf.Size = new Size(50, 24);
            _btnDnsCf.Click += delegate
            {
                _cmbDnsMode.SelectedIndex = 1;
                _txtDns1.Text = "1.1.1.1";
                _txtDns2.Text = "1.0.0.1";
            };
            grpDns.Controls.Add(_btnDnsCf);

            _btnDnsClear = new Button();
            _btnDnsClear.Text = "×";
            _btnDnsClear.Location = new Point(408, 54);
            _btnDnsClear.Size = new Size(42, 24);
            _btnDnsClear.Click += delegate
            {
                _txtDns1.Text = string.Empty;
                _txtDns2.Text = string.Empty;
            };
            grpDns.Controls.Add(_btnDnsClear);

            grpDns.Controls.Add(MakeLabel("Доп. DNS:", 14, 88));
            _txtDns2 = new TextBox();
            _txtDns2.Location = new Point(138, 85);
            _txtDns2.Size = new Size(155, 23);
            grpDns.Controls.Add(_txtDns2);

            grpDns.Controls.Add(MakeLabel("Метрика:", 14, 118));
            _txtMetric = new TextBox();
            _txtMetric.Location = new Point(138, 115);
            _txtMetric.Size = new Size(80, 23);
            grpDns.Controls.Add(_txtMetric);

            Label lblMetricHint = MakeLabel("(необязательно, например 10)", 224, 118);
            lblMetricHint.ForeColor = SystemColors.GrayText;
            grpDns.Controls.Add(lblMetricHint);

            Controls.Add(grpDns);
            y += grpDns.Height + 14;

            Button btnOk = new Button();
            btnOk.Text = "Сохранить";
            btnOk.Location = new Point(304, y);
            btnOk.Size = new Size(86, 28);
            btnOk.Click += BtnOk_Click;

            Button btnCancel = new Button();
            btnCancel.Text = "Отмена";
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Location = new Point(396, y);
            btnCancel.Size = new Size(86, 28);

            AcceptButton = btnOk;
            CancelButton = btnCancel;
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
        }

        private void AddLabel(string text, int x, int y)
        {
            Controls.Add(MakeLabel(text, x, y));
        }

        private static Label MakeLabel(string text, int x, int y)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Location = new Point(x, y);
            lbl.AutoSize = true;
            return lbl;
        }

        private void PopulateAdapters()
        {
            _cmbAdapter.Items.Clear();
            _cmbAdapter.Items.Add(new AdapterComboItem("Любая сетевая карта (общий профиль)", string.Empty, string.Empty));

            int selectedIndex = 0;
            bool matchedExisting = false;

            for (int i = 0; i < _adapters.Count; i++)
            {
                AdapterInfo a = _adapters[i];
                string display = string.Format("{0} {1} ({2})", a.GetStatusSymbol(), a.Name, a.Description);
                int idx = _cmbAdapter.Items.Add(new AdapterComboItem(display, a.Name, a.Guid));
                if (!_editingProfile.IsUniversal && _editingProfile.MatchesAdapter(a) && !matchedExisting)
                {
                    selectedIndex = idx;
                    matchedExisting = true;
                }
            }

            if (!_editingProfile.IsUniversal && !matchedExisting)
            {
                string missingLabel = string.IsNullOrWhiteSpace(_editingProfile.TargetAdapterName)
                    ? "(Неизвестный адаптер)"
                    : string.Format("{0} (не подключён)", _editingProfile.TargetAdapterName);
                selectedIndex = _cmbAdapter.Items.Add(new AdapterComboItem(missingLabel, _editingProfile.TargetAdapterName, _editingProfile.TargetAdapterGuid));
            }

            _cmbAdapter.SelectedIndex = selectedIndex;
        }

        private void LoadProfileToControls()
        {
            _txtName.Text = _editingProfile.Name;
            _rbDhcp.Checked = _editingProfile.UseDhcp;
            _rbStatic.Checked = !_editingProfile.UseDhcp;
            _txtIp.Text = _editingProfile.IpAddress;
            _txtMask.Text = string.IsNullOrWhiteSpace(_editingProfile.SubnetMask) ? "255.255.255.0" : _editingProfile.SubnetMask;
            _txtGateway.Text = _editingProfile.Gateway;
            _txtExtraIps.Text = IpHelpers.FormatExtraAddressesText(_editingProfile.ExtraAddresses);

            string dnsMode = (_editingProfile.DnsMode ?? string.Empty).ToLowerInvariant();
            if (dnsMode == "dhcp" && _editingProfile.UseDhcp)
            {
                _cmbDnsMode.SelectedIndex = 0;
            }
            else if (dnsMode == "static")
            {
                _cmbDnsMode.SelectedIndex = 1;
            }
            else
            {
                _cmbDnsMode.SelectedIndex = 2;
            }

            _txtDns1.Text = _editingProfile.DnsPrimary;
            _txtDns2.Text = _editingProfile.DnsSecondary;
            _txtMetric.Text = _editingProfile.InterfaceMetric.HasValue && _editingProfile.InterfaceMetric.Value > 0
                ? _editingProfile.InterfaceMetric.Value.ToString()
                : string.Empty;
        }

        private void ModeRadio_CheckedChanged(object sender, EventArgs e)
        {
            if (_isLoading)
            {
                return;
            }
            if (_rbStatic.Checked && _cmbDnsMode.SelectedIndex == 0)
            {
                _cmbDnsMode.SelectedIndex = string.IsNullOrWhiteSpace(_txtDns1.Text) ? 2 : 1;
            }
            UpdateControlStates();
        }

        private void UpdateControlStates()
        {
            bool isStatic = _rbStatic.Checked;
            _txtIp.Enabled = isStatic;
            _txtMask.Enabled = isStatic;
            _txtGateway.Enabled = isStatic;
            _txtExtraIps.Enabled = isStatic;

            bool staticDns = _cmbDnsMode.SelectedIndex == 1;
            _txtDns1.Enabled = staticDns;
            _txtDns2.Enabled = staticDns;
            _btnDnsGoogle.Enabled = true;
            _btnDnsCf.Enabled = true;
            _btnDnsClear.Enabled = staticDns;
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            string name = _txtName.Text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowValidationError("Введите название профиля.", _txtName);
                return;
            }

            bool useDhcp = _rbDhcp.Checked;
            string ip = string.Empty;
            string mask = "255.255.255.0";
            string gw = string.Empty;
            List<ExtraIpEntry> extras = new List<ExtraIpEntry>();

            if (!useDhcp)
            {
                ip = _txtIp.Text.Trim();
                if (!IpHelpers.IsValidIpv4(ip))
                {
                    ShowValidationError("Введите корректный IPv4-адрес.", _txtIp);
                    return;
                }

                string maskInput = _txtMask.Text.Trim();
                if (!IpHelpers.TryParseMaskOrCidr(maskInput, out mask))
                {
                    ShowValidationError("Введите корректную маску подсети (например 255.255.255.0 или /24).", _txtMask);
                    return;
                }

                gw = _txtGateway.Text.Trim();
                if (!string.IsNullOrEmpty(gw) && !IpHelpers.IsValidIpv4(gw))
                {
                    ShowValidationError("Введите корректный IPv4-адрес шлюза или оставьте поле пустым.", _txtGateway);
                    return;
                }

                string extraError;
                if (!IpHelpers.ParseExtraAddressesText(_txtExtraIps.Text, out extras, out extraError))
                {
                    ShowValidationError(extraError, _txtExtraIps);
                    return;
                }
            }

            string dnsMode;
            string dns1 = string.Empty;
            string dns2 = string.Empty;
            if (_cmbDnsMode.SelectedIndex == 0)
            {
                if (!useDhcp)
                {
                    ShowValidationError("Для статического IP нельзя выбрать автоматический DNS (DHCP). Выберите «Вручную» или «Очистить».", _cmbDnsMode);
                    return;
                }
                dnsMode = "dhcp";
            }
            else if (_cmbDnsMode.SelectedIndex == 1)
            {
                dnsMode = "static";
                dns1 = _txtDns1.Text.Trim();
                dns2 = _txtDns2.Text.Trim();
                if (string.IsNullOrEmpty(dns1) || !IpHelpers.IsValidIpv4(dns1))
                {
                    ShowValidationError("Введите корректный основной DNS-сервер.", _txtDns1);
                    return;
                }
                if (!string.IsNullOrEmpty(dns2) && !IpHelpers.IsValidIpv4(dns2))
                {
                    ShowValidationError("Введите корректный дополнительный DNS-сервер или оставьте поле пустым.", _txtDns2);
                    return;
                }
            }
            else
            {
                dnsMode = "none";
            }

            int? metric = null;
            string metricText = _txtMetric.Text.Trim();
            if (!string.IsNullOrEmpty(metricText))
            {
                int mVal;
                if (!int.TryParse(metricText, out mVal) || mVal < 1 || mVal > 9999)
                {
                    ShowValidationError("Метрика интерфейса должна быть числом от 1 до 9999.", _txtMetric);
                    return;
                }
                metric = mVal;
            }

            AdapterComboItem selectedAdapter = _cmbAdapter.SelectedItem as AdapterComboItem;
            _editingProfile.Name = name;
            _editingProfile.TargetAdapterName = selectedAdapter != null ? selectedAdapter.AdapterName : string.Empty;
            _editingProfile.TargetAdapterGuid = selectedAdapter != null ? selectedAdapter.AdapterGuid : string.Empty;
            _editingProfile.UseDhcp = useDhcp;
            _editingProfile.IpAddress = ip;
            _editingProfile.SubnetMask = mask;
            _editingProfile.Gateway = gw;
            _editingProfile.ExtraAddresses = extras;
            _editingProfile.DnsMode = dnsMode;
            _editingProfile.DnsPrimary = dns1;
            _editingProfile.DnsSecondary = dns2;
            _editingProfile.InterfaceMetric = metric;

            DialogResult = DialogResult.OK;
            Close();
        }

        private void ShowValidationError(string message, Control focusTarget)
        {
            MessageBox.Show(this, message, "Проверка данных", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (focusTarget != null)
            {
                focusTarget.Focus();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Icon != null)
            {
                Icon.Dispose();
                Icon = null;
            }
            base.Dispose(disposing);
        }
    }
}
