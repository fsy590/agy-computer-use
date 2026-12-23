// The virtual pointer: luminous dot artwork, dynamic themes, optional action pill badge, travel, press ripple, and idle stay.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Point = System.Windows.Point;

namespace AgyCua.Overlay
{
    /// <summary>What the pointer acts out for one instruction.</summary>
    internal enum Gesture { Move, Click, Drag }

    /// <summary>The luminous dot that marks where the helper is operating, drawn in device-independent pixels.</summary>
    internal sealed class VirtualPointer : Canvas
    {
        private const double Anchor = 9.0;

        private Color accentColor = Color.FromArgb(255, 59, 130, 246);
        private Color waveColor = Color.FromArgb(210, 128, 188, 250);
        private double dotSize = 14.0;
        private bool showRing = true;
        private bool showBadge = true;

        private readonly Canvas aura = new Canvas();
        private readonly Ellipse halo = new Ellipse();
        private readonly Ellipse ring = new Ellipse();
        private readonly Ellipse dot = new Ellipse();
        private readonly Border badgeBox = new Border();
        private readonly TextBlock badgeText = new TextBlock();
        private readonly TranslateTransform place = new TranslateTransform();
        private readonly ScaleTransform press = new ScaleTransform(1, 1);
        private readonly ScaleTransform breath = new ScaleTransform(1, 1);

        internal VirtualPointer()
        {
            IsHitTestVisible = false;
            Width = 280;
            Height = 120;
            RenderTransform = place;

            dot.StrokeThickness = 1.5;
            dot.RenderTransformOrigin = new Point(0.5, 0.5);
            dot.RenderTransform = press;

            ring.StrokeThickness = 1.5;
            ring.RenderTransformOrigin = new Point(0.5, 0.5);
            ring.RenderTransform = breath;

            halo.Effect = new BlurEffect { Radius = 13 };

            badgeText.Foreground = new SolidColorBrush(Color.FromArgb(250, 244, 248, 255));
            badgeText.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            badgeText.FontSize = 11.0;
            badgeText.FontWeight = FontWeights.SemiBold;
            badgeText.TextTrimming = TextTrimming.CharacterEllipsis;
            badgeText.MaxWidth = 170;

            badgeBox.Background = new SolidColorBrush(Color.FromArgb(222, 16, 23, 39));
            badgeBox.BorderThickness = new Thickness(1.0);
            badgeBox.CornerRadius = new CornerRadius(9.0);
            badgeBox.Padding = new Thickness(7.5, 2.5, 7.5, 2.5);
            badgeBox.Child = badgeText;
            badgeBox.IsHitTestVisible = false;
            badgeBox.Visibility = Visibility.Collapsed;
            badgeBox.Effect = new DropShadowEffect { Color = Color.FromArgb(255, 4, 10, 24), BlurRadius = 10, ShadowDepth = 1.5, Opacity = 0.45, Direction = 270 };

            aura.Children.Add(halo);
            aura.Children.Add(ring);
            aura.Children.Add(dot);
            aura.Children.Add(badgeBox);
            Children.Add(aura);

            ApplyConfig(accentColor, dotSize, showRing, showBadge);
        }

        private static Color Blend(Color a, Color b, double t)
        {
            byte r = (byte)Math.Max(0, Math.Min(255, Math.Round(a.R + (b.R - a.R) * t)));
            byte g = (byte)Math.Max(0, Math.Min(255, Math.Round(a.G + (b.G - a.G) * t)));
            byte bl = (byte)Math.Max(0, Math.Min(255, Math.Round(a.B + (b.B - a.B) * t)));
            return Color.FromArgb(255, r, g, bl);
        }

        internal void ApplyConfig(Color accent, double newDotSize, bool enableRing, bool enableBadge)
        {
            accentColor = accent;
            dotSize = Math.Max(8.0, Math.Min(28.0, newDotSize));
            showRing = enableRing;
            showBadge = enableBadge;

            Color white = Color.FromRgb(255, 255, 255);
            Color dark = Color.FromRgb(12, 24, 52);
            Color highlight = Blend(accent, white, 0.82);
            Color mid = Blend(accent, white, 0.28);
            Color edge = accent;
            Color rim = Blend(accent, dark, 0.25);
            Color ringBase = Blend(accent, white, 0.30);
            waveColor = Color.FromArgb(215, ringBase.R, ringBase.G, ringBase.B);

            var gradient = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.35, 0.30),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.58,
                RadiusY = 0.58,
            };
            gradient.GradientStops.Add(new GradientStop(highlight, 0.0));
            gradient.GradientStops.Add(new GradientStop(mid, 0.58));
            gradient.GradientStops.Add(new GradientStop(edge, 1.0));
            gradient.Freeze();

            dot.Width = dot.Height = dotSize;
            dot.Fill = gradient;
            dot.Stroke = new SolidColorBrush(Color.FromArgb(240, rim.R, rim.G, rim.B));
            dot.Effect = new DropShadowEffect { Color = Color.FromArgb(255, dark.R, dark.G, dark.B), BlurRadius = 8, ShadowDepth = 0, Opacity = 0.55 };
            Canvas.SetLeft(dot, Anchor - dotSize / 2.0);
            Canvas.SetTop(dot, Anchor - dotSize / 2.0);

            ring.Stroke = new SolidColorBrush(Color.FromArgb(165, ringBase.R, ringBase.G, ringBase.B));
            ring.Fill = new SolidColorBrush(Color.FromArgb(28, ringBase.R, ringBase.G, ringBase.B));
            ring.Visibility = showRing ? Visibility.Visible : Visibility.Collapsed;

            halo.Fill = new SolidColorBrush(Color.FromArgb(44, ringBase.R, ringBase.G, ringBase.B));
            halo.Visibility = showRing ? Visibility.Visible : Visibility.Collapsed;

            badgeBox.BorderBrush = new SolidColorBrush(Color.FromArgb(185, ringBase.R, ringBase.G, ringBase.B));
            if (!showBadge) badgeBox.Visibility = Visibility.Collapsed;

            SetRing(Math.Round(dotSize * 2.0));
            SetHalo(Math.Round(dotSize * 3.5));
        }

        internal void SetLabel(string label, bool placeLeft)
        {
            if (!showBadge || string.IsNullOrEmpty(label))
            {
                badgeBox.Visibility = Visibility.Collapsed;
                return;
            }
            string clean = label.Trim();
            if (clean.Length == 0)
            {
                badgeBox.Visibility = Visibility.Collapsed;
                return;
            }
            if (clean.Length > 28) clean = clean.Substring(0, 27) + "…";
            badgeText.Text = clean;
            badgeBox.Visibility = Visibility.Visible;
            badgeBox.Measure(new Size(220, 40));
            double bw = badgeBox.DesiredSize.Width;
            double offset = dotSize * 0.65 + 7.0;
            Canvas.SetLeft(badgeBox, placeLeft ? (Anchor - offset - bw) : (Anchor + offset));
            Canvas.SetTop(badgeBox, Anchor + dotSize * 0.35 + 4.0);
        }

        private void SetRing(double size)
        {
            ring.Width = ring.Height = size;
            Canvas.SetLeft(ring, Anchor - size / 2.0);
            Canvas.SetTop(ring, Anchor - size / 2.0);
        }

        private void SetHalo(double size)
        {
            halo.Width = halo.Height = size;
            Canvas.SetLeft(halo, Anchor - size / 2.0);
            Canvas.SetTop(halo, Anchor - size / 2.0);
        }

        private static readonly DependencyProperty AimLeftProperty =
            DependencyProperty.Register("AimLeft", typeof(double), typeof(VirtualPointer), new PropertyMetadata(0.0, OnAimChanged));
        private static readonly DependencyProperty AimTopProperty =
            DependencyProperty.Register("AimTop", typeof(double), typeof(VirtualPointer), new PropertyMetadata(0.0, OnAimChanged));

        private static void OnAimChanged(DependencyObject owner, DependencyPropertyChangedEventArgs change)
        {
            var pointer = owner as VirtualPointer;
            if (pointer == null) return;
            pointer.place.X = (double)pointer.GetValue(AimLeftProperty) - Anchor;
            pointer.place.Y = (double)pointer.GetValue(AimTopProperty) - Anchor;
        }

        internal void SnapTo(double x, double y)
        {
            BeginAnimation(AimLeftProperty, null);
            BeginAnimation(AimTopProperty, null);
            SetValue(AimLeftProperty, x);
            SetValue(AimTopProperty, y);
            place.X = x - Anchor;
            place.Y = y - Anchor;
        }

        internal void GlideTo(double x, double y, double milliseconds, Action arrived)
        {
            double fromX = (double)GetValue(AimLeftProperty);
            double fromY = (double)GetValue(AimTopProperty);
            if (milliseconds <= 0 || (Math.Abs(fromX - x) < 0.6 && Math.Abs(fromY - y) < 0.6))
            {
                SnapTo(x, y);
                if (arrived != null) arrived();
                return;
            }
            var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
            var left = new DoubleAnimation(fromX, x, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = easing, FillBehavior = FillBehavior.HoldEnd };
            var top = new DoubleAnimation(fromY, y, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = easing, FillBehavior = FillBehavior.HoldEnd };
            left.Completed += delegate
            {
                SnapTo(x, y);
                if (arrived != null) arrived();
            };
            BeginAnimation(AimLeftProperty, left);
            BeginAnimation(AimTopProperty, top);
        }

        internal void ShowPress()
        {
            var squeeze = new DoubleAnimation(1.0, 0.78, TimeSpan.FromMilliseconds(85)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            squeeze.Completed += delegate
            {
                var release = new DoubleAnimation(0.78, 1.0, TimeSpan.FromMilliseconds(230)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
                press.BeginAnimation(ScaleTransform.ScaleXProperty, release);
                press.BeginAnimation(ScaleTransform.ScaleYProperty, release);
            };
            press.BeginAnimation(ScaleTransform.ScaleXProperty, squeeze);
            press.BeginAnimation(ScaleTransform.ScaleYProperty, squeeze);

            var wave = new Ellipse();
            double baseSize = Math.Max(16.0, dotSize * 1.4);
            wave.Width = wave.Height = baseSize;
            wave.Stroke = new SolidColorBrush(waveColor);
            wave.StrokeThickness = 2.0;
            wave.Fill = new SolidColorBrush(Color.FromArgb(28, waveColor.R, waveColor.G, waveColor.B));
            wave.IsHitTestVisible = false;
            wave.RenderTransformOrigin = new Point(0.5, 0.5);
            var grow = new ScaleTransform(0.6, 0.6);
            wave.RenderTransform = grow;
            Canvas.SetLeft(wave, Anchor - baseSize / 2.0);
            Canvas.SetTop(wave, Anchor - baseSize / 2.0);
            aura.Children.Insert(0, wave);

            var spread = new DoubleAnimation(0.6, 2.7, TimeSpan.FromMilliseconds(450)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            var fade = new DoubleAnimation(0.9, 0.0, TimeSpan.FromMilliseconds(450));
            fade.Completed += delegate { aura.Children.Remove(wave); };
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, spread);
            grow.BeginAnimation(ScaleTransform.ScaleYProperty, spread);
            wave.BeginAnimation(OpacityProperty, fade);
        }

        internal void StartBreathing()
        {
            if (!showRing) return;
            var pulse = new DoubleAnimation(1.0, 1.14, TimeSpan.FromMilliseconds(950))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            breath.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            breath.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }

        internal void StopBreathing()
        {
            breath.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            breath.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            breath.ScaleX = 1;
            breath.ScaleY = 1;
        }

        internal void FadeOut(TimeSpan duration)
        {
            var gone = new DoubleAnimation(Opacity, 0.0, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            BeginAnimation(OpacityProperty, gone);
        }

        internal void Restore()
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1.0;
        }

        internal void TracePath(Point from, Point to)
        {
            var line = new Line();
            line.X1 = from.X; line.Y1 = from.Y;
            line.X2 = to.X; line.Y2 = to.Y;
            line.Stroke = new SolidColorBrush(Color.FromArgb(125, waveColor.R, waveColor.G, waveColor.B));
            line.StrokeThickness = 2.0;
            line.StrokeDashArray = new DoubleCollection { 3.0, 3.0 };
            line.IsHitTestVisible = false;
            Children.Insert(0, line);
            var fade = new DoubleAnimation(0.55, 0.0, TimeSpan.FromMilliseconds(900));
            fade.Completed += delegate { Children.Remove(line); };
            line.BeginAnimation(OpacityProperty, fade);
        }
    }
}
