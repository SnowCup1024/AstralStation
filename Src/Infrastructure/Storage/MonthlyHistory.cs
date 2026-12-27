using System.Globalization;
using AstralStation.Launch;

namespace AstralStation.Storage;

// Each history has a single writer. Until its first write, read that month from Alpha in place.
internal sealed class MonthlyHistory<T>(string folder, Func<string, List<T>> legacy, Action<string, List<T>> validate)
{
    public Dictionary<string, List<T>> Read(string month, List<string>? errors = null)
    {
        var first = DateTime.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, month + ".json");
        if (File.Exists(path))
        {
            var data = JsonFile.Read<Dictionary<string, List<T>>>(path);
            foreach (var (day, items) in data)
            {
                if (!LaunchStore.ValidDate(day) || day[..7] != month || items is null)
                    throw new InvalidDataException("历史记录月份无效。");
                validate(day, items);
            }
            return data;
        }

        Dictionary<string, List<T>> result = [];
        for (int i = 0; i < DateTime.DaysInMonth(first.Year, first.Month); i++)
        {
            string day = first.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            try
            {
                var records = legacy(day);
                validate(day, records);
                if (records.Count > 0) result.Add(day, records);
            }
            catch (Exception ex) when (errors is not null) { errors.Add(day + "：" + ex.Message); }
        }
        return result;
    }

    public void Save(string month, Dictionary<string, List<T>> data)
    {
        foreach (var (day, records) in data)
        {
            if (!LaunchStore.ValidDate(day) || day[..7] != month) throw new InvalidDataException("历史记录月份无效。");
            validate(day, records);
        }
        JsonFile.Write(Path.Combine(folder, month + ".json"), data);
    }
}
