using SimpleDiskAnalyzer.Core.Analysis;
using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.Core.Layout;

/// <summary>
/// Implements Bruls, Huizing, van Wijk (2000) squarified treemap layout
/// with SpaceSniffer-style nested directory containers and small-item packing.
/// </summary>
public static class SquarifiedTreemapLayout
{
    private readonly record struct WeightedItem(
        FileSystemNode? Node,
        IReadOnlyList<FileSystemNode>? GroupedNodes,
        bool IsFreeSpace,
        bool IsOthersGroup,
        double LayoutWeight,
        long RealBytes,
        int GroupedCount,
        long GroupedLargestBytes,
        long GroupedSmallestBytes,
        bool MatchesFilter,
        string Label,
        string SizeText);

    private readonly record struct PlacedItem(WeightedItem Item, double X, double Y, double W, double H);

    public static IReadOnlyList<TreemapRect> ComputeLayout(
        FileSystemNode? root,
        double width,
        double height,
        int maxDepth = 3,
        long freeSpaceBytes = 0,
        string? filterQuery = null,
        bool packSmallItems = true)
    {
        var results = new List<TreemapRect>();
        if (root is null || width <= 2.0 || height <= 2.0)
        {
            return results;
        }

        int clampedDepth = Math.Clamp(maxDepth, 1, 8);
        bool hasFilter = !string.IsNullOrWhiteSpace(filterQuery);

        var topItems = CollectItems(root, freeSpaceBytes, hasFilter, filterQuery);
        if (topItems.Count == 0)
        {
            return results;
        }

        LayoutLevel(
            root,
            topItems,
            x: 0,
            y: 0,
            width: width,
            height: height,
            depth: 0,
            maxDepth: clampedDepth,
            hasFilter: hasFilter,
            filterQuery: filterQuery,
            packSmallItems: packSmallItems,
            output: results);

        return results;
    }

    private static List<WeightedItem> CollectItems(
        FileSystemNode directory,
        long freeSpaceBytes,
        bool hasFilter,
        string? filterQuery)
    {
        var children = directory.Children;
        var items = new List<WeightedItem>(children.Count + (freeSpaceBytes > 0 ? 1 : 0));

        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            long size = child.Size;
            if (size > 0)
            {
                bool matches = !hasFilter || NodeQueryService.SubtreeMatches(child, filterQuery);
                items.Add(new WeightedItem(
                    Node: child,
                    GroupedNodes: null,
                    IsFreeSpace: false,
                    IsOthersGroup: false,
                    LayoutWeight: size,
                    RealBytes: size,
                    GroupedCount: 1,
                    GroupedLargestBytes: size,
                    GroupedSmallestBytes: size,
                    MatchesFilter: matches,
                    Label: child.Name,
                    SizeText: SizeFormatter.FormatBytes(size)));
            }
        }

        if (freeSpaceBytes > 0)
        {
            items.Add(new WeightedItem(
                Node: null,
                GroupedNodes: null,
                IsFreeSpace: true,
                IsOthersGroup: false,
                LayoutWeight: freeSpaceBytes,
                RealBytes: freeSpaceBytes,
                GroupedCount: 1,
                GroupedLargestBytes: freeSpaceBytes,
                GroupedSmallestBytes: freeSpaceBytes,
                MatchesFilter: !hasFilter,
                Label: "Free Space",
                SizeText: SizeFormatter.FormatBytes(freeSpaceBytes)));
        }

        items.Sort((a, b) =>
        {
            if (hasFilter && a.MatchesFilter != b.MatchesFilter)
            {
                return b.MatchesFilter.CompareTo(a.MatchesFilter);
            }
            return b.RealBytes.CompareTo(a.RealBytes);
        });

        return items;
    }

    private static void LayoutLevel(
        FileSystemNode parentDirectory,
        List<WeightedItem> items,
        double x,
        double y,
        double width,
        double height,
        int depth,
        int maxDepth,
        bool hasFilter,
        string? filterQuery,
        bool packSmallItems,
        List<TreemapRect> output)
    {
        if (items.Count == 0 || width < 2.0 || height < 2.0)
        {
            return;
        }

        double totalRealBytes = 0;
        for (int i = 0; i < items.Count; i++)
        {
            totalRealBytes += items[i].RealBytes;
        }
        if (totalRealBytes <= 0)
        {
            return;
        }

        double totalArea = width * height;
        List<WeightedItem> layoutItems = BuildPackedItemList(items, totalArea, totalRealBytes, depth, packSmallItems);
        if (layoutItems.Count == 0)
        {
            return;
        }

        double totalLayoutWeight = 0;
        for (int i = 0; i < layoutItems.Count; i++)
        {
            totalLayoutWeight += layoutItems[i].LayoutWeight;
        }
        if (totalLayoutWeight <= 0)
        {
            return;
        }

        double scale = totalArea / totalLayoutWeight;

        var placed = new List<PlacedItem>(layoutItems.Count);
        Squarify(layoutItems, 0, x, y, width, height, scale, placed);

        for (int i = 0; i < placed.Count; i++)
        {
            var p = placed[i];
            if (p.W < 2.2 || p.H < 2.2)
            {
                continue;
            }

            var item = p.Item;
            var node = item.Node;
            bool isDir = !item.IsOthersGroup && node is not null && node.IsDirectory;
            bool canExpand = isDir && depth < maxDepth - 1 && p.W >= 38.0 && p.H >= 34.0 && node!.Children.Count > 0;
            double headerH = canExpand ? (depth == 0 ? 22.0 : (depth == 1 ? 20.0 : 18.0)) : 0.0;

            bool actuallyExpanded = false;
            double pad = depth == 0 ? 4.0 : (depth == 1 ? 3.0 : 2.0);
            double innerX = p.X + pad;
            double innerY = p.Y + headerH + 1.0;
            double innerW = p.W - pad * 2.0;
            double innerH = p.H - headerH - pad - 1.0;

            List<WeightedItem>? childItems = null;
            if (canExpand && innerW >= 14.0 && innerH >= 14.0)
            {
                childItems = CollectItems(node!, 0, hasFilter, filterQuery);
                if (childItems.Count > 0)
                {
                    actuallyExpanded = true;
                }
            }

            double realPct = totalRealBytes > 0 ? (item.RealBytes / totalRealBytes) * 100.0 : 0.0;

            output.Add(new TreemapRect
            {
                X = p.X,
                Y = p.Y,
                Width = p.W,
                Height = p.H,
                HeaderHeight = actuallyExpanded ? headerH : 0.0,
                Depth = depth,
                Node = node,
                ParentDirectory = parentDirectory,
                GroupedNodes = item.GroupedNodes,
                IsFreeSpace = item.IsFreeSpace,
                IsOthersGroup = item.IsOthersGroup,
                GroupedItemCount = item.GroupedCount,
                GroupedTotalBytes = item.RealBytes,
                GroupedLargestItemBytes = item.GroupedLargestBytes,
                GroupedSmallestItemBytes = item.GroupedSmallestBytes,
                RealPercentOfParent = realPct,
                IsExpandedContainer = actuallyExpanded,
                MatchesFilter = item.MatchesFilter,
                Label = item.Label,
                SizeText = item.SizeText
            });

            if (actuallyExpanded && childItems is not null)
            {
                LayoutLevel(
                    node!,
                    childItems,
                    innerX,
                    innerY,
                    innerW,
                    innerH,
                    depth + 1,
                    maxDepth,
                    hasFilter,
                    filterQuery,
                    packSmallItems,
                    output);
            }
        }
    }

    private static List<WeightedItem> BuildPackedItemList(
        List<WeightedItem> items,
        double totalArea,
        double totalRealBytes,
        int depth,
        bool packSmallItems)
    {
        var normalItems = new List<WeightedItem>(items.Count);
        WeightedItem? freeSpaceItem = null;

        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].IsFreeSpace)
            {
                freeSpaceItem = items[i];
            }
            else
            {
                normalItems.Add(items[i]);
            }
        }

        if (!packSmallItems || normalItems.Count <= 2)
        {
            return items;
        }

        double minItemArea = depth == 0 ? 1800.0 : (depth == 1 ? 850.0 : 500.0);
        int maxDirectItems = depth == 0 ? 48 : (depth == 1 ? 20 : 12);
        double fixedOthersShare = depth == 0 ? 0.12 : 0.15;

        double baseScale = totalArea / totalRealBytes;
        var prominent = new List<WeightedItem>();
        var small = new List<WeightedItem>();

        for (int i = 0; i < normalItems.Count; i++)
        {
            var item = normalItems[i];
            if (small.Count == 0 && prominent.Count < maxDirectItems && item.RealBytes * baseScale >= minItemArea)
            {
                prominent.Add(item);
            }
            else
            {
                small.Add(item);
            }
        }

        if (prominent.Count == 0 && small.Count > 0)
        {
            int fallbackTake = Math.Min(small.Count, depth == 0 ? 12 : 4);
            for (int i = 0; i < fallbackTake; i++)
            {
                prominent.Add(small[i]);
            }
            small.RemoveRange(0, fallbackTake);
        }

        if (small.Count == 1 && small[0].RealBytes * baseScale >= minItemArea * 0.5)
        {
            prominent.Add(small[0]);
            small.Clear();
        }

        if (small.Count == 0)
        {
            return items;
        }

        long othersRealBytes = 0;
        long maxSmallBytes = 0;
        long minSmallBytes = long.MaxValue;
        bool anyMatch = false;

        for (int i = 0; i < small.Count; i++)
        {
            long b = small[i].RealBytes;
            othersRealBytes += b;
            if (b > maxSmallBytes) maxSmallBytes = b;
            if (b < minSmallBytes) minSmallBytes = b;
            if (small[i].MatchesFilter) anyMatch = true;
        }

        double nonOthersWeight = 0;
        for (int i = 0; i < prominent.Count; i++)
        {
            nonOthersWeight += prominent[i].RealBytes;
        }
        if (freeSpaceItem.HasValue)
        {
            nonOthersWeight += freeSpaceItem.Value.RealBytes;
        }

        var result = new List<WeightedItem>(prominent.Count + 2);
        result.AddRange(prominent);

        if (freeSpaceItem.HasValue)
        {
            result.Add(freeSpaceItem.Value);
            // Keep descending priority among prominent + FreeSpace before appending Others last
            result.Sort(static (a, b) => b.RealBytes.CompareTo(a.RealBytes));
        }

        if (nonOthersWeight > 0 && othersRealBytes > 0)
        {
            double actualShare = othersRealBytes / (nonOthersWeight + othersRealBytes);
            double visualShare = depth == 0
                ? Math.Clamp(actualShare, 0.05, fixedOthersShare)
                : Math.Min(actualShare, fixedOthersShare);

            bool shouldEmit = depth == 0 || (visualShare * totalArea >= 240.0);
            if (shouldEmit && visualShare > 0.0 && visualShare < 0.95)
            {
                double othersVisualWeight = nonOthersWeight * (visualShare / (1.0 - visualShare));
                var groupedList = new List<FileSystemNode>(small.Count);
                for (int i = 0; i < small.Count; i++)
                {
                    if (small[i].Node is { } groupedNode)
                    {
                        groupedList.Add(groupedNode);
                    }
                }

                result.Add(new WeightedItem(
                    Node: null,
                    GroupedNodes: groupedList.ToArray(),
                    IsFreeSpace: false,
                    IsOthersGroup: true,
                    LayoutWeight: othersVisualWeight,
                    RealBytes: othersRealBytes,
                    GroupedCount: small.Count,
                    GroupedLargestBytes: maxSmallBytes,
                    GroupedSmallestBytes: minSmallBytes == long.MaxValue ? 0 : minSmallBytes,
                    MatchesFilter: anyMatch,
                    Label: "Others",
                    SizeText: SizeFormatter.FormatBytes(othersRealBytes)));
            }
        }

        return result;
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
            rowAreaSum += items[idx].LayoutWeight * areaScale;
            idx++;

            while (idx < items.Count)
            {
                double nextArea = items[idx].LayoutWeight * areaScale;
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
                double stripW = rh > 0 ? rowAreaSum / rh : 0;
                stripW = Math.Clamp(stripW, 0, rw);
                double cy = ry;
                for (int i = 0; i < row.Count; i++)
                {
                    double itemArea = row[i].LayoutWeight * areaScale;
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
                double stripH = rw > 0 ? rowAreaSum / rw : 0;
                stripH = Math.Clamp(stripH, 0, rh);
                double cx = rx;
                for (int i = 0; i < row.Count; i++)
                {
                    double itemArea = row[i].LayoutWeight * areaScale;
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
            double a = row[i].LayoutWeight * areaScale;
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
