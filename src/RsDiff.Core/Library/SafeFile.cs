namespace RsDiff.Core.Library;

/// <summary>Saving the app's own files: written beside the file, then swapped in, so a crash mid-save can't leave half a
/// file.</summary>
public static class SafeFile
{
    /// <summary>Writes the text to path + ".tmp" and moves it over path. On Windows the move fails while another program
    /// (or the app's own daily backup, R66) has the file open for a moment, so it is tried a few times.</summary>
    public static void WriteAllText(string path, string text)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 10)
            {
                Thread.Sleep(100 * attempt);
            }
        }
    }
}
