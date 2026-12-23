// The border: a soft cobalt outline on the window the helper is operating, following moves and resizes.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace AgyCua.Overlay
{
    /// <summary>A dimmable outline drawn on an overlay that exactly covers the operated window.</summary>
    internal sealed class WindowBorder : Canvas
    {
        private static readonly Color GlowColor = Color.FromArgb(255, 56, 118, 226);
        private static readonly Color CoreColor = Color.FromArgb(255, 122, 182, 255);

        private readonly Rectangle frame = new Rectangle();
        private readonly Rectangle inner = new Rectangle();

        internal WindowBorder()
        {
            IsHitTestVisible = false;
            frame.StrokeThickness = 3.2;
            frame.Opacity = 0.55;

            inner.StrokeThickness = 1.1;
            inner.Opacity = 0.9;

            Children.Add(frame);
            Children.Add(inner);
            ApplyColor(GlowColor);
        }

        internal void ApplyColor(Color accent)
        {
            byte coreR = (byte)Math.Min(255, accent.R + (255 - accent.R) * 42 / 100);
            byte coreG = (byte)Math.Min(255, accent.G + (255 - accent.G) * 42 / 100);
            byte coreB = (byte)Math.Min(255, accent.B + (255 - accent.B) * 42 / 100);
            Color core = Color.FromArgb(255, coreR, coreG, coreB);

            frame.Stroke = new SolidColorBrush(accent);
            frame.Effect = new DropShadowEffect { Color = accent, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.85 };
            inner.Stroke = new SolidColorBrush(core);
        }

        /// <summary>Lay the outline out for a border box of <paramref name="width"/> by <paramref name="height"/> device-independent pixels.</summary>
        internal void Fit(double width, double height, double radius)
        {
            const double inset = 1.6;
            foreach (var shape in new[] { frame, inner })
            {
                shape.Width = Math.Max(0, width - inset * 2);
                shape.Height = Math.Max(0, height - inset * 2);
                shape.RadiusX = shape.RadiusY = Math.Max(0, radius);
                Canvas.SetLeft(shape, inset);
                Canvas.SetTop(shape, inset);
            }
            Width = width;
            Height = height;
        }

        /// <summary>Bring the outline in with a short sweep, the way the Host's own border arrives.</summary>
        internal void Arrive()
        {
            Opacity = 0.0;
            var appear = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            BeginAnimation(OpacityProperty, appear);
        }

        /// <summary>Settle into the steady glow the border keeps while the operation is in progress.</summary>
        internal void Steady()
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1.0;
        }

        internal void FadeOut(TimeSpan duration)
        {
            var gone = new DoubleAnimation(Opacity, 0.0, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            BeginAnimation(OpacityProperty, gone);
        }
    }
}