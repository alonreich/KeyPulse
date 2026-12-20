using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RepoBuild;

public static class CalVer
{
    public static string Next(string scheme, DateTime local, IEnumerable<string> tags)
    {
        string[] t = tags.Select(x => x.Trim().TrimStart('v', 'V')).ToArray();
        int yy = local.Year % 100;
        switch (scheme)
        {
            case "short":
            {
                int max = Last(t, $@"^{yy}\.{local.Month}\.{local.Day}(\d\d)\.0$");
                int n = max + 1;
                if (n > 99) throw new InvalidOperationException("More than 99 releases on one date.");
                return string.Create(CultureInfo.InvariantCulture, $"{yy}.{local.Month}.{local.Day * 100 + n}.0");
            }
            case "day":
            {
                string day = string.Create(CultureInfo.InvariantCulture, $"{yy}.{local.Month}.{local.Day}");
                if (!t.Contains(day)) return day;
                return string.Create(CultureInfo.InvariantCulture, $"{day}.{Last(t, $@"^{Regex.Escape(day)}\.(\d+)$") + 1}");
            }
            default:
            {
                string date = local.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture);
                return string.Create(CultureInfo.InvariantCulture, $"{date}.{Last(t, $@"^{Regex.Escape(date)}\.(\d+)$") + 1}");
            }
        }
    }

    private static int Last(IEnumerable<string> tags, string pattern) =>
        tags.Select(x => Regex.Match(x, pattern)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
}
