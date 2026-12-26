using Island.Core;
using Island.Core.Holidays;
using Island.Interop;
using Island.Settings;

namespace Island.Services;

/// <summary>
/// Праздники страны из открытого календаря. Файл на диске у каждой страны свой, поэтому прежняя возвращается сразу и без сети. Пока календарь не открывали,
/// служба не трогает ни диск, ни сеть. Состояние меняется только в потоке интерфейса.
/// </summary>
internal sealed class HolidayService(AppSettings settings) : IHolidayService
{
    /// <summary>Через сколько снова пробовать загрузить, если не вышло. Проверяется, только когда календарь открывают.</summary>
    static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);

    static readonly string s_folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Name);

    HolidayBook? _book;
    string? _loaded; // файл страны, о котором уже спрашивали диск: у каждого языка он свой
    DateTime _askedAt; // всемирное время последней попытки загрузить
    bool _isBusy, _isFailed;

    public bool IsEnabled
    {
        get => settings.ShowHolidays;
        set
        {
            settings.ShowHolidays = value;
            Refresh();
            Changed?.Invoke();
        }
    }

    public string? Chosen
    {
        get => settings.HolidayCountry is { } country && HolidayCountries.IsKnown(country) ? country : null;
        set
        {
            settings.HolidayCountry = value;
            Refresh();
            Changed?.Invoke();
        }
    }

    public string Country => Chosen ?? WindowsLook.Country;
    public int LastYear => _book?.LastYear ?? 0;
    public event Action? Changed;

    public HolidayState State => !IsEnabled ? HolidayState.Off : _book is not null ? HolidayState.Ready : !HolidayCountries.IsKnown(Country) ? HolidayState.Unknown : _isFailed ? HolidayState.Offline : HolidayState.Loading;

    public ReadOnlySpan<Holiday> On(DateTime day) => _book is { } book ? book.On(day) : default;

    public Holiday? After(DateTime day, int days) => _book?.After(day, days);

    public void Reload()
    {
        if (_loaded is not null) Refresh(); // пока календарь не открывали, и загружать нечего
    }

    // async void: ошибка в самом приложении должна быть видна, а не остаться в забытой задаче.
    public async void Refresh()
    {
        if (_isBusy) return; // закончив, проверит всё ещё раз
        _isBusy = true;
        while (true)
        {
            string? country = IsEnabled && Country is var its && HolidayCountries.IsKnown(its) ? its : null, file = country is null ? null : country + L("", "-en");
            if (file != _loaded)
            {
                // Сменили регион в Windows или страну в настройках: прежние праздники исчезают сразу, даже если новые ещё не пришли.
                (_loaded, _isFailed, _askedAt) = (file, false, default);
                Show(null);
                if (country is null) break;
                var saved = await Task.Run(() => Read(country, file!));
                if (saved is not null) Show(saved);
                continue; // за это время выбрать могли и другую
            }
            if (country is null || _book?.IsStale(WindowsLook.Now) == false || (DateTime.UtcNow - _askedAt).Duration() < RetryDelay) break;
            _askedAt = DateTime.UtcNow;
            var fresh = await Task.Run(() => Download(country, file!));
            if (file != country + L("", "-en")) continue; // пока загружали, сменили язык
            if (file != _loaded) continue;
            _isFailed = fresh is null;
            if (fresh is not null) Show(fresh);
            else if (_book is null) Changed?.Invoke(); // страница настроек объяснит, почему праздников нет
        }
        _isBusy = false;
    }

    void Show(HolidayBook? book)
    {
        if (book is null && _book is null) return;
        _book = book;
        Changed?.Invoke();
    }

    // ---- Фон ----

    static string PathOf(string file) => Path.Combine(s_folder, $"holidays-{file}.txt");

    static HolidayBook? Read(string country, string file)
    {
        try { return HolidayBook.Read(File.ReadAllText(PathOf(file))) is { } book && book.Country == country ? book : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } // ещё не загружали или файл занят
    }

    static HolidayBook? Download(string country, string file)
    {
        try
        {
            bool wasEnglish = IsEnglish;
            using var answer = new HttpGet(HolidayCountries.LinkFor(country), "Accept: text/calendar\r\n");
            if (answer.Status != 200 || HolidayBook.Parse(answer.Read, country, WindowsLook.Now) is not { } book || IsEnglish != wasEnglish) return null; // язык сменили посреди загрузки: в файле одного языка оказались бы названия другого
            Write(book, file);
            return book;
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { return null; } // связь оборвалась; прежние праздники остаются
    }

    /// <summary>Не записалось — не беда: до перезапуска праздники в памяти, а потом загрузятся снова.</summary>
    static void Write(HolidayBook book, string file)
    {
        try
        {
            Directory.CreateDirectory(s_folder);
            string path = PathOf(file), fresh = path + ".new";
            File.WriteAllText(fresh, book.Write());
            File.Move(fresh, path, overwrite: true); // если питание пропадёт посреди записи, останется прежний файл
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
