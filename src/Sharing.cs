using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace ControlCentre
{
    // Layouts as files to keep or give to someone.
    internal static class LayoutFile
    {
        private sealed class Contents { public List<TileConfig> Tiles { get; set; } }

        public static string Backup => Path.Combine(Config.Folder, "layout-backup.json");

        public static void Write(string path, IEnumerable<TileConfig> tiles)
        {
            var copy = JsonSerializer.Deserialize<List<TileConfig>>(JsonSerializer.Serialize(tiles));
            foreach (var t in copy) { t.Target = Portable(t.Target); t.Args = Portable(t.Args); }
            File.WriteAllText(path, JsonSerializer.Serialize(new Contents { Tiles = copy }, new JsonSerializerOptions { WriteIndented = true }));
        }

        // Also takes a whole config.json, using just its tiles. Throws InvalidDataException if there are none.
        public static List<TileConfig> Read(string path)
        {
            if (new FileInfo(path).Length > 1 << 20) throw new InvalidDataException("It is too big to be a layout.");
            Contents contents;
            try { contents = JsonSerializer.Deserialize<Contents>(File.ReadAllText(path)); }
            catch (JsonException) { throw new InvalidDataException("It isn't a layout file."); }
            var config = new Config { Tiles = contents?.Tiles ?? new List<TileConfig>() };
            config.Sanitise();
            foreach (var t in config.Tiles) if (t.Glyph?.Length > 2) t.Glyph = null;   // one icon, not a sentence
            if (config.Tiles.Count == 0) throw new InvalidDataException("There are no controls in it.");
            return config.Tiles;
        }

        // Keeps the user name out of a shared file, and lets the button work on someone else's PC.
        internal static string Portable(string text)
        {
            if (text == null) return null;
            foreach (var name in new[] { "LOCALAPPDATA", "APPDATA", "USERPROFILE" })
            {
                var folder = Environment.GetEnvironmentVariable(name)?.TrimEnd('\\');
                if (string.IsNullOrEmpty(folder)) continue;
                // Anywhere in the text, with either kind of slash, but not as the start of a longer name.
                var pattern = string.Join(@"[\\/]+", folder.Split('\\').Select(Regex.Escape)) + @"(?![\w.\-])";
                text = Regex.Replace(text, pattern, _ => "%" + name + "%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            return text;
        }

        // Shows hidden characters, so an address can't be made to look like a different one.
        internal static string Plain(string text) => string.Concat((text ?? "").Select(c =>
            char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? '\uFFFD' : c));
    }

    internal sealed partial class Overlay
    {
        private const string LayoutFilter = "Control Centre layout|*.json";

        private void ExportLayout()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = LayoutFilter, FileName = "Control Centre layout.json" };
            if (!Ask(dialog)) return;
            try
            {
                LayoutFile.Write(dialog.FileName, config.Tiles);
                Message("Layout exported", config.Tiles.Any(t => t.Type == "custom")
                    ? "The file includes what your own buttons open. Check there is nothing private in them before you share it."
                    : "Use Import on another PC to load it.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message("Couldn't export", e.Message); }
        }

        private void ImportLayout()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = LayoutFilter };
            if (!Ask(dialog)) return;
            List<TileConfig> tiles;
            try { tiles = LayoutFile.Read(dialog.FileName); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Message("Couldn't import", e.Message); return; }
            ConfirmImport(tiles);
        }

        private void ConfirmImport(List<TileConfig> tiles)
        {
            // A button can run anything, so show exactly what each would open before accepting it.
            var details = new StackPanel();
            details.Children.Add(Paragraph("It replaces the layout you have now, which is kept in the settings folder as layout-backup.json."));
            var buttons = tiles.Where(t => t.Type == "custom" && !string.IsNullOrWhiteSpace(t.Target)).ToList();
            if (buttons.Count > 0)
            {
                details.Children.Add(Paragraph("Its buttons open these when clicked. Only import them if you trust where the file came from."));
                foreach (var b in buttons)
                {
                    details.Children.Add(Ui.Label(LayoutFile.Plain(b.Label), 13));
                    var opens = Paragraph(LayoutFile.Plain((b.Target + " " + b.Args).Trim()));
                    opens.Margin = new Thickness(0, 2, 0, 10);
                    details.Children.Add(opens);
                }
            }
            Confirm("Import this layout?", details, "Import", "#0A84FF", 480, () =>
            {
                try { LayoutFile.Write(LayoutFile.Backup, config.Tiles); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message("Couldn't import", "Your current layout couldn't be backed up first. " + e.Message); return; }
                config.Tiles = tiles;
                config.Save();
                Rebuild();
            });
        }

        private bool Ask(Microsoft.Win32.FileDialog dialog)
        {
            busy = true;
            try { return dialog.ShowDialog(this) == true; }
            finally { busy = false; }
        }

        private void Message(string title, string text)
        {
            var body = OpenSheet(title, 420);
            body.Children.Add(Paragraph(text));
            var ok = Ui.Pill(130, 40, Centered(Ui.Label("OK", 14)), CloseSheet);
            ok.HorizontalAlignment = HorizontalAlignment.Right;
            ok.Margin = new Thickness(0, 12, 0, 0);
            body.Children.Add(ok);
        }

        private static TextBlock Paragraph(string text)
        {
            var label = Ui.Label(text, 14, Ui.Dim, FontWeights.Normal);
            label.TextWrapping = TextWrapping.Wrap;
            label.TextTrimming = TextTrimming.None;
            label.Margin = new Thickness(0, 0, 0, 14);
            return label;
        }
    }
}
