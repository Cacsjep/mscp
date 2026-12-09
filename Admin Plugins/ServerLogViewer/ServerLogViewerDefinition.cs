using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CommunitySDK;
using FontAwesome5;
using ServerLogViewer.Admin;
using ServerLogViewer.Victoria;
using VideoOS.Platform;
using VideoOS.Platform.Admin;

namespace ServerLogViewer
{
    // Friendly viewer for the XProtect 2026 R1+ server logs (System / Audit / Rule).
    // The logs live in three VictoriaLogs instances bound to 127.0.0.1 on the
    // management server; the API Gateway proxies them at /API/logs/v1/{type}/ and
    // checks the caller's IDP token. This plugin talks to that route with the
    // Management Client's own token, so it works from any machine.
    public class ServerLogViewerDefinition : PluginDefinition
    {
        internal static readonly Guid PluginId = new Guid("70052E13-6B22-4AD9-9BB3-D62A4C9E44A8");
        internal static readonly Guid SystemLogsKindId = new Guid("E4AB4A9C-608E-4963-99B3-22B97B696364");
        internal static readonly Guid AuditLogsKindId = new Guid("E90D00AA-C7EA-4A58-9263-08D64FD0E1C9");
        internal static readonly Guid RuleLogsKindId = new Guid("C2F43CB4-2111-46AB-88D6-84D412518DC7");

        internal static readonly PluginLog Log = new PluginLog("ServerLogViewer");

        private Image _pluginIcon = PluginIcon.FallbackIcon;
        private Image _systemIcon = PluginIcon.FallbackIcon;
        private Image _auditIcon = PluginIcon.FallbackIcon;
        private Image _ruleIcon = PluginIcon.FallbackIcon;
        private List<ItemNode> _itemNodes;

        public override Guid Id => PluginId;
        public override string Name => "Server Log Viewer";
        public override string Manufacturer => "https://github.com/Cacsjep";
        public override Image Icon => _pluginIcon ?? PluginIcon.FallbackIcon;

        public override void Init()
        {
            if (EnvironmentManager.Instance.EnvironmentType != EnvironmentType.Administration)
                return;

            try
            {
                _pluginIcon = PluginIcon.Render(EFontAwesomeIcon.Solid_ClipboardList);
                _systemIcon = PluginIcon.Render(EFontAwesomeIcon.Solid_Server);
                _auditIcon = PluginIcon.Render(EFontAwesomeIcon.Solid_UserShield);
                _ruleIcon = PluginIcon.Render(EFontAwesomeIcon.Solid_Bolt);
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to render icons: {ex.Message}");
                try
                {
                    var images = VideoOS.Platform.UI.Util.ImageList.Images;
                    _pluginIcon = images[VideoOS.Platform.UI.Util.PluginIx];
                    _systemIcon = _auditIcon = _ruleIcon = images[VideoOS.Platform.UI.Util.PluginIx];
                }
                catch { }
            }
        }

        public override void Close() { _itemNodes = null; }

        // One node per log type, placed in the Management Client's own "Server Logs"
        // section (PlacementHint.Logs). ItemsAllowed.None: clicking a node shows its
        // overview control in the full detail pane, no item list. The plugin node
        // under MIP Plug-ins shows the read-only log settings.
        public override List<ItemNode> ItemNodes
        {
            get
            {
                if (EnvironmentManager.Instance.EnvironmentType != EnvironmentType.Administration)
                    return null;
                return _itemNodes ?? (_itemNodes = new List<ItemNode>
                {
                    LogNode(SystemLogsKindId, "System Logs", _systemIcon, LogKind.System),
                    LogNode(AuditLogsKindId, "Audit Logs", _auditIcon, LogKind.Audit),
                    LogNode(RuleLogsKindId, "Rule-triggered Logs", _ruleIcon, LogKind.Rule),
                });
            }
        }

        private static ItemNode LogNode(Guid kindId, string name, Image icon, LogKind kind)
            => new ItemNode(
                kindId, Guid.Empty,
                name, icon,
                name, icon,
                Category.Text, false, ItemsAllowed.None,
                new LogsItemManager(kind),
                null)
            {
                PlacementHint = PlacementHint.Logs,
            };

        public override UserControl GenerateUserControl() => new LogSettingsUserControl();
    }
}
