namespace Island.Core.Phrases;

// Как называют дни: «послезавтра», «в следующую пятницу», «25 декабря», «с 5 по 10 января», «через неделю».
public sealed partial class EventPhrase
{
    DateTime ThisMonday => _today.AddDays(-IndexOf(_today.DayOfWeek));

    DateTime Ahead(DayOfWeek day) => _today.AddDays((day - _today.DayOfWeek + 7) % 7);

    /// <summary>Понедельник первый.</summary>
    static int IndexOf(DayOfWeek day) => ((int)day + 6) % 7;

    /// <summary>«Через 5 часов», «через неделю», «минут через 20», «сейчас».</summary>
    Match? ReadAfter(int start)
    {
        if (_words.Is(start, "сейчас")) return new(Kind.Moment, start, start + 1);
        int i = _words.Is(start, "примерно", "приблизительно", "буквально", "ровно", "где-то") ? start + 1 : _words.Is(start, "где") && _words.Is(start + 1, "-") && _words.Is(start + 2, "то") ? start + 3 : start;
        if (_words.Is(i, "в") && _words.Is(i + 1, "течение") && (_words.Is(i + 2, "часа") ? new(Hour, 0, 0, i + 3) : ReadAmount(i + 2)) is { Minutes: > 0 } limit)
            return new(Kind.Moment, start, limit.To) { Minutes = limit.Minutes, Other = new(Kind.Length, start, limit.To) { Minutes = limit.Minutes } };

        if (ReadDelay(i) is not { } amount) return null;
        if (amount.Minutes > 0) return new(Kind.Moment, start, amount.To) { Minutes = amount.Minutes + amount.Days * WholeDay };
        // «Пить витамины через день» — это повторение, а не завтра.
        if (amount is { Days: 1, Months: 0 } && _words.Is(i + 1, "день") && _words.Has(PhraseWords.Habits)) return new(Kind.Rule, start, amount.To) { Rule = "FREQ=DAILY;INTERVAL=2" };
        return new(Kind.Day, start, amount.To, 6)
        {
            Date = _today.AddMonths(amount.Months).AddDays(amount.Days),
            Week = amount is { Months: 0, Days: > 0 } && amount.Days % 7 == 0 ? ThisMonday.AddDays(amount.Days) : null, // «через неделю в пятницу»
        };
    }

    /// <summary>«Через 5 часов», «через 1:30», «минут через 20» и «через минут 20».</summary>
    Amount? ReadDelay(int i)
    {
        int j = i + 1;
        if (_words.Is(i, "через"))
        {
            if (_words[j].Number is >= 0 and <= 99 and var hours && ++j > 0 && ReadMinutes(ref j, 0, isLoose: false) is { } clock) return new(hours * Hour + clock.Minute, 0, 0, j);
            if (_words[i + 1].Number is >= 0 and <= 180 && _words.Is(i + 2, "м")) return new(_words[i + 1].Number, 0, 0, i + 3);
            j = i + 2;
            if (_words.Is(i + 1, "минут", "минуток", "часа", "часов", "часиков", "дня", "дней", "недели", "недель", "месяца", "месяцев", "года", "лет") && PhraseWords.Unit(Word(i + 1)) is { } first && ReadNumber(ref j) is { } several and <= 100 && PhraseWords.Unit(Word(j)) is null && MonthAt(j) is null) return Times(first, several, j);
            if (ReadAmount(i + 1) is { } amount) return amount;
            // «Через 5 ми…»: единицу ещё набирают.
            j = i + 1;
            if (ReadNumber(ref j) is not ({ } count and <= 99) || j != _words.Count - 1) return null;
            return Word(j) is "ми" or "мину" ? new(count, 0, 0, j + 1) : Word(j) is "ча" ? new(count * Hour, 0, 0, j + 1) : null;
        }
        j = i + 2;
        if (PhraseWords.Unit(Word(i)) is not { } unit || !_words.Is(i + 1, "через") || ReadNumber(ref j) is not { } number || number > 100) return null;
        int last = j + 1;
        if (IsDash(j) && ReadNumber(ref last) is not null) j = last; // «минут через 5-10»
        return PhraseWords.Unit(Word(j)) is null ? Times(unit, number, j) : null;

        static Amount Times((int Minutes, int Days, int Months) unit, int number, int to) => new(number * unit.Minutes, number * unit.Days, number * unit.Months, to);
    }

    /// <summary>Слово перед днём: на пятницу, до 5 января, не позднее среды, начиная с завтра.</summary>
    string ReadPreposition(int i, out int next)
    {
        next = i + 1;
        if (_words.Is(i, "начиная") && _words.Is(i + 1, "с", "со")) next++;
        else if (_words.Is(i, "не") && _words.Is(i + 1, "позже", "позднее", "раньше"))
        {
            next++;
            return _words.Is(i + 1, "раньше") ? "с" : "до";
        }
        else if (!_words.Is(i, "в", "во", "на", "к", "ко", "до", "по", "с", "со", "после")) next = i;
        return next > i ? Word(next - 1) : "";
    }

    Match? ReadDay(int i)
    {
        string preposition = ReadPreposition(i, out int j);
        bool isIn = preposition is "в" or "во", isDeadline = preposition is "до" or "по";
        if (_words.Is(i, "после") && _words.Is(i + 1, "завтра")) (preposition, j) = ("", i);

        var (shift, length) = Word(j) switch
        {
            "сегодня" => (0, 1),
            "завтра" => (1, 1),
            "послезавтра" => (2, 1),
            "послепослезавтра" => (3, 1),
            "вчера" => (-1, 1),
            "позавчера" => (-2, 1),
            "после" when _words.Is(j + 1, "завтра") => (2, 2),
            "сегодняшний" or "сегодняшнего" or "сегодняшнему" when _words.Is(j + 1, "день", "дня", "дню") => (0, 2),
            "завтрашний" or "завтрашнего" or "завтрашнему" when _words.Is(j + 1, "день", "дня", "дню") => (1, 2),
            _ => (0, 0),
        };
        // «Доделать то, что вчера не успел, завтра в 10»: о прошлом пишут реже, чем о будущем.
        if (length > 0 && _words.Is(j + length, "же")) length++; // «завтра же»
        if (length > 0 && !isIn) return new(Kind.Day, i, SkipInclusive(j + length), shift < 0 ? 1 : 6) { Date = _today.AddDays(shift), IsDeadline = isDeadline };
        // «К новому году», но не «встретить Новый год 31 декабря»
        if (preposition.Length > 0 && _words.Is(j, "новый", "новому", "нового", "новым") && _words.Is(j + 1, "год", "году", "года", "годом"))
            return new(Kind.Day, i, j + 2, 2) { Date = new(_today.Year, 12, 31), IsByNumber = true, IsDeadline = isDeadline, IsKept = _words.Has(["поздрав"]) };
        if (preposition == "на" && _words.Is(j, "майские", "майских")) return new(Kind.Day, i, j + 1, 3) { Date = new(_today.Year + (_today.Month > 5 ? 1 : 0), 5, 1), IsByNumber = true };
        if (i == 0 && preposition is "в" or "во" or "на") // «На Рождество едем к бабушке», а «подарки на Рождество» покупают раньше
            foreach (var (name, month, day) in PhraseWords.Holidays)
                if (Enumerable.Range(0, name.Length).All(k => _words.Is(j + k, name[k]))) return new(Kind.Day, i, j + name.Length, 3) { Date = Nearest(new(day, month, 0, true))!.Value, IsByNumber = true };
        return ReadNight(i) ?? ReadWeek(i, j, preposition) ?? ReadEdge(i, j, preposition) ?? ReadPlacedDay(i, j) ?? ReadWeekday(i, j, preposition) ?? ReadInMonth(i, j, preposition) ?? ReadDate(i, j, preposition);
    }

    /// <summary>«По 4 июля включительно»</summary>
    int SkipInclusive(int i) => _words.Is(i, "включительно") ? i + 1 : i;

    /// <summary>«В ночь на субботу», «в ночь с 24 на 25 марта»: ночь начинается вечером накануне.</summary>
    Match? ReadNight(int i)
    {
        if (!_words.Is(i, "в") || !_words.Is(i + 1, "ночь")) return null;
        int j = i + 2;
        if (_words.Is(j, "с", "со"))
            while (j < i + 6 && !_words.Is(j, "на")) j++;
        return _words.Is(j, "на") && ReadDay(j) is { } day ? new(Kind.Part, i, day.To, 6) { Clock = new(23 * Hour, Half.Night), Date = day.Date.AddDays(-1) } : null;
    }

    /// <summary>«На следующей неделе», «на выходных». День недели бывает назван и в другом месте фразы, см. <see cref="PickDay"/>.</summary>
    Match? ReadWeek(int i, int j, string preposition)
    {
        bool isWhole = _words.Is(i, "всю", "все"); // «всю следующую неделю», «все выходные»
        if (isWhole) j = i + 1;
        else if (preposition.Length == 0) return null;
        bool isNext = IsNext(Word(j)) || _words.Is(j, "той"), isThis = IsThis(Word(j));
        int k = isNext || isThis ? j + 1 : j;
        if (_words.Is(j, "след") && _words.Is(k, ".")) k++;
        if (_words.Is(k, "выходных", "выходные", "выходной")) return Weekend(isNext ? ThisMonday.AddDays(12) : Ahead(DayOfWeek.Saturday));
        if (!_words.Is(k, "неделе", "неделю") || !(isNext || isThis)) return null;
        var monday = ThisMonday.AddDays(isNext ? 7 : 0);
        if (isWhole) return new(Kind.Day, i, k + 1, 5) { Date = isNext ? monday : _today, Last = monday.AddDays(6) };
        return new(Kind.Day, i, k + 1, 5) { Week = monday, Date = isNext ? monday : default };

        Match Weekend(DateTime saturday) => new(Kind.Day, i, k + 1, 5) { Date = saturday, Last = saturday.AddDays(1), IsWeekend = true };
    }

    static bool IsNext(string word) => word is "следующий" or "следующую" or "следующее" or "следующей" or "следующие" or "следующих" or "следующего" or "следующем" or "след";

    static bool IsThis(string word) => word is "эту" or "этот" or "это" or "этой" or "этого" or "этом" or "эти" or "этих" or "ближайшую" or "ближайший" or "ближайшее" or "ближайшие" or "ближайших";

    /// <summary>«В начале июня», «в середине месяца», «до конца недели», «в последний день месяца».</summary>
    Match? ReadEdge(int i, int j, string preposition)
    {
        if (preposition.Length == 0) return null;
        char edge;
        if (Word(j) is "начале" or "началу" or "начала" or "середине" or "середины" or "конце" or "концу" or "конца") edge = Word(j++)[0];
        else if (_words.Is(j, "последний", "первый") && _words.Is(j + 1, "день")) (edge, j) = (_words.Is(j, "первый") ? 'н' : 'к', j + 2);
        else return null;
        int shift = 0;
        if (IsNext(Word(j)) || IsThis(Word(j))) shift = IsNext(Word(j++)) ? 1 : 0;

        if (_words.Is(j, "дня")) return edge == 'к' ? new(Kind.Part, i, j + 1) { Clock = new(18 * Hour, Half.Evening) } : null;
        if (_words.Is(j, "недели"))
        {
            var day = ThisMonday.AddDays(7 * shift + edge switch { 'н' => 0, 'с' => 2, _ => 4 });
            return new(Kind.Day, i, j + 1, 4) { Date = day < _today ? day.AddDays(7) : day, IsDeadline = preposition == "до" };
        }
        DateTime first;
        if (_words.Is(j, "месяца")) first = new DateTime(_today.Year, _today.Month, 1).AddMonths(shift);
        else if (_words.Is(j, "года")) first = new DateTime(_today.Year + shift, edge == 'н' ? 1 : 12, 1);
        else if (MonthAt(j) is { } month) first = new DateTime(_today.Year + (month < _today.Month ? 1 : 0), month, 1);
        else return null;
        DateTime On(DateTime start) => edge switch { 'н' => start, 'с' => start.AddDays(14), _ => start.AddMonths(1).AddDays(-1) };
        var date = On(first);
        if (date < _today) date = On(_words.Is(j, "месяца") ? first.AddMonths(1) : first.AddYears(1));
        return new(Kind.Day, i, j + 1, 4) { Date = date, IsByNumber = true, IsDeadline = preposition == "до" };
    }

    /// <summary>«В последнюю пятницу марта», «в первый понедельник следующего месяца».</summary>
    Match? ReadPlacedDay(int i, int j)
    {
        if (PhraseWords.Place(Word(j)) is not { } place || WeekdayAt(j + 1) is not { } day) return null;
        int k = j + 2;
        DateTime first;
        if (MonthAt(k) is { } month) first = new DateTime(_today.Year + (month < _today.Month ? 1 : 0), month, 1);
        else if ((IsNext(Word(k)) || IsThis(Word(k))) && _words.Is(k + 1, "месяца")) first = new DateTime(_today.Year, _today.Month, 1).AddMonths(IsNext(Word(k++)) ? 1 : 0);
        else return null;
        var date = Enumerable.Range(0, DateTime.DaysInMonth(first.Year, first.Month)).Select(shift => first.AddDays(shift)).FirstOrDefault(at => at.DayOfWeek == day && IsPlaced(at, place));
        return date == default || date < _today ? null : new(Kind.Day, i, k + 1, 5) { Date = date, IsByNumber = true };
    }

    Match? ReadWeekday(int i, int j, string preposition)
    {
        bool isNext = IsNext(Word(j));
        if (isNext || IsThis(Word(j))) j++;
        if (_words.Is(j - 1, "след") && _words.Is(j, ".")) j++;
        if (WeekdayAt(j) is not { } day) return null;
        int to = j + 1;
        bool isShort = Word(j).Length <= 4;
        if (isShort && _words.Is(to, ".") && _words.IsGlued(to)) to++;
        if (_words.Is(j + 1, "разработки", "тестирования")) return null; // «настроить среду разработки»
        if (isShort && _words.Is(to, "-") && _words.IsGlued(to) && _words.IsGlued(to + 1) && WeekdayAt(to + 1) is null) return null; // «ср-ва»
        if (isShort && _words.Is(j - 1, "с", "со") && _words.IsCapitalized(j) && !_words.Is(to, "по", "до", "-")) return null; // «созвон с СБ»
        if (_words.Is(to, "через") && _words.Is(to + 1, "неделю")) (isNext, to) = (true, to + 2);
        else if (isShort && _words.Count == 1) return null; // «вс» — это, может быть, начало «встречи»

        // «В пятницу 26 декабря»: если они противоречат друг другу, вернее число.
        int k = _words.Is(to, ",") ? to + 1 : to;
        if (ReadDate(i, k, preposition is "до" or "по" ? preposition : " ") is { } dated) return dated with { Weight = 5 };

        int weight = 5;
        if (preposition.Length == 0 && !isNext)
        {
            // «Чёрная пятница», «первая среда» и «Пятница, 13-е» — названия, а «кроме пятницы» — вовсе не она.
            if (!isShort && Word(i - 1) is [.., 'а' or 'я' or 'о' or 'ы' or 'и', 'я' or 'е' or 'й'] or [.., 'у' or 'ю', 'ю'] || PhraseWords.Place(Word(i - 1)) is not null || _words.Is(i - 1, "кроме")) return null;
            if (day == DayOfWeek.Friday && _words[k].Number == 13 && (k + 1 == _words.Count || _words.Is(k + 1, "-") && _words.Is(k + 2, "е", "ое"))) return null;
            weight = isShort ? 3 : 1;
        }
        else if (preposition is not ("" or "в" or "во")) weight = preposition is "на" or "с" or "со" ? 3 : 2;

        // «В сб-вс», «в субботу-воскресенье»
        if (IsDash(to) && WeekdayAt(to + 1) is { } last && last != day) return new(Kind.Day, i, to + 2, weight) { Date = Ahead(day), Last = Ahead(day).AddDays((last - day + 7) % 7) };
        if (preposition is "в" or "во" && !isNext && ReadOthers(to) is { } others)
        {
            string names = string.Join(',', others.Days.Append(IndexOf(day)).Order().Distinct().Select(index => NameOf((DayOfWeek)((index + 1) % 7))));
            return new(Kind.Day, i, others.To, weight) { Date = _today, Rule = $"FREQ=WEEKLY;BYDAY={names};COUNT={names.Count(letter => letter == ',') + 1}" };
        }
        return new(Kind.Day, i, SkipInclusive(to), weight) { Date = isNext ? ThisMonday.AddDays(7 + IndexOf(day)) : Ahead(day), Name = isNext ? null : day, IsDeadline = preposition is "до" or "по" };
    }

    /// <summary>«Во вторник и четверг», «в пн, ср и пт»: что идёт после первого дня.</summary>
    (List<int> Days, int To)? ReadOthers(int i)
    {
        var days = new List<int>();
        int to = i;
        while (_words.Is(i, "и", ","))
        {
            i += _words.Is(i + 1, "и") ? 2 : 1;
            if (_words.Is(i, "в", "во")) i++;
            if (WeekdayAt(i) is not { } day) break;
            days.Add(IndexOf(day));
            to = ++i;
        }
        return days.Count > 0 ? (days, to) : null;
    }

    /// <summary>Вес дня, о котором только догадались: рядом с любыми часами он не нужен.</summary>
    const int Vague = -1;

    /// <summary>«В мае 12 числа», «в следующем месяце 5 числа»: месяц назван раньше дня.</summary>
    Match? ReadInMonth(int i, int j, string preposition)
    {
        if (preposition is not ("в" or "во")) return null;
        bool isNext = IsNext(Word(j));
        DateTime first;
        if (MonthAt(j) is { } month) first = new DateTime(_today.Year + (month < _today.Month ? 1 : 0), month, 1);
        else if ((isNext || IsThis(Word(j))) && _words.Is(j + 1, "месяце")) (first, j) = (new DateTime(_today.Year, _today.Month, 1).AddMonths(isNext ? 1 : 0), j + 1);
        else return null;
        int only = ++j;
        if (ReadDayNumber(ref j, isIn: false) is { IsMarked: true, HasMonth: false } said) return IsValid(first.Year, first.Month, said.Day) ? new(Kind.Day, i, j, 5) { Date = first.AddDays(said.Day - 1), IsByNumber = true } : null;
        // «В марте к стоматологу»: хотя бы так, если больше ничего не сказано.
        return first > _today ? new(Kind.Day, i, only, Vague) { Date = first, IsByNumber = true } : null;
    }

    /// <summary>«25 декабря», «25.12.2026», «двадцать пятого», «25-го».</summary>
    Match? ReadDate(int i, int j, string preposition)
    {
        int start = j;
        bool isAlone = preposition is "" or " ";
        if (_words.Is(start - 1, "от", "из", "за")) return null; // «счёт от 12.03», «отчёт за 5 марта»
        if (ReadDayNumber(ref j, isIn: preposition is "в" or "во", isAfterPreposition: !isAlone) is not { } said) return null;
        // «До 28», «ёлка 29 в 10»: столько часов не бывает, значит, это число месяца.
        bool isBare = said is { HasMonth: false, IsMarked: false };
        // «Седьмого на Рождество», «двенадцатого в районе семи», но не «первого класса» и не «в начале седьмого».
        bool isSpoken = isBare && _words[start].Number < 0 && Word(j - 1) is [.., 'о' or 'е', 'г', 'о'] && (j == _words.Count || _words.IsMark(j) || IsTimeWord(j)) && !_words.Is(start - 1, "половина", "половине", "половины", "четверть", "четверти", "минут", "минуты", "начале", "пол");
        if (isBare && !isSpoken && (said.Day <= 24 || preposition is "в" or "во" || _words[start].Number < 0 || _words[j].Number >= 0 || (_words.IsWord(j) && _words.IsGlued(j)) || Counted(j, said.Day, preposition) != Bond.None
            || isAlone && (!_words.Is(j, "в", "к", "с") || _words[j + 1].Number < 0 || PhraseWords.PlaceBond(Word(start - 1)) != Bond.None || _words.Is(start - 1, "№", ".", "ул", "улица")))) return null;
        if (!said.HasMonth && (PhraseWords.PlaceBond(Word(j)) == Bond.Sure || PhraseWords.IsOrdered(Word(j)) || _words.Is(start - 1, "у", "около", "возле", "для"))) return null; // «у 3-го подъезда», «отчёт 1-го квартала»
        if (Nearest(said) is not { } date) return null;
        // «26 декабря, суббота», «26 декабря (сб)», «26 декабря в субботу»
        int k = _words.Is(j, ",", "(") ? j + 1 : j, name = _words.Is(k, "в", "во") ? k + 1 : k;
        if (WeekdayAt(name) is not null && (name > j || Word(name).Length <= 4) && (name == k || isAlone || preposition is "на" or "с")) j = _words.Is(j, "(") && _words.Is(name + 1, ")") ? name + 2 : name + 1;
        // «К 9.10»: если день назван и без этого, речь о часах.
        bool isDotted = said is { HasMonth: true, Year: 0 } && _words.Is(start + 1, ".") && _words[start + 2].Number >= 0 && said.Day is >= 7 and <= 23 && said.Month % 5 == 0;
        return new(Kind.Day, i, SkipInclusive(j), isBare ? 1 : preposition switch { "" or " " => said.HasMonth ? 4 : 3, "в" or "во" => 1, "на" or "с" or "со" => 3, _ => 2 })
        {
            Date = date,
            IsByNumber = true,
            IsMonthless = !said.HasMonth,
            IsDeadline = preposition is "до" or "по",
            IsKept = preposition == "с" && _words.Has(["поздрав"]),
            Other = isDotted && preposition != "на" ? new(Kind.Clock, i, start + 3) { Clock = new(said.Day * Hour + said.Month, Half.Exact) } : null,
        };
    }

    /// <summary>Ближайший такой день, начиная с сегодняшнего. 29 февраля и 31-е число бывают не каждый раз.</summary>
    /// <param name="since">С какого дня искать, если не с сегодняшнего.</param>
    DateTime? Nearest(DayNumber said, DateTime? since = null)
    {
        if (said.Year > 0) return IsValid(said.Year, said.Month, said.Day) ? new DateTime(said.Year, said.Month, said.Day) : null;
        var from = since ?? _today;
        var first = new DateTime(from.Year, from.Month, 1);
        for (int i = 0; i < 9 * 12; i++, first = first.AddMonths(1))
            if ((!said.HasMonth || first.Month == said.Month) && IsValid(first.Year, first.Month, said.Day) && first.AddDays(said.Day - 1) is var date && date >= from) return date;
        return null;
    }

    static bool IsValid(int year, int month, int day) => year is >= 1900 and < 2200 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    /// <param name="IsMarked">Число названо именно днём: «25-го», «25 числа».</param>
    readonly record struct DayNumber(int Day, int Month, int Year, bool IsMarked)
    {
        public bool HasMonth => Month > 0;
    }

    /// <param name="isIn">После «в» две цифры через точку — это часы.</param>
    /// <param name="isAfterPreposition">«На 25-е» — это день, а «Пятница, 13-е» — название.</param>
    DayNumber? ReadDayNumber(ref int i, bool isIn, bool isAfterPreposition = false)
    {
        const int leapYear = 2028; // 29 февраля без года тоже дата
        int j = i, day;
        bool isWritten = _words[j].Number >= 0, isMarked = false;
        if (isWritten)
        {
            // 2026-12-30 и 30-12-2026
            bool IsChain(int length) => Enumerable.Range(j + 1, length - 1).All(_words.IsGlued);
            if (_words.Is(j + 1, "-") && _words.Is(j + 3, "-") && IsChain(5) && (Word(j).Length == 4 || Word(j + 4).Length == 4))
            {
                var (year, date) = Word(j).Length == 4 ? (j, j + 4) : (j + 4, j);
                if (!IsValid(_words[year].Number, _words[j + 2].Number, _words[date].Number)) return null;
                i = j + 5;
                return new(_words[date].Number, _words[j + 2].Number, _words[year].Number, true);
            }
            day = _words[j++].Number;
            if (_words.Is(j, ".", "/") && _words.IsGlued(j) && _words.IsGlued(j + 1) && _words[j + 1].Number is >= 1 and <= 12 and var month)
            {
                bool hasYear = _words.Is(j + 2, Word(j)) && _words.IsGlued(j + 2) && _words.IsGlued(j + 3) && Word(j + 3).Length is 2 or 4 && _words[j + 3].Number >= 0
                    && !(Word(j + 3) == "20" && j + 4 == _words.Count); // «15.03.20» — это 2027-й, который ещё набирают
                if (!hasYear && PhraseWords.IsMeasure(Word(j + 2)) && (Word(j + 2).Length > 1 || j + 3 < _words.Count)) return null; // «12.10 евро»
                // «1.5 литра», «24/7» и «версия 2.1» датами не бывают: месяц в них пишут двумя цифрами. Но «суд 12.3 в 10» — это дата.
                bool isBeforeClock = _words.Is(j + 2, "в", "во", "с", "к") && _words[j + 3].Number >= 0 && !_words.Is(i - 1, "версия", "версии", "версию", "релиз", "релиза", "до", "пункт", "глава");
                if (!hasYear && (isIn || (Word(j + 1).Length != 2 && !isBeforeClock) || (_words.IsGlued(j + 2) && !_words.IsMark(j + 2)))) return null;
                int year = !hasYear ? 0 : _words[j + 3].Number is var full && full < 100 ? 2000 + full : full;
                if (!IsValid(hasYear ? year : leapYear, month, day)) return null;
                i = hasYear ? SkipYearWord(j + 4) : j + 2;
                return new(day, month, year, true);
            }
        }
        else if (PhraseWords.Ordinal(Word(j)) is { } ordinal) (day, j) = (ordinal, j + 1);
        else if (PhraseWords.Number(Word(j)) is 20 or 30 && PhraseWords.Ordinal(Word(j + 1)) is { } unit and < 10) (day, j) = (PhraseWords.Number(Word(j))!.Value + unit, j + 2);
        else return null;
        if (day is < 1 or > 31) return null;

        if (isWritten)
        {
            int k = _words.Is(j, "-") && _words.IsGlued(j) ? j + 1 : j;
            if (_words.Is(k, "го", "ого") || _words.Is(k, "му", "ому") && _words.IsGlued(k)) (isMarked, j) = (true, k + 1);
            else if (_words.Is(k, "е", "ое") && _words.IsGlued(k)) (isMarked, j) = (isAfterPreposition, k + 1);
        }
        else isMarked = day > 12 && Word(j - 1) is [.., 'о' or 'е', 'г', 'о'] || isAfterPreposition && Word(j - 1)[^1] == 'е'; // «двадцать пятого в 12»; «шестого» — это бывает и час
        if (_words.Is(j, "числа", "число", "числу"))
        {
            (isMarked, j) = (true, j + 1);
            if (_words.Is(j + 1, "месяца") && (IsNext(Word(j)) || IsThis(Word(j))))
            {
                var month = new DateTime(_today.Year, _today.Month, 1).AddMonths(IsNext(Word(j)) ? 1 : 0);
                i = j + 2;
                return new(day, month.Month, month.Year, true);
            }
        }
        if (MonthAt(j) is not { } named)
        {
            i = j;
            return new(day, 0, 0, isMarked);
        }
        if (isIn || !IsValid(leapYear, named, day)) return null;
        j++;
        if (Word(j - 1).Length <= 4 && _words.Is(j, ".") && _words.IsGlued(j)) j++;
        int said = 0;
        if (Word(j).Length == 4 && _words[j].Number is >= 1900 and < 2200 and var written && !_words.Is(j + 1, ":")) (said, j) = (written, SkipYearWord(j + 1));
        else if (Word(j).Length == 2 && _words[j].Number is >= 0 and var brief && 2000 + brief - _today.Year is >= 0 and < 20 && SkipYearWord(j + 1) > j + 1) (said, j) = (2000 + brief, SkipYearWord(j + 1)); // «10 января 27 года»
        else if ((IsNext(Word(j)) || IsThis(Word(j))) && _words.Is(j + 1, "года")) (said, j) = (_today.Year + (IsNext(Word(j)) ? 1 : 0), j + 2);
        i = j;
        return new(day, named, said, true);
    }

    int SkipYearWord(int i) => !_words.Is(i, "года", "год", "г") ? i : _words.Is(i, "г") && _words.Is(i + 1, ".") && _words.IsGlued(i + 1) ? i + 2 : i + 1;

    /// <summary>«С 5 по 10 января», «5–10 января», «с понедельника по среду», «6 и 7 марта», «завтра и послезавтра».</summary>
    Match? ReadDays(int i)
    {
        if (_words.Is(i - 1, "за", "от")) return null; // «табель за 1-15 марта»
        bool isFrom = _words.Is(i, "с", "со");
        // Оба дня названы целиком: «с завтра по пятницу», «28 декабря – 8 января». Но «с 1 апреля по средам» — это повторение.
        if (ReadDay(i) is { Kind: Kind.Day, Rule: null, Last: null } first && (isFrom ? _words.Is(first.To, "по", "до") && Word(first.To + 1) is not [.., 'м'] : first.IsByNumber && IsDash(first.To))
            && ReadDay(isFrom ? first.To : first.To + 1) is { Kind: Kind.Day, Rule: null } last && (isFrom || last.IsByNumber))
        {
            var end = last.Date;
            while (last.Name is not null && end < first.Date) end = end.AddDays(7);
            if (end >= first.Date) return Range(first.Date, end, last.To, Hours(i + 1, first.To + 1));
            // Важен ближайший конец: отпуск мог уже начаться.
            if (first.Date.AddYears(-1) is var before && before <= end) return Range(before, end, last.To);
        }
        if (!isFrom && !_words.Is(i, "в", "во") && ReadDay(i) is { Kind: Kind.Day, Rule: null, Last: null, Week: null, IsDeadline: false } day && _words.Is(day.To, "и") && ReadDay(day.To + 1) is { Kind: Kind.Day, Rule: null } next && next.Date == day.Date.AddDays(1))
            return Range(day.Date, next.Date, next.To) with { Weight = day.Weight };

        int j = isFrom ? i + 1 : i;
        if (ReadDayNumber(ref j, isIn: false, isAfterPreposition: true) is not { HasMonth: false } begin) return null;
        int previous = begin.Day;
        while (!isFrom && _words.Is(j, ",") && _words[j + 1].Number == previous + 1 && _words.Is(j + 2, ",", "и")) (previous, j) = (previous + 1, j + 2); // «19, 20 и 21 октября»
        bool isPair = !isFrom && _words.Is(j, "и"), isDoubt = !isFrom && _words.Is(j, "или");
        if (!(isFrom ? _words.Is(j, "по", "до") : isPair || isDoubt || IsDash(j))) return null;
        bool isLasting = _words.Is(j, "по") && _words.Has(PhraseWords.Lasting);
        j++;
        if (ReadDayNumber(ref j, isIn: false, isAfterPreposition: true) is not { } until || isPair && until.Day != previous + 1) return null;
        // «Отпуск с 5 по 20», «каникулы с 31 по 10»: месяц не назван, но это и не часы.
        bool isBare = !until.IsMarked;
        if (isBare && (!isFrom || Math.Max(begin.Day, until.Day) <= 24 && !isLasting || _words.IsGlued(j) || Counted(j, until.Day, "по") != Bond.None)) return null;
        if (Nearest(until, isBare ? _day : null) is not { } to) return null;
        // «С 28 по 3 января»: первый день — из прошлого месяца.
        var month = new DateTime(to.Year, to.Month, 1).AddMonths(begin.Day > until.Day ? -1 : 0);
        if (isDoubt) return begin.Day < until.Day ? new(Kind.Day, i, j, 6) { Date = month.AddDays(begin.Day - 1), IsByNumber = true, IsKept = true } : null; // «28 или 29 марта»: раньше вернее, а сомнение останется в названии
        return IsValid(month.Year, month.Month, begin.Day) ? Range(month.AddDays(begin.Day - 1), to, SkipInclusive(j)) : null;

        Match Range(DateTime from, DateTime to, int next, Match? other = null) => new(Kind.Day, i, next, 6) { Date = from, Last = to, IsByNumber = true, Other = other };

        // «С 9.10 до 11.10 экзамен завтра»
        Match? Hours(int from, int to)
        {
            Clock? Read(int at) => _words[at].Number is >= 0 and <= 23 and var hour && _words.Is(at + 1, ".") && _words[at + 2] is { Text.Length: 2, Number: >= 0 and <= 59 and var minutes } && !_words.Is(at + 3, ".") ? new(hour * Hour + minutes, Half.Exact) : null;
            return Read(from) is { } start && Read(to) is { } end ? new(Kind.Clock, i, to + 3, 6) { Clock = start, Until = end } : null;
        }
    }
}
