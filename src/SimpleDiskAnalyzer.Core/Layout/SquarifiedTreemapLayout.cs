using SimpleDiskAnalyzer.Core.Analysis;
using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Layout;

/// <summary>
/// Implements Bruls, Huizing, van Wijk (2000) squarified treemap layout
/// with SpaceSniffer-style nested directory containers.
/// </summary>
public static class SquarifiedTreemapLayout
{
    private readonly record struct WeightedItem(FileSystemNode? Node, bool IsFreeSpace, double Weight, string Label, string SizeText);
    private readonly record struct PlacedItem(WeightedItem Item, double X, double Y, double W, double H);

    public static IReadOnlyList<TreemapRect> ComputeLayout(
        FileSystemNode? root,
        double width,
        double height,
        int maxDepth = 3,
        long freeSpaceBytes = 0,
        string? filterQuery = null)
    {
        var results = new List<TreemapRect>();
        if (root is null || width <= 2.0 || height <= 2.0)
        {
            return results;
        }

        int clampedDepth = Math.Clamp(maxDepth, 1, 8);
        bool hasFilter = !string.IsNullOrWhiteSpace(filterQuery);

        var topItems = CollectItems(root, freeSpaceBytes);
        if (topItems.Count == 0)
        {
            return results;
        }

        LayoutLevel(
            topItems,
            x: 0,
            y: 0,
            width: width,
            height: height,
            depth: 0,
            maxDepth: clampedDepth,
            hasFilter: hasFilter,
            filterQuery: filterQuery,
            output: results);

        return results;
    }

    private static List<WeightedItem> CollectItems(FileSystemNode directory, long freeSpaceBytes)
    {
        var children = directory.Children;
        var items = new List<WeightedItem>(children.Count + (freeSpaceBytes > 0 ? 1 : 0));

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            long size = child.Size;
            if (size > 0)
            {
                items.Add(new WeightedItem(child, IsFreeSpace: false, size, child.Name, SizeFormatter.FormatBytes(size)));
            }
        }

        if (freeSpaceBytes > 0)
        {
            items.Add(new WeightedItem(null, IsFreeSpace: true, freeSpaceBytes, "Free Space", SizeFormatter.FormatBytes(freeSpaceBytes)));
        }

        items.Sort(static (a, b) => b.Weight.CompareTo(a.Weight));
        return items;
    }

    private static void LayoutLevel(
        List<WeightedItem> items,
        double x,
        double y,
        double width,
        double height,
        int depth,
        int maxDepth,
        bool hasFilter,
        string? filterQuery,
        List<TreemapRect> output)
    {
        if (items.Count == 0 || width < 2.0 || height < 2.0)
        {
            return;
        }

        double totalWeight = 0;
        for (int i = 0; i < items.Count; i++)
        {
            totalWeight += items[i].Weight;
        }
        if (totalWeight <= 0)
        {
            return;
        }

        double totalArea = width * height;
        double scale = totalArea / totalWeight;

        var placed = new List<PlacedItem>(items.Count);
        Squarify(items, 0, x, y, width, height, scale, placed);

        for (int i = 0; i < placed.Count; i++)
        {
            var p = placed[i];
            if (p.W < 2.2 || p.H < 2.2)
            {
                continue;
            }

            var node = p.Item.Node;
            bool isDir = node is not null && node.IsDirectory;
            bool canExpand = isDir && depth < maxDepth - 1 && p.W >= 38.0 && p.H >= 34.0 && node!.Children.Count > 0;
            double headerH = canExpand ? (depth == 0 ? 22.0 : (depth == 1 ? 20.0 : 18.0)) : 0.0;

            bool matches = !hasFilter || (node is not null && NodeQueryService.SubtreeMatches(node, filterQuery));

            bool actuallyExpanded = false;
            double pad = depth == 0 ? 4.0 : (depth == 1 ? 3.0 : 2.0);
            double innerX = p.X + pad;
            double innerY = p.Y + headerH + 1.0;
            double innerW = p.W - pad * 2.0;
            double innerH = p.H - headerH - pad - 1.0;

            List<WeightedItem>? childItems = null;
            if (canExpand && innerW >= 14.0 && innerH >= 14.0)
            {
                childItems = CollectItems(node!, 0);
                if (childItems.Count > 0)
                {
                    actuallyExpanded = true;
                }
            }

            output.Add(new TreemapRect
            {
                X = p.X,
                Y = p.Y,
                Width = p.W,
                Height = p.H,
                HeaderHeight = actuallyExpanded ? headerH : 0.0,
                Depth = depth,
                Node = node,
                IsFreeSpace = p.Item.IsFreeSpace,
                IsExpandedContainer = actuallyExpanded,
                MatchesFilter = matches,
                Label = p.Item.Label,
                SizeText = p.Item.SizeText
            });

            if (actuallyExpanded && childItems is not null)
            {
                LayoutLevel(
                    childItems,
                    innerX,
                    innerY,
                    innerW,
                    innerH,
                    depth + 1,
                    maxDepth,
                    hasFilter,
                    filterQuery,
                    output);
            }
        }
    }

    private static void Squarify(
        List<WeightedItem> items,
        int startIndex,
        double x,
        double y,
        double w,
        double h,
        double areaScale,
        List<PlacedItem> output)
    {
        int idx = startIndex;
        double rx = x, ry = y, rw = w, rh = h;

        while (idx < items.Count && rw > 0.5 && rh > 0.5)
        {
            double shortSide = Math.Min(rw, rh);
            var row = new List<WeightedItem>();
            double rowAreaSum = 0;

            row.Add(items[idx]);
            rowAreaSum += items[idx].Weight * areaScale;
            idx++;

            while (idx < items.Count)
            {
                double nextArea = items[idx].Weight * areaScale;
                if (nextArea <= 0)
                {
                    idx++;
                    continue;
                }

                double currentWorst = WorstAspectRatio(row, rowAreaSum, shortSide, areaScale);
                double nextSum = rowAreaSum + nextArea;
                row.Add(items[idx]);
                double nextWorst = WorstAspectRatio(row, nextSum, shortSide, areaScale);

                if (nextWorst <= currentWorst)
                {
                    rowAreaSum = nextSum;
                    idx++;
                }
                else
                {
                    row.RemoveAt(row.Count - 1);
                    break;
                }
            }

            // Place the finalized row along the shorter side
            if (rw >= rh)
            {
                // Horizontal progress: row forms a vertical strip of width stripW and full height rh
                double stripW = rh > 0 ? rowAreaSum / rh : 0;
                stripW = Math.Clamp(stripW, 0, rw);
                double cy = ry;
                for (int i = 0; i < row.Count; i++)
                {
                    double itemArea = row[i].Weight * areaScale;
                    double itemH = stripW > 0 ? itemArea / stripW : 0;
                    if (i == row.Count - 1)
                    {
                        itemH = Math.Max(0, (ry + rh) - cy);
                    }
                    output.Add(new PlacedItem(row[i], rx, cy, stripW, itemH));
                    cy += itemH;
                }

                rx += stripW;
                rw = Math.Max(0, rw - stripW);
            }
            else
            {
                // Vertical progress: row forms a horizontal strip of height stripH and full width rw
                double stripH = rw > 0 ? rowAreaSum / rw : 0;
                stripH = Math.Clamp(stripH, 0, rh);
                double cx = rx;
                for (int i = 0; i < row.Count; i++)
                {
                    double itemArea = row[i].Weight * areaScale;
                    double itemW = stripH > 0 ? itemArea / stripH : 0;
                    if (i == row.Count - 1)
                    {
                        itemW = Math.Max(0, (rx + rw) - cx);
                    }
                    output.Add(new PlacedItem(row[i], cx, ry, itemW, stripH));
                    cx += itemW;
                }

                ry += stripH;
                rh = Math.Max(0, rh - stripH);
            }
        }
    }

    private static double WorstAspectRatio(List<WeightedItem> row, double areaSum, double shortSide, double areaScale)
    {
        if (row.Count == 0 || shortSide <= 0 || areaSum <= 0)
        {
            return double.MaxValue;
        }

        double s2 = shortSide * shortSide;
        double sum2 = areaSum * areaSum;
        double maxArea = 0;
        double minArea = double.MaxValue;

        for (int i = 0; i < row.Count; i++)
        {
            double a = row[i].Weight * areaScale;
            if (a > maxArea) maxArea = a;
            if (a < minArea) minArea = a;
        }

        if (minArea <= 0)
        {
            return double.MaxValue;
        }

        return Math.Max((s2 * maxArea) / sum2, sum2 / (s2 * minArea));
    }
}
