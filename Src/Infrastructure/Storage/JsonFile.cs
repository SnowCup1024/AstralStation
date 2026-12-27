using System.Text;
using System.Text.Json;

namespace AstralStation.Storage;

internal static class JsonFile
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static T Read<T>(string file)
    {
        if (new FileInfo(file).Length > 16 * 1024 * 1024) throw new InvalidDataException("JSON 数据文件过大。");
        return JsonSerializer.Deserialize<T>(File.ReadAllText(file, new UTF8Encoding(false, true)), Options) ?? throw new InvalidDataException("JSON 数据为空。");
    }
    public static void Write(string file, object value, bool backup = true)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Options); if (bytes.Length > 16 * 1024 * 1024) throw new InvalidDataException("JSON 数据文件过大。"); stream.Write(bytes); stream.Flush(true); }
            if (File.Exists(file)) File.Replace(temporary, file, backup ? file + ".bak" : null); else File.Move(temporary, file);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
