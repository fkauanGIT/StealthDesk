namespace StealthDesk.Web.Server.Logging;

/// <summary>A value someone else typed, made safe to write in the server's log.</summary>
public static class LogText
{
  /// <summary>
  /// The value with each line break replaced by a space, so it can't start a line of its own that looks like the
  /// server wrote it. A missing value is an empty text.
  /// </summary>
  public static string Clean(string? value) =>
    (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
}
