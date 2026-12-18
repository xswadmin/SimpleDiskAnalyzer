using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleDiskAnalyzer.Core.Analysis;
using SimpleDiskAnalyzer.Core.Layout;
using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.App.Controls;

public enum TreemapColorMode
{
    SpaceSnifferTonal,
    FileCategory
}

public sealed class SpaceSnifferTreemapControl : FrameworkElement
{
    private readonly VisualCollection _visuals;
    private readonly DrawingVisual _mapVisual = new();
    private readonly DrawingVisual _overlayVisual = new();

    private IReadOnlyList<TreemapRect> _rects = Array.Empty<TreemapRect>();
    private TreemapRect? _hoveredRect;
    private readonly ToolTip _toolTip = new();

    private static readonly Typeface NormalTypeface = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SemiBoldTypeface = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public static readonly DependencyProperty RootNodeProperty = DependencyProperty.Register(
        nameof(RootNode), typeof(FileSystemNode), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(null, OnLayoutPropertyChanged));

    public static readonly DependencyProperty SelectedNodeProperty = DependencyProperty.Register(
        nameof(SelectedNode), typeof(FileSystemNode), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectionPropertyChanged));

    public static readonly DependencyProperty MaxDepthProperty = DependencyProperty.Register(
        nameof(MaxDepth), typeof(int), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(3, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ColorModeProperty = DependencyProperty.Register(
        nameof(ColorMode), typeof(TreemapColorMode), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(TreemapColorMode.SpaceSnifferTonal, OnRenderOnlyPropertyChanged));

    public static readonly DependencyProperty ShowFreeSpaceProperty = DependencyProperty.Register(
        nameof(ShowFreeSpace), typeof(bool), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(true, OnLayoutPropertyChanged));

    public static readonly DependencyProperty FreeSpaceBytesProperty = DependencyProperty.Register(
        nameof(FreeSpaceBytes), typeof(long), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(0L, OnLayoutPropertyChanged));

    public static readonly DependencyProperty FilterQueryProperty = DependencyProperty.Register(
        nameof(FilterQuery), typeof(string), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(null, OnLayoutPropertyChanged));

    public static readonly DependencyProperty LayoutVersionProperty = DependencyProperty.Register(
        nameof(LayoutVersion), typeof(int), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty IsDarkThemeProperty = DependencyProperty.Register(
        nameof(IsDarkTheme), typeof(bool), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(false, OnRenderOnlyPropertyChanged));

    public static readonly DependencyProperty RootPathProperty = DependencyProperty.Register(
        nameof(RootPath), typeof(string), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(string.Empty));

    public static readonly DependencyProperty IsSnapshotModeProperty = DependencyProperty.Register(
        nameof(IsSnapshotMode), typeof(bool), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty PackSmallItemsProperty = DependencyProperty.Register(
        nameof(PackSmallItems), typeof(bool), typeof(SpaceSnifferTreemapControl),
        new FrameworkPropertyMetadata(true, OnLayoutPropertyChanged));

    public event EventHandler<FileSystemNode>? NodeActivated;
    public event EventHandler<TreemapRect>? OthersGroupActivated;
    public event EventHandler<FileSystemNode?>? ShowAllInListRequested;
    public event EventHandler? NavigateUpRequested;
    public event EventHandler? NavigateBackRequested;
    public event EventHandler<FileSystemNode>? RevealInExplorerRequested;
    public event EventHandler<FileSystemNode>? CopyPathRequested;
    public event EventHandler<FileSystemNode>? RecycleBinDeleteRequested;

    public SpaceSnifferTreemapControl()
    {
        _visuals = new VisualCollection(this) { _mapVisual, _overlayVisual };
        Focusable = true;
        ClipToBounds = true;

        _toolTip.Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse;
        ToolTipService.SetInitialShowDelay(this, 250);
        ToolTipService.SetShowDuration(this, 12000);
        ToolTip = _toolTip;
    }

    public FileSystemNode? RootNode
    {
        get => (FileSystemNode?)GetValue(RootNodeProperty);
        set => SetValue(RootNodeProperty, value);
    }

    public FileSystemNode? SelectedNode
    {
        get => (FileSystemNode?)GetValue(SelectedNodeProperty);
        set => SetValue(SelectedNodeProperty, value);
    }

    public int MaxDepth
    {
        get => (int)GetValue(MaxDepthProperty);
        set => SetValue(MaxDepthProperty, value);
    }

    public TreemapColorMode ColorMode
    {
        get => (TreemapColorMode)GetValue(ColorModeProperty);
        set => SetValue(ColorModeProperty, value);
    }

    public bool ShowFreeSpace
    {
        get => (bool)GetValue(ShowFreeSpaceProperty);
        set => SetValue(ShowFreeSpaceProperty, value);
    }

    public long FreeSpaceBytes
    {
        get => (long)GetValue(FreeSpaceBytesProperty);
        set => SetValue(FreeSpaceBytesProperty, value);
    }

    public string? FilterQuery
    {
        get => (string?)GetValue(FilterQueryProperty);
        set => SetValue(FilterQueryProperty, value);
    }

    public int LayoutVersion
    {
        get => (int)GetValue(LayoutVersionProperty);
        set => SetValue(LayoutVersionProperty, value);
    }

    public bool IsDarkTheme
    {
        get => (bool)GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public string RootPath
    {
        get => (string)GetValue(RootPathProperty);
        set => SetValue(RootPathProperty, value);
    }

    public bool IsSnapshotMode
    {
        get => (bool)GetValue(IsSnapshotModeProperty);
        set => SetValue(IsSnapshotModeProperty, value);
    }

    public bool PackSmallItems
    {
        get => (bool)GetValue(PackSmallItemsProperty);
        set => SetValue(PackSmallItemsProperty, value);
    }

    protected override int VisualChildrenCount => _visuals.Count;

    protected override Visual GetVisualChild(int index) => _visuals[index];

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SpaceSnifferTreemapControl ctrl)
        {
            ctrl.RebuildLayoutAndRender();
        }
    }

    private static void OnRenderOnlyPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SpaceSnifferTreemapControl ctrl)
        {
            ctrl.RenderMap();
            ctrl.RenderOverlay();
        }
    }

    private static void OnSelectionPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SpaceSnifferTreemapControl ctrl)
        {
            ctrl.RenderOverlay();
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        RebuildLayoutAndRender();
    }

    public void RebuildLayoutAndRender()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (double.IsNaN(w) || double.IsNaN(h) || w <= 4 || h <= 4 || RootNode is null)
        {
            _rects = Array.Empty<TreemapRect>();
            _hoveredRect = null;
            RenderMap();
            RenderOverlay();
            return;
        }

        long effectiveFree = (ShowFreeSpace && RootNode.Parent is null) ? FreeSpaceBytes : 0;
        _rects = SquarifiedTreemapLayout.ComputeLayout(
            RootNode,
            w,
            h,
            MaxDepth,
            effectiveFree,
            FilterQuery,
            PackSmallItems);

        _hoveredRect = null;
        RenderMap();
        RenderOverlay();
    }

    public BitmapSource RenderToBitmap(int width, int height)
    {
        Width = width;
        Height = height;
        Measure(new Size(width, height));
        Arrange(new Rect(0, 0, width, height));
        RebuildLayoutAndRender();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(_mapVisual);
        rtb.Render(_overlayVisual);
        return rtb;
    }

    private void RenderMap()
    {
        using DrawingContext dc = _mapVisual.RenderOpen();
        double w = ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? 0 : Width);
        double h = ActualHeight > 0 ? ActualHeight : (double.IsNaN(Height) ? 0 : Height);
        if (w <= 0 || h <= 0)
        {
            return;
        }

        bool dark = IsDarkTheme;
        Color bgColor = dark ? Color.FromRgb(0x14, 0x12, 0x18) : Color.FromRgb(0xF7, 0xF2, 0xFA);
        dc.DrawRectangle(CreateFrozenBrush(bgColor), null, new Rect(0, 0, w, h));

        if (_rects.Count == 0)
        {
            return;
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        for (int i = 0; i < _rects.Count; i++)
        {
            TreemapRect r = _rects[i];
            Rect bounds = new(r.X + 0.5, r.Y + 0.5, Math.Max(0.5, r.Width - 1.0), Math.Max(0.5, r.Height - 1.0));
            double radius = r.IsExpandedContainer ? Math.Max(3.0, 6.0 - r.Depth) : 2.5;

            (Brush fill, Brush headerFill, Pen borderPen, Brush textBrush) = ResolveBrushes(r, dark);

            dc.PushOpacity(r.MatchesFilter ? 1.0 : 0.25);
            dc.DrawRoundedRectangle(fill, borderPen, bounds, radius, radius);

            if (r.IsOthersGroup)
            {
                if (bounds.Width >= 56 && bounds.Height >= 36)
                {
                    string title = $"Others · {r.GroupedItemCount:N0} items";
                    string pct = SizeFormatter.FormatPercentValue(r.RealPercentOfParent);
                    DrawClippedText(dc, title, bounds.X + 6, bounds.Y + 4, bounds.Width - 12, 16, 11.0, SemiBoldTypeface, textBrush, dpi);
                    DrawClippedText(dc, $"{r.SizeText} ({pct})", bounds.X + 6, bounds.Y + 19, bounds.Width - 12, 15, 10.0, NormalTypeface, textBrush, dpi, opacity: 0.9);
                    if (bounds.Height >= 56 && bounds.Width >= 130)
                    {
                        DrawClippedText(dc, "Double-click to inspect Others", bounds.X + 6, bounds.Y + 35, bounds.Width - 12, 14, 9.5, NormalTypeface, textBrush, dpi, opacity: 0.7);
                    }
                }
                else if (bounds.Width >= 34 && bounds.Height >= 18)
                {
                    DrawClippedText(dc, $"+{r.GroupedItemCount:N0}", bounds.X + 4, bounds.Y + 2, bounds.Width - 8, bounds.Height - 4, 10.0, SemiBoldTypeface, textBrush, dpi);
                }
            }
            else if (r.IsExpandedContainer && r.HeaderHeight > 0)
            {
                Rect headerRect = new(bounds.X, bounds.Y, bounds.Width, Math.Min(r.HeaderHeight, bounds.Height));
                dc.DrawRoundedRectangle(headerFill, null, headerRect, radius, radius);

                if (bounds.Width >= 50)
                {
                    string headerText = $"{r.Label}  ({r.SizeText})";
                    DrawClippedText(dc, headerText, bounds.X + 6, bounds.Y + 2.5, bounds.Width - 12, r.HeaderHeight - 3, 11.0, SemiBoldTypeface, textBrush, dpi);
                }
            }
            else if (bounds.Width >= 44 && bounds.Height >= 20)
            {
                if (bounds.Height >= 34 && bounds.Width >= 60)
                {
                    DrawClippedText(dc, r.Label, bounds.X + 5, bounds.Y + 4, bounds.Width - 10, 16, 11.0, SemiBoldTypeface, textBrush, dpi);
                    DrawClippedText(dc, r.SizeText, bounds.X + 5, bounds.Y + 19, bounds.Width - 10, 15, 10.0, NormalTypeface, textBrush, dpi, opacity: 0.85);
                }
                else
                {
                    DrawClippedText(dc, r.Label, bounds.X + 4, bounds.Y + 2, bounds.Width - 8, bounds.Height - 4, 10.5, NormalTypeface, textBrush, dpi);
                }
            }

            dc.Pop();
        }
    }

    private void RenderOverlay()
    {
        using DrawingContext dc = _overlayVisual.RenderOpen();
        if (_rects.Count == 0)
        {
            return;
        }

        bool dark = IsDarkTheme;
        var selectedNode = SelectedNode;

        if (selectedNode is not null)
        {
            for (int i = _rects.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_rects[i].Node, selectedNode))
                {
                    TreemapRect r = _rects[i];
                    Rect bounds = new(r.X + 1.0, r.Y + 1.0, Math.Max(1, r.Width - 2.0), Math.Max(1, r.Height - 2.0));
                    var selPen = new Pen(CreateFrozenBrush(dark ? Color.FromRgb(0xD0, 0xBC, 0xFF) : Color.FromRgb(0x67, 0x50, 0xA4)), 2.5);
                    selPen.Freeze();
                    dc.DrawRoundedRectangle(null, selPen, bounds, 4, 4);
                    break;
                }
            }
        }

        if (_hoveredRect is not null && !ReferenceEquals(_hoveredRect.Node, selectedNode))
        {
            TreemapRect r = _hoveredRect;
            Rect bounds = new(r.X + 0.5, r.Y + 0.5, Math.Max(1, r.Width - 1.0), Math.Max(1, r.Height - 1.0));
            var hoverFill = CreateFrozenBrush(dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(35, 255, 255, 255));
            var hoverPen = new Pen(CreateFrozenBrush(dark ? Color.FromRgb(0xFF, 0xFF, 0xFF) : Color.FromRgb(0x1D, 0x1B, 0x20)), 1.6);
            hoverPen.Freeze();
            dc.DrawRoundedRectangle(hoverFill, hoverPen, bounds, 4, 4);
        }
    }

    private (Brush Fill, Brush HeaderFill, Pen BorderPen, Brush TextBrush) ResolveBrushes(TreemapRect rect, bool dark)
    {
        if (rect.IsOthersGroup)
        {
            Color othersBg = dark ? Color.FromRgb(0x2B, 0x28, 0x32) : Color.FromRgb(0xE6, 0xE0, 0xEC);
            Color othersBorder = dark ? Color.FromRgb(0x93, 0x8F, 0x99) : Color.FromRgb(0x79, 0x74, 0x7E);
            Color othersText = dark ? Color.FromRgb(0xE6, 0xE0, 0xE9) : Color.FromRgb(0x36, 0x30, 0x3D);
            var dashedPen = new Pen(CreateFrozenBrush(othersBorder), 1.1) { DashStyle = DashStyles.Dash };
            dashedPen.Freeze();
            return (CreateFrozenBrush(othersBg), CreateFrozenBrush(othersBg), dashedPen, CreateFrozenBrush(othersText));
        }

        if (rect.IsFreeSpace)
        {
            Color freeBg = dark ? Color.FromRgb(0x23, 0x33, 0x29) : Color.FromRgb(0xD6, 0xEE, 0xDC);
            Color freeBorder = dark ? Color.FromRgb(0x4E, 0x7A, 0x5D) : Color.FromRgb(0x6F, 0xB3, 0x82);
            Color freeText = dark ? Color.FromRgb(0xC4, 0xEE, 0xD0) : Color.FromRgb(0x0E, 0x3B, 0x1C);
            return (CreateFrozenBrush(freeBg), CreateFrozenBrush(freeBg), CreateFrozenPen(freeBorder, 1.0), CreateFrozenBrush(freeText));
        }

        Color fill;
        Color header;
        Color border;
        Color text = dark ? Color.FromRgb(0xF2, 0xED, 0xF7) : Color.FromRgb(0x1D, 0x1B, 0x20);

        if (ColorMode == TreemapColorMode.FileCategory && rect.Node is { IsDirectory: false } fileNode)
        {
            FileCategory cat = FileCategoryClassifier.Classify(fileNode.Extension, isDirectory: false);
            fill = GetCategoryColor(cat, dark);
            header = fill;
            border = AdjustColor(fill, dark ? 0.25 : -0.22);
        }
        else if (rect.IsExpandedContainer)
        {
            // SpaceSniffer tonal hierarchy by nesting depth
            (fill, header, border) = (rect.Depth % 4, dark) switch
            {
                (0, false) => (Color.FromRgb(0xEA, 0xDD, 0xC6), Color.FromRgb(0xD9, 0xC4, 0xA2), Color.FromRgb(0xB4, 0x9B, 0x76)),
                (1, false) => (Color.FromRgb(0xF1, 0xE7, 0xD4), Color.FromRgb(0xE2, 0xD1, 0xB5), Color.FromRgb(0xBE, 0xA8, 0x88)),
                (2, false) => (Color.FromRgb(0xF6, 0xF0, 0xE4), Color.FromRgb(0xE9, 0xDC, 0xC6), Color.FromRgb(0xC9, 0xB8, 0x9D)),
                (_, false) => (Color.FromRgb(0xFA, 0xF6, 0xEE), Color.FromRgb(0xEE, 0xE4, 0xD2), Color.FromRgb(0xD2, 0xC4, 0xAF)),

                (0, true) => (Color.FromRgb(0x2E, 0x29, 0x24), Color.FromRgb(0x3F, 0x37, 0x2E), Color.FromRgb(0x63, 0x56, 0x47)),
                (1, true) => (Color.FromRgb(0x28, 0x24, 0x20), Color.FromRgb(0x38, 0x31, 0x2A), Color.FromRgb(0x57, 0x4C, 0x40)),
                (2, true) => (Color.FromRgb(0x22, 0x1F, 0x1D), Color.FromRgb(0x31, 0x2B, 0x26), Color.FromRgb(0x4D, 0x44, 0x3B)),
                (_, true) => (Color.FromRgb(0x1D, 0x1B, 0x19), Color.FromRgb(0x2A, 0x26, 0x22), Color.FromRgb(0x43, 0x3C, 0x35))
            };
        }
        else if (rect.Node is { IsDirectory: true })
        {
            fill = dark ? Color.FromRgb(0x4A, 0x3D, 0x30) : Color.FromRgb(0xE4, 0xC9, 0x9E);
            header = fill;
            border = dark ? Color.FromRgb(0x6E, 0x5B, 0x47) : Color.FromRgb(0xBA, 0x9A, 0x6B);
        }
        else
        {
            // SpaceSniffer classic warm blue-slate / muted file tones
            int hash = Math.Abs(rect.Node?.Extension.GetHashCode(StringComparison.OrdinalIgnoreCase) ?? 0) % 5;
            fill = (hash, dark) switch
            {
                (0, false) => Color.FromRgb(0xC9, 0xD9, 0xEE),
                (1, false) => Color.FromRgb(0xD4, 0xE2, 0xF2),
                (2, false) => Color.FromRgb(0xDF, 0xD8, 0xF2),
                (3, false) => Color.FromRgb(0xCB, 0xE3, 0xDF),
                (_, false) => Color.FromRgb(0xEA, 0xD9, 0xCC),

                (0, true) => Color.FromRgb(0x35, 0x49, 0x63),
                (1, true) => Color.FromRgb(0x3E, 0x52, 0x6B),
                (2, true) => Color.FromRgb(0x4B, 0x42, 0x66),
                (3, true) => Color.FromRgb(0x32, 0x54, 0x4F),
                (_, true) => Color.FromRgb(0x59, 0x47, 0x3C)
            };
            header = fill;
            border = AdjustColor(fill, dark ? 0.22 : -0.2);
        }

        return (CreateFrozenBrush(fill), CreateFrozenBrush(header), CreateFrozenPen(border, 0.8), CreateFrozenBrush(text));
    }

    private static Color GetCategoryColor(FileCategory category, bool dark) => (category, dark) switch
    {
        (FileCategory.Video, false) => Color.FromRgb(0xF4, 0xC7, 0xC3),
        (FileCategory.Audio, false) => Color.FromRgb(0xF8, 0xD8, 0xB0),
        (FileCategory.Image, false) => Color.FromRgb(0xCE, 0xEA, 0xD6),
        (FileCategory.Archive, false) => Color.FromRgb(0xFD, 0xE2, 0x93),
        (FileCategory.Code, false) => Color.FromRgb(0xD2, 0xE3, 0xFC),
        (FileCategory.Executable, false) => Color.FromRgb(0xE8, 0xD5, 0xF5),
        (FileCategory.Document, false) => Color.FromRgb(0xCB, 0xE4, 0xF9),
        (FileCategory.DiskImage, false) => Color.FromRgb(0xF2, 0xC8, 0xE0),
        (FileCategory.SystemAndData, false) => Color.FromRgb(0xDC, 0xDC, 0xE2),
        (_, false) => Color.FromRgb(0xE2, 0xDF, 0xE7),

        (FileCategory.Video, true) => Color.FromRgb(0x70, 0x34, 0x31),
        (FileCategory.Audio, true) => Color.FromRgb(0x6E, 0x4D, 0x28),
        (FileCategory.Image, true) => Color.FromRgb(0x2A, 0x59, 0x3B),
        (FileCategory.Archive, true) => Color.FromRgb(0x69, 0x57, 0x23),
        (FileCategory.Code, true) => Color.FromRgb(0x2F, 0x4B, 0x73),
        (FileCategory.Executable, true) => Color.FromRgb(0x52, 0x38, 0x6B),
        (FileCategory.Document, true) => Color.FromRgb(0x2C, 0x52, 0x70),
        (FileCategory.DiskImage, true) => Color.FromRgb(0x6B, 0x32, 0x54),
        (FileCategory.SystemAndData, true) => Color.FromRgb(0x45, 0x45, 0x4F),
        (_, true) => Color.FromRgb(0x3D, 0x3B, 0x44)
    };

    private static Color AdjustColor(Color c, double factor)
    {
        byte Adj(byte v)
        {
            double next = factor >= 0 ? v + (255 - v) * factor : v * (1.0 + factor);
            return (byte)Math.Clamp((int)Math.Round(next), 0, 255);
        }
        return Color.FromRgb(Adj(c.R), Adj(c.G), Adj(c.B));
    }

    private static void DrawClippedText(
        DrawingContext dc,
        string text,
        double x,
        double y,
        double maxWidth,
        double maxHeight,
        double fontSize,
        Typeface typeface,
        Brush brush,
        double dpi,
        double opacity = 1.0)
    {
        if (maxWidth <= 6 || maxHeight <= 6 || string.IsNullOrEmpty(text))
        {
            return;
        }

        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            brush,
            dpi)
        {
            MaxTextWidth = maxWidth,
            MaxTextHeight = maxHeight,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = 1
        };

        if (opacity < 1.0)
        {
            dc.PushOpacity(opacity);
            dc.DrawText(ft, new Point(x, y));
            dc.Pop();
        }
        else
        {
            dc.DrawText(ft, new Point(x, y));
        }
    }

    private TreemapRect? HitTestRect(Point pt)
    {
        // Reverse order hits deepest child first
        for (int i = _rects.Count - 1; i >= 0; i--)
        {
            if (_rects[i].ContainsPoint(pt.X, pt.Y))
            {
                return _rects[i];
            }
        }
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point pos = e.GetPosition(this);
        TreemapRect? hit = HitTestRect(pos);
        if (!ReferenceEquals(hit, _hoveredRect))
        {
            _hoveredRect = hit;
            RenderOverlay();
            UpdateToolTip(hit);
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredRect is not null)
        {
            _hoveredRect = null;
            RenderOverlay();
            _toolTip.IsOpen = false;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        Point pos = e.GetPosition(this);
        TreemapRect? hit = HitTestRect(pos);

        if (hit is not null)
        {
            if (hit.IsOthersGroup && e.ClickCount >= 2)
            {
                OthersGroupActivated?.Invoke(this, hit);
                return;
            }

            if (hit.Node is not null)
            {
                SelectedNode = hit.Node;
                if (e.ClickCount >= 2 && hit.Node.IsDirectory)
                {
                    NodeActivated?.Invoke(this, hit.Node);
                }
            }
        }
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        Point pos = e.GetPosition(this);
        TreemapRect? hit = HitTestRect(pos);
        if (hit is null)
        {
            return;
        }

        if (hit.IsOthersGroup)
        {
            ShowOthersContextMenu(hit);
            e.Handled = true;
            return;
        }

        if (hit.Node is null)
        {
            return;
        }

        SelectedNode = hit.Node;
        ShowNodeContextMenu(hit.Node);
        e.Handled = true;
    }

    private void ShowOthersContextMenu(TreemapRect hit)
    {
        var menu = new ContextMenu();

        var inspectOthers = new MenuItem { Header = $"Inspect Others Only ({hit.GroupedItemCount:N0} items)" };
        inspectOthers.Click += (_, _) => OthersGroupActivated?.Invoke(this, hit);
        menu.Items.Add(inspectOthers);

        var showAll = new MenuItem { Header = "Show All Files in Folder" };
        showAll.Click += (_, _) => ShowAllInListRequested?.Invoke(this, hit.ParentDirectory);
        menu.Items.Add(showAll);

        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton == MouseButton.XButton1)
        {
            NavigateBackRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            int next = Math.Clamp(MaxDepth + (e.Delta > 0 ? 1 : -1), 1, 6);
            if (next != MaxDepth)
            {
                MaxDepth = next;
            }
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Back)
        {
            NavigateUpRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SelectedNode is { IsDirectory: true } dir)
        {
            NodeActivated?.Invoke(this, dir);
            e.Handled = true;
        }
    }

    private void ShowNodeContextMenu(FileSystemNode node)
    {
        var menu = new ContextMenu();

        if (node.IsDirectory)
        {
            var zoomIn = new MenuItem { Header = "Zoom Into Folder" };
            zoomIn.Click += (_, _) => NodeActivated?.Invoke(this, node);
            menu.Items.Add(zoomIn);
        }

        if (RootNode?.Parent is not null)
        {
            var zoomOut = new MenuItem { Header = "Zoom Out to Parent" };
            zoomOut.Click += (_, _) => NavigateUpRequested?.Invoke(this, EventArgs.Empty);
            menu.Items.Add(zoomOut);
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        var copyPath = new MenuItem { Header = "Copy Full Path" };
        copyPath.Click += (_, _) => CopyPathRequested?.Invoke(this, node);
        menu.Items.Add(copyPath);

        if (!IsSnapshotMode)
        {
            var reveal = new MenuItem { Header = "Reveal in File Explorer" };
            reveal.Click += (_, _) => RevealInExplorerRequested?.Invoke(this, node);
            menu.Items.Add(reveal);

            menu.Items.Add(new Separator());

            var deleteItem = new MenuItem { Header = "Move to Recycle Bin" };
            deleteItem.Click += (_, _) => RecycleBinDeleteRequested?.Invoke(this, node);
            menu.Items.Add(deleteItem);
        }

        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    private void UpdateToolTip(TreemapRect? rect)
    {
        if (rect is null)
        {
            _toolTip.Content = null;
            return;
        }

        if (rect.IsOthersGroup)
        {
            string pctReal = SizeFormatter.FormatPercentValue(rect.RealPercentOfParent);
            string minSize = SizeFormatter.FormatBytes(rect.GroupedSmallestItemBytes);
            string maxSize = SizeFormatter.FormatBytes(rect.GroupedLargestItemBytes);
            _toolTip.Content = $"Others ({rect.GroupedItemCount:N0} small items)\nCombined Size: {rect.SizeText} ({pctReal} of current folder)\nSize Range: {minSize} – {maxSize}\nPacked into a fixed-size block to keep large items readable.\nDouble-click to show only these packed items (right-click for Show All).";
            return;
        }

        if (rect.IsFreeSpace)
        {
            _toolTip.Content = $"Free Space\nSize: {rect.SizeText}";
            return;
        }

        if (rect.Node is null)
        {
            _toolTip.Content = null;
            return;
        }

        var n = rect.Node;
        long parentSize = RootNode?.Size ?? n.Size;
        string pct = SizeFormatter.FormatPercent(n.Size, parentSize);
        string fullPath = string.IsNullOrEmpty(RootPath) ? n.GetRelativePath() : n.GetFullPath(RootPath);

        if (n.IsDirectory)
        {
            _toolTip.Content = $"{n.Name}\nPath: {fullPath}\nSize: {SizeFormatter.FormatBytes(n.Size)} ({pct})\nAllocated: {SizeFormatter.FormatBytes(n.AllocatedSize)}\nItems: {n.FileCount:N0} files, {n.DirCount:N0} folders" +
                               (n.AccessDenied ? "\n[Access Denied]" : string.Empty);
        }
        else
        {
            _toolTip.Content = $"{n.Name}\nPath: {fullPath}\nSize: {SizeFormatter.FormatBytes(n.Size)} ({pct})\nAllocated: {SizeFormatter.FormatBytes(n.AllocatedSize)}";
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private static Pen CreateFrozenPen(Color color, double thickness)
    {
        var p = new Pen(CreateFrozenBrush(color), thickness);
        p.Freeze();
        return p;
    }
}
