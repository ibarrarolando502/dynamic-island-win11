using Island.Core.Files;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Island.Workshop;

/// <summary>
/// Новый файл или папка. Пишется под временным именем, а под настоящим появляется, только когда готово: недописанный архив никто не примет за целый.
/// Занятого имени не трогает никогда.
/// </summary>
sealed class Draft : IDisposable
{
    static readonly Lock s_naming = new();

    readonly string _folder, _name;
    readonly bool _isFolder;
    bool _isDone;

    Draft(string folder, string name, bool isFolder)
    {
        (_folder, _name, _isFolder) = (folder, name, isFolder);
        // По одному: «Кот.png» и «Кот.jpg» могут превращаться в «Кот.webp» одновременно.
        lock (s_naming)
        {
            Path = System.IO.Path.Combine(folder, FileNames.Free(name + ".part", IsTaken));
            if (isFolder) Directory.CreateDirectory(Path);
            else File.Create(Path).Dispose();
        }
        Job.Say("temporary", Path); // если помощник упадёт, приберёт за ним остров
    }

    /// <summary>Где писать.</summary>
    public string Path { get; }

    bool IsTaken(string name) => System.IO.Path.Exists(System.IO.Path.Combine(_folder, name));

    /// <summary>Рядом с исходником, а если писать туда нельзя, в «Загрузки».</summary>
    public static Draft Create(string folder, string name, bool isFolder = false)
    {
        try { return new(folder, name, isFolder); }
        catch (Exception e) when (e is UnauthorizedAccessException or DirectoryNotFoundException || (uint)e.HResult is 0x80070013 or 0x8007001F) // защищённая папка, диск только для чтения
        {
            return new(Downloads(), name, isFolder);
        }
    }

    public static unsafe string Downloads()
    {
        var id = PInvoke.FOLDERID_Downloads;
        PWSTR path;
        PInvoke.SHGetKnownFolderPath(&id, KNOWN_FOLDER_FLAG.KF_FLAG_CREATE, default, &path).ThrowOnFailure();
        string folder = path.ToString();
        PInvoke.CoTaskMemFree(path.Value);
        return folder;
    }

    /// <returns>Настоящий путь.</returns>
    public string Finish()
    {
        while (true)
        {
            string path = System.IO.Path.Combine(_folder, FileNames.Free(_name, IsTaken));
            try
            {
                if (_isFolder) Directory.Move(Path, path);
                else File.Move(Path, path);
                _isDone = true;
                return path;
            }
            catch (IOException) when (System.IO.Path.Exists(path)) { } // имя заняли в это самое мгновение
        }
    }

    public void Dispose()
    {
        if (_isDone) return;
        try
        {
            if (_isFolder) Directory.Delete(Path, recursive: true);
            else File.Delete(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
