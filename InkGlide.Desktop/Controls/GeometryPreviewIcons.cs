using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using InkGlide.Ink.Models;
using PathShape = Avalonia.Controls.Shapes.Path;

namespace InkGlide.Desktop.Controls;

public static class GeometryPreviewIcons
{
    public static readonly (GeometricShapeKind Kind, string Label)[] Row1Plane =
    [
        (GeometricShapeKind.Line, "画直线"),
        (GeometricShapeKind.DashedLine, "画虚线"),
        (GeometricShapeKind.DottedLine, "画点线"),
        (GeometricShapeKind.Arrow, "画箭头"),
        (GeometricShapeKind.ParallelLines, "平行线"),
        (GeometricShapeKind.CenteredSquare, "中心正方"),
        (GeometricShapeKind.CenteredCircle, "中心圆"),
        (GeometricShapeKind.CenteredDashedCircle, "中心虚圆"),
        (GeometricShapeKind.CenteredEllipse, "中心椭圆"),
        (GeometricShapeKind.CenteredEllipseWithFocal, "焦点椭圆")
    ];

    public static readonly (GeometricShapeKind Kind, string Label)[] Row2Analytic =
    [
        (GeometricShapeKind.Axis2D, "坐标系1"),
        (GeometricShapeKind.CoordinateRight, "坐标系2"),
        (GeometricShapeKind.CoordinateTop, "坐标系3"),
        (GeometricShapeKind.CoordinateFirstQuadrant, "坐标系4"),
        (GeometricShapeKind.Axis3D, "坐标系5"),
        (GeometricShapeKind.Hyperbola, "双曲线"),
        (GeometricShapeKind.HyperbolaWithFocal, "双曲线焦点"),
        (GeometricShapeKind.ParabolaUp, "抛物线"),
        (GeometricShapeKind.ParabolaRightWithFocal, "抛物线焦点"),
        (GeometricShapeKind.ParabolaRight, "抛物线2")
    ];

    public static readonly (GeometricShapeKind Kind, string Label)[] Row3Solid =
    [
        (GeometricShapeKind.Cuboid, "长方体"),
        (GeometricShapeKind.Rectangle, "正方形"),
        (GeometricShapeKind.Cylinder, "圆柱体"),
        (GeometricShapeKind.Cone, "圆锥体")
    ];

    public static Viewbox CreatePreview(GeometricShapeKind kind, double size, IBrush stroke)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        Line Ln(double x1, double y1, double x2, double y2, double thick = 1.7, AvaloniaList<double>? dash = null) => new()
        {
            StartPoint = new Point(x1, y1),
            EndPoint = new Point(x2, y2),
            Stroke = stroke,
            StrokeThickness = thick,
            StrokeLineCap = PenLineCap.Round,
            StrokeDashArray = dash
        };

        void Dot(double cx, double cy, double r = 1.7)
        {
            var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = stroke };
            Canvas.SetLeft(e, cx - r);
            Canvas.SetTop(e, cy - r);
            canvas.Children.Add(e);
        }

        void HollowDot(double cx, double cy, double r = 2.0)
        {
            var e = new Ellipse { Width = r * 2, Height = r * 2, Stroke = stroke, StrokeThickness = 1.4 };
            Canvas.SetLeft(e, cx - r);
            Canvas.SetTop(e, cy - r);
            canvas.Children.Add(e);
        }

        void AddPath(string data, double thick = 1.6, AvaloniaList<double>? dash = null)
        {
            canvas.Children.Add(new PathShape
            {
                Data = Geometry.Parse(data),
                Stroke = stroke,
                StrokeThickness = thick,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round,
                StrokeDashArray = dash
            });
        }

        switch (kind)
        {
            case GeometricShapeKind.Line:
                canvas.Children.Add(Ln(5, 19, 19, 5));
                HollowDot(5, 19);
                HollowDot(19, 5);
                break;

            case GeometricShapeKind.DashedLine:
                canvas.Children.Add(Ln(3, 12, 21, 12, 1.8, [2.4, 2.0]));
                break;

            case GeometricShapeKind.DottedLine:
                canvas.Children.Add(Ln(3, 12, 21, 12, 1.8, [0.4, 2.2]));
                break;

            case GeometricShapeKind.Arrow:
                canvas.Children.Add(Ln(5, 19, 19, 5));
                AddPath("M13,5 H19 V11");
                HollowDot(5, 19, 1.8);
                break;

            case GeometricShapeKind.ParallelLines:
                canvas.Children.Add(Ln(4, 5, 20, 5, 1.6));
                canvas.Children.Add(Ln(4, 9.7, 20, 9.7, 1.6));
                canvas.Children.Add(Ln(4, 14.3, 20, 14.3, 1.6));
                canvas.Children.Add(Ln(4, 19, 20, 19, 1.6));
                break;

            case GeometricShapeKind.CenteredSquare:
                AddPath("M4.5,4.5 H19.5 V19.5 H4.5 Z");
                Dot(12, 12, 1.6);
                break;

            case GeometricShapeKind.CenteredCircle:
            {
                var c = new Ellipse { Width = 16, Height = 16, Stroke = stroke, StrokeThickness = 1.7 };
                Canvas.SetLeft(c, 4);
                Canvas.SetTop(c, 4);
                canvas.Children.Add(c);
                Dot(12, 12, 1.6);
                break;
            }

            case GeometricShapeKind.CenteredDashedCircle:
            {
                var c = new Ellipse { Width = 16, Height = 16, Stroke = stroke, StrokeThickness = 1.7, StrokeDashArray = [2.2, 2.0] };
                Canvas.SetLeft(c, 4);
                Canvas.SetTop(c, 4);
                canvas.Children.Add(c);
                Dot(12, 12, 1.6);
                break;
            }

            case GeometricShapeKind.CenteredEllipse:
            {
                var c = new Ellipse { Width = 12, Height = 17, Stroke = stroke, StrokeThickness = 1.7 };
                Canvas.SetLeft(c, 6);
                Canvas.SetTop(c, 3.5);
                canvas.Children.Add(c);
                Dot(12, 12, 1.5);
                break;
            }

            case GeometricShapeKind.CenteredEllipseWithFocal:
            {
                var c = new Ellipse { Width = 18, Height = 12, Stroke = stroke, StrokeThickness = 1.7 };
                Canvas.SetLeft(c, 3);
                Canvas.SetTop(c, 6);
                canvas.Children.Add(c);
                Dot(8.5, 12, 1.4);
                Dot(15.5, 12, 1.4);
                break;
            }

            case GeometricShapeKind.Axis2D:
                AddPath("M3,12 H21 M18,9.5 L21,12 L18,14.5 M12,21 V3 M9.5,6 L12,3 L14.5,6");
                break;

            case GeometricShapeKind.CoordinateRight:
                AddPath("M4,12 H21 M18,9.5 L21,12 L18,14.5 M8,21 V3 M5.5,6 L8,3 L10.5,6");
                break;

            case GeometricShapeKind.CoordinateTop:
                AddPath("M3,17 H21 M18,14.5 L21,17 L18,19.5 M12,21 V3 M9.5,6 L12,3 L14.5,6");
                break;

            case GeometricShapeKind.CoordinateFirstQuadrant:
                AddPath("M4,18 H21 M18,15.5 L21,18 L18,20.5 M6,20 V3 M3.5,6 L6,3 L8.5,6");
                break;

            case GeometricShapeKind.Axis3D:
                AddPath("M12,13 H21 M18.5,10.8 L21,13 L18.5,15.2 M12,13 V3 M9.8,5.5 L12,3 L14.2,5.5 M12,13 L5,19 M5,15.8 L5,19 L8.2,19");
                break;

            case GeometricShapeKind.Hyperbola:
                AddPath("M5,4 C9.5,9 9.5,15 5,20 M19,4 C14.5,9 14.5,15 19,20");
                break;

            case GeometricShapeKind.HyperbolaWithFocal:
                AddPath("M5,4 C9.5,9 9.5,15 5,20 M19,4 C14.5,9 14.5,15 19,20");
                Dot(4.2, 12, 1.4);
                Dot(19.8, 12, 1.4);
                break;

            case GeometricShapeKind.ParabolaUp:
                AddPath("M5,4 Q12,30 19,4");
                break;

            case GeometricShapeKind.ParabolaRightWithFocal:
                AddPath("M20,5 Q-6,12 20,19");
                Dot(10.5, 12, 1.5);
                break;

            case GeometricShapeKind.ParabolaRight:
                AddPath("M20,5 Q-6,12 20,19");
                break;

            case GeometricShapeKind.Cuboid:
                AddPath("M4,9 H15 V20 H4 Z M4,9 L9,4 H20 V15 L15,20 M15,9 L20,4");
                AddPath("M9,4 V15 H20 M4,20 L9,15", 1.2, [1.8, 1.8]);
                break;

            case GeometricShapeKind.Rectangle:
                AddPath("M4.5,4.5 H19.5 V19.5 H4.5 Z");
                break;

            case GeometricShapeKind.Cylinder:
            {
                var top = new Ellipse { Width = 14, Height = 5.5, Stroke = stroke, StrokeThickness = 1.5 };
                Canvas.SetLeft(top, 5);
                Canvas.SetTop(top, 3.5);
                canvas.Children.Add(top);
                canvas.Children.Add(Ln(5, 6.2, 5, 17.8, 1.5));
                canvas.Children.Add(Ln(19, 6.2, 19, 17.8, 1.5));
                AddPath("M5,17.8 A7,2.8 0 0,0 19,17.8", 1.5);
                AddPath("M5,17.8 A7,2.8 0 0,1 19,17.8", 1.2, [1.8, 1.8]);
                break;
            }

            case GeometricShapeKind.Cone:
                AddPath("M12,3.5 L5,18 M12,3.5 L19,18 M5,18 A7,2.8 0 0,0 19,18", 1.5);
                AddPath("M5,18 A7,2.8 0 0,1 19,18", 1.2, [1.8, 1.8]);
                break;

            default:
                AddPath("M4,18 L12,5 L20,18 Z");
                break;
        }

        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = canvas
        };
    }
}
