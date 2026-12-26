using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace ControlCentre
{
    // A glyph from the Windows icon font, drawn as a shape so it can be outlined.
    // The font has a single thin weight; the outline sets how heavy the strokes look.
    internal sealed class Icon : FrameworkElement
    {
        private const double Outline = 0.062;   // stroke width as a fraction of the icon size
        private static readonly Typeface Face = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        // The icon font has no letters, so a short word such as HDR is set in the text font.
        private static readonly Typeface Word = new Typeface(Ui.Text, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Icon),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(Icon),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
        public double FontSize { get; init; } = 24;

        private static IDictionary<int, ushort> Map =>
            Face.TryGetGlyphTypeface(out var font) ? font.CharacterToGlyphMap : new Dictionary<int, ushort>();

        public static bool Exists(string glyph) => !string.IsNullOrEmpty(glyph) && Map.ContainsKey(glyph[0]);

        // Every icon in the font (they live in the private use area).
        public static IEnumerable<string> All() =>
            Map.Keys.Where(c => c >= 0xE000 && c <= 0xF8FF).OrderBy(c => c).Select(c => ((char)c).ToString());

        private FormattedText Format() => new FormattedText(Text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Text?.Length > 0 && Text[0] < 0x80 ? Word : Face, FontSize, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        protected override Size MeasureOverride(Size available)
        {
            var text = Format();
            return new Size(text.Width, text.Height);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var text = Format();
            var shape = text.BuildGeometry(new Point((RenderSize.Width - text.Width) / 2, (RenderSize.Height - text.Height) / 2));
            var pen = new Pen(Foreground, FontSize * Outline) { LineJoin = PenLineJoin.Round };
            drawing.DrawGeometry(Foreground, pen, shape);
        }
    }
}
