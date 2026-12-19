using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TelaControl
{
    public class TrayManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly Icon _trayIcon;

        public event Action OpenRequested;
        public event Action<ColorPreset> PresetRequested;
        public event Action ResetAllRequested;
        public event Action<MonitorInfo> ToggleMonitorPowerRequested;
        public event Action TurnOnAllRequested;
        public event Action BlackoutAllRequested;
        public event Action StandbyAllRequested;
        public event Action ExitRequested;
        public Func<IList<MonitorInfo>> MonitorsProvider;

        public TrayManager()
        {
            _trayIcon = CreateTrayIcon();
            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = _trayIcon;
            _notifyIcon.Text = "TelaControl — Controle de Telas";
            _notifyIcon.Visible = true;
            _notifyIcon.DoubleClick += delegate
            {
                if (OpenRequested != null) OpenRequested();
            };

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem openItem = new ToolStripMenuItem("Abrir TelaControl");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += delegate
            {
                if (OpenRequested != null) OpenRequested();
            };
            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem presetsMenu = new ToolStripMenuItem("Perfis de Cor (Todas as Telas)");
            List<ColorPreset> presets = ColorPreset.GetDefaults();
            for (int i = 0; i < presets.Count; i++)
            {
                ColorPreset preset = presets[i];
                ToolStripMenuItem item = new ToolStripMenuItem(string.Format("{0} ({1}K)", preset.Name, preset.TemperatureKelvin));
                item.Click += delegate
                {
                    if (PresetRequested != null) PresetRequested(preset);
                };
                presetsMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(presetsMenu);

            ToolStripMenuItem resetItem = new ToolStripMenuItem("Restaurar Cores Padrão");
            resetItem.Click += delegate
            {
                if (ResetAllRequested != null) ResetAllRequested();
            };
            menu.Items.Add(resetItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem powerSubmenu = new ToolStripMenuItem("Ligar / Desligar Telas");
            menu.Opening += delegate
            {
                powerSubmenu.DropDownItems.Clear();
                if (MonitorsProvider != null)
                {
                    IList<MonitorInfo> list = MonitorsProvider();
                    if (list != null)
                    {
                        for (int i = 0; i < list.Count; i++)
                        {
                            MonitorInfo captured = list[i];
                            string itemLabel = captured.IsActive
                                ? string.Format("● Tela {0}: {1} — Desligar", captured.Index, captured.DisplayTitle)
                                : string.Format("○ Tela {0}: {1} (Desligada) — Ligar", captured.Index, captured.DisplayTitle);
                            ToolStripMenuItem monItem = new ToolStripMenuItem(itemLabel);
                            monItem.Click += delegate
                            {
                                if (ToggleMonitorPowerRequested != null) ToggleMonitorPowerRequested(captured);
                            };
                            powerSubmenu.DropDownItems.Add(monItem);
                        }
                    }
                }
                if (powerSubmenu.DropDownItems.Count == 0)
                {
                    ToolStripMenuItem empty = new ToolStripMenuItem("(Nenhuma tela detectada)");
                    empty.Enabled = false;
                    powerSubmenu.DropDownItems.Add(empty);
                }
            };
            menu.Items.Add(powerSubmenu);

            ToolStripMenuItem turnOnAllItem = new ToolStripMenuItem("Ligar / Acender Todas as Telas");
            turnOnAllItem.Click += delegate
            {
                if (TurnOnAllRequested != null) TurnOnAllRequested();
            };
            menu.Items.Add(turnOnAllItem);

            ToolStripMenuItem blackoutAllItem = new ToolStripMenuItem("Apagar Todas (Tela Preta)");
            blackoutAllItem.Click += delegate
            {
                if (BlackoutAllRequested != null) BlackoutAllRequested();
            };
            menu.Items.Add(blackoutAllItem);

            ToolStripMenuItem standbyAllItem = new ToolStripMenuItem("Desligar Todas (Standby)");
            standbyAllItem.Click += delegate
            {
                if (StandbyAllRequested != null) StandbyAllRequested();
            };
            menu.Items.Add(standbyAllItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Sair");
            exitItem.Click += delegate
            {
                if (ExitRequested != null) ExitRequested();
            };
            menu.Items.Add(exitItem);

            _notifyIcon.ContextMenuStrip = menu;
        }

        public void ShowBalloon(string title, string text)
        {
            try
            {
                _notifyIcon.ShowBalloonTip(2200, title, text, ToolTipIcon.Info);
            }
            catch
            {
                // Ignore balloon failures
            }
        }

        private static Icon CreateTrayIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (LinearGradientBrush grad = new LinearGradientBrush(
                    new Point(3, 5), new Point(29, 22),
                    Color.FromArgb(255, 255, 152, 56),
                    Color.FromArgb(255, 56, 189, 248)))
                {
                    g.FillRectangle(grad, 3, 5, 26, 17);
                }

                using (Pen borderPen = new Pen(Color.FromArgb(255, 241, 245, 249), 2.0f))
                {
                    g.DrawRectangle(borderPen, 3, 5, 26, 17);
                }

                using (SolidBrush stand = new SolidBrush(Color.FromArgb(255, 148, 163, 184)))
                {
                    g.FillRectangle(stand, 13, 22, 6, 4);
                    g.FillRectangle(stand, 9, 26, 14, 3);
                }

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        public void Dispose()
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            if (_trayIcon != null)
            {
                _trayIcon.Dispose();
            }
        }
    }
}
