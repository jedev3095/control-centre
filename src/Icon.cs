using System.Globalization;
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

        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Icon),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(Icon),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
        public double FontSize { get; init; } = 24;

        private FormattedText Format() => new FormattedText(Text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Face, FontSize, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);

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
