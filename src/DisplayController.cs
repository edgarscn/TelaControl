using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
            public string GdiDeviceName;
            public bool IsInternal;
            public bool IsActive;
            public string ConnectionType;
            public int NativeWidth;
            public int NativeHeight;
            public int NativeRefreshRate;
            public NativeDisplayApi.LUID AdapterId;
            public uint SourceId;
            public uint TargetId;
        }

        private class TopologySnapshot
        {
            public NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] Paths;
            public NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[] Modes;
            public HashSet<string> TargetIds;
        }

        private readonly Dictionary<string, Window> _colorOverlays = new Dictionary<string, Window>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Window> _blackoutOverlays = new Dictionary<string, Window>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MonitorInfo> _lastKnownMonitors = new Dictionary<string, MonitorInfo>(StringComparer.OrdinalIgnoreCase);
        private TopologySnapshot _fullTopologySnapshot;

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
            List<TargetMeta> allConnectedTargets = QueryAllConnectedTargets();
            List<MonitorInfo> monitors = new List<MonitorInfo>();
            HashSet<string> activeTargetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                        m.AdapterId = meta.AdapterId;
                        m.SourceId = meta.SourceId;
                        m.TargetId = meta.TargetId;
                    }
                    m.IsActive = true;

                    // Preserve live blackout/DDC standby flags across refreshes
                    string cacheKey = BuildMonitorCacheKey(m);
                    MonitorInfo prevCached;
                    if (_lastKnownMonitors.TryGetValue(cacheKey, out prevCached))
                    {
                        m.IsBlackout = prevCached.IsBlackout && _blackoutOverlays.ContainsKey(m.DeviceName);
                        m.SavedHardwareBrightnessBeforeBlackout = prevCached.SavedHardwareBrightnessBeforeBlackout;
                        m.IsDdcStandby = prevCached.IsDdcStandby;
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
                    if (!string.IsNullOrEmpty(m.MonitorDevicePath))
                    {
                        activeTargetKeys.Add(m.MonitorDevicePath);
                    }
                    activeTargetKeys.Add(BuildAdapterTargetKey(m.AdapterId, m.TargetId));
                    return true;
                },
                IntPtr.Zero);

            // Include physically connected monitors currently turned OFF (disconnected in Windows)
            int inactiveRightOffset = 0;
            for (int i = 0; i < allConnectedTargets.Count; i++)
            {
                TargetMeta tgt = allConnectedTargets[i];
                string targetKey = !string.IsNullOrEmpty(tgt.MonitorDevicePath)
                    ? tgt.MonitorDevicePath
                    : BuildAdapterTargetKey(tgt.AdapterId, tgt.TargetId);
                if (activeTargetKeys.Contains(targetKey) ||
                    activeTargetKeys.Contains(BuildAdapterTargetKey(tgt.AdapterId, tgt.TargetId)))
                {
                    continue;
                }

                MonitorInfo offMon = new MonitorInfo();
                offMon.IsActive = false;
                offMon.IsPrimary = false;
                offMon.IsInternal = tgt.IsInternal;
                offMon.ConnectionType = tgt.ConnectionType;
                offMon.FriendlyName = !string.IsNullOrEmpty(tgt.FriendlyName)
                    ? tgt.FriendlyName
                    : (tgt.IsInternal ? "Tela do Notebook" : "Monitor Externo");
                offMon.MonitorDevicePath = tgt.MonitorDevicePath;
                offMon.DeviceName = !string.IsNullOrEmpty(tgt.GdiDeviceName)
                    ? tgt.GdiDeviceName
                    : ("OFF_" + tgt.TargetId);
                offMon.AdapterId = tgt.AdapterId;
                offMon.SourceId = tgt.SourceId;
                offMon.TargetId = tgt.TargetId;
                offMon.NativeWidth = tgt.NativeWidth;
                offMon.NativeHeight = tgt.NativeHeight;
                offMon.NativeRefreshRate = tgt.NativeRefreshRate;
                offMon.HardwareProbeCompleted = true;

                MonitorInfo cached;
                if (!string.IsNullOrEmpty(tgt.MonitorDevicePath) &&
                    _lastKnownMonitors.TryGetValue(tgt.MonitorDevicePath, out cached))
                {
                    offMon.BoundsX = cached.BoundsX;
                    offMon.BoundsY = cached.BoundsY;
                    offMon.Width = cached.Width;
                    offMon.Height = cached.Height;
                    offMon.RefreshRate = cached.RefreshRate;
                    offMon.AdapterName = cached.AdapterName;
                }
                else
                {
                    offMon.Width = tgt.NativeWidth > 0 ? tgt.NativeWidth : 1920;
                    offMon.Height = tgt.NativeHeight > 0 ? tgt.NativeHeight : 1080;
                    offMon.RefreshRate = tgt.NativeRefreshRate > 0 ? tgt.NativeRefreshRate : 60;
                    offMon.BoundsX = 100000 + (inactiveRightOffset * 2000);
                    offMon.BoundsY = 0;
                    inactiveRightOffset++;
                }

                monitors.Add(offMon);
            }

            // Sort consistently across any PC: Internal first, then Primary, then left-to-right, top-to-bottom
            monitors.Sort(delegate(MonitorInfo a, MonitorInfo b)
            {
                if (a.IsInternal != b.IsInternal) return a.IsInternal ? -1 : 1;
                if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
                int cmpX = a.BoundsX.CompareTo(b.BoundsX);
                if (cmpX != 0) return cmpX;
                return a.BoundsY.CompareTo(b.BoundsY);
            });

            int activeCount = 0;
            for (int i = 0; i < monitors.Count; i++)
            {
                monitors[i].Index = i + 1;
                if (monitors[i].IsActive)
                {
                    activeCount++;
                    string key = BuildMonitorCacheKey(monitors[i]);
                    if (!string.IsNullOrEmpty(key))
                    {
                        _lastKnownMonitors[key] = monitors[i];
                    }
                }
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

            // Capture full multi-monitor topology snapshot when all physically connected displays are active
            if (monitors.Count > 1 && activeCount == monitors.Count)
            {
                CaptureFullTopologySnapshot();
            }

            // Close stale overlays belonging to disconnected or turned-off monitors
            CleanupDisconnectedOverlays(monitors);

            return monitors;
        }

        public void ProbeAllHardwareAsync(List<MonitorInfo> monitors, Action<MonitorInfo> onMonitorProbed)
        {
            if (monitors == null) return;
            for (int i = 0; i < monitors.Count; i++)
            {
                MonitorInfo target = monitors[i];
                if (!target.IsActive)
                {
                    target.HardwareProbeCompleted = true;
                    continue;
                }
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
                        meta.GdiDeviceName = src.viewGdiDeviceName;
                        meta.IsInternal = NativeDisplayApi.IsInternalTechnology(tgt.outputTechnology);
                        meta.IsActive = true;
                        meta.ConnectionType = NativeDisplayApi.DescribeOutputTechnology(tgt.outputTechnology);
                        meta.AdapterId = paths[i].targetInfo.adapterId;
                        meta.SourceId = paths[i].sourceInfo.id;
                        meta.TargetId = paths[i].targetInfo.id;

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

        private List<TargetMeta> QueryAllConnectedTargets()
        {
            List<TargetMeta> result = new List<TargetMeta>();
            Dictionary<string, TargetMeta> byId = new Dictionary<string, TargetMeta>(StringComparer.OrdinalIgnoreCase);
            try
            {
                uint pathCount;
                uint modeCount;
                int res = NativeDisplayApi.GetDisplayConfigBufferSizes(NativeDisplayApi.QDC_ALL_PATHS, out pathCount, out modeCount);
                if (res != 0 || pathCount == 0) return result;

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] paths = new NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[pathCount];
                NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[] modes = new NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[modeCount];
                res = NativeDisplayApi.QueryDisplayConfig(NativeDisplayApi.QDC_ALL_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (res != 0) return result;

                for (int i = 0; i < pathCount; i++)
                {
                    if (!paths[i].targetInfo.targetAvailable) continue;

                    NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME tgt = new NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    tgt.header.type = NativeDisplayApi.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                    tgt.header.size = (uint)Marshal.SizeOf(typeof(NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME));
                    tgt.header.adapterId = paths[i].targetInfo.adapterId;
                    tgt.header.id = paths[i].targetInfo.id;
                    if (NativeDisplayApi.DisplayConfigGetDeviceInfo(ref tgt) != 0) continue;

                    string uid = !string.IsNullOrEmpty(tgt.monitorDevicePath)
                        ? tgt.monitorDevicePath
                        : BuildAdapterTargetKey(paths[i].targetInfo.adapterId, paths[i].targetInfo.id);

                    bool isActive = (paths[i].flags & NativeDisplayApi.DISPLAYCONFIG_PATH_ACTIVE) != 0;
                    TargetMeta existing;
                    if (byId.TryGetValue(uid, out existing))
                    {
                        if (existing.IsActive || !isActive) continue;
                    }

                    NativeDisplayApi.DISPLAYCONFIG_SOURCE_DEVICE_NAME src = new NativeDisplayApi.DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                    src.header.type = NativeDisplayApi.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                    src.header.size = (uint)Marshal.SizeOf(typeof(NativeDisplayApi.DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                    src.header.adapterId = paths[i].sourceInfo.adapterId;
                    src.header.id = paths[i].sourceInfo.id;
                    string gdiName = (NativeDisplayApi.DisplayConfigGetDeviceInfo(ref src) == 0) ? src.viewGdiDeviceName : "";

                    TargetMeta meta = new TargetMeta();
                    meta.FriendlyName = tgt.monitorFriendlyDeviceName;
                    meta.MonitorDevicePath = tgt.monitorDevicePath;
                    meta.GdiDeviceName = gdiName;
                    meta.IsInternal = NativeDisplayApi.IsInternalTechnology(tgt.outputTechnology);
                    meta.IsActive = isActive;
                    meta.ConnectionType = NativeDisplayApi.DescribeOutputTechnology(tgt.outputTechnology);
                    meta.AdapterId = paths[i].targetInfo.adapterId;
                    meta.SourceId = paths[i].sourceInfo.id;
                    meta.TargetId = paths[i].targetInfo.id;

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

                    byId[uid] = meta;
                }

                foreach (TargetMeta item in byId.Values)
                {
                    result.Add(item);
                }
            }
            catch
            {
                // Best effort
            }
            return result;
        }

        private void CaptureFullTopologySnapshot()
        {
            try
            {
                uint pathCount;
                uint modeCount;
                if (NativeDisplayApi.GetDisplayConfigBufferSizes(NativeDisplayApi.QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount) != 0)
                    return;

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] paths = new NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[pathCount];
                NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[] modes = new NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[modeCount];
                if (NativeDisplayApi.QueryDisplayConfig(NativeDisplayApi.QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
                    return;

                HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < pathCount; i++)
                {
                    ids.Add(GetPathTargetKey(paths[i]));
                }

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] savedPaths = new NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[pathCount];
                Array.Copy(paths, savedPaths, (int)pathCount);
                NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[] savedModes = new NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[modeCount];
                Array.Copy(modes, savedModes, (int)modeCount);

                TopologySnapshot snap = new TopologySnapshot();
                snap.Paths = savedPaths;
                snap.Modes = savedModes;
                snap.TargetIds = ids;
                _fullTopologySnapshot = snap;
            }
            catch { }
        }

        private static string BuildMonitorCacheKey(MonitorInfo m)
        {
            if (m == null) return string.Empty;
            if (!string.IsNullOrEmpty(m.MonitorDevicePath)) return m.MonitorDevicePath;
            return BuildAdapterTargetKey(m.AdapterId, m.TargetId);
        }

        private static string BuildAdapterTargetKey(NativeDisplayApi.LUID adapterId, uint targetId)
        {
            return string.Format("TGT:{0}:{1}:{2}", adapterId.HighPart, adapterId.LowPart, targetId);
        }

        private static string BuildSourceKey(NativeDisplayApi.LUID adapterId, uint sourceId)
        {
            return string.Format("SRC:{0}:{1}:{2}", adapterId.HighPart, adapterId.LowPart, sourceId);
        }

        private static string GetPathTargetKey(NativeDisplayApi.DISPLAYCONFIG_PATH_INFO path)
        {
            NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME tgt = new NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME();
            tgt.header.type = NativeDisplayApi.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            tgt.header.size = (uint)Marshal.SizeOf(typeof(NativeDisplayApi.DISPLAYCONFIG_TARGET_DEVICE_NAME));
            tgt.header.adapterId = path.targetInfo.adapterId;
            tgt.header.id = path.targetInfo.id;
            if (NativeDisplayApi.DisplayConfigGetDeviceInfo(ref tgt) == 0 && !string.IsNullOrEmpty(tgt.monitorDevicePath))
            {
                return tgt.monitorDevicePath;
            }
            return BuildAdapterTargetKey(path.targetInfo.adapterId, path.targetInfo.id);
        }

        private static bool PathMatchesMonitor(NativeDisplayApi.DISPLAYCONFIG_PATH_INFO path, MonitorInfo target)
        {
            if (target == null) return false;
            string pathKey = GetPathTargetKey(path);
            if (!string.IsNullOrEmpty(target.MonitorDevicePath) &&
                string.Equals(pathKey, target.MonitorDevicePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return path.targetInfo.adapterId.LowPart == target.AdapterId.LowPart &&
                   path.targetInfo.adapterId.HighPart == target.AdapterId.HighPart &&
                   path.targetInfo.id == target.TargetId;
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
            if (!monitor.IsActive)
            {
                monitor.HardwareProbeCompleted = true;
                return;
            }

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

                                uint vctTmp, curP, maxP;
                                if (!monitor.SupportsDdcPower &&
                                    NativeDisplayApi.GetVCPFeatureAndVCPFeatureReply(pMonitors[i].hPhysicalMonitor, NativeDisplayApi.VCP_POWER_MODE, out vctTmp, out curP, out maxP) &&
                                    maxP > 0)
                                {
                                    monitor.SupportsDdcPower = true;
                                    monitor.IsDdcStandby = (curP >= 2);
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
            if (monitor == null || !monitor.IsActive) return false;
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
            if (monitor == null || !monitor.IsActive || !monitor.SupportsDdcContrast) return false;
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
            if (monitor == null || !monitor.IsActive) return false;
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

        private void CleanupDisconnectedOverlays(List<MonitorInfo> allMonitors)
        {
            if (Application.Current == null || (_colorOverlays.Count == 0 && _blackoutOverlays.Count == 0)) return;

            HashSet<string> active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < allMonitors.Count; i++)
            {
                if (allMonitors[i].IsActive && !string.IsNullOrEmpty(allMonitors[i].DeviceName))
                {
                    active.Add(allMonitors[i].DeviceName);
                }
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

                List<string> staleBlackouts = new List<string>();
                foreach (KeyValuePair<string, Window> kv in _blackoutOverlays)
                {
                    if (!active.Contains(kv.Key))
                    {
                        try { kv.Value.Close(); } catch { }
                        staleBlackouts.Add(kv.Key);
                    }
                }
                for (int i = 0; i < staleBlackouts.Count; i++)
                {
                    _blackoutOverlays.Remove(staleBlackouts[i]);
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

                foreach (KeyValuePair<string, Window> kv in _blackoutOverlays)
                {
                    try { kv.Value.Close(); } catch { }
                }
                _blackoutOverlays.Clear();
            }));
        }

        public void ResetColorSettings(MonitorInfo monitor)
        {
            if (monitor == null || !monitor.IsActive) return;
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

        // ==================== POWER MANAGEMENT: REAL OFF/ON, BLACKOUT, DDC STANDBY, SYSTEM STANDBY ====================

        public bool SetMonitorPower(MonitorInfo target, bool turnOn, out string message)
        {
            if (target == null)
            {
                message = "Nenhuma tela selecionada.";
                return false;
            }

            if (turnOn)
            {
                return EnableMonitorPath(target, out message);
            }

            return DisableMonitorPath(target, out message);
        }

        private bool DisableMonitorPath(MonitorInfo target, out string message)
        {
            try
            {
                uint pathCount;
                uint modeCount;
                int rc = NativeDisplayApi.GetDisplayConfigBufferSizes(NativeDisplayApi.QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
                if (rc != 0)
                {
                    message = string.Format("Falha ao consultar telas ativas (código {0}).", rc);
                    return false;
                }

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] paths = new NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[pathCount];
                NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[] modes = new NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[modeCount];
                rc = NativeDisplayApi.QueryDisplayConfig(NativeDisplayApi.QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (rc != 0)
                {
                    message = string.Format("Falha ao ler topologia das telas (código {0}).", rc);
                    return false;
                }

                if (pathCount <= 1)
                {
                    message = "Não é possível desligar a única tela ativa no Windows. Use 'Desligar Todas' (Standby) para colocar todas as telas em suspensão.";
                    return false;
                }

                List<NativeDisplayApi.DISPLAYCONFIG_PATH_INFO> remaining = new List<NativeDisplayApi.DISPLAYCONFIG_PATH_INFO>();
                bool removed = false;
                for (int i = 0; i < pathCount; i++)
                {
                    if (!removed && PathMatchesMonitor(paths[i], target))
                    {
                        removed = true;
                        continue;
                    }
                    remaining.Add(paths[i]);
                }

                if (!removed)
                {
                    message = string.Format("{0} já está desligada.", target.DisplayTitle);
                    return true;
                }

                if (remaining.Count == 0)
                {
                    message = "Pelo menos uma tela precisa permanecer ativa no Windows. Use 'Desligar Todas' para suspender todas.";
                    return false;
                }

                // Close any blackout or color overlay on the monitor being powered off
                SetBlackout(target, false, null);
                HideColorOverlay(target.DeviceName);

                // Ensure at least one remaining active source sits at desktop origin (0, 0)
                EnsurePrimaryOrigin(remaining, modes, (int)modeCount);

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] newPaths = remaining.ToArray();
                uint flags = NativeDisplayApi.SDC_APPLY | NativeDisplayApi.SDC_USE_SUPPLIED_DISPLAY_CONFIG |
                             NativeDisplayApi.SDC_ALLOW_CHANGES | NativeDisplayApi.SDC_SAVE_TO_DATABASE;

                rc = NativeDisplayApi.SetDisplayConfig((uint)newPaths.Length, newPaths, modeCount, modes, flags);
                if (rc != 0)
                {
                    for (int i = 0; i < newPaths.Length; i++)
                    {
                        newPaths[i].sourceInfo.modeInfoIdx = NativeDisplayApi.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                        newPaths[i].targetInfo.modeInfoIdx = NativeDisplayApi.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                    }
                    rc = NativeDisplayApi.SetDisplayConfig((uint)newPaths.Length, newPaths, 0, null, flags);
                }

                if (rc == 0)
                {
                    message = string.Format("{0} desligada (sinal de vídeo cortado no Windows).", target.DisplayTitle);
                    return true;
                }

                message = string.Format("O Windows não permitiu desligar {0} (código {1}).", target.DisplayTitle, rc);
                return false;
            }
            catch (Exception ex)
            {
                message = "Erro ao desligar tela: " + ex.Message;
                return false;
            }
        }

        private bool EnableMonitorPath(MonitorInfo target, out string message)
        {
            try
            {
                uint pathCount;
                uint modeCount;
                int rc = NativeDisplayApi.GetDisplayConfigBufferSizes(NativeDisplayApi.QDC_ALL_PATHS, out pathCount, out modeCount);
                if (rc != 0)
                {
                    message = string.Format("Falha ao consultar saídas de vídeo (código {0}).", rc);
                    return false;
                }

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] allPaths = new NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[pathCount];
                NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[] allModes = new NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[modeCount];
                rc = NativeDisplayApi.QueryDisplayConfig(NativeDisplayApi.QDC_ALL_PATHS, ref pathCount, allPaths, ref modeCount, allModes, IntPtr.Zero);
                if (rc != 0)
                {
                    message = string.Format("Falha ao ler saídas de vídeo (código {0}).", rc);
                    return false;
                }

                List<NativeDisplayApi.DISPLAYCONFIG_PATH_INFO> activePaths = new List<NativeDisplayApi.DISPLAYCONFIG_PATH_INFO>();
                HashSet<string> usedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> targetSetAfterEnable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < pathCount; i++)
                {
                    if ((allPaths[i].flags & NativeDisplayApi.DISPLAYCONFIG_PATH_ACTIVE) != 0)
                    {
                        if (PathMatchesMonitor(allPaths[i], target))
                        {
                            message = string.Format("{0} já está ligada.", target.DisplayTitle);
                            return true;
                        }
                        NativeDisplayApi.DISPLAYCONFIG_PATH_INFO p = allPaths[i];
                        p.sourceInfo.modeInfoIdx = NativeDisplayApi.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                        p.targetInfo.modeInfoIdx = NativeDisplayApi.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                        activePaths.Add(p);
                        usedSources.Add(BuildSourceKey(p.sourceInfo.adapterId, p.sourceInfo.id));
                        targetSetAfterEnable.Add(GetPathTargetKey(p));
                    }
                }

                targetSetAfterEnable.Add(BuildMonitorCacheKey(target));

                uint flags = NativeDisplayApi.SDC_APPLY | NativeDisplayApi.SDC_USE_SUPPLIED_DISPLAY_CONFIG |
                             NativeDisplayApi.SDC_ALLOW_CHANGES | NativeDisplayApi.SDC_SAVE_TO_DATABASE;

                if (_fullTopologySnapshot != null &&
                    _fullTopologySnapshot.TargetIds != null &&
                    _fullTopologySnapshot.TargetIds.SetEquals(targetSetAfterEnable))
                {
                    rc = NativeDisplayApi.SetDisplayConfig(
                        (uint)_fullTopologySnapshot.Paths.Length,
                        _fullTopologySnapshot.Paths,
                        (uint)_fullTopologySnapshot.Modes.Length,
                        _fullTopologySnapshot.Modes,
                        flags);
                    if (rc == 0)
                    {
                        message = string.Format("{0} ligada (layout original restaurado).", target.DisplayTitle);
                        return true;
                    }
                }

                int chosenIndex = -1;
                for (int i = 0; i < pathCount; i++)
                {
                    if ((allPaths[i].flags & NativeDisplayApi.DISPLAYCONFIG_PATH_ACTIVE) != 0) continue;
                    if (!allPaths[i].targetInfo.targetAvailable) continue;
                    if (!PathMatchesMonitor(allPaths[i], target)) continue;

                    string srcKey = BuildSourceKey(allPaths[i].sourceInfo.adapterId, allPaths[i].sourceInfo.id);
                    if (!usedSources.Contains(srcKey))
                    {
                        chosenIndex = i;
                        break;
                    }
                }

                if (chosenIndex < 0)
                {
                    rc = NativeDisplayApi.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, NativeDisplayApi.SDC_APPLY | NativeDisplayApi.SDC_TOPOLOGY_EXTEND);
                    if (rc == 0)
                    {
                        message = string.Format("{0} ligada (modo Estender).", target.DisplayTitle);
                        return true;
                    }
                    message = string.Format("Não foi possível encontrar saída livre para ligar {0}.", target.DisplayTitle);
                    return false;
                }

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO toEnable = allPaths[chosenIndex];
                toEnable.flags |= NativeDisplayApi.DISPLAYCONFIG_PATH_ACTIVE;
                toEnable.sourceInfo.modeInfoIdx = NativeDisplayApi.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                toEnable.targetInfo.modeInfoIdx = NativeDisplayApi.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                activePaths.Add(toEnable);

                NativeDisplayApi.DISPLAYCONFIG_PATH_INFO[] applyPaths = activePaths.ToArray();
                rc = NativeDisplayApi.SetDisplayConfig((uint)applyPaths.Length, applyPaths, 0, null, flags);
                if (rc != 0)
                {
                    rc = NativeDisplayApi.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, NativeDisplayApi.SDC_APPLY | NativeDisplayApi.SDC_TOPOLOGY_EXTEND);
                }

                if (rc == 0)
                {
                    message = string.Format("{0} ligada com sucesso.", target.DisplayTitle);
                    return true;
                }

                message = string.Format("Falha ao ligar {0} (código {1}).", target.DisplayTitle, rc);
                return false;
            }
            catch (Exception ex)
            {
                message = "Erro ao ligar tela: " + ex.Message;
                return false;
            }
        }

        private static void EnsurePrimaryOrigin(List<NativeDisplayApi.DISPLAYCONFIG_PATH_INFO> activePaths, NativeDisplayApi.DISPLAYCONFIG_MODE_INFO[] modes, int modeCount)
        {
            if (modes == null || activePaths.Count == 0) return;

            bool hasOrigin = false;
            bool foundFirst = false;
            int offsetX = 0;
            int offsetY = 0;
            HashSet<uint> activeSourceIndices = new HashSet<uint>();

            for (int i = 0; i < activePaths.Count; i++)
            {
                uint idx = activePaths[i].sourceInfo.modeInfoIdx;
                if (idx == NativeDisplayApi.DISPLAYCONFIG_PATH_MODE_IDX_INVALID || idx >= modeCount) continue;
                if (modes[idx].infoType != NativeDisplayApi.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE) continue;

                activeSourceIndices.Add(idx);
                int px = unchecked((int)modes[idx].u3);
                int py = unchecked((int)modes[idx].u4);
                if (px == 0 && py == 0)
                {
                    hasOrigin = true;
                }
                if (!foundFirst)
                {
                    offsetX = px;
                    offsetY = py;
                    foundFirst = true;
                }
            }

            if (hasOrigin || !foundFirst) return;

            foreach (uint idx in activeSourceIndices)
            {
                int px = unchecked((int)modes[idx].u3) - offsetX;
                int py = unchecked((int)modes[idx].u4) - offsetY;
                modes[idx].u3 = unchecked((uint)px);
                modes[idx].u4 = unchecked((uint)py);
            }
        }

        public bool TurnOnAllMonitors(out string message)
        {
            try
            {
                if (_fullTopologySnapshot != null && _fullTopologySnapshot.Paths != null && _fullTopologySnapshot.Paths.Length > 0)
                {
                    uint flags = NativeDisplayApi.SDC_APPLY | NativeDisplayApi.SDC_USE_SUPPLIED_DISPLAY_CONFIG |
                                 NativeDisplayApi.SDC_ALLOW_CHANGES | NativeDisplayApi.SDC_SAVE_TO_DATABASE;
                    int snapRc = NativeDisplayApi.SetDisplayConfig(
                        (uint)_fullTopologySnapshot.Paths.Length,
                        _fullTopologySnapshot.Paths,
                        (uint)_fullTopologySnapshot.Modes.Length,
                        _fullTopologySnapshot.Modes,
                        flags);
                    if (snapRc == 0)
                    {
                        message = "Todas as telas ligadas (layout original restaurado).";
                        return true;
                    }
                }

                int rc = NativeDisplayApi.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, NativeDisplayApi.SDC_APPLY | NativeDisplayApi.SDC_TOPOLOGY_EXTEND);
                if (rc == 0)
                {
                    message = "Todas as telas conectadas foram ligadas.";
                    return true;
                }

                message = string.Format("Não foi possível ligar todas as telas (código {0}).", rc);
                return false;
            }
            catch (Exception ex)
            {
                message = "Erro ao ligar todas as telas: " + ex.Message;
                return false;
            }
        }

        public void TurnOffAllDisplaysStandby(IntPtr hwnd)
        {
            Thread t = new Thread(delegate()
            {
                // Grace delay so releasing the mouse button does not immediately wake the screens
                Thread.Sleep(850);
                IntPtr target = hwnd != IntPtr.Zero ? hwnd : (IntPtr)0xFFFF;
                NativeDisplayApi.PostMessage(target, NativeDisplayApi.WM_SYSCOMMAND, (IntPtr)NativeDisplayApi.SC_MONITORPOWER, (IntPtr)2);
            });
            t.IsBackground = true;
            t.Start();
        }

        public bool SetDdcPowerStandby(MonitorInfo monitor, bool standby)
        {
            if (monitor == null || !monitor.IsActive || !monitor.SupportsDdcPower) return false;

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
                            uint powerVal = standby ? (uint)4 : (uint)1; // MCCS VCP 0xD6: 1=On, 4=Standby/Off
                            for (int i = 0; i < pMonitors.Length; i++)
                            {
                                if (NativeDisplayApi.SetVCPFeature(pMonitors[i].hPhysicalMonitor, NativeDisplayApi.VCP_POWER_MODE, powerVal))
                                {
                                    anyOk = true;
                                }
                            }
                            if (anyOk) monitor.IsDdcStandby = standby;
                            return anyOk;
                        }
                        finally
                        {
                            NativeDisplayApi.DestroyPhysicalMonitors(count, pMonitors);
                        }
                    }
                }
            }
            catch { }

            return false;
        }

        public void SetBlackout(MonitorInfo monitor, bool blackout, Action<MonitorInfo> onWakeRequested)
        {
            if (monitor == null || string.IsNullOrEmpty(monitor.DeviceName)) return;

            if (!blackout)
            {
                bool wasBlackout = monitor.IsBlackout;
                monitor.IsBlackout = false;

                if (Application.Current != null)
                {
                    Application.Current.Dispatcher.Invoke(new Action(delegate
                    {
                        Window win;
                        if (_blackoutOverlays.TryGetValue(monitor.DeviceName, out win))
                        {
                            _blackoutOverlays.Remove(monitor.DeviceName);
                            try { win.Close(); } catch { }
                        }
                    }));
                }

                if (wasBlackout && monitor.IsActive && (monitor.SupportsWmiBrightness || monitor.SupportsDdcBrightness))
                {
                    int restoreVal = monitor.SavedHardwareBrightnessBeforeBlackout > 0 ? monitor.SavedHardwareBrightnessBeforeBlackout : 60;
                    ThreadPool.QueueUserWorkItem(delegate { SetHardwareBrightness(monitor, restoreVal); });
                }
                return;
            }

            if (!monitor.IsActive) return;

            if (!monitor.IsBlackout)
            {
                monitor.SavedHardwareBrightnessBeforeBlackout = monitor.HardwareBrightness;
            }
            monitor.IsBlackout = true;

            if (monitor.SupportsWmiBrightness || monitor.SupportsDdcBrightness)
            {
                ThreadPool.QueueUserWorkItem(delegate { SetHardwareBrightness(monitor, monitor.HardwareBrightnessMin); });
            }

            if (Application.Current == null) return;

            Application.Current.Dispatcher.Invoke(new Action(delegate
            {
                Window existing;
                if (_blackoutOverlays.TryGetValue(monitor.DeviceName, out existing))
                {
                    try { existing.Close(); } catch { }
                    _blackoutOverlays.Remove(monitor.DeviceName);
                }

                Window win = new Window();
                win.WindowStyle = WindowStyle.None;
                win.AllowsTransparency = false;
                win.Background = Brushes.Black;
                win.Topmost = true;
                win.ShowInTaskbar = false;
                win.ResizeMode = ResizeMode.NoResize;
                win.Cursor = Cursors.None;

                Grid root = new Grid();
                root.Background = Brushes.Black;

                TextBlock hint = new TextBlock();
                hint.Text = string.Format("{0} apagada — clique duplo ou pressione ESC para acender", monitor.DisplayTitle);
                hint.FontFamily = new FontFamily("Segoe UI");
                hint.FontSize = 14;
                hint.Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105));
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                hint.VerticalAlignment = VerticalAlignment.Center;
                hint.Opacity = 0.0;
                root.Children.Add(hint);
                win.Content = root;

                DispatcherTimer hideHintTimer = new DispatcherTimer();
                hideHintTimer.Interval = TimeSpan.FromSeconds(2.0);
                hideHintTimer.Tick += delegate
                {
                    hideHintTimer.Stop();
                    hint.Opacity = 0.0;
                    win.Cursor = Cursors.None;
                };

                win.SourceInitialized += delegate
                {
                    IntPtr hwnd = new WindowInteropHelper(win).Handle;
                    int exStyle = NativeDisplayApi.GetWindowLong(hwnd, NativeDisplayApi.GWL_EXSTYLE);
                    exStyle |= NativeDisplayApi.WS_EX_TOOLWINDOW;
                    NativeDisplayApi.SetWindowLong(hwnd, NativeDisplayApi.GWL_EXSTYLE, exStyle);
                    SetWindowPos(hwnd, HWND_TOPMOST, monitor.BoundsX, monitor.BoundsY, monitor.Width, monitor.Height, SWP_SHOWWINDOW);
                };

                win.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ClickCount >= 2)
                    {
                        SetBlackout(monitor, false, null);
                        if (onWakeRequested != null) onWakeRequested(monitor);
                        return;
                    }
                    win.Cursor = Cursors.Arrow;
                    hint.Opacity = 1.0;
                    hideHintTimer.Stop();
                    hideHintTimer.Start();
                };

                win.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape)
                    {
                        SetBlackout(monitor, false, null);
                        if (onWakeRequested != null) onWakeRequested(monitor);
                    }
                };

                _blackoutOverlays[monitor.DeviceName] = win;
                win.Show();
            }));
        }

        public void IdentifyMonitors(List<MonitorInfo> monitors)
        {
            if (monitors == null || Application.Current == null) return;

            for (int i = 0; i < monitors.Count; i++)
            {
                MonitorInfo m = monitors[i];
                if (!m.IsActive) continue;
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
