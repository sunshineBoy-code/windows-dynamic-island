using System.IO;
using System.Text.Json;

namespace DynamicIsland.Services;

public static class NotesService
{
    public const int DraftCount = 5;

    private static readonly string NotesFile = Path.Combine(SettingsService.DataDirectory, "notes.json");

    public static string[] LoadDrafts()
    {
        var drafts = new string[DraftCount];
        Array.Fill(drafts, string.Empty);
        try
        {
            if (File.Exists(NotesFile))
            {
                var json = File.ReadAllText(NotesFile);
                var loaded = JsonSerializer.Deserialize<string[]>(json);
                if (loaded != null)
                {
                    for (int i = 0; i < Math.Min(DraftCount, loaded.Length); i++)
                    {
                        drafts[i] = loaded[i] ?? string.Empty;
                    }
                }
            }
        }
        catch
        {
            // ignore
        }
        return drafts;
    }

    public static void SaveDrafts(string[] drafts)
    {
        try
        {
            Directory.CreateDirectory(SettingsService.DataDirectory);
            var json = JsonSerializer.Serialize(drafts, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(NotesFile, json);
        }
        catch
        {
            // ignore
        }
    }
}
