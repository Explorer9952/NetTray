using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows.Forms;

namespace NetTray
{
    public class TrayApplicationContext : ApplicationContext
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly Control _marshalControl;
        private readonly Font _boldMenuFont;
        private readonly Icon _idleIcon;
        private readonly Icon _busyIcon;
        private readonly HashSet<int> _busyAdapterIndices;
        private readonly object _busyLock = new object();
        private readonly System.Windows.Forms.Timer _refreshTimer;
        private readonly bool _testMode;
        private bool _cleanedUp;

        private ManagerForm _managerForm;
        private List<AdapterInfo> _cachedAdapters;

        public AppConfig Config { get; private set; }

        internal ContextMenuStrip ContextMenu
        {
            get { return _menu; }
        }

        internal int MenuItemCount
        {
            get { return _menu != null ? _menu.Items.Count : 0; }
        }

        public TrayApplicationContext()
            : this(false)
        {
        }

        internal TrayApplicationContext(bool testMode)
        {
            _testMode = testMode;
            _marshalControl = new Control();
            _marshalControl.CreateControl();
            IntPtr unusedHandle = _marshalControl.Handle;

            _busyAdapterIndices = new HashSet<int>();
            _cachedAdapters = new List<AdapterInfo>();
            Config = testMode ? new AppConfig() : ConfigStore.Load(null);

            _idleIcon = IconHelper.CreateTrayIcon(32, false);
            _busyIcon = IconHelper.CreateTrayIcon(32, true);

            _menu = new ContextMenuStrip();
            _boldMenuFont = new Font(_menu.Font, FontStyle.Bold);
            _menu.Items.Add("Загрузка...");
            _menu.Opening += Menu_Opening;

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = _idleIcon;
            _notifyIcon.ContextMenuStrip = _menu;
            _notifyIcon.Text = "NetTray — Профили сетевых карт";
            _notifyIcon.Visible = !testMode;
            _notifyIcon.MouseClick += NotifyIcon_MouseClick;
            _notifyIcon.DoubleClick += delegate { ShowManagerForm(); };

            _refreshTimer = new System.Windows.Forms.Timer();
            _refreshTimer.Interval = 700;
            _refreshTimer.Tick += delegate
            {
                _refreshTimer.Stop();
                RefreshTooltipAndCache();
                if (_managerForm != null && !_managerForm.IsDisposed && _managerForm.Visible)
                {
                    _managerForm.RefreshAll();
                }
            };

            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;

            if (!testMode)
            {
                RefreshTooltipAndCache();
            }
        }

        private void OnNetworkChanged(object sender, EventArgs e)
        {
            ScheduleUiRefresh();
        }

        private void ScheduleUiRefresh()
        {
            PostToUi(delegate
            {
                if (_refreshTimer != null)
                {
                    _refreshTimer.Stop();
                    _refreshTimer.Start();
                }
            });
        }

        private void NotifyIcon_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowManagerForm();
            }
        }

        private void RefreshTooltipAndCache()
        {
            try
            {
                _cachedAdapters = NetworkService.GetAdapters(Config.ShowVirtualAdapters);
                string tooltip = BuildTooltipText(_cachedAdapters);
                _notifyIcon.Text = tooltip;
            }
            catch
            {
            }
        }

        private static string BuildTooltipText(List<AdapterInfo> adapters)
        {
            if (adapters == null || adapters.Count == 0)
            {
                return "NetTray — Нет сетевых карт";
            }

            List<string> lines = new List<string>();
            lines.Add("NetTray:");
            for (int i = 0; i < adapters.Count && i < 3; i++)
            {
                AdapterInfo a = adapters[i];
                lines.Add(string.Format("{0}: {1}", a.Name, a.GetPrimaryIpDisplay()));
            }
            string text = string.Join(Environment.NewLine, lines.ToArray());
            if (text.Length > 63)
            {
                text = text.Substring(0, 60) + "...";
            }
            return text;
        }

        private void Menu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = false;
            RebuildContextMenu();
        }

        internal void RebuildContextMenu()
        {
            _menu.SuspendLayout();
            ClearAndDisposeMenuItems();

            List<AdapterInfo> allAdapters = NetworkService.GetAdapters(true);
            List<AdapterInfo> visibleAdapters = new List<AdapterInfo>();
            for (int i = 0; i < allAdapters.Count; i++)
            {
                AdapterInfo a = allAdapters[i];
                bool hasBoundProfile = HasBoundProfileFor(a);
                if (Config.ShowVirtualAdapters || a.IsPhysical || hasBoundProfile)
                {
                    visibleAdapters.Add(a);
                }
            }
            _cachedAdapters = visibleAdapters;

            if (visibleAdapters.Count == 0)
            {
                ToolStripMenuItem emptyItem = new ToolStripMenuItem("Сетевые карты не найдены");
                emptyItem.Enabled = false;
                _menu.Items.Add(emptyItem);
            }
            else
            {
                for (int i = 0; i < visibleAdapters.Count; i++)
                {
                    _menu.Items.Add(BuildAdapterSubmenu(visibleAdapters[i]));
                }

                _menu.Items.Add(new ToolStripSeparator());
                _menu.Items.Add(BuildQuickToggleSubmenu(visibleAdapters));
            }

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miManage = new ToolStripMenuItem("Управление профилями...");
            miManage.Font = _boldMenuFont;
            miManage.Click += delegate { ShowManagerForm(); };
            _menu.Items.Add(miManage);

            ToolStripMenuItem miVirtual = new ToolStripMenuItem("Показывать виртуальные адаптеры");
            miVirtual.Checked = Config.ShowVirtualAdapters;
            miVirtual.Click += delegate { SetShowVirtualAdapters(!Config.ShowVirtualAdapters); };
            _menu.Items.Add(miVirtual);

            ToolStripMenuItem miAutostart = new ToolStripMenuItem("Автозапуск с Windows");
            miAutostart.Checked = NetworkService.IsAutostartEnabled();
            miAutostart.Click += MiAutostart_Click;
            _menu.Items.Add(miAutostart);

            ToolStripMenuItem miNotify = new ToolStripMenuItem("Уведомления");
            miNotify.Checked = Config.ShowNotifications;
            miNotify.Click += delegate
            {
                Config.ShowNotifications = !Config.ShowNotifications;
                SaveConfig();
            };
            _menu.Items.Add(miNotify);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miExit = new ToolStripMenuItem("Выход");
            miExit.Click += delegate { ExitThread(); };
            _menu.Items.Add(miExit);

            _menu.ResumeLayout();
        }

        private void ClearAndDisposeMenuItems()
        {
            if (_menu.Items.Count == 0)
            {
                return;
            }
            ToolStripItem[] oldItems = new ToolStripItem[_menu.Items.Count];
            _menu.Items.CopyTo(oldItems, 0);
            _menu.Items.Clear();
            for (int i = 0; i < oldItems.Length; i++)
            {
                try
                {
                    oldItems[i].Dispose();
                }
                catch
                {
                }
            }
        }

        private bool HasBoundProfileFor(AdapterInfo adapter)
        {
            for (int i = 0; i < Config.Profiles.Count; i++)
            {
                if (Config.Profiles[i].IsBoundToAdapter(adapter))
                {
                    return true;
                }
            }
            return false;
        }

        private ToolStripMenuItem BuildQuickToggleSubmenu(List<AdapterInfo> adapters)
        {
            ToolStripMenuItem toggleMenu = new ToolStripMenuItem("Вкл / Выкл сетевые карты");
            for (int i = 0; i < adapters.Count; i++)
            {
                AdapterInfo a = adapters[i];
                bool busy = IsAdapterBusy(a.InterfaceIndex);
                string stateHint = a.IsEnabled ? "Включена — выключить" : "Выключена — включить";
                string text = busy
                    ? string.Format("{0}  (выполняется...)", a.Name)
                    : string.Format("{0}  ({1})", a.Name, stateHint);
                ToolStripMenuItem item = new ToolStripMenuItem(text);
                item.Checked = a.IsEnabled;
                item.Enabled = !busy;
                AdapterInfo captured = a;
                item.Click += delegate { ToggleAdapterEnabled(captured); };
                toggleMenu.DropDownItems.Add(item);
            }
            return toggleMenu;
        }

        private ToolStripMenuItem BuildAdapterSubmenu(AdapterInfo adapter)
        {
            bool busy = IsAdapterBusy(adapter.InterfaceIndex);
            string title = busy
                ? string.Format("{0} {1}  [Применение...]", adapter.GetStatusSymbol(), adapter.Name)
                : string.Format("{0} {1}  [{2}]", adapter.GetStatusSymbol(), adapter.Name, adapter.GetPrimaryIpDisplay());

            ToolStripMenuItem parent = new ToolStripMenuItem(title);

            ToolStripMenuItem miStatus = new ToolStripMenuItem(adapter.GetDetailsSummary());
            miStatus.Enabled = false;
            parent.DropDownItems.Add(miStatus);

            parent.DropDownItems.Add(new ToolStripSeparator());

            AdapterInfo capturedAdapter = adapter;
            ToolStripMenuItem miToggle = new ToolStripMenuItem(adapter.IsEnabled ? "Выключить карту" : "Включить карту");
            if (!adapter.IsEnabled)
            {
                miToggle.Font = _boldMenuFont;
            }
            miToggle.Enabled = !busy;
            miToggle.Click += delegate { ToggleAdapterEnabled(capturedAdapter); };
            parent.DropDownItems.Add(miToggle);

            if (adapter.IsEnabled)
            {
                ToolStripMenuItem miRestart = new ToolStripMenuItem("Перезапустить карту");
                miRestart.Enabled = !busy;
                miRestart.Click += delegate { RestartAdapter(capturedAdapter); };
                parent.DropDownItems.Add(miRestart);
            }

            parent.DropDownItems.Add(new ToolStripSeparator());

            List<NetworkProfile> boundProfiles = new List<NetworkProfile>();
            List<NetworkProfile> universalProfiles = new List<NetworkProfile>();
            bool anyNamedDhcpActive = false;

            for (int i = 0; i < Config.Profiles.Count; i++)
            {
                NetworkProfile p = Config.Profiles[i];
                if (p.IsBoundToAdapter(adapter))
                {
                    boundProfiles.Add(p);
                    if (p.UseDhcp && NetworkService.IsProfileActiveOnAdapter(adapter, p))
                    {
                        anyNamedDhcpActive = true;
                    }
                }
                else if (p.IsUniversal)
                {
                    universalProfiles.Add(p);
                    if (p.UseDhcp && NetworkService.IsProfileActiveOnAdapter(adapter, p))
                    {
                        anyNamedDhcpActive = true;
                    }
                }
            }

            ToolStripMenuItem miDhcp = new ToolStripMenuItem("DHCP (Автоматически)");
            miDhcp.Checked = adapter.IsEnabled && adapter.DhcpEnabled && !adapter.HasStaticDns && !anyNamedDhcpActive;
            miDhcp.Enabled = adapter.IsEnabled && !busy;
            miDhcp.Click += delegate { ApplyDhcpToAdapter(capturedAdapter); };
            parent.DropDownItems.Add(miDhcp);

            for (int i = 0; i < boundProfiles.Count; i++)
            {
                parent.DropDownItems.Add(CreateProfileMenuItem(adapter, boundProfiles[i], busy));
            }

            if (boundProfiles.Count > 0 && universalProfiles.Count > 0)
            {
                parent.DropDownItems.Add(new ToolStripSeparator());
            }

            for (int i = 0; i < universalProfiles.Count; i++)
            {
                parent.DropDownItems.Add(CreateProfileMenuItem(adapter, universalProfiles[i], busy));
            }

            parent.DropDownItems.Add(new ToolStripSeparator());

            ToolStripMenuItem miSaveCurrent = new ToolStripMenuItem("Сохранить текущие настройки...");
            miSaveCurrent.Click += delegate { PromptQuickSave(capturedAdapter, null); };
            parent.DropDownItems.Add(miSaveCurrent);

            ToolStripMenuItem miNewProfile = new ToolStripMenuItem("Новый профиль для этой карты...");
            miNewProfile.Click += delegate { PromptNewProfileForAdapter(capturedAdapter); };
            parent.DropDownItems.Add(miNewProfile);

            if (adapter.IsEnabled && adapter.DhcpEnabled)
            {
                ToolStripMenuItem miRenew = new ToolStripMenuItem("Обновить DHCP (Renew)");
                miRenew.Enabled = !busy;
                miRenew.Click += delegate { RenewDhcpForAdapter(capturedAdapter); };
                parent.DropDownItems.Add(miRenew);
            }

            return parent;
        }

        private ToolStripMenuItem CreateProfileMenuItem(AdapterInfo adapter, NetworkProfile profile, bool busy)
        {
            string label = string.Format("{0}  ({1})", profile.Name, profile.GetShortSummary());
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.Checked = NetworkService.IsProfileActiveOnAdapter(adapter, profile);
            item.Enabled = adapter.IsEnabled && !busy;
            AdapterInfo capturedAdapter = adapter;
            NetworkProfile capturedProfile = profile.Clone();
            item.Click += delegate { ApplyProfileToAdapter(capturedAdapter, capturedProfile); };
            return item;
        }

        public void ShowManagerForm()
        {
            if (_managerForm == null || _managerForm.IsDisposed)
            {
                _managerForm = new ManagerForm(this);
                _managerForm.Show();
            }
            else
            {
                if (_managerForm.WindowState == FormWindowState.Minimized)
                {
                    _managerForm.WindowState = FormWindowState.Normal;
                }
                _managerForm.RefreshAll();
                _managerForm.Activate();
            }
        }

        public void SaveConfig()
        {
            try
            {
                ConfigStore.Save(Config, null);
            }
            catch (Exception ex)
            {
                ShowBalloon("NetTray — Ошибка сохранения", ex.Message, ToolTipIcon.Error);
            }
        }

        public void SetShowVirtualAdapters(bool show)
        {
            Config.ShowVirtualAdapters = show;
            SaveConfig();
            RefreshTooltipAndCache();
        }

        public void PromptQuickSave(AdapterInfo adapter, IWin32Window owner)
        {
            if (adapter == null)
            {
                return;
            }
            using (QuickSaveForm dlg = new QuickSaveForm(adapter))
            {
                DialogResult res = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
                if (res == DialogResult.OK)
                {
                    NetworkProfile profile = NetworkService.CreateProfileFromAdapter(adapter, dlg.ProfileName, dlg.BindToAdapter);
                    Config.Profiles.Add(profile);
                    SaveConfig();
                    ShowBalloon("NetTray", string.Format("Профиль «{0}» сохранён.", profile.Name), ToolTipIcon.Info);
                    if (_managerForm != null && !_managerForm.IsDisposed && _managerForm.Visible)
                    {
                        _managerForm.RefreshAll();
                    }
                }
            }
        }

        private void PromptNewProfileForAdapter(AdapterInfo adapter)
        {
            List<AdapterInfo> all = NetworkService.GetAdapters(true);
            using (ProfileEditorForm dlg = new ProfileEditorForm(null, all, adapter, true))
            {
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    Config.Profiles.Add(dlg.ResultProfile);
                    SaveConfig();
                    ShowBalloon("NetTray", string.Format("Профиль «{0}» добавлен.", dlg.ResultProfile.Name), ToolTipIcon.Info);
                    if (_managerForm != null && !_managerForm.IsDisposed && _managerForm.Visible)
                    {
                        _managerForm.RefreshAll();
                    }
                }
            }
        }

        public void ApplyProfileToAdapter(AdapterInfo adapter, NetworkProfile profile)
        {
            if (!TryBeginAdapterOperation(adapter.InterfaceIndex))
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                string error;
                bool ok = NetworkService.ApplyProfile(adapter, profile, out error);
                FinishAdapterOperation(adapter.InterfaceIndex, delegate
                {
                    if (ok)
                    {
                        ShowBalloon(
                            "NetTray",
                            string.Format("«{0}»: применён профиль «{1}».", adapter.Name, profile.Name),
                            ToolTipIcon.Info);
                    }
                    else
                    {
                        ShowBalloon("NetTray — Ошибка", error, ToolTipIcon.Error);
                    }
                });
            });
        }

        public void ApplyDhcpToAdapter(AdapterInfo adapter)
        {
            NetworkProfile dhcp = new NetworkProfile();
            dhcp.Name = "DHCP (Автоматически)";
            dhcp.UseDhcp = true;
            dhcp.DnsMode = "dhcp";
            ApplyProfileToAdapter(adapter, dhcp);
        }

        public void RenewDhcpForAdapter(AdapterInfo adapter)
        {
            if (!TryBeginAdapterOperation(adapter.InterfaceIndex))
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                string error;
                bool ok = NetworkService.RenewDhcp(adapter, out error);
                FinishAdapterOperation(adapter.InterfaceIndex, delegate
                {
                    if (ok)
                    {
                        ShowBalloon("NetTray", string.Format("«{0}»: DHCP-адрес обновлён.", adapter.Name), ToolTipIcon.Info);
                    }
                    else
                    {
                        ShowBalloon("NetTray — Ошибка", error, ToolTipIcon.Error);
                    }
                });
            });
        }

        public void ToggleAdapterEnabled(AdapterInfo adapter)
        {
            bool targetEnable = !adapter.IsEnabled;
            if (!TryBeginAdapterOperation(adapter.InterfaceIndex))
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                string error;
                bool ok = NetworkService.SetAdapterEnabled(adapter, targetEnable, out error);
                FinishAdapterOperation(adapter.InterfaceIndex, delegate
                {
                    if (ok)
                    {
                        ShowBalloon(
                            "NetTray",
                            string.Format("Карта «{0}» {1}.", adapter.Name, targetEnable ? "включена" : "выключена"),
                            ToolTipIcon.Info);
                    }
                    else
                    {
                        ShowBalloon("NetTray — Ошибка", error, ToolTipIcon.Error);
                    }
                });
            });
        }

        public void RestartAdapter(AdapterInfo adapter)
        {
            if (!TryBeginAdapterOperation(adapter.InterfaceIndex))
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                string error;
                bool ok = NetworkService.RestartAdapter(adapter, out error);
                FinishAdapterOperation(adapter.InterfaceIndex, delegate
                {
                    if (ok)
                    {
                        ShowBalloon(
                            "NetTray",
                            string.Format("Карта «{0}» перезапущена.", adapter.Name),
                            ToolTipIcon.Info);
                    }
                    else
                    {
                        ShowBalloon("NetTray — Ошибка", error, ToolTipIcon.Error);
                    }
                });
            });
        }

        private void MiAutostart_Click(object sender, EventArgs e)
        {
            bool currentlyEnabled = NetworkService.IsAutostartEnabled();
            bool target = !currentlyEnabled;
            string error;
            if (NetworkService.SetAutostart(target, Application.ExecutablePath, out error))
            {
                ShowBalloon(
                    "NetTray",
                    target ? "Автозапуск с Windows включён." : "Автозапуск с Windows отключён.",
                    ToolTipIcon.Info);
            }
            else
            {
                ShowBalloon("NetTray — Ошибка автозапуска", error, ToolTipIcon.Error);
            }
        }

        private bool IsAdapterBusy(int ifIndex)
        {
            lock (_busyLock)
            {
                return _busyAdapterIndices.Contains(ifIndex);
            }
        }

        private bool TryBeginAdapterOperation(int ifIndex)
        {
            lock (_busyLock)
            {
                if (_busyAdapterIndices.Contains(ifIndex))
                {
                    return false;
                }
                _busyAdapterIndices.Add(ifIndex);
            }
            PostToUi(delegate { _notifyIcon.Icon = _busyIcon; });
            return true;
        }

        private void FinishAdapterOperation(int ifIndex, Action callback)
        {
            bool anyBusy;
            lock (_busyLock)
            {
                _busyAdapterIndices.Remove(ifIndex);
                anyBusy = _busyAdapterIndices.Count > 0;
            }

            PostToUi(delegate
            {
                if (!anyBusy)
                {
                    _notifyIcon.Icon = _idleIcon;
                }
                if (callback != null)
                {
                    callback();
                }
                RefreshTooltipAndCache();
                if (_managerForm != null && !_managerForm.IsDisposed && _managerForm.Visible)
                {
                    _managerForm.RefreshAll();
                }
            });
        }

        internal void PostToUi(Action action)
        {
            if (action == null || _cleanedUp)
            {
                return;
            }
            if (_marshalControl == null || _marshalControl.IsDisposed || !_marshalControl.IsHandleCreated)
            {
                return;
            }
            if (_marshalControl.InvokeRequired)
            {
                try
                {
                    _marshalControl.BeginInvoke(action);
                }
                catch
                {
                }
            }
            else
            {
                action();
            }
        }

        private void ShowBalloon(string title, string message, ToolTipIcon icon)
        {
            if (_testMode || (!Config.ShowNotifications && icon != ToolTipIcon.Error))
            {
                return;
            }
            string safeText = message ?? string.Empty;
            if (safeText.Length > 250)
            {
                safeText = safeText.Substring(0, 247) + "...";
            }
            _notifyIcon.ShowBalloonTip(3000, title, safeText, icon);
        }

        private void Cleanup()
        {
            if (_cleanedUp)
            {
                return;
            }
            _cleanedUp = true;

            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
            _refreshTimer.Stop();
            _refreshTimer.Dispose();

            if (_managerForm != null && !_managerForm.IsDisposed)
            {
                _managerForm.Close();
                _managerForm.Dispose();
            }

            ClearAndDisposeMenuItems();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _boldMenuFont.Dispose();
            _idleIcon.Dispose();
            _busyIcon.Dispose();
            _marshalControl.Dispose();
        }

        protected override void ExitThreadCore()
        {
            Cleanup();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Cleanup();
            }
            base.Dispose(disposing);
        }
    }
}
