using Island.Core.Dock;

namespace Island.Core.Tests;

public class StartFoldersTests
{
    static readonly Found Steam = App("Steam"), Paint = App("Paint"), Nvidia = App("NVIDIA Control Panel"), Services = App("Службы") with { Category = AppCategory.System };
    static readonly Found[] All = [Steam, Paint, Nvidia, Services];

    static Found App(string name) => new(FoundKind.App, name, "app:" + name);
    static string Told(StartFolders folders) => string.Join(" | ", folders.Sort(All).Select(its => $"{(its.Folder.IsOwn ? its.Folder.Name : its.Folder.Id)}:{string.Join(',', its.Letters.SelectMany(letter => letter.Items).Select(app => app.Name))}"));

    [Fact]
    public void Program_goes_where_it_was_put()
    {
        var folders = new StartFolders([]);
        Assert.Equal("User:NVIDIA Control Panel,Paint,Steam | System:Службы", Told(folders));
        Assert.True(folders.Put(Nvidia, "System"));
        Assert.False(folders.Put(Nvidia, "System")); // она уже там
        Assert.False(folders.Put(Nvidia, "7")); // такой папки нет
        var games = folders.Add("  Игры \t и\n прочее ")!.Value;
        Assert.Equal("Игры и прочее", games.Name);
        Assert.Equal("User:Paint,Steam | System:NVIDIA Control Panel,Службы | Игры и прочее:", Told(folders)); // своя видна и пустой: в неё ещё положат
        Assert.True(folders.Put(Steam with { Launch = "APP:steam" }, games.Id));
        Assert.Equal("User:Paint | System:NVIDIA Control Panel,Службы | Игры и прочее:Steam", Told(folders));
        Assert.Equal(Told(folders), Told(new(folders.Lines)));
        Assert.Equal(folders.Lines, new StartFolders(folders.Lines).Lines);
    }

    [Fact]
    public void Only_what_was_moved_is_remembered()
    {
        var folders = new StartFolders([]);
        folders.Put(Nvidia, "System");
        folders.Put(Nvidia, "User");
        Assert.Empty(folders.Lines);
        folders.Put(Paint, "System");
        folders.Put(Steam, "System");
        folders.Put(Nvidia, "System");
        Assert.Equal("System:NVIDIA Control Panel,Paint,Steam,Службы", Told(folders)); // «Программ» не осталось, и имени над списком нет, но вернуть туда можно
        Assert.Contains(folders.All, its => its.Id == "User");
        Assert.Empty(folders.Sort([]));
    }

    [Fact]
    public void Deleted_folder_gives_its_programs_back()
    {
        var folders = new StartFolders([]);
        string work = folders.Add("Работа")!.Value.Id, games = folders.Add("Игры")!.Value.Id;
        foreach (var its in All) folders.Put(its, its == Steam ? games : work);
        Assert.Equal("Работа:NVIDIA Control Panel,Paint,Службы | Игры:Steam", Told(folders));
        Assert.True(folders.Remove(work));
        Assert.False(folders.Remove(work));
        Assert.False(folders.Remove("System"));
        Assert.Equal("User:NVIDIA Control Panel,Paint | System:Службы | Игры:Steam", Told(folders));
        Assert.Equal(work, folders.Add("Другая")!.Value.Id); // номер свободен, и прежних программ в ней нет
        Assert.Equal("User:NVIDIA Control Panel,Paint | System:Службы | Игры:Steam | Другая:", Told(folders));
    }

    [Fact]
    public void Updated_program_stays_in_its_folder()
    {
        Found old = new(FoundKind.App, "CapCut", @"C:\CapCut\9.0.0.3858\capcut.exe"), now = old with { Launch = @"C:\CapCut\9.1.0\capcut.exe" };
        var folders = new StartFolders([]);
        string video = folders.Add("Видео")!.Value.Id;
        folders.Put(old, video);
        folders.Put(Steam, "System");
        var before = Launches.Of([.. All, old]);
        Assert.False(folders.Renew(All, before)); // её как раз обновляют
        Assert.Equal(video, folders.Of(old));
        Assert.True(folders.Renew([.. All, now], before));
        Assert.False(folders.Renew([.. All, now], before));
        Assert.Equal(video, folders.Of(now));
        Assert.Equal("System", folders.Of(Steam));
        Assert.Equal(["System\t\tapp:Steam", "1\tВидео\t" + now.Launch], folders.Lines);
        Assert.False(folders.Renew([], before)); // список прочитать не вышло
    }

    [Fact]
    public void Folders_are_renamed_and_counted()
    {
        var folders = new StartFolders([]);
        string id = folders.Add("Игры")!.Value.Id;
        folders.Put(Steam, id);
        Assert.False(folders.Rename(id, " Игры "));
        Assert.False(folders.Rename(id, " \t "));
        Assert.False(folders.Rename("User", "Мои"));
        Assert.True(folders.Rename(id, "Система")); // имя может быть и таким: узнают папку по номеру
        Assert.Equal("User:NVIDIA Control Panel,Paint | System:Службы | Система:Steam", Told(new(folders.Lines)));
        Assert.Null(folders.Add("  "));
        for (int i = 1; i < StartFolders.Most; i++) Assert.NotNull(folders.Add($"Папка {i}"));
        Assert.False(folders.CanAdd);
        Assert.Null(folders.Add("Лишняя"));
        Assert.Equal(StartFolders.Most + 2, folders.All.Select(its => its.Id).Distinct().Count());
        Assert.Equal(40, new StartFolders(["1\t" + new string('ы', 90)]).All[2].Name.Length);
        Assert.Equal(39, new StartFolders(["1\t" + new string('ы', 39) + "😀😀"]).All[2].Name.Length); // знак из двух частей пополам не режут
    }

    [Fact]
    public void Spoiled_record_is_skipped()
    {
        string[] lines = ["", "1", "1\t", "0\tНоль", "-1\tМинус", "01\tЛишний ноль", "x\tБуква", "2\tИгры\t\tapp:steam\tapp:Paint", "2\tПовтор\tapp:Службы", "3\tРабота\tapp:paint", "System\tимя не нужно\tapp:NVIDIA Control Panel", "system\t\tapp:Службы", "99999999999\tМного"];
        Assert.Equal("System:NVIDIA Control Panel,Службы | Игры:Paint,Steam | Работа:", Told(new(lines)));
        Assert.Equal(StartFolders.Most, new StartFolders(Enumerable.Range(1, 500).Select(i => $"{i}\tПапка")).All.Count(its => its.IsOwn));
    }
}
