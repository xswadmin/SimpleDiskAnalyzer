using System.Globalization;

namespace SimpleDiskAnalyzer.Core.Analysis;

public enum SizeFilterOperator
{
    None,
    GreaterThan,
    GreaterOrEqual,
    LessThan,
    LessOrEqual
}

public readonly record struct SizeFilterPredicate(SizeFilterOperator Operator, long ThresholdBytes)
{
    public bool Matches(long sizeBytes) => Operator switch
    {
        SizeFilterOperator.GreaterThan => sizeBytes > ThresholdBytes,
        SizeFilterOperator.GreaterOrEqual => sizeBytes >= ThresholdBytes,
        SizeFilterOperator.LessThan => sizeBytes < ThresholdBytes,
        SizeFilterOperator.LessOrEqual => sizeBytes <= ThresholdBytes,
        _ => true
    };
}

public static class SizeFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0)
        {
            return "-" + FormatBytes(-bytes);
        }

        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double value = bytes;
        int unitIndex = 0;
        while (value >= 1024.0 && unitIndex < Units.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }

        string format = value >= 100.0 ? "0.#" : (value >= 10.0 ? "0.##" : "0.##");
        return $"{value.ToString(format, CultureInfo.InvariantCulture)} {Units[unitIndex]}";
    }

    public static string FormatSignedBytes(long deltaBytes)
    {
        if (deltaBytes == 0)
        {
            return "0 B";
        }
        return deltaBytes > 0 ? "+" + FormatBytes(deltaBytes) : "-" + FormatBytes(-deltaBytes);
    }

    public static string FormatPercent(long part, long total)
    {
        if (total <= 0 || part <= 0)
        {
            return "0.0%";
        }

        double pct = (double)part / total * 100.0;
        return FormatPercentValue(pct);
    }

    public static string FormatPercentValue(double pct)
    {
        if (pct <= 0.0 || double.IsNaN(pct))
        {
            return "0.0%";
        }

        if (pct < 0.1)
        {
            return "<0.1%";
        }

        return $"{pct.ToString("0.0", CultureInfo.InvariantCulture)}%";
    }

    public static bool TryParseSizeFilter(string? query, out SizeFilterPredicate predicate)
    {
        predicate = default;
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        string trimmed = query.Trim();
        SizeFilterOperator op;
        int offset;

        if (trimmed.StartsWith(">=", StringComparison.Ordinal))
        {
            op = SizeFilterOperator.GreaterOrEqual;
            offset = 2;
        }
        else if (trimmed.StartsWith("<=", StringComparison.Ordinal))
        {
            op = SizeFilterOperator.LessOrEqual;
            offset = 2;
        }
        else if (trimmed.StartsWith('>'))
        {
            op = SizeFilterOperator.GreaterThan;
            offset = 1;
        }
        else if (trimmed.StartsWith('<'))
        {
            op = SizeFilterOperator.LessThan;
            offset = 1;
        }
        else
        {
            return false;
        }

        string rest = trimmed[offset..].Trim();
        if (string.IsNullOrEmpty(rest))
        {
            return false;
        }

        int numEnd = 0;
        while (numEnd < rest.Length && (char.IsDigit(rest[numEnd]) || rest[numEnd] == '.'))
        {
            numEnd++;
        }

        if (numEnd == 0 || !double.TryParse(rest[..numEnd], NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
        {
            return false;
        }

        string unit = rest[numEnd..].Trim().ToUpperInvariant();
        long multiplier = unit switch
        {
            "" or "B" => 1L,
            "K" or "KB" or "KIB" => 1024L,
            "M" or "MB" or "MIB" => 1024L * 1024L,
            "G" or "GB" or "GIB" => 1024L * 1024L * 1024L,
            "T" or "TB" or "TIB" => 1024L * 1024L * 1024L * 1024L,
            _ => -1L
        };

        if (multiplier < 0)
        {
            return false;
        }

        long bytes = (long)Math.Round(number * multiplier);
        predicate = new SizeFilterPredicate(op, bytes);
        return true;
    }
}
