namespace Modal.Core.Util;

public static class FileLock
{
    /// <summary>
    /// Whether something (a running game, usually) has the file open, so Windows wouldn't let it be moved or deleted.
    /// A file that isn't there isn't in use.
    /// </summary>
    public static bool IsInUse(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
