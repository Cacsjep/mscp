using System;
using System.Collections.Generic;
using System.Windows;
using SmartClientToRTSP.Client;
using SmartClientToRTSP.Core;
using VideoOS.Platform;
using VideoOS.Platform.Background;

namespace SmartClientToRTSP.Background
{
    /// <summary>Starts the engine and the hotkey when the Smart Client starts, and stops them when it closes.</summary>
    public class StreamBackgroundPlugin : BackgroundPlugin
    {
        public override Guid Id => SmartClientToRTSPDefinition.BackgroundPluginId;

        public override string Name => "SmartClientToRTSP BackgroundPlugin";

        public override List<EnvironmentType> TargetEnvironments => new List<EnvironmentType> { EnvironmentType.SmartClient };

        public override void Init()
        {
            try
            {
                var settings = StreamSettings.Load();
                StreamEngine.Instance.Start(settings);
                SelectionOverlay.ErrorLog = (m, ex) => SmartClientToRTSPDefinition.Log.Error(m, ex);
                HotkeyHandler.Pressed += OnHotkey;
                Application.Current?.Dispatcher.BeginInvoke(new Action(HotkeyHandler.Install));
                SmartClientToRTSPDefinition.Log.Info("Started. Hotkey " + StreamSettings.FormatHotkey(settings.HotkeyModifiers, settings.HotkeyKey) + ".");
            }
            catch (Exception ex)
            {
                SmartClientToRTSPDefinition.Log.Error("Start failed", ex);
            }
        }

        private static void OnHotkey(Window window)
        {
            try { OpenOverlay(window); }
            catch (Exception ex) { SmartClientToRTSPDefinition.Log.Error("Opening the selection failed", ex); }
        }

        private static void OpenOverlay(Window window)
        {
            // Runs on the window's own thread (the key event's thread).
            var streaming = StreamEngine.Instance.Settings.Source.Kind != SourceKind.None;
            var overlay = new SelectionOverlay(window,
                (spec, w, element) => StreamEngine.Instance.SetSource(spec, w, element),
                () => StreamEngine.Instance.SetSource(new SourceSpec(), null, null),
                streaming);
            overlay.Show();
        }

        public override void Close()
        {
            HotkeyHandler.Pressed -= OnHotkey;
            HotkeyHandler.Uninstall();
            StreamEngine.Instance.Dispose();
            SmartClientToRTSPDefinition.Log.Info("Stopped.");
        }
    }
}
