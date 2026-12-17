using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace TelaControl
{
    public static class SettingsManager
    {
        private static readonly string DefaultSettingsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TelaControl"
        );

        private static readonly string DefaultSettingsPath = Path.Combine(DefaultSettingsDir, "settings.json");

        public static string GetSettingsPath()
        {
            return DefaultSettingsPath;
        }

        public static AppSettings Load()
        {
            return LoadFromPath(DefaultSettingsPath);
        }

        public static AppSettings LoadFromPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return new AppSettings();
                }

                string json = File.ReadAllText(path);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                AppSettings loaded = ser.Deserialize<AppSettings>(json);
                if (loaded == null)
                {
                    return new AppSettings();
                }
                if (loaded.Profiles == null)
                {
                    loaded.Profiles = new List<SavedMonitorProfile>();
                }
                return loaded;
            }
            catch
            {
                return new AppSettings();
            }
        }

        public static void Save(AppSettings settings)
        {
            SaveToPath(settings, DefaultSettingsPath);
        }

        public static void SaveToPath(AppSettings settings, string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(settings);
                File.WriteAllText(path, json);
            }
            catch
            {
                // Ignore persistence errors
            }
        }

        /// <summary>
        /// Builds a stable, unique identifier per physical monitor so that even multiple identical
        /// monitor models on the same computer keep independent saved profiles.
        /// </summary>
        public static string BuildDeviceKey(MonitorInfo monitor)
        {
            if (monitor == null) return string.Empty;

            if (!string.IsNullOrEmpty(monitor.MonitorDevicePath))
            {
                return "EDID|" + monitor.MonitorDevicePath.Trim();
            }

            if (!string.IsNullOrEmpty(monitor.FriendlyName))
            {
                return (monitor.DeviceName ?? "DISPLAY") + "|" + monitor.FriendlyName;
            }

            return monitor.DeviceName ?? "DISPLAY";
        }

        public static void SaveMonitorState(AppSettings settings, MonitorInfo monitor)
        {
            SaveMonitorState(settings, monitor, DefaultSettingsPath);
        }

        public static void SaveMonitorState(AppSettings settings, MonitorInfo monitor, string path)
        {
            if (settings == null || monitor == null) return;
            if (settings.Profiles == null)
            {
                settings.Profiles = new List<SavedMonitorProfile>();
            }

            string key = BuildDeviceKey(monitor);
            SavedMonitorProfile existing = FindProfile(settings, monitor, key);

            if (existing == null)
            {
                existing = new SavedMonitorProfile();
                existing.DeviceKey = key;
                settings.Profiles.Add(existing);
            }
            else
            {
                existing.DeviceKey = key;
            }

            existing.TemperatureKelvin = monitor.ColorState.TemperatureKelvin;
            existing.SoftwareBrightness = monitor.ColorState.SoftwareBrightness;
            existing.Gamma = monitor.ColorState.Gamma;
            existing.RedGain = monitor.ColorState.RedGain;
            existing.GreenGain = monitor.ColorState.GreenGain;
            existing.BlueGain = monitor.ColorState.BlueGain;

            SaveToPath(settings, path);
        }

        public static bool TryRestoreMonitorState(AppSettings settings, MonitorInfo monitor)
        {
            if (settings == null || settings.Profiles == null || monitor == null) return false;
            string key = BuildDeviceKey(monitor);
            SavedMonitorProfile p = FindProfile(settings, monitor, key);
            if (p == null) return false;

            monitor.ColorState.TemperatureKelvin = ClampInt(p.TemperatureKelvin, 2000, 10000, 6500);
            monitor.ColorState.SoftwareBrightness = ClampInt(p.SoftwareBrightness, 20, 100, 100);
            monitor.ColorState.Gamma = (p.Gamma >= 0.6 && p.Gamma <= 1.8) ? p.Gamma : 1.0;
            monitor.ColorState.RedGain = ClampInt(p.RedGain, 50, 100, 100);
            monitor.ColorState.GreenGain = ClampInt(p.GreenGain, 50, 100, 100);
            monitor.ColorState.BlueGain = ClampInt(p.BlueGain, 50, 100, 100);
            return true;
        }

        private static SavedMonitorProfile FindProfile(AppSettings settings, MonitorInfo monitor, string primaryKey)
        {
            string legacyKey = (!string.IsNullOrEmpty(monitor.FriendlyName))
                ? ((monitor.DeviceName ?? "") + "|" + monitor.FriendlyName)
                : (monitor.DeviceName ?? "");

            for (int i = 0; i < settings.Profiles.Count; i++)
            {
                if (string.Equals(settings.Profiles[i].DeviceKey, primaryKey, StringComparison.OrdinalIgnoreCase))
                {
                    return settings.Profiles[i];
                }
            }

            for (int i = 0; i < settings.Profiles.Count; i++)
            {
                if (string.Equals(settings.Profiles[i].DeviceKey, legacyKey, StringComparison.OrdinalIgnoreCase))
                {
                    return settings.Profiles[i];
                }
            }

            return null;
        }

        private static int ClampInt(int value, int min, int max, int fallback)
        {
            if (value == 0) return fallback;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
