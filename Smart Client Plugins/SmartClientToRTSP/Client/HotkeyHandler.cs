using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SmartClientToRTSP.Client
{
    /// <summary>
    /// Opens the selection overlay when the hotkey is pressed in any Smart Client window
    /// (the same approach as SmartBar: a class handler on every WPF window).
    /// </summary>
    internal static class HotkeyHandler
    {
        private static bool _registered;
        private static volatile bool _enabled;

        public static Key Key { get; set; } = Key.S;
        public static ModifierKeys Modifiers { get; set; } = ModifierKeys.Control;

        /// <summary>Called with the window the hotkey was pressed in.</summary>
        public static event Action<Window> Pressed;

        public static void Install()
        {
            _enabled = true;
            if (_registered) return;
            // A class handler can't be removed again; Uninstall only disables it.
            EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown));
            _registered = true;
        }

        public static void Uninstall() => _enabled = false;

        private static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            for (; d != null; d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is T t) return t;
            return null;
        }

        private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_enabled || e.Handled) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key != Key || Keyboard.Modifiers != Modifiers) return;
            if (sender is SelectionOverlay) return;
            // The settings page records the hotkey itself; there the keys must reach its hotkey box.
            if (Keyboard.FocusedElement is DependencyObject focused && FindAncestor<StreamSettingsControl>(focused) != null) return;

            // A key without modifiers must still be typeable in text fields.
            if (Modifiers == ModifierKeys.None &&
                (Keyboard.FocusedElement is TextBoxBase || Keyboard.FocusedElement is PasswordBox))
                return;

            if (!(sender is Window window)) return;
            e.Handled = true;
            try { Pressed?.Invoke(window); }
            catch (Exception ex) { SmartClientToRTSPDefinition.Log.Error("Opening the selection failed", ex); }
        }
    }
}
