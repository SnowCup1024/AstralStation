using System.Text;
using System.Text.RegularExpressions;
namespace AstralStation;

internal static class SteamChangePreview
{
    internal sealed record ComparedLine(string? Before, string? After, bool Changed);
    internal static IEnumerable<ComparedLine> CompareLines(string before, string after)
    {
        string[] Split(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var left = Split(before); var right = Split(after); int i = 0, j = 0;
        while (i < left.Length || j < right.Length)
        {
            if (i < left.Length && j < right.Length && left[i] == right[j]) { yield return new(left[i++], right[j++], false); continue; }
            int skipLeft = i < left.Length && j < right.Length ? Array.IndexOf(left, right[j], i, Math.Min(64, left.Length - i)) : -1;
            int skipRight = i < left.Length && j < right.Length ? Array.IndexOf(right, left[i], j, Math.Min(64, right.Length - j)) : -1;
            if (skipLeft >= 0 && (skipRight < 0 || skipLeft - i <= skipRight - j))
                while (i < skipLeft) yield return new(left[i++], null, true);
            else if (skipRight >= 0)
                while (j < skipRight) yield return new(null, right[j++], true);
            else yield return new(i < left.Length ? left[i++] : null, j < right.Length ? right[j++] : null, true);
        }
    }
}
