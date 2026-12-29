using System;
using System.Drawing;
using System.Windows.Forms;

namespace NetTray
{
    public class QuickSaveForm : Form
    {
        private readonly AdapterInfo _adapter;
        private readonly TextBox _txtName;
        private readonly CheckBox _chkBind;
        private readonly TextBox _txtSummary;

        public string ProfileName
        {
            get { return _txtName.Text.Trim(); }
        }

        public bool BindToAdapter
        {
            get { return _chkBind.Checked; }
        }

        public QuickSaveForm(AdapterInfo adapter)
        {
            _adapter = adapter;

            Text = "Сохранить текущие настройки";
            Font = new Font("Segoe UI", 9F);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(430, 232);
            Icon = IconHelper.CreateTrayIcon(32, false);

            Label lblTitle = new Label();
            lblTitle.Text = string.Format("Снимок текущих параметров карты «{0}»:", adapter.Name);
            lblTitle.Location = new Point(14, 12);
            lblTitle.AutoSize = true;
            lblTitle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);

            _txtSummary = new TextBox();
            _txtSummary.Location = new Point(14, 34);
            _txtSummary.Size = new Size(402, 68);
            _txtSummary.Multiline = true;
            _txtSummary.ReadOnly = true;
            _txtSummary.BackColor = SystemColors.Info;
            _txtSummary.ScrollBars = ScrollBars.Vertical;
            _txtSummary.Text = BuildSummaryText(adapter);

            Label lblName = new Label();
            lblName.Text = "Название профиля:";
            lblName.Location = new Point(14, 114);
            lblName.AutoSize = true;

            _txtName = new TextBox();
            _txtName.Location = new Point(14, 134);
            _txtName.Size = new Size(402, 23);
            _txtName.Text = BuildDefaultName(adapter);

            _chkBind = new CheckBox();
            _chkBind.Text = string.Format("Привязать только к карте «{0}»", adapter.Name);
            _chkBind.Location = new Point(14, 165);
            _chkBind.AutoSize = true;
            _chkBind.Checked = true;

            Button btnOk = new Button();
            btnOk.Text = "Сохранить";
            btnOk.Location = new Point(244, 194);
            btnOk.Size = new Size(84, 28);
            btnOk.Click += BtnOk_Click;

            Button btnCancel = new Button();
            btnCancel.Text = "Отмена";
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Location = new Point(332, 194);
            btnCancel.Size = new Size(84, 28);

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(lblTitle);
            Controls.Add(_txtSummary);
            Controls.Add(lblName);
            Controls.Add(_txtName);
            Controls.Add(_chkBind);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);

            Shown += delegate
            {
                _txtName.SelectAll();
                _txtName.Focus();
            };
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_txtName.Text))
            {
                MessageBox.Show(this, "Введите название профиля.", "Проверка данных", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtName.Focus();
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private static string BuildDefaultName(AdapterInfo adapter)
        {
            if (adapter.DhcpEnabled)
            {
                return string.Format("{0} — DHCP", adapter.Name);
            }
            if (adapter.IpAddresses != null && adapter.IpAddresses.Count > 0)
            {
                return string.Format("{0} — {1}", adapter.Name, adapter.IpAddresses[0].Address);
            }
            return string.Format("{0} — профиль", adapter.Name);
        }

        private static string BuildSummaryText(AdapterInfo adapter)
        {
            string mode = adapter.DhcpEnabled ? "DHCP (автоматически)" : "Статический IP";
            string ip = adapter.GetIpWithMaskDisplay();
            string gw = adapter.GetGatewayDisplay();
            string dnsMode = adapter.HasStaticDns ? "статический" : (adapter.DhcpEnabled ? "DHCP" : "не задан");
            string dns = adapter.GetDnsDisplay();
            return string.Format(
                "Режим: {0}{1}IP / маска: {2}{1}Шлюз: {3}{1}DNS ({4}): {5}",
                mode, Environment.NewLine, ip, gw, dnsMode, dns);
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
