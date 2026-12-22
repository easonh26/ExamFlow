namespace quiz_sys.Infrastructure;

public static class DisplayFormat
{
    public static string Bytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var index = Math.Min((int)Math.Floor(Math.Log(bytes, 1024)), units.Length - 1);
        var value = bytes / Math.Pow(1024, index);
        return value >= 10 || index == 0
            ? $"{value:0} {units[index]}"
            : $"{value:0.0} {units[index]}";
    }

    public static string DateTimeText(DateTimeOffset value) =>
        value.ToLocalTime().ToString("MM/dd HH:mm");

    public static string Duration(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }

        return value.TotalHours >= 1
            ? $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{value.Minutes:00}:{value.Seconds:00}";
    }
}
