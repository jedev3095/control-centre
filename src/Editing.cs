using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ControlCentre
{
    // Edit mode: jiggle, drag, resize, remove, add, and custom button settings.
    internal sealed partial class Overlay
    {
        private static readonly string[] Palette = { null, "#FF453A", "#FF9F0A", "#FFD60A", "#30D158", "#64D2FF", "#0A84FF", "#5E5CE6", "#BF5AF2", "#FF2D55" };

        // Offered first; "Show all icons" adds everything else in the Windows icon font.
        private static readonly string[] Glyphs =
        {
            "\uE710", "\uE774", "\uE8B7", "\uE7FC", "\uE8D6", "\uE714", "\uE715", "\uE8BD", "\uE943", "\uE734",
            "\uEB51", "\uE80F", "\uE77B", "\uE716", "\uE719", "\uE7BF", "\uE8A5", "\uE91B", "\uE756", "\uE753",
            "\uE7BE", "\uE82D", "\uE8F1", "\uE713", "\uE721", "\uE722", "\uE720", "\uE767", "\uE768", "\uE8B2",
            "\uE93C", "\uE7F4", "\uE7F8", "\uE7F6", "\uE95B", "\uE717", "\uE8EA", "\uE787", "\uE823", "\uE916",
            "\uEA8F", "\uE72E", "\uE785", "\uE8D7", "\uE74D", "\uE896", "\uE898", "\uE71B", "\uE8A7", "\uE70F",
            "\uE790", "\uE771", "\uE8B9", "\uE90F", "\uEC7A", "\uE9D9", "\uEDA2", "\uE950", "\uE772", "\uE88E",
            "\uE701", "\uE702", "\uE709", "\uE804", "\uE806", "\uE7C1", "\uE707", "\uE816", "\uE945", "\uEA80",
            "\uE7E8", "\uE72C", "\uE946", "\uE897", "\uE7BA", "\uE73E", "\uE909", "\uE8C1", "\uE8D2", "\uE8EF",
            "\uE9F9", "\uE9D2", "\uEB05", "\uE825", "\uE8EC", "\uE7B8", "\uE9E9", "\uEC32", "\uE706", "\uE708",
            "\uE890", "\uE8C6", "\uE77F", "\uE749", "\uE74E", "\uE8F4", "\uE8FD", "\uE71D", "\uE7C5", "\uE762",
        };

        // A thin floating pill in place of the Windows scroll bar: no track or arrows, brighter under the mouse.
        private static readonly Style SlimScrollBar = (Style)System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
  <Setter Property='Width' Value='8'/>
  <Setter Property='MinWidth' Value='8'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Track x:Name='PART_Track' IsDirectionReversed='True'>
          <Track.Thumb>
            <Thumb MinHeight='28'>
              <Thumb.Template>
                <ControlTemplate TargetType='Thumb'>
                  <Border Background='Transparent'>
                    <Border x:Name='Pill' Width='4' CornerRadius='2' Background='#55FFFFFF' HorizontalAlignment='Right'/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'>
                      <Setter TargetName='Pill' Property='Width' Value='7'/>
                      <Setter TargetName='Pill' Property='CornerRadius' Value='3.5'/>
                      <Setter TargetName='Pill' Property='Background' Value='#99FFFFFF'/>
                    </Trigger>
                    <Trigger Property='IsDragging' Value='True'>
                      <Setter TargetName='Pill' Property='Width' Value='7'/>
                      <Setter TargetName='Pill' Property='CornerRadius' Value='3.5'/>
                      <Setter TargetName='Pill' Property='Background' Value='#BBFFFFFF'/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Thumb.Template>
            </Thumb>
          </Track.Thumb>
        </Track>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");

        // Ready-made addresses that open one particular page. Any other app address works too.
        private static readonly (string Name, string Target, string Args, string Glyph)[] Pages =
        {
            ("Mouse", "ms-settings:mousetouchpad", "", "\uE962"),
            ("Pointer options", "control.exe", "main.cpl,,2", "\uE962"),
            ("Sound", "ms-settings:sound", "", "\uE767"),
            ("Display", "ms-settings:display", "", "\uE7F4"),
            ("Bluetooth", "ms-settings:bluetooth", "", "\uE702"),
            ("Wi-Fi", "ms-settings:network-wifi", "", "\uE701"),
            ("Network", "ms-settings:network", "", "\uE774"),
            ("Keyboard", "ms-settings:typing", "", "\uE765"),
            ("Installed apps", "ms-settings:appsfeatures", "", "\uE71D"),
            ("Default apps", "ms-settings:defaultapps", "", "\uE71D"),
            ("Startup apps", "ms-settings:startupapps", "", "\uE7E8"),
            ("Storage", "ms-settings:storagesense", "", "\uEDA2"),
            ("Power", "ms-settings:powersleep", "", "\uE945"),
            ("Personalise", "ms-settings:personalization", "", "\uE771"),
            ("Windows Update", "ms-settings:windowsupdate", "", "\uE777"),
            ("Notifications", "ms-settings:notifications", "", "\uEA8F"),
            ("Game Mode", "ms-settings:gaming-gamemode", "", "\uE7FC"),
            ("About this PC", "ms-settings:about", "", "\uE946"),
            ("Device Manager", "devmgmt.msc", "", "\uE772"),
            ("Downloads", "shell:Downloads", "", "\uE896"),
            ("Steam library", "steam://open/games", "", "\uE8F1"),
        };

        private FrameworkElement EditWrapper(TileView view)
        {
            var tile = view.Config;
            var def = Catalog.Find(tile.Type);
            var g = new Grid { Width = view.Width, Height = view.Height, Cursor = Cursors.SizeAll };
            view.IsHitTestVisible = false;
            g.Children.Add(view);

            var shield = new Border { Background = Brushes.Transparent };
            g.Children.Add(shield);

            void Badge(string glyph, string color, HorizontalAlignment h, VerticalAlignment v, string tip, Action click)
            {
                var b = Ui.Pill(26, 26, Ui.Glyph(glyph, 12), click);
                b.Background = Ui.Brush(color);
                b.ToolTip = tip;
                b.HorizontalAlignment = h;
                b.VerticalAlignment = v;
                b.Margin = new Thickness(-7);
                g.Children.Add(b);
            }

            Badge("\uE738", "#E6636366", HorizontalAlignment.Left, VerticalAlignment.Top, "Remove", () =>
            {
                config.Tiles.Remove(tile);
                config.Save();
                Rebuild();
            });
            if (def.IsButton)
                Badge("\uE713", "#E6636366", HorizontalAlignment.Right, VerticalAlignment.Top,
                    tile.Type == "custom" ? "Edit button" : "Colour", () => ShowTileOptions(tile));
            if (def.Sizes.Length > 1)
                Badge("\uE740", "#E60A84FF", HorizontalAlignment.Right, VerticalAlignment.Bottom, "Change size", () =>
                {
                    var i = Array.FindIndex(def.Sizes, s => s.W == tile.W && s.H == tile.H);
                    var next = def.Sizes[(i + 1) % def.Sizes.Length];
                    if (Layout.Move(config.Tiles, tile, tile.Col, tile.Row, next.W, next.H)) config.Save();
                    Rebuild();
                });

            var rotate = new RotateTransform();
            var move = new TranslateTransform();
            g.RenderTransformOrigin = new Point(0.5, 0.5);
            g.RenderTransform = new TransformGroup { Children = { rotate, move } };
            var angle = 1.6 / Math.Max(tile.W, tile.H);
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-angle, angle, TimeSpan.FromMilliseconds(130))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromMilliseconds((tile.Col * 37 + tile.Row * 71) % 130),
            });

            Point? start = null;
            shield.MouseLeftButtonDown += (_, e) =>
            {
                start = e.GetPosition(board);
                Panel.SetZIndex(g, 10);
                shield.CaptureMouse();
                e.Handled = true;
            };
            shield.MouseMove += (_, e) =>
            {
                if (start == null) return;
                var p = e.GetPosition(board);
                move.X = p.X - start.Value.X;
                move.Y = p.Y - start.Value.Y;
            };
            shield.MouseLeftButtonUp += (_, e) =>
            {
                if (start == null) return;
                start = null;
                shield.ReleaseMouseCapture();
                e.Handled = true;
                int col = (int)Math.Round(tile.Col + move.X / (Ui.Cell + Ui.Gap));
                int row = (int)Math.Round(tile.Row + move.Y / (Ui.Cell + Ui.Gap));
                if (Layout.Move(config.Tiles, tile, col, row, tile.W, tile.H)) config.Save();
                Rebuild();
            };
            shield.LostMouseCapture += (_, _) =>
            {
                if (start == null) return;
                start = null;
                move.X = move.Y = 0;
            };
            return g;
        }

        private void BuildToolbar()
        {
            toolbar.Children.Clear();
            toolbar.Visibility = Editing ? Visibility.Visible : Visibility.Collapsed;
            if (!Editing) return;

            void Add(string text, string glyph, Action click, string color = null)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (glyph != null) row.Children.Add(Ui.Glyph(glyph, 14));
                if (text != null)
                {
                    var l = Ui.Label(text, 14);
                    l.Margin = new Thickness(glyph != null ? 8 : 0, 0, 0, 0);
                    row.Children.Add(l);
                }
                var b = Ui.Pill(text == null ? 42 : 36 + text.Length * 8 + (glyph != null ? 22 : 0), 42, row, click);
                if (color != null) b.Background = Ui.Brush(color);
                b.Margin = new Thickness(5, 0, 5, 0);
                toolbar.Children.Add(b);
            }
            void Resize(double by) { config.Scale = Math.Clamp(Math.Round(config.Scale + by, 2), 0.6, 1.5); config.Save(); Rebuild(); }

            Add("Add a control", "\uE710", ShowGallery);
            Add("Smaller", "\uE738", () => Resize(-0.1));
            Add("Bigger", "\uE710", () => Resize(0.1));
            Add("Import", "\uE896", ImportLayout);
            Add("Export", "\uE898", ExportLayout);
            Add("Done", "\uE73E", () => SetEditing(false), "#0A84FF");
        }

        // ---- sheets (drawn inside the overlay so focus never leaves) -------------
        private StackPanel OpenSheet(string title, double width)
        {
            sheetReady = DateTime.MinValue;
            sheet.Children.Clear();
            sheet.Visibility = Visibility.Visible;
            sheet.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = SlimScrollBar;
            var shade = new Border { Background = Ui.Brush("#88000000") };
            shade.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (DateTime.UtcNow >= sheetReady) CloseSheet(); };
            sheet.Children.Add(shade);

            var body = new StackPanel();
            var heading = Ui.Label(title, 20);
            heading.Margin = new Thickness(0, 0, 0, 16);
            body.Children.Add(heading);
            sheet.Children.Add(new Border
            {
                Width = width, Padding = new Thickness(26), CornerRadius = new CornerRadius(30),
                Background = Ui.Brush("#F22C2C2E"), BorderBrush = Ui.Edge, BorderThickness = new Thickness(1.2),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                MaxHeight = screenSize.Height * 0.8,
                Child = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            });
            return body;
        }

        private DateTime sheetReady;   // clicks on the sheet and behind it are ignored until then

        public void Confirm(string question, string action, Action confirmed) =>
            Confirm(question, Ui.Label("Unsaved work may be lost.", 14, Ui.Dim), action, "#FF453A", 360, confirmed);

        private void Confirm(string question, UIElement details, string action, string color, double width, Action confirmed)
        {
            var body = OpenSheet(question, width);
            // So the second half of a double-click can neither confirm nor cancel.
            sheetReady = DateTime.UtcNow.AddMilliseconds(500);
            body.Children.Add(details);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            var cancel = Ui.Pill(140, 40, Centered(Ui.Label("Cancel", 14)), () => { if (DateTime.UtcNow >= sheetReady) CloseSheet(); });
            var yes = Ui.Pill(140, 40, Centered(Ui.Label(action, 14)), () =>
            {
                if (DateTime.UtcNow < sheetReady) return;
                CloseSheet();
                confirmed();
            });
            yes.Background = Ui.Brush(color);
            cancel.Margin = new Thickness(0, 0, 10, 0);
            buttons.Children.Add(cancel);
            buttons.Children.Add(yes);
            body.Children.Add(buttons);
        }

        private void CloseSheet()
        {
            sheet.Children.Clear();
            sheet.Visibility = Visibility.Collapsed;
        }

        private void ShowGallery()
        {
            var body = OpenSheet("Add a control", 600);
            var wrap = new WrapPanel();
            body.Children.Add(wrap);
            foreach (var def in Catalog.All)
            {
                if (def.Type != "custom" && config.Tiles.Any(t => t.Type == def.Type)) continue;
                var item = new StackPanel { Width = 108, Margin = new Thickness(0, 0, 0, 14) };
                var circle = Ui.Pill(62, 62, Ui.Glyph(def.Glyph, 24), () => AddTile(def));
                if (def.Type == "custom") circle.Background = Ui.Brush("#0A84FF");
                item.Children.Add(circle);
                var name = Ui.Label(def.Type == "custom" ? "App / website" : def.Name, 12);
                name.HorizontalAlignment = HorizontalAlignment.Center;
                name.Margin = new Thickness(0, 6, 0, 0);
                item.Children.Add(name);
                wrap.Children.Add(item);
            }
        }

        private void AddTile(TileDef def)
        {
            var size = def.Sizes[0];
            var tile = new TileConfig { Type = def.Type, W = size.W, H = size.H };
            if (def.Type == "custom") { tile.Label = "My button"; tile.Glyph = def.Glyph; }
            if (!Layout.FindFree(config.Tiles, tile))
            {
                var body = OpenSheet("No room left", 380);
                body.Children.Add(Ui.Label("Remove or shrink a tile first.", 14, Ui.Dim));
                return;
            }
            config.Tiles.Add(tile);
            config.Save();
            CloseSheet();
            Rebuild();
            if (def.Type == "custom") ShowTileOptions(tile);
        }

        private void ShowTileOptions(TileConfig tile)
        {
            var custom = tile.Type == "custom";
            var body = OpenSheet(custom ? "Edit button" : Catalog.Find(tile.Type).Name, 460);
            var color = tile.Color;
            var glyph = tile.Glyph;
            TextBox label = null, target = null, args = null;
            WrapPanel pageList = null;
            Action<IEnumerable<string>> addIcons = null;

            TextBox Field(string title, string value)
            {
                var l = Ui.Label(title, 12, Ui.Dim);
                l.Margin = new Thickness(2, 0, 0, 4);
                body.Children.Add(l);
                var box = new TextBox
                {
                    Text = value ?? "", FontFamily = Ui.Text, FontSize = 14, Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 0, 0, 12), Foreground = Ui.White, CaretBrush = Ui.White,
                    Background = Ui.Glass, BorderThickness = new Thickness(0),
                };
                body.Children.Add(box);
                return box;
            }

            // Returns a way to append more options later. Picking only moves the ring, so long lists stay quick.
            Action<IEnumerable<T>> Choices<T>(string title, IEnumerable<T> options, Func<T, Action, Border> make, Func<T> current, Action<T> pick, double maxHeight = double.PositiveInfinity)
            {
                var l = Ui.Label(title, 12, Ui.Dim);
                l.Margin = new Thickness(2, 4, 0, 6);
                body.Children.Add(l);
                var wrap = new WrapPanel();
                var all = new List<(T Option, Border Swatch)>();
                void Ring()
                {
                    foreach (var (option, swatch) in all) swatch.BorderThickness = new Thickness(Equals(option, current()) ? 2.5 : 0);
                }
                void Add(IEnumerable<T> more)
                {
                    foreach (var o in more)
                    {
                        var option = o;
                        var b = make(option, () => { pick(option); Ring(); });
                        b.BorderBrush = Ui.White;
                        b.Margin = new Thickness(0, 0, 7, 7);
                        all.Add((option, b));
                        wrap.Children.Add(b);
                    }
                    Ring();
                }
                Add(options);
                body.Children.Add(new ScrollViewer { Content = wrap, MaxHeight = maxHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 10) });
                return Add;
            }

            if (custom)
            {
                label = Field("Name", tile.Label);
                target = Field("Opens (app, file, folder or web address)", tile.Target);
                var browse = Ui.Pill(130, 34, Centered(Ui.Label("Browse\u2026", 13)), () =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.bat|All files|*.*", DereferenceLinks = false };
                    busy = true;
                    try
                    {
                        if (dialog.ShowDialog(this) != true) return;
                        target.Text = dialog.FileName;
                        if (label.Text is "" or "My button") label.Text = System.IO.Path.GetFileNameWithoutExtension(dialog.FileName);
                    }
                    finally { busy = false; }
                });
                var pick = Ui.Pill(160, 34, Centered(Ui.Label("Windows page\u2026", 13)),
                    () => pageList.Visibility = pageList.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
                pick.Margin = new Thickness(8, 0, 0, 0);
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, -4, 0, 12) };
                row.Children.Add(browse);
                row.Children.Add(pick);
                body.Children.Add(row);

                pageList = new WrapPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6) };
                foreach (var page in Pages)
                {
                    var p = page;
                    var chipText = Ui.Label(p.Name, 12);
                    chipText.Margin = new Thickness(12, 0, 12, 0);
                    var chip = Ui.Pill(30, 30, Centered(chipText), () =>
                    {
                        label.Text = p.Name;
                        target.Text = p.Target;
                        args.Text = p.Args;
                        glyph = p.Glyph;
                        addIcons(Array.Empty<string>());   // moves the ring to the new icon, if it is listed
                        pageList.Visibility = Visibility.Collapsed;
                    });
                    chip.Width = double.NaN;   // sized to its text
                    chip.Margin = new Thickness(0, 0, 7, 7);
                    pageList.Children.Add(chip);
                }
                body.Children.Add(pageList);
                args = Field("Arguments (optional)", tile.Args);
                var icons = Glyphs.Concat(Pages.Select(p => p.Glyph)).Distinct().Where(ControlCentre.Icon.Exists).ToList();
                if (!string.IsNullOrEmpty(glyph) && !icons.Contains(glyph)) icons.Insert(0, glyph);   // chosen from the full set earlier
                addIcons = Choices("Icon", icons, (x, choose) => Ui.Pill(34, 34, Ui.Glyph(x, 15), choose), () => glyph, x => glyph = x, 170);
                Border showAll = null;
                showAll = Ui.Pill(150, 34, Centered(Ui.Label("Show all icons", 13)), () =>
                {
                    showAll.Visibility = Visibility.Collapsed;
                    addIcons(ControlCentre.Icon.All().Except(icons));
                });
                showAll.HorizontalAlignment = HorizontalAlignment.Left;
                showAll.Margin = new Thickness(0, -4, 0, 12);
                body.Children.Add(showAll);
            }
            Choices("Colour", Palette, (x, choose) =>
            {
                var b = Ui.Pill(30, 30, x == null ? Centered(Ui.Label("A", 12)) : null, choose);
                if (x != null) b.Background = Ui.Brush(x);
                b.ToolTip = x == null ? "Default" : null;
                return b;
            }, () => color, x => color = x);

            var save = Ui.Pill(130, 40, Centered(Ui.Label("Save", 14)), () =>
            {
                tile.Color = color;
                if (custom)
                {
                    tile.Label = label.Text.Trim();
                    tile.Target = target.Text.Trim().Trim('"');
                    tile.Args = args.Text.Trim();
                    tile.Glyph = glyph;
                }
                config.Save();
                CloseSheet();
                Rebuild();
            });
            save.Background = Ui.Brush("#0A84FF");
            save.HorizontalAlignment = HorizontalAlignment.Right;
            body.Children.Add(save);
        }

        private static FrameworkElement Centered(FrameworkElement e)
        {
            e.HorizontalAlignment = HorizontalAlignment.Center;
            e.VerticalAlignment = VerticalAlignment.Center;
            return e;
        }
    }
}
