namespace WledNative.App.Services;

/// <summary>Appends unexpected errors to errors.log in the app's data folder, so intermittent problems leave a trace.</summary>
public static class ErrorLog
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, int> Counts = [];

    public static string FilePath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WledNative", "errors.log");

    public static void Write(string where, Exception ex)
    {
        lock (Gate)
        {
            // Don't flood the log when the same failure repeats every frame.
            var key = where + ex.GetType().Name + ex.Message;
            Counts[key] = Counts.GetValueOrDefault(key) + 1;
            var n = Counts[key];
            if (n > 3 && n % 1000 != 0) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:O} [{where}] (#{n}) {ex}{Environment.NewLine}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
