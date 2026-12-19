using System;
using System.Collections.Generic;

namespace TelaControl
{
    public enum ProjectionMode
    {
        Extend,
        Clone,
        InternalOnly,
        ExternalOnly
    }

    public class DisplayModeInfo
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public int RefreshRate { get; set; }
        public int BitsPerPel { get; set; }
        public bool IsInterlaced { get; set; }
        public bool IsNativePreferred { get; set; }
        public bool ExceedsNative { get; set; }

        public string ResolutionText
        {
            get { return string.Format("{0} x {1}", Width, Height); }
        }

        public string ResolutionDisplayText
        {
            get
            {
                if (IsNativePreferred)
                {
                    return string.Format("{0} x {1} (Recomendada)", Width, Height);
                }
                if (ExceedsNative)
                {
                    return string.Format("{0} x {1} (Acima da nativa)", Width, Height);
                }
                return ResolutionText;
            }
        }

        public string RefreshText
        {
            get { return string.Format("{0} Hz", RefreshRate); }
        }

        public override string ToString()
        {
            return string.Format("{0} x {1} ({2} Hz)", Width, Height, RefreshRate);
        }
    }

    public class MonitorColorState
    {
        public int TemperatureKelvin { get; set; }
        public int SoftwareBrightness { get; set; }
        public double Gamma { get; set; }
        public int RedGain { get; set; }
        public int GreenGain { get; set; }
        public int BlueGain { get; set; }

        public MonitorColorState()
        {
            TemperatureKelvin = 6500;
            SoftwareBrightness = 100;
            Gamma = 1.0;
            RedGain = 100;
            GreenGain = 100;
            BlueGain = 100;
        }

        public bool IsDefault()
        {
            return TemperatureKelvin == 6500 &&
                   SoftwareBrightness == 100 &&
                   Math.Abs(Gamma - 1.0) <= 0.01 &&
                   RedGain == 100 &&
                   GreenGain == 100 &&
                   BlueGain == 100;
        }

        public MonitorColorState Clone()
        {
            MonitorColorState copy = new MonitorColorState();
            copy.TemperatureKelvin = this.TemperatureKelvin;
            copy.SoftwareBrightness = this.SoftwareBrightness;
            copy.Gamma = this.Gamma;
            copy.RedGain = this.RedGain;
            copy.GreenGain = this.GreenGain;
            copy.BlueGain = this.BlueGain;
            return copy;
        }
    }

    public class MonitorInfo
    {
        public int Index { get; set; }
        public IntPtr HMonitor { get; set; }
        public string DeviceName { get; set; }
        public string MonitorDevicePath { get; set; }
        public string FriendlyName { get; set; }
        public string AdapterName { get; set; }
        public bool IsPrimary { get; set; }
        public bool IsInternal { get; set; }
        public bool IsActive { get; set; }
        public string ConnectionType { get; set; }

        // Windows DisplayConfig identifiers for individual screen power on/off
        public NativeDisplayApi.LUID AdapterId { get; set; }
        public uint SourceId { get; set; }
        public uint TargetId { get; set; }

        public int BoundsX { get; set; }
        public int BoundsY { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int RefreshRate { get; set; }
        public int Orientation { get; set; } // 0=0, 1=90, 2=180, 3=270
        public int NativeWidth { get; set; }
        public int NativeHeight { get; set; }
        public int NativeRefreshRate { get; set; }

        public List<DisplayModeInfo> SupportedModes { get; set; }

        // Hardware controls (populated asynchronously so N monitors never block startup)
        public bool HardwareProbeCompleted { get; set; }
        public bool SupportsWmiBrightness { get; set; }
        public string WmiInstanceName { get; set; }
        public bool SupportsDdcBrightness { get; set; }
        public bool SupportsDdcContrast { get; set; }
        public bool SupportsDdcPower { get; set; }
        public bool IsDdcStandby { get; set; }
        public bool IsBlackout { get; set; }
        public int SavedHardwareBrightnessBeforeBlackout { get; set; }
        public int HardwareBrightness { get; set; }
        public int HardwareBrightnessMin { get; set; }
        public int HardwareBrightnessMax { get; set; }
        public int HardwareContrast { get; set; }
        public int HardwareContrastMin { get; set; }
        public int HardwareContrastMax { get; set; }

        // Color & Gamma controls
        public MonitorColorState ColorState { get; set; }
        public NativeDisplayApi.RAMP? OriginalRamp { get; set; }
        public bool LastGammaUsedOverlay { get; set; }

        public MonitorInfo()
        {
            IsActive = true;
            SupportedModes = new List<DisplayModeInfo>();
            ColorState = new MonitorColorState();
            HardwareBrightness = 75;
            SavedHardwareBrightnessBeforeBlackout = 75;
            HardwareBrightnessMin = 0;
            HardwareBrightnessMax = 100;
            HardwareContrast = 50;
            HardwareContrastMin = 0;
            HardwareContrastMax = 100;
            ConnectionType = "Monitor";
        }

        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrEmpty(FriendlyName))
                {
                    if (IsInternal)
                    {
                        if (FriendlyName.IndexOf("Notebook", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            FriendlyName.IndexOf("Integrada", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return FriendlyName;
                        }
                        return string.Format("{0} (Integrada)", FriendlyName);
                    }

                    if (!string.IsNullOrEmpty(ConnectionType) &&
                        !string.Equals(ConnectionType, "Monitor", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(ConnectionType, "Externo", StringComparison.OrdinalIgnoreCase))
                    {
                        return string.Format("{0} ({1})", FriendlyName, ConnectionType);
                    }
                    return FriendlyName;
                }

                return IsInternal
                    ? "Tela Integrada"
                    : string.Format("Monitor {0}", Index);
            }
        }

        public string ShortBadge
        {
            get
            {
                string role = IsInternal ? "Tela Integrada" : ("Monitor • " + ConnectionType);
                if (!IsActive)
                {
                    return role + " • Desligada";
                }
                if (IsBlackout)
                {
                    return role + " • Apagada";
                }
                if (IsDdcStandby)
                {
                    return role + " • Standby DDC";
                }
                if (IsPrimary)
                {
                    return role + " • Principal";
                }
                return role;
            }
        }

        public string MapShortLabel
        {
            get
            {
                if (IsInternal) return string.Format("{0} • Integrada", Index);
                string label = !string.IsNullOrEmpty(FriendlyName) ? FriendlyName : ConnectionType;
                if (label.Length > 14) label = label.Substring(0, 13) + "…";
                return string.Format("{0} • {1}", Index, label);
            }
        }

        public string ResolutionSummary
        {
            get
            {
                if (!IsActive)
                {
                    if (Width > 0 && Height > 0)
                    {
                        return string.Format("{0} x {1} • Desligada", Width, Height);
                    }
                    return "Desligada (sem sinal)";
                }
                return string.Format("{0} x {1} @ {2} Hz", Width, Height, RefreshRate);
            }
        }
    }

    public class ColorPreset
    {
        public string Name { get; set; }
        public string Subtitle { get; set; }
        public string AccentHex { get; set; }
        public int TemperatureKelvin { get; set; }
        public int SoftwareBrightness { get; set; }
        public double Gamma { get; set; }
        public int RedGain { get; set; }
        public int GreenGain { get; set; }
        public int BlueGain { get; set; }

        public ColorPreset(string name, string subtitle, string accentHex, int kelvin, int brightness, double gamma, int r, int g, int b)
        {
            Name = name;
            Subtitle = subtitle;
            AccentHex = accentHex;
            TemperatureKelvin = kelvin;
            SoftwareBrightness = brightness;
            Gamma = gamma;
            RedGain = r;
            GreenGain = g;
            BlueGain = b;
        }

        public static List<ColorPreset> GetDefaults()
        {
            List<ColorPreset> list = new List<ColorPreset>();
            list.Add(new ColorPreset("Padrão (Dia)", "6500K • Cores neutras", "#60A5FA", 6500, 100, 1.0, 100, 100, 100));
            list.Add(new ColorPreset("Leitura", "4800K • Menos luz azul", "#FBBF24", 4800, 92, 1.0, 100, 100, 100));
            list.Add(new ColorPreset("Noite", "3400K • Conforto ocular", "#F97316", 3400, 82, 0.95, 100, 100, 100));
            list.Add(new ColorPreset("Ultra Quente", "2600K • Madrugada", "#EF4444", 2600, 72, 0.92, 100, 100, 100));
            list.Add(new ColorPreset("Cinema", "5200K • Contraste suave", "#A78BFA", 5200, 95, 1.08, 100, 100, 100));
            list.Add(new ColorPreset("Foco Frio", "7800K • Branco nítido", "#38BDF8", 7800, 100, 1.0, 100, 100, 100));
            return list;
        }
    }

    public class SavedMonitorProfile
    {
        public string DeviceKey { get; set; }
        public int TemperatureKelvin { get; set; }
        public int SoftwareBrightness { get; set; }
        public double Gamma { get; set; }
        public int RedGain { get; set; }
        public int GreenGain { get; set; }
        public int BlueGain { get; set; }
    }

    public class AppSettings
    {
        public bool SyncAllMonitors { get; set; }
        public bool ApplySavedOnStartup { get; set; }
        public bool RestoreColorsOnExit { get; set; }
        public List<SavedMonitorProfile> Profiles { get; set; }

        public AppSettings()
        {
            SyncAllMonitors = false;
            ApplySavedOnStartup = true;
            RestoreColorsOnExit = false;
            Profiles = new List<SavedMonitorProfile>();
        }
    }
}
