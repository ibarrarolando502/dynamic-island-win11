namespace Island.Core;

/// <summary>Строка микшера громкости Windows: программа, у которой есть звук, на одном из устройств.</summary>
/// <param name="File">Имя файла программы без папки; пусто, если Windows его не говорит.</param>
/// <param name="Package">Имя программы из магазина; пусто у обычных.</param>
/// <param name="IsSounding">Звучит прямо сейчас. Замолчавшая остаётся в микшере, пока не закроет звук.</param>
/// <param name="IsOnMain">На основном устройстве.</param>
public readonly record struct SoundSource(string File, string Package, bool IsSounding, bool IsOnMain)
{
    /// <summary>Какие из них — плеер, о котором рассказывает Windows. Сам плеер называет себя именем, а не файлом, поэтому способов несколько, от точного к догадке.</summary>
    /// <param name="app">Имя плеера для Windows (AUMID).</param>
    /// <param name="file">Файл программы с таким именем, если его удалось узнать.</param>
    /// <param name="isPlaying">Музыка играет: значит, кто-то из звучащих и есть плеер.</param>
    /// <returns>Номера строк. Пусто, если уверенности нет: убавить чужой звук хуже, чем никакого.</returns>
    public static List<int> Find(IReadOnlyList<SoundSource> all, string app, string? file, bool isPlaying)
    {
        string family = app.Contains('!') ? app.Split('!')[0] : "";
        var found = Where(its => family.Length > 0 && its.Package.Split('!')[0].Equals(family, StringComparison.OrdinalIgnoreCase));
        if (found.Count == 0 && file is { Length: > 0 }) found = Where(its => its.File.Equals(file, StringComparison.OrdinalIgnoreCase));
        if (found.Count == 0) found = Where(its => IsNamedAfter(app, its.File));
        // Имя ничего не сказало. Но если музыка играет, а звучит одна-единственная программа, то это она. Когда известно, кого искать, гадать нельзя: Spotify мог играть и на телефоне, а здесь звучит игра.
        if (found.Count == 0 && isPlaying && family.Length == 0 && file is null && Where(its => its.IsSounding) is { Count: > 0 } sounding && sounding.TrueForAll(at => all[at].File.Length > 0 && all[at].File == all[sounding[0]].File)) found = sounding;

        // У программы бывает звук и на нескольких устройствах: музыка там, где она слышна.
        int best = found.Count > 0 ? found.Max(at => all[at].Rank) : 0;
        found.RemoveAll(at => all[at].Rank < best);
        return found;

        List<int> Where(Predicate<SoundSource> isIt)
        {
            var some = new List<int>();
            for (int i = 0; i < all.Count; i++) if (isIt(all[i])) some.Add(i);
            return some;
        }
    }

    int Rank => (IsSounding ? 2 : 0) + (IsOnMain ? 1 : 0);

    /// <summary>«com.squirrel.TIDAL.TIDAL» и TIDAL.exe, «Telegram.TelegramDesktop» и Telegram.exe. У программ из магазина после восклицательного знака чаще всего стоит просто «App», и это ни о чём не говорит.</summary>
    static bool IsNamedAfter(string app, string file) => file.Length > 0 && Array.Exists(app.Split('!')[0].Split('.', '_', '\\'), word => word.Equals(Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase));
}
