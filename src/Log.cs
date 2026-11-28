namespace IvaroVolt;

public static class Log
{
    static readonly object Gate = new();
    static List<string>? _capture;

    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IvaroVolt");

    static string FilePath => Path.Combine(DataDir, "IvaroVolt.log");

    /// <summary>Si está activo se registran también los bytes enviados y recibidos.</summary>
    public static bool Verbose { get; set; }

    public static void Info(string message) => Write("INFO", message);

    public static void Debug(string message)
    {
        if (Verbose || _capture is not null) Write("DEBUG", message);
    }

    public static void Error(string message, Exception? e = null) =>
        Write("ERROR", e is null ? message : $"{message}: {e}");

    static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        lock (Gate)
        {
            _capture?.Add(line);
            try
            {
                Directory.CreateDirectory(DataDir);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length > 1_000_000) File.Move(FilePath, FilePath + ".old", true);
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
            catch
            {
                // El registro nunca debe tumbar la aplicación.
            }
        }
    }

    /// <summary>Ejecuta la acción registrando todo en detalle y devuelve las líneas generadas.</summary>
    public static List<string> Capture(Action action)
    {
        lock (Gate) _capture = new List<string>();
        try
        {
            action();
        }
        finally
        {
        }
        lock (Gate)
        {
            var lines = _capture!;
            _capture = null;
            return lines;
        }
    }

    public static string Hex(byte[]? data, int max = 16)
    {
        if (data is null) return "(nada)";
        var shown = string.Join(" ", data.Take(max).Select(b => b.ToString("X2")));
        return data.Length > max ? $"{shown} … ({data.Length} bytes)" : shown;
    }
}
