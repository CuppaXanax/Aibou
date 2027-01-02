using System.Security.Cryptography;
using System.Text;

namespace SixPence;

/// <summary>Remembers speeds and levels between sessions, one small file per song part.</summary>
sealed class PracticeLog
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SixPence", "practice");
    static readonly string Last = Path.Combine(Folder, "last-song.txt");
    readonly Practice practice;
    readonly string path;
    int saved;

    public PracticeLog(Practice practice)
    {
        this.practice = practice;
        string notes = string.Join(' ', practice.Notes.Select(n => FormattableString.Invariant($"{n.Time:F3}:{n.Pitch}")));
        string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(notes)))[..16];
        path = Path.Combine(Folder, name + ".txt");
        try
        {
            if (File.Exists(path))
            {
                practice.Load(File.ReadAllText(path));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not read practice progress: {e.Message}");
        }
    }

    public static void Remember(string song, int track)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Last, $"{track}\n{Path.GetFullPath(song)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not remember the song: {e.Message}");
        }
    }

    /// <summary>The part used last time, or null if there is none or the file has gone.</summary>
    public static Song.Event[]? Recall()
    {
        try
        {
            if (!File.Exists(Last))
            {
                return null;
            }

            string[] saved = File.ReadAllText(Last).Split('\n', 2);
            return saved.Length == 2 && int.TryParse(saved[0], out int track) && File.Exists(saved[1])
                ? Song.Arrange(new Song(File.ReadAllBytes(saved[1])).Pick(track)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine($"Could not reopen the last song: {e.Message}");
            return null;
        }
    }

    public void Save()
    {
        int revision = practice.Revision;
        if (revision == saved)
        {
            return;
        }

        saved = revision;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, practice.Save());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not save practice progress: {e.Message}");
        }
    }
}
