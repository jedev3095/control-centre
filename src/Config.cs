using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ControlCentre
{
    public sealed class TileConfig
    {
        public string Type { get; set; }
        public int Col { get; set; }
        public int Row { get; set; }
        public int W { get; set; } = 1;
        public int H { get; set; } = 1;
        public string Color { get; set; }
        // Custom buttons only.
        public string Label { get; set; }
        public string Glyph { get; set; }
        public string Target { get; set; }
        public string Args { get; set; }

        public bool Overlaps(TileConfig o) =>
            Col < o.Col + o.W && o.Col < Col + W && Row < o.Row + o.H && o.Row < Row + H;
    }

    public sealed class Config
    {
        public const int Columns = 8;
        public const int MaxRows = 7;

        public string Hotkey { get; set; } = "Ctrl+Alt+C";
        public double Scale { get; set; } = 1.0;
        public double Blur { get; set; } = 1.0;
        public bool Live { get; set; } = true;
        public bool BrightnessKeys { get; set; } = true;
        public List<TileConfig> Tiles { get; set; } = new List<TileConfig>();

        public static string Folder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ControlCentre");
        public static string FilePath => Path.Combine(Folder, "config.json");

        public static Config Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath));
                    if (c?.Tiles != null) { c.Sanitise(); return c; }
                }
            }
            catch
            {
                try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
            }
            return Default();
        }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true);
        }

        // The file is hand-editable, so clamp everything and drop unknown or unplaceable tiles.
        public void Sanitise()
        {
            Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, 0.6, 1.5) : 1;
            Blur = double.IsFinite(Blur) ? Math.Clamp(Blur, 0.2, 2) : 1;
            var placed = new List<TileConfig>();
            foreach (var t in Tiles.Where(t => t != null && Catalog.Find(t.Type) != null))
            {
                var def = Catalog.Find(t.Type);
                if (!def.Sizes.Any(s => s.W == t.W && s.H == t.H)) { t.W = def.Sizes[0].W; t.H = def.Sizes[0].H; }
                t.Col = Math.Clamp(t.Col, 0, Columns - t.W);
                t.Row = Math.Clamp(t.Row, 0, MaxRows - t.H);
                if (placed.Any(t.Overlaps) && !Layout.FindFree(placed, t)) continue;
                placed.Add(t);
            }
            Tiles = placed;
        }

        public static Config Default()
        {
            var c = new Config();
            void Add(string type, int col, int row, int w = 1, int h = 1) =>
                c.Tiles.Add(new TileConfig { Type = type, Col = col, Row = row, W = w, H = h });

            Add("connectivity", 0, 0, 2, 2); Add("media", 2, 0, 2, 2); Add("clock", 4, 0, 2, 2); Add("calendar", 6, 0, 2, 2);
            Add("brightness", 0, 2, 1, 2); Add("volume", 1, 2, 1, 2);
            Add("mute", 2, 2); Add("mic", 3, 2); Add("darkmode", 2, 3); Add("awake", 3, 3);
            Add("system", 4, 2, 2, 2);
            Add("screenshot", 6, 2); Add("calculator", 7, 2); Add("lock", 6, 3); Add("sleep", 7, 3);
            Add("mixer", 0, 5); Add("settings", 0, 4); Add("explorer", 1, 4); Add("taskmgr", 2, 4); Add("project", 3, 4);
            c.Tiles.Add(new TileConfig { Type = "custom", Col = 4, Row = 4, W = 2, H = 1, Label = "YouTube", Glyph = "\uE714", Target = "https://www.youtube.com", Color = "#FF453A" });
            Add("restart", 6, 4); Add("shutdown", 7, 4);
            return c;
        }
    }

    public static class Layout
    {
        // Moves t to the first free cell at or after its own position, wrapping once.
        public static bool FindFree(IReadOnlyCollection<TileConfig> placed, TileConfig t)
        {
            int cols = Config.Columns - t.W + 1, rows = Config.MaxRows - t.H + 1;
            int start = Math.Clamp(t.Row, 0, rows - 1) * cols + Math.Clamp(t.Col, 0, cols - 1);
            int oc = t.Col, or = t.Row;
            for (int i = 0; i < rows * cols; i++)
            {
                int n = (start + i) % (rows * cols);
                t.Col = n % cols; t.Row = n / cols;
                if (!placed.Any(t.Overlaps)) return true;
            }
            t.Col = oc; t.Row = or;
            return false;
        }

        // Puts `moved` at (col,row) with size (w,h) and pushes other tiles out of the way.
        // Returns false, changing nothing, if everything cannot fit.
        public static bool Move(List<TileConfig> tiles, TileConfig moved, int col, int row, int w, int h)
        {
            var before = tiles.Select(t => (t, t.Col, t.Row, t.W, t.H)).ToList();
            moved.W = w; moved.H = h;
            moved.Col = Math.Clamp(col, 0, Config.Columns - w);
            moved.Row = Math.Clamp(row, 0, Config.MaxRows - h);
            var others = tiles.Where(t => t != moved).OrderBy(t => t.Row).ThenBy(t => t.Col).ToList();
            var placed = new List<TileConfig> { moved };
            var pushed = new List<TileConfig>();
            foreach (var t in others)
                if (placed.Any(t.Overlaps)) pushed.Add(t); else placed.Add(t);
            foreach (var t in pushed.OrderByDescending(t => t.W * t.H))
            {
                if (!FindFree(placed, t))
                {
                    foreach (var b in before) { b.t.Col = b.Col; b.t.Row = b.Row; b.t.W = b.W; b.t.H = b.H; }
                    return false;
                }
                placed.Add(t);
            }
            return true;
        }
    }
}
