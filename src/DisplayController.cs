using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace TelaControl
{
    public class DisplayController
    {
        private class TargetMeta
        {
            public string FriendlyName;
            public string MonitorDevicePath;
            public bool IsInternal;
            public string ConnectionType;
            public int NativeWidth;
            public int NativeHeight;
            public int NativeRefreshRate;
        }

        private readonly Dictionary<string, Window> _colorOverlays = new Dictionary<string, Window>(StringComparer.OrdinalIgnoreCase);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        public List<MonitorInfo> GetMonitors()
        {
            return GetMonitors(false);
        }

        /// <summary>
        /// Enumerates all active monitors on any Windows computer (laptops, desktops, multi-GPU, N screens).
        /// When probeHardwareSync is false, call ProbeAllHardwareAsync after updating the UI for instant startup.
        /// </summary>
        public List<MonitorInfo> GetMonitors(bool probeHardwareSync)
        {
            Dictionary<string, TargetMeta> metaMap = QueryTargetMetadata();
            List<MonitorInfo> monitors = new List<MonitorInfo>();
            int counter = 0;

            NativeDisplayApi.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
                delegate(IntPtr hMonitor, IntPtr hdcMonitor, ref NativeDisplayApi.RECT lprcMonitor, IntPtr dwData)
                {
                    NativeDisplayApi.MONITORINFOEX info = new NativeDisplayApi.MONITORINFOEX();
                    info.cbSize = Marshal.SizeOf(typeof(NativeDisplayApi.MONITORINFOEX));
                    if (!NativeDisplayApi.GetMonitorInfo(hMonitor, ref info))
                    {
                        return true;
                    }

                    counter++;
                    MonitorInfo m = new MonitorInfo();
                    m.Index = counter;
                    m.HMonitor = hMonitor;
                    m.DeviceName = info.szDevice;
                    m.IsPrimary = (info.dwFlags & 1) != 0;
                    m.BoundsX = info.rcMonitor.Left;
                    m.BoundsY = info.rcMonitor.Top;
                    m.Width = info.rcMonitor.Right - info.rcMonitor.Left;
                    m.Height = info.rcMonitor.Bottom - info.rcMonitor.Top;

                    // Adapter & fallback monitor name
                    NativeDisplayApi.DISPLAY_DEVICE dd = new NativeDisplayApi.DISPLAY_DEVICE();
                    dd.cb = Marshal.SizeOf(typeof(NativeDisplayApi.DISPLAY_DEVICE));
                    if (NativeDisplayApi.EnumDisplayDevices(m.DeviceName, 0, ref dd, 0))
                    {
                        m.FriendlyName = dd.DeviceString;
                        if (!string.IsNullOrEmpty(dd.DeviceID))
                        {
                            m.MonitorDevicePath = dd.DeviceID;
                        }
                    }

                    NativeDisplayApi.DISPLAY_DEVICE adapter = new NativeDisplayApi.DISPLAY_DEVICE();
                    adapter.cb = Marshal.SizeOf(typeof(NativeDisplayApi.DISPLAY_DEVICE));
                    for (uint idx = 0; NativeDisplayApi.EnumDisplayDevices(null, idx, ref adapter, 0); idx++)
                    {
                        if (string.Equals(adapter.DeviceName, m.DeviceName, StringComparison.OrdinalIgnoreCase))
                        {
                            m.AdapterName = adapter.DeviceString;
                            break;
                        }
                    }

                    TargetMeta meta;
                    if (metaMap.TryGetValue(m.DeviceName, out meta))
                    {
                        if (!string.IsNullOrEmpty(meta.FriendlyName))
                        {
                            m.FriendlyName = meta.FriendlyName;
                        }
                        if (!string.IsNullOrEmpty(meta.MonitorDevicePath))
                        {
                            m.MonitorDevicePath = meta.MonitorDevicePath;
                        }
                        m.IsInternal = meta.IsInternal;
                        m.ConnectionType = meta.ConnectionType;
                        m.NativeWidth = meta.NativeWidth;
                        m.NativeHeight = meta.NativeHeight;
                        m.NativeRefreshRate = meta.NativeRefreshRate;
                    }

                    if (string.IsNullOrEmpty(m.FriendlyName) ||
                        string.Equals(m.FriendlyName, "Generic PnP Monitor", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(m.FriendlyName, "Monitor Genérico PnP", StringComparison.OrdinalIgnoreCase))
                    {
                        m.FriendlyName = m.IsInternal ? "Tela do Notebook" : ("Monitor " + m.Index);
                    }

                    // Current resolution, refresh rate, orientation
                    NativeDisplayApi.DEVMODE currentMode = new NativeDisplayApi.DEVMODE();
                    currentMode.dmSize = (ushort)Marshal.SizeOf(typeof(NativeDisplayApi.DEVMODE));
                    if (NativeDisplayApi.EnumDisplaySettingsEx(m.DeviceName, NativeDisplayApi.ENUM_CURRENT_SETTINGS, ref currentMode, 0))
                    {
                        m.Width = (int)currentMode.dmPelsWidth;
                        m.Height = (int)currentMode.dmPelsHeight;
                        m.RefreshRate = (int)currentMode.dmDisplayFrequency;
                        m.Orientation = (int)currentMode.dmDisplayOrientation;
                    }

                    m.SupportedModes = EnumerateSupportedModes(m.DeviceName, m.NativeWidth, m.NativeHeight);
                    m.OriginalRamp = CaptureGammaRamp(m.DeviceName);

                    if (probeHardwareSync)
                    {
                        ProbeHardwareBrightness(m);
                    }

                    monitors.Add(m);
                    return true;
                },
                IntPtr.Zero);

            // Sort consistently across any PC: Primary first, then left-to-right, top-to-bottom
            monitors.Sort(delegate(MonitorInfo a, MonitorInfo b)
            {
                if (a.IsInternal != b.IsInternal) return a.IsInternal ? -1 : 1;
                if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
                int cmpX = a.BoundsX.CompareTo(b.BoundsX);
                if (cmpX != 0) return cmpX;
                return a.BoundsY.CompareTo(b.BoundsY);
            });

            for (int i = 0; i < monitors.Count; i++)
            {
                monitors[i].Index = i + 1;
                if (!monitors[i].IsInternal &&
                    monitors[i].FriendlyName != null &&
                    monitors[i].FriendlyName.StartsWith("Monitor ", StringComparison.OrdinalIgnoreCase))
                {
                    // Normalize generic fallback numbering after sort
                    int dummy;
                    if (int.TryParse(monitors[i].FriendlyName.Substring(8).Trim(), out dummy))
                    {
                        monitors[i].FriendlyName = "Monitor " + monitors[i].Index;
                    }
                }
            }

            // Close stale overlays belonging to disconnected monitors
            CleanupDisconnectedOverlays(monitors);

            return monitors;
        }

        public void ProbeAllHardwareAsync(List<MonitorInfo> monitors, Action<MonitorInfo> onMonitorProbed)
        {
            if (monitors == null) return;
            for (int i = 0; i < monitors.Count; i++)
            {
                MonitorInfo target = monitors[i];
                ThreadPool.QueueUserWorkItem(delegate
                {
                    ProbeHardwareBrightness(target);
                    if (onMonitorProbed != null)
                    {
                        onMonitorProbed(target);
                    }
                });
            }
        }

        private Dictionary<string, TargetMeta> QueryTargetMetadata()
        {
            Dictionary<string, TargetMeta> map = new Dictionary<string, TargetMeta>(StringComparer.OrdinalIgnoreCase);
            try
            {
                uint pathCount;
                uint modeCount;
                int res = NativeDisplayApi.GetDisplayConfigBufferSizes(NativeDisplayApi.QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
                if (res != 0 || pathCount == 0) return map;

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] paths = new NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[pathCount];
                NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[] modes = new NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[modeCount];
                res = NativeDisplayApi.QueryDisplayConfig(NativeDisplayApi.QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (res != 0) return map;

                for (int i = 0; i < pathCount; i++)
                {
                    NativeDisplayApi.DISPLAYCONFIG_SOURCE_DEVICE_NAME src = new NativeDisplayApi.DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                    src.header.type = NativeDisplayApi.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                    src.header.size = (uint)Marshal.SizeOf(typeof(NativeDisplayApi.DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                    src.header.adapterId = paths[i].sourceInfo.adapterId;
                    src.header.id = paths[i].sourceInfo.id;

                    if (NativeDisplayApi.DisplayConfigGetDeviceInfo(ref src) != 0) continue;

                    NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME tgt = new NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    tgt.header.type = NativeDisplayApi.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                    tgt.header.size = (uint)Marshal.SizeOf(typeof(NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME));
                    tgt.header.adapterId = paths[i].targetInfo.adapterId;
                    tgt.header.id = paths[i].targetInfo.id;

                    if (NativeDisplayApi.DisplayConfigGetDeviceInfo(ref tgt) != 0) continue;

                    if (!string.IsNullOrEmpty(src.viewGdiDeviceName) && !map.ContainsKey(src.viewGdiDeviceName))
                    {
                        TargetMeta meta = new TargetMeta();
                        meta.FriendlyName = tgt.monitorFriendlyDeviceName;
                        meta.MonitorDevicePath = tgt.monitorDevicePath;
                        meta.IsInternal = NativeDisplayApi.IsInternalTechnology(tgt.outputTechnology);
                        meta.ConnectionType = NativeDisplayApi.DescribeOutputTechnology(tgt.outputTechnology);

                        // Query exact EDID hardware preferred (native) resolution for this target
                        NativeDisplayApi.DISPLAYCONFIG_TARGET_PREFERRED_MODE pref = new NativeDisplayApi.DISPLAYCONFIG_TARGET_PREFERRED_MODE();
                        pref.header.type = NativeDisplayApi.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_PREFERRED_MODE;
                        pref.header.size = (uint)Marshal.SizeOf(typeof(NativeDisplayApi.DISPLAYCONFIG_TARGET_PREFERRED_MODE));
                        pref.header.adapterId = paths[i].targetInfo.adapterId;
                        pref.header.id = paths[i].targetInfo.id;

                        if (NativeDisplayApi.DisplayConfigGetDeviceInfo(ref pref) == 0 && pref.width > 0 && pref.height > 0)
                        {
                            meta.NativeWidth = (int)pref.width;
                            meta.NativeHeight = (int)pref.height;
                            if (pref.targetMode.vSyncFreq.Denominator > 0)
                            {
                                meta.NativeRefreshRate = (int)Math.Round(
                                    (double)pref.targetMode.vSyncFreq.Numerator / pref.targetMode.vSyncFreq.Denominator);
                            }
                        }

                        map[src.viewGdiDeviceName] = meta;
                    }
                }
            }
            catch
            {
                // Fallback to EnumDisplayDevices
            }

            return map;
        }

        private List<DisplayModeInfo> EnumerateSupportedModes(string deviceName, int nativeWidth, int nativeHeight)
        {
            List<DisplayModeInfo> modes = new List<DisplayModeInfo>();
            HashSet<string> seen = new HashSet<string>();

            NativeDisplayApi.DEVMODE dm = new NativeDisplayApi.DEVMODE();
            dm.dmSize = (ushort)Marshal.SizeOf(typeof(NativeDisplayApi.DEVMODE));

            int modeNum = 0;
            while (NativeDisplayApi.EnumDisplaySettingsEx(deviceName, modeNum, ref dm, 0))
            {
                modeNum++;
                if (dm.dmBitsPerPel < 32) continue;
                if (dm.dmPelsWidth < 640 || dm.dmPelsHeight < 480) continue;

                bool isInterlaced = (dm.dmDisplayFlags & NativeDisplayApi.DM_INTERLACED) != 0;
                if (isInterlaced) continue;

                int w = (int)dm.dmPelsWidth;
                int h = (int)dm.dmPelsHeight;
                int hz = (int)dm.dmDisplayFrequency;

                string key = string.Format("{0}x{1}@{2}", w, h, hz);
                if (seen.Add(key))
                {
                    DisplayModeInfo info = new DisplayModeInfo();
                    info.Width = w;
                    info.Height = h;
                    info.RefreshRate = hz;
                    info.BitsPerPel = (int)dm.dmBitsPerPel;
                    info.IsInterlaced = false;
                    if (nativeWidth > 0 && nativeHeight > 0)
                    {
                        info.IsNativePreferred = (w == nativeWidth && h == nativeHeight);
                        info.ExceedsNative = (w > nativeWidth || h > nativeHeight);
                    }
                    modes.Add(info);
                }
            }

            modes.Sort(delegate(DisplayModeInfo a, DisplayModeInfo b)
            {
                if (a.ExceedsNative != b.ExceedsNative) return a.ExceedsNative ? 1 : -1;
                if (a.IsNativePreferred != b.IsNativePreferred) return a.IsNativePreferred ? -1 : 1;
                int cmp = b.Width.CompareTo(a.Width);
                if (cmp != 0) return cmp;
                cmp = b.Height.CompareTo(a.Height);
                if (cmp != 0) return cmp;
                return b.RefreshRate.CompareTo(a.RefreshRate);
            });

            return modes;
        }

        public void ProbeHardwareBrightness(MonitorInfo monitor)
        {
            if (monitor == null) return;

            // 1. Try WMI for internal laptop panel (matching InstanceName when multiple internal panels exist)
            if (monitor.IsInternal)
            {
                int wmiVal;
                string matchedInstance;
                if (TryGetWmiBrightness(monitor.MonitorDevicePath, out wmiVal, out matchedInstance))
                {
                    monitor.SupportsWmiBrightness = true;
                    monitor.WmiInstanceName = matchedInstance;
                    monitor.HardwareBrightness = wmiVal;
                    monitor.HardwareBrightnessMin = 0;
                    monitor.HardwareBrightnessMax = 100;
                    monitor.HardwareProbeCompleted = true;
                    return;
                }
            }

            // 2. Try DDC/CI via dxva2.dll (universal for external HDMI/DP/DVI/USB-C/VGA monitors)
            try
            {
                uint count;
                if (NativeDisplayApi.GetNumberOfPhysicalMonitorsFromHMONITOR(monitor.HMonitor, out count) && count > 0)
                {
                    NativeDisplayApi.PHYSICAL_MONITOR[] pMonitors = new NativeDisplayApi.PHYSICAL_MONITOR[count];
                    if (NativeDisplayApi.GetPhysicalMonitorsFromHMONITOR(monitor.HMonitor, count, pMonitors))
                    {
                        try
                        {
                            for (int i = 0; i < pMonitors.Length; i++)
                            {
                                uint minB, curB, maxB;
                                if (!monitor.SupportsDdcBrightness &&
                                    NativeDisplayApi.GetMonitorBrightness(pMonitors[i].hPhysicalMonitor, out minB, out curB, out maxB) &&
                                    maxB > minB)
                                {
                                    monitor.SupportsDdcBrightness = true;
                                    monitor.HardwareBrightnessMin = (int)minB;
                                    monitor.HardwareBrightnessMax = (int)maxB;
                                    monitor.HardwareBrightness = (int)curB;
                                }

                                uint minC, curC, maxC;
                                if (!monitor.SupportsDdcContrast &&
                                    NativeDisplayApi.GetMonitorContrast(pMonitors[i].hPhysicalMonitor, out minC, out curC, out maxC) &&
                                    maxC > minC)
                                {
                                    monitor.SupportsDdcContrast = true;
                                    monitor.HardwareContrastMin = (int)minC;
                                    monitor.HardwareContrastMax = (int)maxC;
                                    monitor.HardwareContrast = (int)curC;
                                }
                            }
                        }
                        finally
                        {
                            NativeDisplayApi.DestroyPhysicalMonitors(count, pMonitors);
                        }
                    }
                }
            }
            catch
            {
                // DDC/CI unsupported on this display
            }

            // 3. Fallback: some laptops report internal panel as generic on older drivers; try WMI if primary & no DDC
            if (!monitor.SupportsDdcBrightness && !monitor.SupportsWmiBrightness && monitor.IsPrimary)
            {
                int wmiVal;
                string matchedInstance;
                if (TryGetWmiBrightness(monitor.MonitorDevicePath, out wmiVal, out matchedInstance))
                {
                    monitor.SupportsWmiBrightness = true;
                    monitor.WmiInstanceName = matchedInstance;
                    monitor.HardwareBrightness = wmiVal;
                    monitor.HardwareBrightnessMin = 0;
                    monitor.HardwareBrightnessMax = 100;
                }
            }

            monitor.HardwareProbeCompleted = true;
        }

        private bool TryGetWmiBrightness(string devicePathHint, out int brightness, out string matchedInstance)
        {
            brightness = 75;
            matchedInstance = null;
            try
            {
                string hardwareIdFragment = ExtractDisplayHardwareId(devicePathHint);
                ManagementScope scope = new ManagementScope(@"\\.\root\wmi");
                SelectQuery query = new SelectQuery("WmiMonitorBrightness");
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
                {
                    using (ManagementObjectCollection results = searcher.Get())
                    {
                        int firstVal = -1;
                        string firstInst = null;

                        foreach (ManagementObject obj in results)
                        {
                            object val = obj["CurrentBrightness"];
                            string inst = obj["InstanceName"] != null ? obj["InstanceName"].ToString() : null;
                            if (val == null) continue;

                            int current = Convert.ToInt32(val);
                            if (firstVal < 0)
                            {
                                firstVal = current;
                                firstInst = inst;
                            }

                            if (!string.IsNullOrEmpty(hardwareIdFragment) &&
                                !string.IsNullOrEmpty(inst) &&
                                inst.IndexOf(hardwareIdFragment, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                brightness = current;
                                matchedInstance = inst;
                                return true;
                            }
                        }

                        if (firstVal >= 0)
                        {
                            brightness = firstVal;
                            matchedInstance = firstInst;
                            return true;
                        }
                    }
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        private static string ExtractDisplayHardwareId(string devicePath)
        {
            if (string.IsNullOrEmpty(devicePath)) return null;
            // Example: \\?\DISPLAY#BOE07A2#4&2d... -> returns BOE07A2
            int idx = devicePath.IndexOf("DISPLAY#", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int start = idx + 8;
            int end = devicePath.IndexOf('#', start);
            if (end <= start) return null;
            return devicePath.Substring(start, end - start);
        }

        public bool SetHardwareBrightness(MonitorInfo monitor, int value)
        {
            if (monitor == null) return false;
            int clamped = Math.Max(monitor.HardwareBrightnessMin, Math.Min(monitor.HardwareBrightnessMax, value));

            if (monitor.SupportsWmiBrightness)
            {
                try
                {
                    ManagementScope scope = new ManagementScope(@"\\.\root\wmi");
                    SelectQuery query = new SelectQuery("WmiMonitorBrightnessMethods");
                    using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
                    {
                        using (ManagementObjectCollection results = searcher.Get())
                        {
                            foreach (ManagementObject obj in results)
                            {
                                string inst = obj["InstanceName"] != null ? obj["InstanceName"].ToString() : null;
                                if (!string.IsNullOrEmpty(monitor.WmiInstanceName) &&
                                    !string.IsNullOrEmpty(inst) &&
                                    !string.Equals(inst, monitor.WmiInstanceName, StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }

                                obj.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)clamped });
                                monitor.HardwareBrightness = clamped;
                                return true;
                            }
                        }
                    }
                }
                catch
                {
                    return false;
                }
            }

            if (monitor.SupportsDdcBrightness)
            {
                try
                {
                    uint count;
                    if (NativeDisplayApi.GetNumberOfPhysicalMonitorsFromHMONITOR(monitor.HMonitor, out count) && count > 0)
                    {
                        NativeDisplayApi.PHYSICAL_MONITOR[] pMonitors = new NativeDisplayApi.PHYSICAL_MONITOR[count];
                        if (NativeDisplayApi.GetPhysicalMonitorsFromHMONITOR(monitor.HMonitor, count, pMonitors))
                        {
                            try
                            {
                                bool anyOk = false;
                                for (int i = 0; i < pMonitors.Length; i++)
                                {
                                    if (NativeDisplayApi.SetMonitorBrightness(pMonitors[i].hPhysicalMonitor, (uint)clamped))
                                    {
                                        anyOk = true;
                                    }
                                }
                                if (anyOk) monitor.HardwareBrightness = clamped;
                                return anyOk;
                            }
                            finally
                            {
                                NativeDisplayApi.DestroyPhysicalMonitors(count, pMonitors);
                            }
                        }
                    }
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        public bool SetHardwareContrast(MonitorInfo monitor, int value)
        {
            if (monitor == null || !monitor.SupportsDdcContrast) return false;
            int clamped = Math.Max(monitor.HardwareContrastMin, Math.Min(monitor.HardwareContrastMax, value));

            try
            {
                uint count;
                if (NativeDisplayApi.GetNumberOfPhysicalMonitorsFromHMONITOR(monitor.HMonitor, out count) && count > 0)
                {
                    NativeDisplayApi.PHYSICAL_MONITOR[] pMonitors = new NativeDisplayApi.PHYSICAL_MONITOR[count];
                    if (NativeDisplayApi.GetPhysicalMonitorsFromHMONITOR(monitor.HMonitor, count, pMonitors))
                    {
                        try
                        {
                            bool anyOk = false;
                            for (int i = 0; i < pMonitors.Length; i++)
                            {
                                if (NativeDisplayApi.SetMonitorContrast(pMonitors[i].hPhysicalMonitor, (uint)clamped))
                                {
                                    anyOk = true;
                                }
                            }
                            if (anyOk) monitor.HardwareContrast = clamped;
                            return anyOk;
                        }
                        finally
                        {
                            NativeDisplayApi.DestroyPhysicalMonitors(count, pMonitors);
                        }
                    }
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        public NativeDisplayApi.RAMP? CaptureGammaRamp(string deviceName)
        {
            IntPtr hdc = NativeDisplayApi.CreateDC("DISPLAY", deviceName, null, IntPtr.Zero);
            if (hdc == IntPtr.Zero) return null;
            try
            {
                NativeDisplayApi.RAMP ramp = new NativeDisplayApi.RAMP();
                ramp.Red = new ushort[256];
                ramp.Green = new ushort[256];
                ramp.Blue = new ushort[256];
                if (NativeDisplayApi.GetDeviceGammaRamp(hdc, ref ramp))
                {
                    return ramp;
                }
                return null;
            }
            finally
            {
                NativeDisplayApi.DeleteDC(hdc);
            }
        }

        public static void KelvinToRgbMultipliers(int kelvin, out double r, out double g, out double b)
        {
            double temp = Math.Max(1500, Math.Min(12000, kelvin)) / 100.0;

            if (temp <= 66.0)
            {
                r = 255.0;
                g = 99.4708025861 * Math.Log(temp) - 161.1195681661;
                if (temp <= 19.0)
                {
                    b = 0.0;
                }
                else
                {
                    b = 138.5177312231 * Math.Log(temp - 10.0) - 305.0447927307;
                }
            }
            else
            {
                r = 329.698727446 * Math.Pow(temp - 60.0, -0.1332047592);
                g = 288.1221695283 * Math.Pow(temp - 60.0, -0.0755148492);
                b = 255.0;
            }

            r = Math.Max(0.0, Math.Min(255.0, r)) / 255.0;
            g = Math.Max(0.0, Math.Min(255.0, g)) / 255.0;
            b = Math.Max(0.0, Math.Min(255.0, b)) / 255.0;
        }

        public bool ApplyColorSettings(MonitorInfo monitor)
        {
            if (monitor == null) return false;
            MonitorColorState s = monitor.ColorState;

            double kr, kg, kb;
            KelvinToRgbMultipliers(s.TemperatureKelvin, out kr, out kg, out kb);

            double bright = Math.Max(0.20, Math.Min(1.0, s.SoftwareBrightness / 100.0));
            double gamma = Math.Max(0.60, Math.Min(1.80, s.Gamma));

            double rMul = kr * (s.RedGain / 100.0) * bright;
            double gMul = kg * (s.GreenGain / 100.0) * bright;
            double bMul = kb * (s.BlueGain / 100.0) * bright;

            NativeDisplayApi.RAMP fullRamp = BuildGammaRamp(rMul, gMul, bMul, gamma, false);
            bool directOk = TrySetGammaRamp(monitor.DeviceName, fullRamp);

            if (directOk)
            {
                monitor.LastGammaUsedOverlay = false;
                HideColorOverlay(monitor.DeviceName);
                return true;
            }

            // Windows ICM rejects ramps that deviate > 32768 from identity unless GdiIcmGammaRange is enabled.
            // Fallback: apply maximum Windows-safe clamped gamma ramp + lightweight click-through tint/dim overlay.
            NativeDisplayApi.RAMP safeRamp = BuildGammaRamp(rMul, gMul, bMul, gamma, true);
            bool safeOk = TrySetGammaRamp(monitor.DeviceName, safeRamp);

            monitor.LastGammaUsedOverlay = true;
            UpdateFallbackOverlay(monitor, rMul, gMul, bMul, safeOk);
            return true;
        }

        public static NativeDisplayApi.RAMP BuildGammaRamp(double rMul, double gMul, double bMul, double gamma, bool clampToWindowsLimit)
        {
            NativeDisplayApi.RAMP ramp = new NativeDisplayApi.RAMP();
            ramp.Red = new ushort[256];
            ramp.Green = new ushort[256];
            ramp.Blue = new ushort[256];

            double invGamma = 1.0 / gamma;
            for (int i = 0; i < 256; i++)
            {
                double norm = Math.Pow(i / 255.0, invGamma);
                int identity = i * 256;

                ramp.Red[i] = ComputeRampEntry(norm * rMul, identity, clampToWindowsLimit);
                ramp.Green[i] = ComputeRampEntry(norm * gMul, identity, clampToWindowsLimit);
                ramp.Blue[i] = ComputeRampEntry(norm * bMul, identity, clampToWindowsLimit);
            }

            return ramp;
        }

        private static ushort ComputeRampEntry(double scaledNorm, int identity, bool clampToWindowsLimit)
        {
            int val = (int)Math.Round(scaledNorm * 65535.0);
            if (clampToWindowsLimit)
            {
                int minAllowed = Math.Max(0, identity - 30500);
                int maxAllowed = Math.Min(65535, identity + 30500);
                if (val < minAllowed) val = minAllowed;
                if (val > maxAllowed) val = maxAllowed;
            }

            if (val < 0) val = 0;
            if (val > 65535) val = 65535;
            return (ushort)val;
        }

        private bool TrySetGammaRamp(string deviceName, NativeDisplayApi.RAMP ramp)
        {
            IntPtr hdc = NativeDisplayApi.CreateDC("DISPLAY", deviceName, null, IntPtr.Zero);
            if (hdc == IntPtr.Zero) return false;
            try
            {
                return NativeDisplayApi.SetDeviceGammaRamp(hdc, ref ramp);
            }
            finally
            {
                NativeDisplayApi.DeleteDC(hdc);
            }
        }

        private void UpdateFallbackOverlay(MonitorInfo monitor, double rMul, double gMul, double bMul, bool clampedRampApplied)
        {
            double maxChannel = Math.Max(rMul, Math.Max(gMul, bMul));

            double extraDim = 0.0;
            if (maxChannel < (clampedRampApplied ? 0.54 : 0.99))
            {
                extraDim = Math.Min(0.75, (clampedRampApplied ? 0.54 : 1.0) - maxChannel);
            }

            double warmDeficit = 0.0;
            if (rMul > bMul)
            {
                double effectiveBlue = clampedRampApplied ? Math.Max(bMul, 0.53) : 1.0;
                if (effectiveBlue > bMul + 0.03)
                {
                    warmDeficit = Math.Min(0.45, (effectiveBlue - bMul) * 0.65);
                }
            }

            double totalAlpha = Math.Min(0.78, extraDim + warmDeficit);
            if (totalAlpha < 0.02)
            {
                HideColorOverlay(monitor.DeviceName);
                return;
            }

            byte tintR = (byte)(warmDeficit > extraDim ? 255 : 18);
            byte tintG = (byte)(warmDeficit > extraDim ? 128 : 12);
            byte tintB = (byte)(warmDeficit > extraDim ? 24 : 8);
            byte alpha = (byte)Math.Round(totalAlpha * 255.0);

            Color overlayColor = Color.FromArgb(alpha, tintR, tintG, tintB);
            ShowOrUpdateColorOverlay(monitor, overlayColor);
        }

        private void ShowOrUpdateColorOverlay(MonitorInfo monitor, Color color)
        {
            if (Application.Current == null) return;

            Application.Current.Dispatcher.Invoke(new Action(delegate
            {
                Window win;
                if (!_colorOverlays.TryGetValue(monitor.DeviceName, out win) || !win.IsLoaded)
                {
                    win = new Window();
                    win.WindowStyle = WindowStyle.None;
                    win.AllowsTransparency = true;
                    win.ShowInTaskbar = false;
                    win.Topmost = true;
                    win.IsHitTestVisible = false;
                    win.Focusable = false;
                    win.ShowActivated = false;
                    win.ResizeMode = ResizeMode.NoResize;
                    win.Background = new SolidColorBrush(color);

                    win.SourceInitialized += delegate
                    {
                        IntPtr hwnd = new WindowInteropHelper(win).Handle;
                        int exStyle = NativeDisplayApi.GetWindowLong(hwnd, NativeDisplayApi.GWL_EXSTYLE);
                        exStyle |= NativeDisplayApi.WS_EX_TRANSPARENT | NativeDisplayApi.WS_EX_TOOLWINDOW | NativeDisplayApi.WS_EX_NOACTIVATE;
                        NativeDisplayApi.SetWindowLong(hwnd, NativeDisplayApi.GWL_EXSTYLE, exStyle);
                        SetWindowPos(hwnd, HWND_TOPMOST, monitor.BoundsX, monitor.BoundsY, monitor.Width, monitor.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                    };

                    _colorOverlays[monitor.DeviceName] = win;
                    win.Show();
                }
                else
                {
                    win.Background = new SolidColorBrush(color);
                    IntPtr hwnd = new WindowInteropHelper(win).Handle;
                    SetWindowPos(hwnd, HWND_TOPMOST, monitor.BoundsX, monitor.BoundsY, monitor.Width, monitor.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                    if (!win.IsVisible) win.Show();
                }
            }));
        }

        public void HideColorOverlay(string deviceName)
        {
            if (Application.Current == null) return;
            Application.Current.Dispatcher.Invoke(new Action(delegate
            {
                Window win;
                if (_colorOverlays.TryGetValue(deviceName, out win))
                {
                    try { win.Hide(); } catch { }
                }
            }));
        }

        private void CleanupDisconnectedOverlays(List<MonitorInfo> activeMonitors)
        {
            if (Application.Current == null || _colorOverlays.Count == 0) return;

            HashSet<string> active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < activeMonitors.Count; i++)
            {
                active.Add(activeMonitors[i].DeviceName);
            }

            Application.Current.Dispatcher.Invoke(new Action(delegate
            {
                List<string> staleKeys = new List<string>();
                foreach (KeyValuePair<string, Window> kv in _colorOverlays)
                {
                    if (!active.Contains(kv.Key))
                    {
                        try { kv.Value.Close(); } catch { }
                        staleKeys.Add(kv.Key);
                    }
                }
                for (int i = 0; i < staleKeys.Count; i++)
                {
                    _colorOverlays.Remove(staleKeys[i]);
                }
            }));
        }

        public void CloseAllOverlays()
        {
            if (Application.Current == null) return;
            Application.Current.Dispatcher.Invoke(new Action(delegate
            {
                foreach (KeyValuePair<string, Window> kv in _colorOverlays)
                {
                    try { kv.Value.Close(); } catch { }
                }
                _colorOverlays.Clear();
            }));
        }

        public void ResetColorSettings(MonitorInfo monitor)
        {
            if (monitor == null) return;
            monitor.ColorState = new MonitorColorState();
            monitor.LastGammaUsedOverlay = false;
            HideColorOverlay(monitor.DeviceName);

            if (monitor.OriginalRamp.HasValue)
            {
                TrySetGammaRamp(monitor.DeviceName, monitor.OriginalRamp.Value);
            }
            else
            {
                NativeDisplayApi.RAMP linear = BuildGammaRamp(1.0, 1.0, 1.0, 1.0, false);
                TrySetGammaRamp(monitor.DeviceName, linear);
            }
        }

        public bool TryGetCurrentDevMode(string deviceName, out NativeDisplayApi.DEVMODE devMode)
        {
            devMode = new NativeDisplayApi.DEVMODE();
            devMode.dmSize = (ushort)Marshal.SizeOf(typeof(NativeDisplayApi.DEVMODE));
            return NativeDisplayApi.EnumDisplaySettingsEx(deviceName, NativeDisplayApi.ENUM_CURRENT_SETTINGS, ref devMode, 0);
        }

        public bool IsMonitorActive(string deviceName)
        {
            bool found = false;
            NativeDisplayApi.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
                delegate(IntPtr hMonitor, IntPtr hdcMonitor, ref NativeDisplayApi.RECT lprcMonitor, IntPtr dwData)
                {
                    NativeDisplayApi.MONITORINFOEX info = new NativeDisplayApi.MONITORINFOEX();
                    info.cbSize = Marshal.SizeOf(typeof(NativeDisplayApi.MONITORINFOEX));
                    if (NativeDisplayApi.GetMonitorInfo(hMonitor, ref info) &&
                        string.Equals(info.szDevice, deviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        return false;
                    }
                    return true;
                },
                IntPtr.Zero);
            return found;
        }

        private bool TryFindMatchingDriverMode(string deviceName, int targetW, int targetH, int refreshRate, out NativeDisplayApi.DEVMODE matched)
        {
            matched = new NativeDisplayApi.DEVMODE();
            NativeDisplayApi.DEVMODE probe = new NativeDisplayApi.DEVMODE();
            probe.dmSize = (ushort)Marshal.SizeOf(typeof(NativeDisplayApi.DEVMODE));

            bool foundAny = false;
            int modeNum = 0;
            while (NativeDisplayApi.EnumDisplaySettingsEx(deviceName, modeNum, ref probe, 0))
            {
                modeNum++;
                if (probe.dmBitsPerPel < 32) continue;
                if ((probe.dmDisplayFlags & NativeDisplayApi.DM_INTERLACED) != 0) continue;

                if ((int)probe.dmPelsWidth == targetW &&
                    (int)probe.dmPelsHeight == targetH &&
                    (int)probe.dmDisplayFrequency == refreshRate)
                {
                    if (!foundAny || probe.dmDisplayFixedOutput == 0)
                    {
                        matched = probe;
                        foundAny = true;
                        if (probe.dmDisplayFixedOutput == 0) break;
                    }
                }
            }
            return foundAny;
        }

        public int ApplyDisplayMode(MonitorInfo monitor, int width, int height, int refreshRate, int orientation, out NativeDisplayApi.DEVMODE previousMode)
        {
            previousMode = new NativeDisplayApi.DEVMODE();
            if (!TryGetCurrentDevMode(monitor.DeviceName, out previousMode))
            {
                return -1;
            }

            bool prevPortrait = (previousMode.dmDisplayOrientation == 1 || previousMode.dmDisplayOrientation == 3);
            bool nextPortrait = (orientation == 1 || orientation == 3);

            int targetW = width;
            int targetH = height;
            if (nextPortrait && targetW > targetH)
            {
                int tmp = targetW;
                targetW = targetH;
                targetH = tmp;
            }
            else if (!nextPortrait && targetH > targetW && prevPortrait)
            {
                int tmp = targetW;
                targetW = targetH;
                targetH = tmp;
            }

            // Start from the exact driver-enumerated DEVMODE when available so flags/scaling match hardware
            NativeDisplayApi.DEVMODE dm;
            if (TryFindMatchingDriverMode(monitor.DeviceName, targetW, targetH, refreshRate, out dm))
            {
                dm.dmPositionX = previousMode.dmPositionX;
                dm.dmPositionY = previousMode.dmPositionY;
                dm.dmDisplayOrientation = (uint)orientation;
                dm.dmFields = NativeDisplayApi.DM_PELSWIDTH |
                              NativeDisplayApi.DM_PELSHEIGHT |
                              NativeDisplayApi.DM_DISPLAYFREQUENCY |
                              NativeDisplayApi.DM_BITSPERPEL |
                              NativeDisplayApi.DM_DISPLAYFLAGS |
                              NativeDisplayApi.DM_DISPLAYFIXEDOUTPUT |
                              NativeDisplayApi.DM_DISPLAYORIENTATION;
            }
            else
            {
                dm = previousMode;
                dm.dmPelsWidth = (uint)targetW;
                dm.dmPelsHeight = (uint)targetH;
                dm.dmDisplayFrequency = (uint)refreshRate;
                dm.dmDisplayOrientation = (uint)orientation;
                dm.dmFields = NativeDisplayApi.DM_PELSWIDTH |
                              NativeDisplayApi.DM_PELSHEIGHT |
                              NativeDisplayApi.DM_DISPLAYFREQUENCY |
                              NativeDisplayApi.DM_DISPLAYORIENTATION;
            }

            // Pre-validate with CDS_TEST before actually changing the display signal
            int testResult = NativeDisplayApi.ChangeDisplaySettingsEx(
                monitor.DeviceName,
                ref dm,
                IntPtr.Zero,
                NativeDisplayApi.CDS_TEST,
                IntPtr.Zero);

            if (testResult != NativeDisplayApi.DISP_CHANGE_SUCCESSFUL)
            {
                return testResult;
            }

            int result = NativeDisplayApi.ChangeDisplaySettingsEx(
                monitor.DeviceName,
                ref dm,
                IntPtr.Zero,
                NativeDisplayApi.CDS_UPDATEREGISTRY,
                IntPtr.Zero);

            if (result == NativeDisplayApi.DISP_CHANGE_SUCCESSFUL)
            {
                monitor.Width = targetW;
                monitor.Height = targetH;
                monitor.RefreshRate = refreshRate;
                monitor.Orientation = orientation;
            }

            return result;
        }

        public int RevertDisplayMode(MonitorInfo monitor, NativeDisplayApi.DEVMODE previousMode)
        {
            NativeDisplayApi.DEVMODE dm = previousMode;
            dm.dmFields = NativeDisplayApi.DM_PELSWIDTH |
                          NativeDisplayApi.DM_PELSHEIGHT |
                          NativeDisplayApi.DM_DISPLAYFREQUENCY |
                          NativeDisplayApi.DM_DISPLAYORIENTATION;

            int result = NativeDisplayApi.ChangeDisplaySettingsEx(
                monitor.DeviceName,
                ref dm,
                IntPtr.Zero,
                NativeDisplayApi.CDS_UPDATEREGISTRY,
                IntPtr.Zero);

            if (result == NativeDisplayApi.DISP_CHANGE_SUCCESSFUL)
            {
                monitor.Width = (int)dm.dmPelsWidth;
                monitor.Height = (int)dm.dmPelsHeight;
                monitor.RefreshRate = (int)dm.dmDisplayFrequency;
                monitor.Orientation = (int)dm.dmDisplayOrientation;
            }

            return result;
        }

        public bool SetProjectionMode(ProjectionMode mode)
        {
            uint flag = NativeDisplayApi.SDC_TOPOLOGY_EXTEND;
            switch (mode)
            {
                case ProjectionMode.Extend: flag = NativeDisplayApi.SDC_TOPOLOGY_EXTEND; break;
                case ProjectionMode.Clone: flag = NativeDisplayApi.SDC_TOPOLOGY_CLONE; break;
                case ProjectionMode.InternalOnly: flag = NativeDisplayApi.SDC_TOPOLOGY_INTERNAL; break;
                case ProjectionMode.ExternalOnly: flag = NativeDisplayApi.SDC_TOPOLOGY_EXTERNAL; break;
            }

            int res = NativeDisplayApi.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, NativeDisplayApi.SDC_APPLY | flag);
            return res == 0;
        }

        public void IdentifyMonitors(List<MonitorInfo> monitors)
        {
            if (monitors == null || Application.Current == null) return;

            for (int i = 0; i < monitors.Count; i++)
            {
                MonitorInfo m = monitors[i];
                ShowIdentifyBadge(m);
            }
        }

        private void ShowIdentifyBadge(MonitorInfo monitor)
        {
            Window badge = new Window();
            badge.WindowStyle = WindowStyle.None;
            badge.AllowsTransparency = true;
            badge.Background = Brushes.Transparent;
            badge.ShowInTaskbar = false;
            badge.Topmost = true;
            badge.ShowActivated = false;
            badge.Width = 240;
            badge.Height = 148;
            badge.ResizeMode = ResizeMode.NoResize;

            Border card = new Border();
            card.CornerRadius = new CornerRadius(18);
            card.Background = new SolidColorBrush(Color.FromArgb(235, 15, 23, 42));
            card.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            card.BorderThickness = new Thickness(2);
            card.Padding = new Thickness(16);

            StackPanel stack = new StackPanel();
            stack.VerticalAlignment = VerticalAlignment.Center;
            stack.HorizontalAlignment = HorizontalAlignment.Center;

            TextBlock num = new TextBlock();
            num.Text = monitor.Index.ToString();
            num.FontSize = 52;
            num.FontWeight = FontWeights.Bold;
            num.Foreground = Brushes.White;
            num.HorizontalAlignment = HorizontalAlignment.Center;

            TextBlock name = new TextBlock();
            name.Text = monitor.DisplayTitle;
            name.FontSize = 13;
            name.Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225));
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.MaxWidth = 200;

            TextBlock res = new TextBlock();
            res.Text = monitor.ResolutionSummary;
            res.FontSize = 11;
            res.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            res.HorizontalAlignment = HorizontalAlignment.Center;

            stack.Children.Add(num);
            stack.Children.Add(name);
            stack.Children.Add(res);
            card.Child = stack;
            badge.Content = card;

            badge.SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(badge).Handle;
                int exStyle = NativeDisplayApi.GetWindowLong(hwnd, NativeDisplayApi.GWL_EXSTYLE);
                exStyle |= NativeDisplayApi.WS_EX_TRANSPARENT | NativeDisplayApi.WS_EX_TOOLWINDOW | NativeDisplayApi.WS_EX_NOACTIVATE;
                NativeDisplayApi.SetWindowLong(hwnd, NativeDisplayApi.GWL_EXSTYLE, exStyle);

                int cx = monitor.BoundsX + (monitor.Width - 240) / 2;
                int cy = monitor.BoundsY + (monitor.Height - 148) / 2;
                SetWindowPos(hwnd, HWND_TOPMOST, cx, cy, 240, 148, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            };

            badge.Show();

            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(2.5);
            timer.Tick += delegate
            {
                timer.Stop();
                try { badge.Close(); } catch { }
            };
            timer.Start();
        }
    }
}
