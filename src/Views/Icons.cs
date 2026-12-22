using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BlueForge.Models;

namespace BlueForge.Views
{
    internal static class Icons
    {
        public static FrameworkElement CreateBatteryRing(int? percent, double size = 30, HorizontalAlignment align = HorizontalAlignment.Center)
        {
            if (!percent.HasValue)
            {
                var dash = new TextBlock
                {
                    Text = "—",
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 12,
                    HorizontalAlignment = align,
                    VerticalAlignment = VerticalAlignment.Center
                };
                dash.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                return dash;
            }

            int p = Math.Max(0, Math.Min(100, percent.Value));
            string colorKey = p >= 50
                ? "BatteryHighBrush"
                : (p > 20 ? "BatteryMidBrush" : "BatteryLowBrush");

            double stroke = Math.Max(2.2, Math.Round(size * 0.088 * 10.0) / 10.0);
            var grid = new Grid
            {
                Width = size,
                Height = size,
                HorizontalAlignment = align,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = p.ToString() + "%",
                SnapsToDevicePixels = false,
                UseLayoutRounding = false
            };

            var track = new Ellipse
            {
                Width = size - stroke,
                Height = size - stroke,
                StrokeThickness = stroke,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            track.SetResourceReference(Shape.StrokeProperty, "BatteryTrackBrush");
            grid.Children.Add(track);

            if (p >= 100)
            {
                var full = new Ellipse
                {
                    Width = size - stroke,
                    Height = size - stroke,
                    StrokeThickness = stroke,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                full.SetResourceReference(Shape.StrokeProperty, colorKey);
                grid.Children.Add(full);
            }
            else if (p > 0)
            {
                double radius = (size - stroke) / 2.0;
                double cx = size / 2.0;
                double cy = size / 2.0;
                double angleDeg = (p / 100.0) * 360.0;
                double rad = (angleDeg - 90.0) * (Math.PI / 180.0);

                var startPt = new Point(cx, cy - radius);
                var endPt = new Point(cx + radius * Math.Cos(rad), cy + radius * Math.Sin(rad));

                var fig = new PathFigure { StartPoint = startPt, IsClosed = false, IsFilled = false };
                fig.Segments.Add(new ArcSegment
                {
                    Point = endPt,
                    Size = new Size(radius, radius),
                    IsLargeArc = p > 50,
                    SweepDirection = SweepDirection.Clockwise
                });

                var geom = new PathGeometry();
                geom.Figures.Add(fig);

                var arc = new Path
                {
                    Data = geom,
                    StrokeThickness = stroke,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    SnapsToDevicePixels = false,
                    UseLayoutRounding = false
                };
                arc.SetResourceReference(Shape.StrokeProperty, colorKey);
                grid.Children.Add(arc);
            }

            var num = new TextBlock
            {
                Text = p.ToString(),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                FontWeight = FontWeights.SemiBold,
                FontSize = p >= 100 ? Math.Round(size * 0.28, 1) : Math.Round(size * 0.34, 1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, -0.5, 0, 0)
            };
            num.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            grid.Children.Add(num);

            return grid;
        }

        public static FrameworkElement CreateSmallHeart(double size = 10)
        {
            var p = new Path
            {
                Data = Geometry.Parse(Heart),
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                StrokeThickness = 0,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                SnapsToDevicePixels = false,
                UseLayoutRounding = false
            };
            p.SetResourceReference(Shape.FillProperty, "NegativeDotBrush");
            return p;
        }

        public static FrameworkElement CreateBrandMark(double size = 22)
        {
            var grid = new Grid { Width = size, Height = size };

            var bg = new Border
            {
                CornerRadius = new CornerRadius(size * 0.24),
                Width = size,
                Height = size
            };
            bg.SetResourceReference(Border.BackgroundProperty, "AccentBrush");

            var rune = new Path
            {
                Data = Geometry.Parse("M 6.8,8.4 L 15.2,15.6 L 11.2,19 L 11.2,5 L 15.2,8.4 L 6.8,15.6"),
                Stroke = Brushes.White,
                StrokeThickness = 1.9,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(size * 0.22)
            };

            grid.Children.Add(bg);
            grid.Children.Add(rune);
            return grid;
        }

        public static Path Create(string pathData, double size = 15, string brushKey = "TextSecondaryBrush", double strokeThickness = 1.45)
        {
            var p = new Path
            {
                Data = Geometry.Parse(pathData),
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                StrokeThickness = strokeThickness,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                SnapsToDevicePixels = false,
                UseLayoutRounding = false,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            if (!string.IsNullOrEmpty(brushKey))
                p.SetResourceReference(Shape.StrokeProperty, brushKey);
            return p;
        }

        public static Path CreateForCategory(DeviceCategory cat, double size = 16, string brushKey = "TextSecondaryBrush")
        {
            switch (cat)
            {
                case DeviceCategory.Headphones: return Create(Headphones, size, brushKey);
                case DeviceCategory.Mouse: return Create(Mouse, size, brushKey);
                case DeviceCategory.Keyboard: return Create(Keyboard, size, brushKey);
                case DeviceCategory.Speaker: return Create(Speaker, size, brushKey);
                case DeviceCategory.Gamepad: return Create(Gamepad, size, brushKey);
                case DeviceCategory.Phone: return Create(Phone, size, brushKey);
                default: return Create(Bluetooth, size, brushKey);
            }
        }

        // Unified 24x24 outline icon geometries
        public const string Bluetooth = "M 7,7 L 17,17 L 12,21 L 12,3 L 17,7 L 7,17";
        public const string Search = "M 11,4 A 7,7 0 1 0 11,18 A 7,7 0 1 0 11,4 M 16.5,16.5 L 21,21";
        public const string Refresh = "M 20,12 A 8,8 0 1 1 17.6,6.3 M 20,4 L 20,9 L 15,9";
        public const string Sun = "M 12,8 A 4,4 0 1 0 12,16 A 4,4 0 1 0 12,8 M 12,2 L 12,4 M 12,20 L 12,22 M 4.9,4.9 L 6.3,6.3 M 17.7,17.7 L 19.1,19.1 M 2,12 L 4,12 M 20,12 L 22,12 M 4.9,19.1 L 6.3,17.7 M 17.7,6.3 L 19.1,4.9";
        public const string Moon = "M 20,14.5 A 8,8 0 1 1 9.5,4 A 6.2,6.2 0 0 0 20,14.5 Z";
        public const string Copy = "M 9,9 L 19,9 L 19,20 L 9,20 Z M 5,15 L 5,4 L 15,4";
        public const string Check = "M 5,12.5 L 10,17.5 L 19,7";
        public const string Trash = "M 4,7 L 20,7 M 9,7 L 9,4 L 15,4 L 15,7 M 6,7 L 7,20 L 17,20 L 18,7 M 10,11 L 10,16 M 14,11 L 14,16";
        public const string Restore = "M 3,12 A 9,9 0 1 0 5.6,5.6 M 3,4 L 3,9 L 8,9";
        public const string Reapply = "M 4,12 L 10,6 M 4,12 L 10,18 M 4,12 L 20,12";
        public const string ExportImport = "M 7,10 L 12,5 L 17,10 M 12,5 L 12,16 M 5,19 L 19,19";
        public const string ExternalLink = "M 14,4 L 20,4 L 20,10 M 20,4 L 11,13 M 18,14 L 18,19 L 5,19 L 5,6 L 10,6";
        public const string Warning = "M 12,3 L 21,19 L 3,19 Z M 12,10 L 12,14 M 12,16.8 L 12,17";
        public const string Plug = "M 9,3 L 9,8 M 15,3 L 15,8 M 6,8 L 18,8 L 18,11 A 6,6 0 0 1 6,11 Z M 12,17 L 12,21";
        public const string Close = "M 6,6 L 18,18 M 18,6 L 6,18";
        public const string Devices = "M 3,6 L 15,6 L 15,15 L 3,15 Z M 7,18 L 11,18 M 17,10 L 21,10 L 21,19 L 17,19 Z";
        public const string Volume = "M 4,9 L 8,9 L 13,5 L 13,19 L 8,15 L 4,15 Z M 16.5,8.5 A 5,5 0 0 1 16.5,15.5 M 19,6 A 8.5,8.5 0 0 1 19,18";
        public const string Download = "M 12,4 L 12,15 M 7,10 L 12,15 L 17,10 M 5,19 L 19,19";
        public const string Rename = "M 4,20 L 8.5,19 L 19,8.5 L 15.5,5 L 5,15.5 Z M 13.5,7 L 17,10.5";
        public const string ListAll = "M 4,6 L 20,6 M 4,12 L 20,12 M 4,18 L 20,18";
        public const string ConnectedDot = "M 12,8 A 4,4 0 1 0 12,16 A 4,4 0 1 0 12,8";
        public const string Ghost = "M 6,19 L 6,10 A 6,6 0 0 1 18,10 L 18,19 L 15.5,17 L 13.5,19 L 12,17 L 10.5,19 L 8.5,17 Z M 10,10.5 L 10,11 M 14,10.5 L 14,11";

        // Category icons (24x24)
        public const string Headphones = "M 4,14 L 4,12 A 8,8 0 0 1 20,12 L 20,14 M 4,13 L 7,13 L 7,19 L 4,19 Z M 17,13 L 20,13 L 20,19 L 17,19 Z";
        public const string Mouse = "M 12,3 C 8.5,3 6,5.6 6,9 L 6,15 C 6,18.4 8.5,21 12,21 C 15.5,21 18,18.4 18,15 L 18,9 C 18,5.6 15.5,3 12,3 Z M 12,7 L 12,11";
        public const string Keyboard = "M 3,6 L 21,6 L 21,18 L 3,18 Z M 7,10 L 7.5,10 M 11,10 L 11.5,10 M 15,10 L 15.5,10 M 17.5,10 L 18,10 M 7,14 L 17,14";
        public const string Speaker = "M 6,3 L 18,3 L 18,21 L 6,21 Z M 12,7 A 1.5,1.5 0 1 0 12,7.1 M 12,12 A 3.2,3.2 0 1 0 12,18.4 A 3.2,3.2 0 1 0 12,12";
        public const string Gamepad = "M 6,8 L 18,8 C 20,8 21,10 21,13 L 20,17 C 19.5,18.5 17.8,19 16.5,17.5 L 15,16 L 9,16 L 7.5,17.5 C 6.2,19 4.5,18.5 4,17 L 3,13 C 3,10 4,8 6,8 Z M 7.5,12 L 10.5,12 M 9,10.5 L 9,13.5 M 15.5,11.5 L 15.6,11.5 M 17.5,13 L 17.6,13";
        public const string Phone = "M 7,3 L 17,3 L 17,21 L 7,21 Z M 10.5,18 L 13.5,18";
        public const string Heart = "M 12,20.5 C 12,20.5 4,15.2 4,9.3 C 4,6.4 6.2,4.5 8.7,4.5 C 10.3,4.5 11.4,5.4 12,6.4 C 12.6,5.4 13.7,4.5 15.3,4.5 C 17.8,4.5 20,6.4 20,9.3 C 20,15.2 12,20.5 12,20.5 Z";
    }
}
