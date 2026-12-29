namespace AstralStation;

public static class ProductVersion
{
    public static string Display(Version value) => value.Revision == 0
        ? $"v{value.ToString(2)} Release"
        : $"v{value.ToString(2)} Beta {value.Build}.{value.Revision}";

    public static string TitleBarVersion(Version value) => value.Revision > 0 ? Display(value) : string.Empty;

    public static int Compare(string? left, string? right)
    {
        // Alpha product metadata used 1.0.0-alpha.N, while file versions used four numbers.
        static Version? Parse(string? value)
        {
            var parts = value?.Split('+')[0].Split('-', 2);
            if (parts is null || !Version.TryParse(parts[0], out var core)) return null;
            if (parts.Length == 1) return core;
            if (core.Major == 1 && parts[1].StartsWith("alpha.", StringComparison.Ordinal)
                && int.TryParse(parts[1][6..], out int alpha) && alpha >= 0)
                return new Version(1, core.Minor, 0, alpha);
            return null;
        }
        var a = Parse(left);
        var b = Parse(right);
        return a is null || b is null ? 0 : a.CompareTo(b);
    }

    // Published names carry only major and minor. A matching final supersedes every Beta.
    public static bool NewerFinal(Version current, Version published)
    {
        var series = new Version(current.Major, current.Minor);
        return published > series || (published == series && current.Revision > 0);
    }
}
