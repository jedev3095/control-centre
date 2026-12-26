using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ControlCentre
{
    // The system-wide shortcut that opens the control centre.
    internal sealed class Hotkey
    {
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint mods, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);

        private readonly IntPtr window;
        public Hotkey(IntPtr window) => this.window = window;

        // False when it can't be read or another program already has it.
        public bool Set(string text)
        {
            Clear();
            return Program.TryHotkey(text, out var mods, out var key) && RegisterHotKey(window, 1, mods | 0x4000, key);
        }

        public void Clear() => UnregisterHotKey(window, 1);

        // The text saved for a key press, or null if it wouldn't make a sensible shortcut: an
        // ordinary key on its own would stop working everywhere else.
        public static string Describe(Key key, ModifierKeys mods)
        {
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin or Key.System or Key.None) return null;
            var function = key >= Key.F1 && key <= Key.F24;
            if (!function && (mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return null;
            var text = "";
            if (mods.HasFlag(ModifierKeys.Control)) text += "Ctrl+";
            if (mods.HasFlag(ModifierKeys.Alt)) text += "Alt+";
            if (mods.HasFlag(ModifierKeys.Shift)) text += "Shift+";
            if (mods.HasFlag(ModifierKeys.Windows)) text += "Win+";
            return text + key;
        }
    }

    // Press the keys you want, then Save.
    internal sealed class ShortcutWindow : Window
    {
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint type);

        private readonly Func<string, bool> apply;
        private readonly TextBlock shown, hint;
        private string chosen;

        // apply registers and saves the shortcut, returning false if it is taken.
        public ShortcutWindow(string current, Func<string, bool> apply)
        {
            this.apply = apply;
            Title = "Change shortcut";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = false;

            var stack = new StackPanel { Width = 360 };
            TextBlock Line(double size, Brush brush, FontWeight weight, double below)
            {
                var label = Ui.Label("", size, brush, weight);
                label.TextAlignment = TextAlignment.Center;
                label.TextWrapping = TextWrapping.Wrap;
                label.Margin = new Thickness(0, 0, 0, below);
                stack.Children.Add(label);
                return label;
            }
            Line(20, Ui.White, FontWeights.Bold, 16).Text = "Change shortcut";
            shown = Line(26, Ui.White, FontWeights.SemiBold, 10);
            shown.Text = Pretty(current);
            hint = Line(13, Ui.Dim, FontWeights.Normal, 18);
            hint.Text = "Press the new keys";

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            Border Button(string text, Action click)
            {
                var label = Ui.Label(text, 14);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.VerticalAlignment = VerticalAlignment.Center;
                var button = Ui.Pill(130, 40, label, click);
                button.Margin = new Thickness(6, 0, 6, 0);
                buttons.Children.Add(button);
                return button;
            }
            Button("Cancel", Close);
            Button("Save", Save).Background = Ui.Brush("#0A84FF");
            stack.Children.Add(buttons);

            Content = new Border
            {
                Background = Ui.Brush("#F22C2C2E"), BorderBrush = Ui.Edge, BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(28), Padding = new Thickness(24), Child = stack,
            };

            PreviewKeyDown += (_, e) =>
            {
                e.Handled = true;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                var mods = Keyboard.Modifiers;
                if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) mods |= ModifierKeys.Windows;
                Press(key, mods);
            };
        }

        internal void Press(Key key, ModifierKeys mods)
        {
            if (mods == ModifierKeys.None && key == Key.Escape) { Close(); return; }
            if (mods == ModifierKeys.None && key == Key.Enter) { Save(); return; }
            var text = Hotkey.Describe(key, mods);
            if (text == null)
            {
                hint.Text = "Include Ctrl, Alt or Win, or use an F key";
                return;
            }
            chosen = text;
            shown.Text = Pretty(text);
            hint.Text = "Press Save to use it";
        }

        private void Save()
        {
            if (chosen == null || apply(chosen)) Close();
            else hint.Text = "Another program is using that. Try a different one.";
        }

        // "Ctrl+Alt+D1" reads better as "Ctrl + Alt + 1", and the punctuation keys as their symbol.
        private static string Pretty(string text)
        {
            var parts = (text ?? "").Split('+');
            var last = parts[^1];
            if (Enum.TryParse<Key>(last, true, out var key))
            {
                if (key >= Key.D0 && key <= Key.D9) last = ((int)(key - Key.D0)).ToString();
                else if (last.StartsWith("Oem", StringComparison.OrdinalIgnoreCase))
                {
                    var symbol = (char)MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), 2);
                    if (symbol > ' ') last = symbol.ToString();
                }
            }
            parts[^1] = last;
            return string.Join(" + ", parts);
        }
    }
}
