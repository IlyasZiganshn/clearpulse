using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClearPulse.App.Helpers;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Models;

namespace ClearPulse.App.Controls;

/// <summary>
/// Interactive proportional treemap control for visualizing folder/file disk consumption.
/// </summary>
public sealed class TreemapControl : FrameworkElement
{
    public static readonly DependencyProperty RootNodeProperty =
        DependencyProperty.Register(nameof(RootNode), typeof(DiskNode), typeof(TreemapControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnRootChanged));

    public DiskNode? RootNode
    {
        get => (DiskNode?)GetValue(RootNodeProperty);
        set => SetValue(RootNodeProperty, value);
    }

    public event EventHandler<DiskNode>? NodeClicked;

    private sealed record TreemapTile(Rect Bounds, DiskNode Node, Brush Fill);
    private readonly List<TreemapTile> _tiles = [];
    private TreemapTile? _hovered;

    private static readonly Color[] Palette =
    [
        Color.FromRgb(16, 124, 65),   // ClearPulse Emerald
        Color.FromRgb(22, 148, 80),
        Color.FromRgb(9, 105, 218),   // Steel Blue
        Color.FromRgb(45, 136, 168),  // Teal
        Color.FromRgb(178, 94, 9),    // Amber
        Color.FromRgb(110, 64, 201),  // Muted Indigo
        Color.FromRgb(90, 102, 117)   // Slate
    ];

    public TreemapControl()
    {
        ToolTipService.SetInitialShowDelay(this, 120);
        MouseMove += OnMouseMove;
        MouseLeave += (_, _) => { _hovered = null; InvalidateVisual(); };
        MouseLeftButtonUp += OnMouseLeftButtonUp;
    }

    private static void OnRootChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TreemapControl tc)
        {
            tc._hovered = null;
            tc.InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _tiles.Clear();

        var fullRect = new Rect(0, 0, ActualWidth, ActualHeight);
        if (fullRect.Width < 10 || fullRect.Height < 10 || RootNode is null || RootNode.Children.Count == 0)
            return;

        var items = RootNode.Children
            .Where(c => c.SizeBytes > 0)
            .OrderByDescending(c => c.SizeBytes)
            .Take(28)
            .ToList();

        if (items.Count == 0)
            return;

        LayoutSliceAndDice(items, fullRect, horizontalFirst: fullRect.Width >= fullRect.Height, depth: 0);

        var borderPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 1.0);
        var hoverPen = new Pen(Brushes.White, 2.0);
        var typeface = new Typeface("Segoe UI");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (var tile in _tiles)
        {
            var isHover = ReferenceEquals(tile, _hovered);
            dc.DrawRoundedRectangle(tile.Fill, isHover ? hoverPen : borderPen, tile.Bounds, 3, 3);

            if (tile.Bounds.Width > 68 && tile.Bounds.Height > 32)
            {
                var sizeText = ByteSizeFormatter.Format(tile.Node.SizeBytes, LocBridge.Service?.CurrentLanguageCode);
                var label = $"{tile.Node.Name}\n{sizeText}";
                var ft = new FormattedText(
                    label,
                    System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    11.5,
                    Brushes.White,
                    dpi)
                {
                    MaxTextWidth = Math.Max(10, tile.Bounds.Width - 10),
                    MaxTextHeight = Math.Max(10, tile.Bounds.Height - 8),
                    Trimming = TextTrimming.CharacterEllipsis
                };
                dc.DrawText(ft, new Point(tile.Bounds.X + 6, tile.Bounds.Y + 5));
            }
        }
    }

    private void LayoutSliceAndDice(IReadOnlyList<DiskNode> items, Rect rect, bool horizontalFirst, int depth)
    {
        if (items.Count == 0 || rect.Width < 2 || rect.Height < 2)
            return;

        if (items.Count == 1)
        {
            var color = Palette[depth % Palette.Length];
            var alpha = (byte)Math.Clamp(225 - (depth % 3) * 18, 160, 235);
            var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            brush.Freeze();
            var padded = new Rect(rect.X + 1, rect.Y + 1, Math.Max(1, rect.Width - 2), Math.Max(1, rect.Height - 2));
            _tiles.Add(new TreemapTile(padded, items[0], brush));
            return;
        }

        // Balanced binary split by weight
        long total = items.Sum(i => i.SizeBytes);
        if (total <= 0) return;

        long running = 0;
        var splitIdx = 0;
        for (var i = 0; i < items.Count - 1; i++)
        {
            running += items[i].SizeBytes;
            splitIdx = i + 1;
            if (running >= total / 2)
                break;
        }

        var leftItems = items.Take(splitIdx).ToList();
        var rightItems = items.Skip(splitIdx).ToList();
        var ratio = (double)leftItems.Sum(i => i.SizeBytes) / total;

        if (horizontalFirst)
        {
            var w1 = rect.Width * ratio;
            LayoutSliceAndDice(leftItems, new Rect(rect.X, rect.Y, w1, rect.Height), rect.Height < w1, depth + 1);
            LayoutSliceAndDice(rightItems, new Rect(rect.X + w1, rect.Y, rect.Width - w1, rect.Height), rect.Height < (rect.Width - w1), depth + 2);
        }
        else
        {
            var h1 = rect.Height * ratio;
            LayoutSliceAndDice(leftItems, new Rect(rect.X, rect.Y, rect.Width, h1), (rect.Width >= h1), depth + 1);
            LayoutSliceAndDice(rightItems, new Rect(rect.X, rect.Y + h1, rect.Width, rect.Height - h1), (rect.Width >= (rect.Height - h1)), depth + 2);
        }
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        var hit = _tiles.FirstOrDefault(t => t.Bounds.Contains(pos));
        if (!ReferenceEquals(hit, _hovered))
        {
            _hovered = hit;
            if (hit is not null)
            {
                var size = ByteSizeFormatter.Format(hit.Node.SizeBytes, LocBridge.Service?.CurrentLanguageCode);
                ToolTip = $"{hit.Node.Name}\n{size} ({hit.Node.PercentageOfParent:0.1}%)\n{hit.Node.FullPath}";
            }
            else
            {
                ToolTip = null;
            }
            InvalidateVisual();
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(this);
        var hit = _tiles.FirstOrDefault(t => t.Bounds.Contains(pos));
        if (hit is not null && hit.Node.IsDirectory)
            NodeClicked?.Invoke(this, hit.Node);
    }
}
