using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Input;
using System.Xml.Linq;

namespace SmartClientToRTSP.Core
{
    /// <summary>
    /// The plugin's settings, per Windows user (the selection depends on the user's screens and windows).
    /// The password is stored encrypted for the Windows user (DPAPI), never in plain text.
    /// </summary>
    public sealed class StreamSettings
    {
        public bool Enabled = true;
        public int Port = 8554;
        public string Username = "";
        public string Password = "";
        public bool AllowBasic = true;
        public OutputResolution Resolution = OutputResolution.FullHd;
        public StreamQuality Quality = StreamQuality.Medium;
        public int Fps = StreamProfile.DefaultFps;
        public FitMode Fit = FitMode.BlackBars;
        public Key HotkeyKey = Key.S;
        public ModifierKeys HotkeyModifiers = ModifierKeys.Control;
        public int UdpPortMin = 50000;
        public int UdpPortMax = 50999;
        public SourceSpec Source = new SourceSpec();

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MSCP", "SmartClientToRTSP", "settings.xml");

        /// <summary>Why the server can't start with these settings, or null when it can.</summary>
        public string Problem()
        {
            if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrEmpty(Password))
                return "Set a username and a password for the RTSP server.";
            if (Username.Contains(":")) return "The username must not contain a colon.";
            if (Port < 1 || Port > 65535) return "The RTSP port must be between 1 and 65535.";
            if (UdpPortMin < 1024 || UdpPortMax > 65535 || UdpPortMax - UdpPortMin < 1)
                return "The UDP port range must be within 1024-65535 and hold at least two ports.";
            if (Port >= UdpPortMin && Port <= UdpPortMax) return "The RTSP port must not be inside the UDP port range.";
            return null;
        }

        public XElement ToXml()
        {
            return new XElement("SmartClientToRTSP",
                new XElement("Enabled", Enabled),
                new XElement("Port", Port),
                new XElement("Username", Username ?? ""),
                new XElement("Password", Protect(Password)),
                new XElement("AllowBasic", AllowBasic),
                new XElement("Resolution", Resolution),
                new XElement("Quality", Quality),
                new XElement("Fps", Fps),
                new XElement("Fit", Fit),
                new XElement("HotkeyKey", HotkeyKey),
                new XElement("HotkeyModifiers", HotkeyModifiers),
                new XElement("UdpPortMin", UdpPortMin),
                new XElement("UdpPortMax", UdpPortMax),
                Source.ToXml());
        }

        public static StreamSettings FromXml(XElement root)
        {
            var s = new StreamSettings();
            if (root == null) return s;
            s.Enabled = (bool?)root.Element("Enabled") ?? s.Enabled;
            s.Port = (int?)root.Element("Port") ?? s.Port;
            s.Username = (string)root.Element("Username") ?? "";
            s.Password = Unprotect((string)root.Element("Password"));
            s.AllowBasic = (bool?)root.Element("AllowBasic") ?? s.AllowBasic;
            s.Resolution = ParseEnum(root.Element("Resolution"), s.Resolution);
            s.Quality = ParseEnum(root.Element("Quality"), s.Quality);
            s.Fps = StreamProfile.ClampFps((int?)root.Element("Fps") ?? s.Fps);
            s.Fit = ParseEnum(root.Element("Fit"), s.Fit);
            s.HotkeyKey = ParseEnum(root.Element("HotkeyKey"), s.HotkeyKey);
            s.HotkeyModifiers = ParseEnum(root.Element("HotkeyModifiers"), s.HotkeyModifiers);
            s.UdpPortMin = (int?)root.Element("UdpPortMin") ?? s.UdpPortMin;
            s.UdpPortMax = (int?)root.Element("UdpPortMax") ?? s.UdpPortMax;
            s.Source = SourceSpec.FromXml(root.Element("Source"));
            return s;
        }

        private static readonly object FileLock = new object();

        public static StreamSettings Load(string path = null)
        {
            path = path ?? DefaultPath;
            lock (FileLock)
            {
                try
                {
                    return File.Exists(path) ? FromXml(XDocument.Load(path).Root) : new StreamSettings();
                }
                catch
                {
                    return new StreamSettings(); // damaged file: start with defaults
                }
            }
        }

        public void Save(string path = null)
        {
            path = path ?? DefaultPath;
            lock (FileLock)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                var tmp = path + ".tmp";
                new XDocument(ToXml()).Save(tmp);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
        }

        public StreamSettings Clone() => FromXml(ToXml());

        private static T ParseEnum<T>(XElement e, T fallback) where T : struct
            => e != null && Enum.TryParse((string)e, out T v) ? v : fallback;

        private static readonly byte[] Entropy = Encoding.ASCII.GetBytes("MSCP.SmartClientToRTSP");

        private static string Protect(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(data);
        }

        private static string Unprotect(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            try
            {
                var data = ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch
            {
                return ""; // another Windows user's file, or damaged: the password must be set again
            }
        }

        public static string FormatHotkey(ModifierKeys mods, Key key)
        {
            var sb = new StringBuilder();
            if ((mods & ModifierKeys.Control) != 0) sb.Append("Ctrl+");
            if ((mods & ModifierKeys.Alt) != 0) sb.Append("Alt+");
            if ((mods & ModifierKeys.Shift) != 0) sb.Append("Shift+");
            sb.Append(key.ToString());
            return sb.ToString();
        }
    }
}
