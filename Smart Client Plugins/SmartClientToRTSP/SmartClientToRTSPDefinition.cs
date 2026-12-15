using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunitySDK;
using SmartClientToRTSP.Background;
using SmartClientToRTSP.Client;
using VideoOS.Platform;
using VideoOS.Platform.Background;
using VideoOS.Platform.Client;

namespace SmartClientToRTSP
{
    /// <summary>
    /// Streams a Smart Client window, an area of it, or one of its components as RTSP.
    /// The hotkey (default Ctrl+S) opens the selection overlay; the settings are under
    /// Settings > SmartClientToRTSP.
    /// </summary>
    public class SmartClientToRTSPDefinition : PluginDefinition
    {
        internal static readonly PluginLog Log = new PluginLog("SmartClientToRTSP");

        internal static readonly Guid PluginId = new Guid("9008F950-8FC0-42B9-86CF-B034852CA351");
        internal static readonly Guid BackgroundPluginId = new Guid("49F8D789-2944-4600-843B-15B00E1C4AFC");
        internal static readonly Guid SettingsPanelId = new Guid("743E729E-6E9C-4508-87AC-BEBB66250165");

        private readonly List<BackgroundPlugin> _backgroundPlugins = new List<BackgroundPlugin>();

        public override Guid Id => PluginId;

        public override string Name => "RTSP Streamer";

        public override string Manufacturer => "MSC Community Plugins";

        public override System.Drawing.Image Icon
            => VideoOS.Platform.UI.Util.ImageList.Images[VideoOS.Platform.UI.Util.PluginIx];

        public override void Init()
        {
            if (EnvironmentManager.Instance.EnvironmentType != EnvironmentType.SmartClient) return;
            _backgroundPlugins.Add(new StreamBackgroundPlugin());
        }

        public override void Close()
        {
            _backgroundPlugins.Clear();
        }

        public override List<BackgroundPlugin> BackgroundPlugins => _backgroundPlugins;

        public override Collection<SettingsPanelPlugin> SettingsPanelPlugins
            => new Collection<SettingsPanelPlugin> { new StreamSettingsPanel() };
    }
}
