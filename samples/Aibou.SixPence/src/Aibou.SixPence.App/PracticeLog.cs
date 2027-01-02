using System.Security.Cryptography;
using System.Text;

namespace SixPence;

/// <summary>Remembers speeds and levels between sessions, one small file per song part.</summary>
sealed class PracticeLog
{
    readonly Practice practice;
    readonly string path;
    int saved;

    public PracticeLog(Practice practice)
    {
        this.practice = practice;
        string notes = string.Join(' ', practice.Notes.Select(n => FormattableString.Invariant($"{n.Time:F3}:{n.Pitch}")));
        string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(notes)))[..16];
        path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SixPence", "practice", name + ".txt");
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
