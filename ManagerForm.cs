using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace NetTray
{
    public class ManagerForm : Form
    {
        private readonly TrayApplicationContext _context;
        private SplitContainer _split;
        private Panel _pnlAdaptersHeader;
        private ListView _lvAdapters;
        private ListView _lvProfiles;
        private CheckBox _chkShowVirtual;
        private Button _btnToggleAdapter;
        private Button _btnApply;
        private List<AdapterInfo> _adapters;

        public ManagerForm(TrayApplicationContext context)
        {
            _context = context;
            _adapters = new List<AdapterInfo>();

            InitializeLayout();
            RefreshAll();
        }

        private void InitializeLayout()
        {
            SuspendLayout();

            Text = "NetTray — Управление сетевыми профилями";
            Font = new Font("Segoe UI", 9F);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(760, 520);
            Size = new Size(860, 590);
            Icon = IconHelper.CreateTrayIcon(32, false);

            _split = new SplitContainer();
            ((System.ComponentModel.ISupportInitialize)_split).BeginInit();
            _split.SuspendLayout();
            _split.Orientation = Orientation.Horizontal;
            _split.SplitterWidth = 6;
            _split.Size = new Size(840, 540);
            _split.Panel1MinSize = 120;
            _split.Panel2MinSize = 160;
            _split.SplitterDistance = 215;
            _split.Dock = DockStyle.Fill;

            // --- TOP PANEL: ADAPTERS ---
            _pnlAdaptersHeader = new Panel();
            _pnlAdaptersHeader.Dock = DockStyle.Top;
            _pnlAdaptersHeader.Height = 32;
            _pnlAdaptersHeader.Padding = new Padding(8, 6, 8, 2);

            Label lblAdapters = new Label();
            lblAdapters.Text = "Сетевые карты";
            lblAdapters.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            lblAdapters.AutoSize = true;
            lblAdapters.Location = new Point(10, 7);
            _pnlAdaptersHeader.Controls.Add(lblAdapters);

            _chkShowVirtual = new CheckBox();
            _chkShowVirtual.Text = "Показывать виртуальные адаптеры";
            _chkShowVirtual.AutoSize = true;
            _chkShowVirtual.Location = new Point(560, 7);
            _chkShowVirtual.Checked = _context.Config.ShowVirtualAdapters;
            _chkShowVirtual.CheckedChanged += ChkShowVirtual_CheckedChanged;
            _pnlAdaptersHeader.Controls.Add(_chkShowVirtual);

            _lvAdapters = new ListView();
            _lvAdapters.Dock = DockStyle.Fill;
            _lvAdapters.View = View.Details;
            _lvAdapters.FullRowSelect = true;
            _lvAdapters.GridLines = true;
            _lvAdapters.MultiSelect = false;
            _lvAdapters.HideSelection = false;
            _lvAdapters.Columns.Add("Карта", 145);
            _lvAdapters.Columns.Add("Статус", 125);
            _lvAdapters.Columns.Add("Режим", 72);
            _lvAdapters.Columns.Add("IP / Маска", 180);
            _lvAdapters.Columns.Add("Шлюз", 115);
            _lvAdapters.Columns.Add("DNS", 170);
            _lvAdapters.SelectedIndexChanged += delegate { UpdateButtonStates(); };
            _lvAdapters.DoubleClick += delegate { QuickSaveSelectedAdapter(); };

            FlowLayoutPanel pnlAdaptersButtons = new FlowLayoutPanel();
            pnlAdaptersButtons.Dock = DockStyle.Bottom;
            pnlAdaptersButtons.Height = 38;
            pnlAdaptersButtons.Padding = new Padding(8, 4, 8, 4);
            pnlAdaptersButtons.WrapContents = false;

            Button btnRefresh = MakeButton("Обновить", 90);
            btnRefresh.Click += delegate { RefreshAll(); };

            Button btnSaveCurrent = MakeButton("Сохранить текущие настройки...", 210);
            btnSaveCurrent.Click += delegate { QuickSaveSelectedAdapter(); };

            _btnToggleAdapter = MakeButton("Выключить карту", 130);
            _btnToggleAdapter.Click += BtnToggleAdapter_Click;

            Button btnDhcpQuick = MakeButton("Переключить на DHCP", 160);
            btnDhcpQuick.Click += BtnDhcpQuick_Click;

            pnlAdaptersButtons.Controls.Add(btnRefresh);
            pnlAdaptersButtons.Controls.Add(btnSaveCurrent);
            pnlAdaptersButtons.Controls.Add(btnDhcpQuick);
            pnlAdaptersButtons.Controls.Add(_btnToggleAdapter);

            _split.Panel1.Controls.Add(_lvAdapters);
            _split.Panel1.Controls.Add(pnlAdaptersButtons);
            _split.Panel1.Controls.Add(_pnlAdaptersHeader);

            // --- BOTTOM PANEL: PROFILES ---
            Panel pnlProfilesHeader = new Panel();
            pnlProfilesHeader.Dock = DockStyle.Top;
            pnlProfilesHeader.Height = 30;

            Label lblProfiles = new Label();
            lblProfiles.Text = "Сохранённые профили";
            lblProfiles.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            lblProfiles.AutoSize = true;
            lblProfiles.Location = new Point(10, 6);
            pnlProfilesHeader.Controls.Add(lblProfiles);

            _lvProfiles = new ListView();
            _lvProfiles.Dock = DockStyle.Fill;
            _lvProfiles.View = View.Details;
            _lvProfiles.FullRowSelect = true;
            _lvProfiles.GridLines = true;
            _lvProfiles.MultiSelect = false;
            _lvProfiles.HideSelection = false;
            _lvProfiles.Columns.Add("Название", 180);
            _lvProfiles.Columns.Add("Карта", 135);
            _lvProfiles.Columns.Add("Режим", 72);
            _lvProfiles.Columns.Add("IP / Маска", 165);
            _lvProfiles.Columns.Add("Шлюз", 110);
            _lvProfiles.Columns.Add("DNS", 145);
            _lvProfiles.SelectedIndexChanged += delegate { UpdateButtonStates(); };
            _lvProfiles.DoubleClick += delegate { EditSelectedProfile(); };

            FlowLayoutPanel pnlProfilesButtons = new FlowLayoutPanel();
            pnlProfilesButtons.Dock = DockStyle.Bottom;
            pnlProfilesButtons.Height = 42;
            pnlProfilesButtons.Padding = new Padding(8, 6, 8, 6);
            pnlProfilesButtons.WrapContents = false;

            Button btnAdd = MakeButton("Добавить", 84);
            btnAdd.Click += delegate { AddProfile(); };

            Button btnEdit = MakeButton("Изменить", 84);
            btnEdit.Click += delegate { EditSelectedProfile(); };

            Button btnDup = MakeButton("Дублировать", 96);
            btnDup.Click += delegate { DuplicateSelectedProfile(); };

            Button btnDel = MakeButton("Удалить", 76);
            btnDel.Click += delegate { DeleteSelectedProfile(); };

            Button btnUp = MakeButton("▲", 34);
            btnUp.Click += delegate { MoveSelectedProfile(-1); };

            Button btnDown = MakeButton("▼", 34);
            btnDown.Click += delegate { MoveSelectedProfile(1); };

            _btnApply = MakeButton("Применить к карте", 136);
            _btnApply.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            _btnApply.Click += delegate { ApplySelectedProfile(); };

            Button btnOpenFolder = MakeButton("Папка конфига", 112);
            btnOpenFolder.Click += delegate { OpenConfigFolder(); };

            pnlProfilesButtons.Controls.Add(btnAdd);
            pnlProfilesButtons.Controls.Add(btnEdit);
            pnlProfilesButtons.Controls.Add(btnDup);
            pnlProfilesButtons.Controls.Add(btnDel);
            pnlProfilesButtons.Controls.Add(btnUp);
            pnlProfilesButtons.Controls.Add(btnDown);
            pnlProfilesButtons.Controls.Add(_btnApply);
            pnlProfilesButtons.Controls.Add(btnOpenFolder);

            _split.Panel2.Controls.Add(_lvProfiles);
            _split.Panel2.Controls.Add(pnlProfilesButtons);
            _split.Panel2.Controls.Add(pnlProfilesHeader);

            _split.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)_split).EndInit();

            Controls.Add(_split);

            _pnlAdaptersHeader.Resize += delegate { PositionShowVirtualCheckbox(); };
            Shown += delegate
            {
                SetSafeSplitterDistance(215);
                PositionShowVirtualCheckbox();
            };

            ResumeLayout(false);
        }

        private void PositionShowVirtualCheckbox()
        {
            if (_pnlAdaptersHeader == null || _chkShowVirtual == null)
            {
                return;
            }
            int x = Math.Max(150, _pnlAdaptersHeader.ClientSize.Width - _chkShowVirtual.Width - 10);
            _chkShowVirtual.Location = new Point(x, 7);
        }

        private void SetSafeSplitterDistance(int desired)
        {
            if (_split == null || WindowState == FormWindowState.Minimized)
            {
                return;
            }
            int minDist = _split.Panel1MinSize;
            int maxDist = _split.Height - _split.Panel2MinSize - _split.SplitterWidth;
            if (maxDist <= minDist)
            {
                return;
            }
            int clamped = desired;
            if (clamped < minDist)
            {
                clamped = minDist;
            }
            else if (clamped > maxDist)
            {
                clamped = maxDist;
            }
            _split.SplitterDistance = clamped;
        }

        private static Button MakeButton(string text, int width)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Width = width;
            btn.Height = 28;
            btn.Margin = new Padding(0, 0, 5, 0);
            return btn;
        }

        public void RefreshAll()
        {
            _chkShowVirtual.Checked = _context.Config.ShowVirtualAdapters;
            RefreshAdapters();
            RefreshProfiles();
            UpdateButtonStates();
        }

        private void RefreshAdapters()
        {
            string prevSelectedName = null;
            AdapterInfo prev = GetSelectedAdapter();
            if (prev != null)
            {
                prevSelectedName = prev.Name;
            }

            _adapters = NetworkService.GetAdapters(_context.Config.ShowVirtualAdapters);
            _lvAdapters.BeginUpdate();
            _lvAdapters.Items.Clear();

            for (int i = 0; i < _adapters.Count; i++)
            {
                AdapterInfo a = _adapters[i];
                ListViewItem item = new ListViewItem(string.Format("{0} {1}", a.GetStatusSymbol(), a.Name));
                item.SubItems.Add(a.GetStatusText());
                item.SubItems.Add(a.DhcpEnabled ? "DHCP" : "Статика");
                item.SubItems.Add(a.GetIpWithMaskDisplay());
                item.SubItems.Add(a.GetGatewayDisplay());
                item.SubItems.Add(a.GetDnsDisplay());
                item.Tag = a;
                item.ToolTipText = a.Description;
                if (!a.IsEnabled)
                {
                    item.ForeColor = SystemColors.GrayText;
                }
                _lvAdapters.Items.Add(item);

                if (prevSelectedName != null && string.Equals(prevSelectedName, a.Name, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                }
            }

            if (_lvAdapters.SelectedItems.Count == 0 && _lvAdapters.Items.Count > 0)
            {
                _lvAdapters.Items[0].Selected = true;
            }
            _lvAdapters.EndUpdate();
        }

        private void RefreshProfiles()
        {
            string prevId = null;
            NetworkProfile prev = GetSelectedProfile();
            if (prev != null)
            {
                prevId = prev.Id;
            }

            _lvProfiles.BeginUpdate();
            _lvProfiles.Items.Clear();

            List<NetworkProfile> profiles = _context.Config.Profiles;
            for (int i = 0; i < profiles.Count; i++)
            {
                NetworkProfile p = profiles[i];
                ListViewItem item = new ListViewItem(p.Name);
                item.SubItems.Add(p.IsUniversal ? "(Любая карта)" : p.TargetAdapterName);
                item.SubItems.Add(p.UseDhcp ? "DHCP" : "Статика");
                item.SubItems.Add(p.UseDhcp ? "Авто" : p.GetShortSummary());
                item.SubItems.Add(string.IsNullOrWhiteSpace(p.Gateway) ? "—" : p.Gateway);
                item.SubItems.Add(p.GetDnsSummary());
                item.Tag = p;
                _lvProfiles.Items.Add(item);

                if (prevId != null && string.Equals(prevId, p.Id, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                }
            }

            _lvProfiles.EndUpdate();
        }

        private AdapterInfo GetSelectedAdapter()
        {
            if (_lvAdapters.SelectedItems.Count == 0)
            {
                return null;
            }
            return _lvAdapters.SelectedItems[0].Tag as AdapterInfo;
        }

        private NetworkProfile GetSelectedProfile()
        {
            if (_lvProfiles.SelectedItems.Count == 0)
            {
                return null;
            }
            return _lvProfiles.SelectedItems[0].Tag as NetworkProfile;
        }

        private void UpdateButtonStates()
        {
            AdapterInfo adapter = GetSelectedAdapter();
            NetworkProfile profile = GetSelectedProfile();

            if (adapter != null)
            {
                _btnToggleAdapter.Enabled = true;
                _btnToggleAdapter.Text = adapter.IsEnabled ? "Выключить карту" : "Включить карту";
            }
            else
            {
                _btnToggleAdapter.Enabled = false;
                _btnToggleAdapter.Text = "Выключить карту";
            }

            _btnApply.Enabled = (adapter != null && adapter.IsEnabled && profile != null);
        }

        private void ChkShowVirtual_CheckedChanged(object sender, EventArgs e)
        {
            if (_context.Config.ShowVirtualAdapters != _chkShowVirtual.Checked)
            {
                _context.SetShowVirtualAdapters(_chkShowVirtual.Checked);
                RefreshAdapters();
                UpdateButtonStates();
            }
        }

        private void QuickSaveSelectedAdapter()
        {
            AdapterInfo adapter = GetSelectedAdapter();
            if (adapter == null)
            {
                MessageBox.Show(this, "Выберите сетевую карту в верхнем списке.", "NetTray", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _context.PromptQuickSave(adapter, this);
            RefreshProfiles();
        }

        private void BtnDhcpQuick_Click(object sender, EventArgs e)
        {
            AdapterInfo adapter = GetSelectedAdapter();
            if (adapter == null)
            {
                return;
            }
            _context.ApplyDhcpToAdapter(adapter);
        }

        private void BtnToggleAdapter_Click(object sender, EventArgs e)
        {
            AdapterInfo adapter = GetSelectedAdapter();
            if (adapter == null)
            {
                return;
            }
            _context.ToggleAdapterEnabled(adapter);
        }

        private void AddProfile()
        {
            AdapterInfo selectedAdapter = GetSelectedAdapter();
            using (ProfileEditorForm dlg = new ProfileEditorForm(null, _adapters, selectedAdapter, true))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _context.Config.Profiles.Add(dlg.ResultProfile);
                    _context.SaveConfig();
                    RefreshProfiles();
                }
            }
        }

        private void EditSelectedProfile()
        {
            NetworkProfile selected = GetSelectedProfile();
            if (selected == null)
            {
                return;
            }
            int idx = _context.Config.Profiles.IndexOf(selected);
            if (idx < 0)
            {
                return;
            }
            using (ProfileEditorForm dlg = new ProfileEditorForm(selected, _adapters, null, false))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _context.Config.Profiles[idx] = dlg.ResultProfile;
                    _context.SaveConfig();
                    RefreshProfiles();
                }
            }
        }

        private void DuplicateSelectedProfile()
        {
            NetworkProfile selected = GetSelectedProfile();
            if (selected == null)
            {
                return;
            }
            NetworkProfile copy = selected.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            copy.Name = selected.Name + " (копия)";
            int idx = _context.Config.Profiles.IndexOf(selected);
            if (idx >= 0)
            {
                _context.Config.Profiles.Insert(idx + 1, copy);
            }
            else
            {
                _context.Config.Profiles.Add(copy);
            }
            _context.SaveConfig();
            RefreshProfiles();
        }

        private void DeleteSelectedProfile()
        {
            NetworkProfile selected = GetSelectedProfile();
            if (selected == null)
            {
                return;
            }
            DialogResult res = MessageBox.Show(
                this,
                string.Format("Удалить профиль «{0}»?", selected.Name),
                "Подтверждение",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (res == DialogResult.Yes)
            {
                _context.Config.Profiles.Remove(selected);
                _context.SaveConfig();
                RefreshProfiles();
            }
        }

        private void MoveSelectedProfile(int delta)
        {
            NetworkProfile selected = GetSelectedProfile();
            if (selected == null)
            {
                return;
            }
            List<NetworkProfile> list = _context.Config.Profiles;
            int idx = list.IndexOf(selected);
            int target = idx + delta;
            if (idx < 0 || target < 0 || target >= list.Count)
            {
                return;
            }
            list.RemoveAt(idx);
            list.Insert(target, selected);
            _context.SaveConfig();
            RefreshProfiles();
        }

        private void ApplySelectedProfile()
        {
            AdapterInfo adapter = GetSelectedAdapter();
            NetworkProfile profile = GetSelectedProfile();
            if (adapter == null || profile == null)
            {
                return;
            }
            _context.ApplyProfileToAdapter(adapter, profile);
        }

        private void OpenConfigFolder()
        {
            try
            {
                string configPath = ConfigStore.GetConfigPath();
                if (File.Exists(configPath))
                {
                    Process.Start("explorer.exe", "/select,\"" + configPath + "\"");
                }
                else
                {
                    string dir = Path.GetDirectoryName(configPath);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        Process.Start("explorer.exe", "\"" + dir + "\"");
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось открыть папку конфига: " + ex.Message, "NetTray", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
