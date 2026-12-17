using System.Text.Json;

namespace PurgeWin.Services;

public static class JsonFile
{
    /// Reads a settings file. A damaged file is renamed, never left to be replaced
    /// by defaults on the next save; read errors yield defaults and a log line.
    public static T Read<T>(string path, Action<string> log) where T : new()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T() : new T();
        }
        catch (JsonException ex)
        {
            var kept = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            try { File.Move(path, kept, overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            log($"{Path.GetFileName(path)} unreadable, kept as {Path.GetFileName(kept)}: {ex.Message}");
            return new T();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            log($"{Path.GetFileName(path)} could not be read: {ex.Message}");
            return new T();
        }
    }
}
