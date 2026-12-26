namespace Island.Core.Phrases;

// Как называют часы и длительность: «в 17:00», «завтра 18.30», «в полшестого», «с 10 до 12», «часов в семь», «на полтора часа».
public sealed partial class EventPhrase
{
    /// <summary>«По мск», «по московскому времени», а рядом с часами и «мск», и «по Москве»: в других местах это прогулка.</summary>
    /// <param name="isAfterClock">Перед этими словами названы часы.</param>
    Match? ReadZone(int i, bool isAfterClock)
    {
        bool isOpen = isAfterClock && _words.Is(i, "(", ",");
        int start = isOpen ? i + 1 : i, j = _words.Is(start, "по") ? start + 1 : start, to;
        bool isBeforeClock = j > start && _words.Is(j + 1, "в", "к", "с") && _words[j + 2].Number >= 0;
        if (_words.Is(j, "мск", "москве", "москва") && (isAfterClock || isBeforeClock || _words.Is(j, "мск") && j > start)) to = j + 1;
        else if (_words.Is(j, "московскому", "московского") && _words.Is(j + 1, "времени")) to = j + 2;
        else return null;
        return new(Kind.Zone, i, isOpen && _words.Is(i, "(") && _words.Is(to, ")") ? to + 1 : to);
    }

    static Half? QualifierOf(string word) => word switch { "утра" or "am" => Half.Morning, "дня" => Half.Day, "вечера" or "pm" => Half.Evening, "ночи" => Half.Night, _ => null };

    bool IsHourWord(int index) => _words.Is(index, "часов", "часа", "час", "часу", "часам", "часами", "ч");

    /// <summary>Пропускает слово «часов» и сокращение с точкой: «18:00 ч.».</summary>
    int SkipHourWord(int i) => !IsHourWord(i) ? i : _words.Is(i, "ч") && _words.Is(i + 1, ".") && _words.IsGlued(i + 1) ? i + 2 : i + 1;

    /// <summary>«Примерно», «где-то», «ближе»: на часах это не сказывается.</summary>
    int SkipSoftener(int i) => _words.Is(i, "ровно", "примерно", "приблизительно", "ближе", "ориентировочно") ? i + 1 : _words.Is(i, "где") && _words.Is(i + 1, "-") && _words.Is(i + 2, "то") ? i + 3 : i;

    // ---- Промежутки ----

    /// <summary>«С 10 до 12», «10:00–11:30», «завтра 10-12», «между 10 и 12», «с утра до обеда».</summary>
    /// <param name="isAfterDay">Перед этими словами назван день.</param>
    Match? ReadHours(int i, bool isAfterDay)
    {
        int j = SkipSoftener(i);
        if (_words.Is(j, "часов") && _words.Is(j + 1, "в", "с")) j++;
        bool isBetween = _words.Is(j, "между"), isFrom = isBetween || _words.Is(j, "с", "со", "от"), isIn = _words.Is(j, "в");
        if (isFrom && _words.Starts(i - 1, "цен", "упал", "вырос", "сниз", "подня", "повыс")) return null; // «поднять цену с 10 до 15»
        if (isFrom || isIn) j++;
        int first = j;
        if (ReadBound(ref j, isEnd: false, isIn) is not { } start) return null;
        bool isDash = IsDash(j), isBy = isFrom && _words.Is(j, "по");
        if (isFrom && _words.Is(j, "и", ",") && _words.Is(j + 1, "до")) j++;
        if (!(isBetween ? _words.Is(j, "и") : isDash || isBy || _words.Is(j, "до"))) return null;
        int second = ++j;
        if (ReadBound(ref j, isEnd: true, isIn: false) is not { } end) return null;

        // «Сдать 20.11 до 17:00» и «каждый день в 9 до 20.03»: через точку записана дата.
        bool IsDate(int at) => _words.Is(at + 1, ".") && ReadDayNumber(ref at, isIn: false) is { HasMonth: true };
        if (IsDate(first) && (!isFrom && !isIn || IsDate(second)) || start.Half == Half.Bare && IsDate(second)) return null;
        if (end.Half == Half.Bare && !IsHourWord(j - 1))
        {
            var bond = Counted(j, end.Minute / Hour, isBy ? "по" : "до");
            if (bond == Bond.Sure || bond != Bond.None && (isBy || !isFrom && !isIn)) return null; // «с 1 по 4 класс», «8-9 класс», «в 9 до 20 марта»
        }
        if (_words.IsWord(j) && _words.IsGlued(j)) return null;

        if (!isFrom && start.Half == Half.Bare && end.Half == Half.Bare)
        {
            // «В 9-15» — это минуты. А числа через чёрточку без «в» — часы, только если рядом сказано, что речь о времени: иначе это страницы или «2-3 человека».
            if (isDash ? AreMinutes(first, second, isIn) || !(isAfterDay || isIn || i == 0 || IsAffair(i - 1)) || start.Minute >= end.Minute || IsHourWord(j - 1) && !isIn : !isIn) return null;
            // «Завтра 2-3 вопроса обсудить»: соседние малые числа — это примерно столько.
            if (isDash && !isIn && end.Minute == start.Minute + Hour && end.Minute <= 7 * Hour && _words.IsWord(j) && !IsAffair(j) && !IsTimeWord(j)) return null;
        }
        // «С 3 до 5 вечера»: слово относится к обоим, если начало не позже конца. А «с 10 до 2 ночи» началось вечером.
        if (end.Half is Half.Morning or Half.Day or Half.Evening or Half.Night)
        {
            if (start.Minute < end.Minute && (start.Half == Half.Bare || start is { Half: Half.Exact or Half.Short, Minute: < 12 * Hour } && end.Half != Half.Morning)) start = start with { Half = end.Half };
            else if (start is { Half: Half.Bare, Minute: >= 6 * Hour and <= 12 * Hour } && end is { Half: Half.Night, Minute: < 6 * Hour }) start = start with { Half = Half.Evening };
        }
        return new(Kind.Clock, i, j, _words.Is(first - 1, "от") ? 1 : 6) { Clock = start, Until = end }; // «для детей от 3 до 7 завтра в 12»
    }

    /// <summary>Край промежутка: 10, 10:30, 11 30, десять, 10 утра, половина шестого, полдень, обед.</summary>
    Clock? ReadBound(ref int i, bool isEnd, bool isIn)
    {
        if (ReadSpecialHour(ref i) is { } special) return Qualify(special, ref i);
        int? edge = Word(i) switch { "утра" => isEnd ? 6 : 9, "обеда" => isEnd ? 12 : 13, "вечера" => 19, "ночи" => 23, _ => null };
        if (edge is { } named)
        {
            i++;
            return new(named * Hour, Half.Exact);
        }
        if (_words.Is(i, "час", "часу", "часа")) return Qualify(new(Hour), ref i, skip: 1);
        int j = i;
        if (_words.Is(j, "пара", "пару", "пары") || ReadNumber(ref j) is not { } hour) return null;
        if (hour > 24)
        {
            if (ReadFourDigits(i, isAfterDay: false) is not { } written) return null;
            i = j;
            return written;
        }
        Clock clock;
        if (ReadMinutes(ref j, hour, isLoose: true, isIn) is { } exact) (clock, i) = (exact, SkipHourWord(j));
        else if (_words[i].Number >= 0 && ReadSpokenMinutes(j, hour, isWritten: true) is var (spoken, next)) (clock, i) = (spoken, next);
        else if (IsHourWord(j) && ReadSpokenMinutes(j + 1, hour, isWritten: false) is var (full, after) && _words.Is(after - 1, "минут", "минуты")) (clock, i) = (full, after); // «с 8 часов 30 минут до 10»
        else (clock, i) = (new(hour * Hour), SkipHourWord(j));
        return Qualify(clock, ref i);
    }

    /// <summary>Учитывает «утра», «дня», «вечера» или «ночи», если они стоят следом.</summary>
    Clock Qualify(Clock clock, ref int i, int skip = 0)
    {
        i += skip;
        if (QualifierOf(Word(i)) is not { } half) return clock;
        i++;
        return clock with { Half = half };
    }

    // ---- Минуты ----

    /// <summary>Минуты ли стоят через чёрточку после часов. «17-00» и «9-45» — всегда, «в 9-15» — после «в», если это не соседний час: «в 17-18 заеду».</summary>
    /// <param name="hour">Где стоят часы.</param>
    bool AreMinutes(int hour, int minutes, bool isIn) =>
        Word(minutes).Length == 2 && _words[minutes].Number is var after and >= 0 and <= 59 && _words[hour].Number is var before and >= 0
        && (after is 0 or > 24 || isIn && (after <= before || after % 5 == 0 && after != before + 1) || after % 5 == 0 && after > before + 4 && !_words.Has(PhraseWords.Long) && Enumerable.Range(0, _words.Count).Any(IsAffair)); // «узи 14-20»: шесть часов оно не длится

    /// <summary>Минуты сразу за часами: 17:00, а после предлога и 17.00, и 17-00, и 17,30.</summary>
    /// <param name="isIn">Перед часами стоит «в»: «в 9-15» — это 9:15, а «9-15» — с девяти до трёх.</param>
    Clock? ReadMinutes(ref int j, int hour, bool isLoose, bool isIn = false)
    {
        string mark = Word(j);
        if (mark != ":" && !(isLoose && mark is "." or "-" or ",")) return null;
        if (!_words.IsGlued(j) || !_words.IsGlued(j + 1) || Word(j + 1).Length != 2 || _words[j + 1].Number is not (>= 0 and <= 59 and var minutes)) return null;
        if (hour > 24 || (hour == 24 && minutes > 0)) return null;
        // 25.12.2026 и 192.168.10.25 — не часы. И «10-12» — скорее промежуток, а не двенадцать минут одиннадцатого.
        if (_words.Is(j + 2, mark) && _words.IsGlued(j + 2) && _words[j + 3].Number >= 0 && _words.IsGlued(j + 3)) return null;
        if (mark == "-" && !AreMinutes(j - 1, j + 1, isIn) || mark == "," && minutes % 5 != 0) return null;
        bool isShort = hour is >= 1 and <= 5 && Word(j - 1).Length == 1;
        j += 2;
        return new(hour * Hour + minutes, isShort ? Half.Short : Half.Exact);
    }

    /// <summary>«В 17 00», «в семь тридцать», «в семнадцать ноль пять», «в 7 часов 30 минут», но не «в 10 25 декабря» и не «в 10 20 коробок».</summary>
    /// <param name="i">Где должны стоять минуты.</param>
    /// <param name="isWritten">Часы записаны цифрами и без слова «часов».</param>
    (Clock Clock, int To)? ReadSpokenMinutes(int i, int hour, bool isWritten)
    {
        if (hour > 24) return null;
        int j = i;
        if (_words.Is(i, "ноль"))
        {
            j = _words.Is(i + 1, "-") ? i + 2 : i + 1;
            int unit = PhraseWords.Number(Word(j)) ?? -1;
            return unit is >= 0 and <= 9 ? (new(hour % 24 * Hour + unit, Half.Exact), j + 1) : null;
        }
        bool isNumber = _words[i].Number >= 0;
        if ((isNumber && Word(i).Length != 2) || ReadNumber(ref j) is not { } minutes || minutes > 59) return null;
        if (_words.Is(j, "минут", "минуты", "минуту", "мин") || !isWritten && _words.Is(j, "м")) j++;
        else
        {
            if (minutes < 10 && !(isNumber && Word(i)[0] == '0')) return null;
            if (minutes != 0 && (_words.Is(j, "числа", "го") || ((IsDash(j) || _words.Is(j, ".", ":", "/")) && _words.IsGlued(j)) || Counted(j, minutes, "") is Bond.Sure or Bond.Likely)) return null;
            if (isNumber && minutes % 5 != 0 && _words.IsWord(j) && !IsTimeWord(j) && QualifierOf(Word(j)) is null) return null;
        }
        bool isShort = hour is >= 1 and <= 5 && Word(i - 1).Length == 1;
        var clock = Qualify(new(hour % 24 * Hour + minutes, !isWritten ? Half.Bare : isShort ? Half.Short : Half.Exact), ref j);
        return (clock, j);
    }

    // ---- Часы ----

    /// <summary>Полдень, полшестого, четверть шестого, без десяти шесть.</summary>
    Clock? ReadSpecialHour(ref int i)
    {
        if (_words.Is(i, "полдень", "полудню", "полудня")) return Take(ref i, 1, new(12 * Hour, Half.Exact));
        if (_words.Is(i, "полночь", "полуночи")) return Take(ref i, 1, new(WholeDay, Half.Exact));
        // «Полпервого» — это половина первого часа, 12:30.
        static Clock Within(int next, int minutes) => new((next == 1 ? 12 : next - 1) * Hour + minutes);
        if (Word(i) is { Length: > 5 } word && word.StartsWith("пол", StringComparison.Ordinal) && HourOf(word[3..]) is { } glued) return Take(ref i, 1, Within(glued, 30));
        if (_words.Is(i, "половине", "половину", "половина", "половины", "пол") && (_words.Is(i + 1, "-") ? i + 2 : i + 1) is var named && (HourOf(Word(named)) ?? (_words[named].Number is >= 1 and <= 12 and var number ? number : null)) is { } half && PhraseWords.PlaceBond(Word(named + 1)) != Bond.Sure) return Take(ref i, named + 1 - i, Within(half, 30)); // но не «пол второго этажа»
        if (_words.Is(i, "четверть", "четверти") && HourOf(Word(i + 1)) is { } quarter) return Take(ref i, 2, Within(quarter, 15));

        int j = i;
        if (ReadNumber(ref j) is { } past and <= 59 && _words.Is(j, "минут", "минуты", "минуту", "мин") && HourOf(Word(j + 1)) is { } next) return Take(ref i, j + 2 - i, Within(next, past));
        if (!_words.Is(i, "без")) return null;
        int before;
        j = i + 2;
        if (_words.Is(i + 1, "четверти")) before = 15;
        else if ((_words[i + 1].Number is >= 1 and < 60 and var written ? written : PhraseWords.Number(Word(i + 1))) is { } said)
        {
            before = said;
            // «Без двадцати пяти семь», но «без двадцати семь» — не без двадцати семи.
            if (said == 20 && PhraseWords.Number(Word(j)) is { } unit and <= 9 && (PhraseWords.Number(Word(j + 1)) is not null || _words.Is(j + 1, "минут", "час"))) (before, j) = (20 + unit, j + 1);
            if (_words.Is(j, "минут", "минуты", "мин")) j++;
        }
        else return null;
        int hour = 1;
        if (_words.Is(j, "час")) j++;
        else if (ReadNumber(ref j) is { } stated and >= 1 and <= 24) hour = stated;
        else return null;
        // Половину суток выбирает названный час: «без четверти восемь» — утром, раз и «в восемь» утром.
        return Take(ref i, j - i, new((hour == 1 ? 13 : hour) * Hour - before, hour == 1 ? Half.Exact : hour == 8 && !_words.Has(PhraseWords.Evening) ? Half.Morning : Half.Bare));

        static Clock Take(ref int i, int count, Clock clock)
        {
            i += count;
            return clock;
        }
        // «Шестого» — шестой час, то есть после пяти.
        static int? HourOf(string word) => word.EndsWith("го", StringComparison.Ordinal) && PhraseWords.Ordinal(word) is { } hour and <= 12 ? hour : null;
    }

    /// <param name="isAfterDay">Перед этими словами назван день.</param>
    Match? ReadClock(int i, bool isAfterDay)
    {
        int j = SkipSoftener(i);
        if (_words.Is(j, "часов", "часа", "часам", "часиков") && _words.Is(j + 1, "в", "к")) j++;
        else if (_words.Is(j, "не") && _words.Is(j + 1, "позже", "позднее", "раньше")) j += 2;
        else if (_words.Is(j, "в") && _words.Is(j + 1, "районе")) j += 2;
        string preposition = Word(j) is "в" or "во" or "к" or "ко" or "на" or "до" or "после" or "около" or "с" or "со" ? Word(j) : j > i ? "в" : "";
        if (preposition == Word(j)) j++;
        if (preposition.Length > 0 && _words.Is(j, "часам", "часов") && _words[j + 1].Number >= 0) j++; // «к часам 7»
        if (preposition == "до" && (_words.Is(i - 1, "он", "она", "они") || _words[i - 1].Number >= 0 && _words.Is(i - 2, "с", "со", "от"))) return null; // «забрать костюм, они до восьми», «поднять цену с 10 до 15»
        int weight = preposition switch { "" or "с" or "со" => 3, "к" or "ко" or "до" => 2, "на" => 1, _ => 4 } + (isAfterDay ? 1 : 0); // сразу за днём называют время самого дела
        Match Done(Clock clock, int to)
        {
            // За часами незнакомое слово: это может оказаться и счёт, «в 1 очередь».
            if (_words.Is(to, "или") && ReadClock(to + 1, isAfterDay: false) is { } other) to = other.To; // «в 13:00 или 13:30»: раньше вернее
            bool isSure = clock.Half != Half.Bare || !_words.IsWord(to) || IsAffair(to) || IsTimeWord(to) || PhraseWords.PlaceBond(Word(to)) == Bond.Maybe;
            return new(Kind.Clock, i, _words.Is(to, "ровно") ? to + 1 : to, isSure ? weight + 1 : weight) { Clock = clock };
        }

        int k = j;
        if (preposition == "в" && _words.Is(j, "это") && (_words.Is(j + 1, "же") ? j + 2 : j + 1) is var moment && _words.Is(moment, "время")) return Done(new((int)_now.TimeOfDay.TotalMinutes, Half.Exact), moment + 1);
        if (ReadSpecialHour(ref k) is { } special)
        {
            var clock = Qualify(special, ref k);
            return Done(clock, k);
        }
        // «В час» — в час дня, но не «в час пик» и не «на час».
        bool isQualified = QualifierOf(Word(j + 1)) is not null; // «в четверг час дня»
        if ((preposition.Length > 0 || isQualified && !_words.Is(i - 1, "за", "через")) && (_words.Is(j, "час", "часу") || _words.Is(j, "часа") && isQualified))
        {
            k = j + 1;
            if (ReadSpokenMinutes(k, 1, isWritten: false) is var (withMinutes, after)) return Done(withMinutes, after);
            var clock = Qualify(new(Hour), ref k);
            return _words.Is(k, "пик", "икс") || (preposition == "на" && clock.Half == Half.Bare) ? null : Done(clock, k);
        }
        if (_words.Is(j, "один", "одну", "одно", "одного", "одна") && !IsHourWord(j + 1)) return null; // «в один конец»
        if (_words.Is(j, "пара", "пару", "пары")) return null; // «в пару мест»

        k = j;
        if (ReadNumber(ref k) is not { } hour) return null;
        bool isLoose = preposition.Length > 0 || isAfterDay || IsLooseTime(j);
        if (ReadMinutes(ref k, hour, isLoose, isIn: preposition is "в" or "во") is { } exact)
        {
            bool isSure = Word(k - 2) == ":";
            k = SkipHourWord(k);
            var clock = Qualify(exact, ref k);
            if (!isSure && Counted(k, clock.Minute % Hour, preposition) == Bond.Sure) return null; // «12.50 евро»
            if (!isSure && preposition is "до" or "на" && exact is { Half: Half.Short } && exact.Minute % 5 != 0) return null; // «обновить python до 3.14»
            return isSure || preposition.Length > 0 || isAfterDay ? Done(clock, k) : Done(clock, k) with { Weight = 1 };
        }
        if (_words.Is(k, ":") && _words.IsGlued(k) && _words.IsGlued(k + 1) && _words[k + 1].Number is >= 0 and var tens)
        {
            // «В 17:3» ещё не дописали, «17:75» — вовсе не время, а «Спартак — Зенит 2:1» — счёт.
            return hour < 24 && tens < 6 && (preposition.Length > 0 || (isAfterDay || i == 0) && Word(j).Length == 2) && Word(k + 1).Length == 1 && k + 2 == _words.Count ? Done(new(hour * Hour + 10 * tens, Half.Exact), k + 2) : null;
        }
        if (preposition is "до" or "на" && _words.Is(k, ".") && _words.IsGlued(k) && _words.IsGlued(k + 1) && _words[k + 1].Number >= 0) return null; // «обновить до 17.4»
        // «В 1700». Но «в 2028» — это год, а «до 1500 рублей» и «в 1205 аудитории» — вовсе не о времени.
        if (hour > 24)
        {
            if (preposition.Length == 0) return ReadFourDigits(j, isAfterDay) is { } clock && Counted(k, hour, "") == Bond.None && !_words.Is(k, "и") ? Done(clock, k) with { Weight = isAfterDay ? 4 : 1 } : null;
            bool isYear = !isAfterDay && _day is null && hour >= _today.Year && hour < _today.Year + 40 && hour % 5 != 0;
            bool isTime = Word(j).Length == 4 && preposition.Length > 0 && hour < 2400 && hour % 100 < 60 && !isYear && Counted(k, hour, preposition) == Bond.None && !_words.Is(k, "году", "год", "года", "г");
            // «Штраф в 1500 оплатить», «подарок до 1500», «фильм о войне в 1941»: без дня рядом это скорее сумма или год.
            return isTime && (isAfterDay || i == 0 || hour % 5 == 0 && (preposition is "в" or "к" && (k == _words.Count || IsTimeWord(k)) || preposition == "на" && k == _words.Count && !_words.Has(PhraseWords.Money))) ? Done(new(hour / 100 * Hour + hour % 100, Half.Exact), k) : null;
        }

        if (preposition is "с" or "со" && _words.Is(k, "по", "до") && _words[k + 1].Number >= 0) return null; // «с 10 по 15 страницу»
        bool hasUnit = IsHourWord(k);
        k = SkipHourWord(k);
        if ((preposition is not ("" or "с" or "со") || !hasUnit && IsSpacedTime(j, isAfterDay)) && ReadSpokenMinutes(k, hour, isWritten: _words[j].Number >= 0 && !hasUnit) is var (whole, to))
            return preposition.Length > 0 || isAfterDay ? Done(whole, to) : Done(whole, to) with { Weight = 1 };

        var bare = Qualify(new(hour * Hour), ref k);
        if (bare.Half != Half.Bare) return preposition.Length == 0 && bare.Half == Half.Day && !hasUnit ? null : Done(bare, k); // «3 дня» без предлога — это длительность
        if (hasUnit) return preposition == "на" || (preposition.Length == 0 && hour < 13) || _words.Is(i - 1, "за", "через", "каждые", "по", "не") ? null : Done(bare, k);
        if (_words.IsWord(k) && _words.IsGlued(k)) return null;

        var bond = Counted(k, hour, preposition);
        if (bond is Bond.Sure or Bond.Likely) return null;
        bool isNumberBefore = _words[i - 1].Number >= 0 && !isAfterDay && !_words.Has(["перенес", "перенос", "сдвин"]); // «фото 10 на 15», «шампунь 2 в 1»
        if (isNumberBefore && (preposition == "на" || hour == 1)) return null;
        // «Позвонить на 8 916 123-45-67»
        if (_words[k].Number >= 0 && Word(k).Length > 2 && preposition is "на" or "") return null;
        if (preposition.Length == 0)
        {
            // «Завтра 17 встреча», «собрание завтра 18», «стоматолог 15»: предлог в спешке пропускают, но «завтра 2 встречи» — это счёт.
            bool isEnd = k == _words.Count, isBig = hour is >= 8 and <= 23;
            if (isAfterDay ? !(IsAffair(k) || _words.Starts(k, PhraseWords.Morning) || isBig && (isEnd || _words.IsWord(k) && bond == Bond.None)) : !isBig || !(i == 0 && IsAffair(k) || (isEnd || bond == Bond.None && _words.IsWord(k) && PhraseWords.UnfinishedMonth(Word(k)) is null) && IsAffair(i - 1) && !_words.Is(i - 1, "рейс", "урок", "поезд", "фильм", "самолет"))) return null;
            return Done(bare, k) with { Weight = isAfterDay ? 2 : 0 }; // «завтра 10 врач в 15:30» — скорее десятый врач
        }
        // «Сдать на 5» и «играть на 2 поля»: после «на» число бывает чем угодно, если рядом нет дня: «на завтра на 12 встречу».
        if (preposition == "на" && _words.IsWord(k) && !IsTimeWord(k) && !IsAffair(k) && (isAfterDay ? hour is >= 2 and <= 4 && Word(k)[^1] is 'и' or 'ы' or 'я' or 'а' : AffairOf(k) is null || Word(k)[^1] is 'и' or 'ы' or 'я')) return null;
        // «Завтра в 8 садик, в 10:30 врач» — это два дела, а «приём в 5 зал» — скорее номер.
        return bond == Bond.Maybe && !isAfterDay && i > 0 && !_words.IsMark(i - 1) ? Done(bare, k) with { Weight = 0 } : Done(bare, k);
    }

    /// <summary>«17.30 тренировка», «стоматолог 15-30»: часы без предлога и без дня. Датой это быть не может, а вот номером дома или ценой — да.</summary>
    bool IsLooseTime(int i) =>
        _words[i].Number is >= 7 and <= 23 && _words.Is(i + 1, ".", "-", ",") && !_words.IsGlued(i) && !_words.Is(i - 1, "дом", "д", ".", "кв", "ул", "улица", "номер", "версия", "версии", "пункт", "статья", "глава", "по", "за", "от", "из", "цена", "размер", "курс", "№")
        // «Курьер Ленина 15-30» — дом и квартира, «кофе 7.50» — цена: через чёрточку часы пишут за самим делом, а через точку это бывают и четверти часа.
        && (i == 0 || IsBeforeTime(i - 1) || _words.Is(i + 1, ".") && _words[i + 2].Number % 15 == 0 && Word(i - 1) is not ([>= 'a' and <= 'z', ..] or "релиз" or "договор" or "артикул" or "п" or "ст" or "упр" or "ауд" or "пин" or "код"))
        && (_words.Is(i + 1, "-") ? AreMinutes(i, i + 2, isIn: false) : ReadDayNumber(ref i, isIn: false) is not { HasMonth: true });

    /// <summary>«Завтра 9 30», «кардиолог 9 20», «19 00 ряд 8»: часы и минуты через пробел. Минуты при этом круглые, а целый ряд чисел — это телефон.</summary>
    bool IsSpacedTime(int i, bool isAfterDay)
    {
        if (_words[i].Number is not (>= 0 and <= 23) || Word(i).Length > 2 || Word(i + 1).Length != 2 || _words[i + 1].Number is not (>= 0 and <= 55 and var minutes) || minutes % 5 != 0) return false;
        bool isRow = _words[i + 2].Number >= 0 && _words[i + 3].Number >= 0 || minutes != 0 && _words[i - 1].Number >= 0;
        return isAfterDay || !isRow && (minutes == 0 || i == 0 || i + 2 == _words.Count || IsBeforeTime(i - 1));
    }

    /// <summary>«Завтра 1200 маникюр», «созвон 1530»: часы без знаков. Суммы и годы не в счёт.</summary>
    Clock? ReadFourDigits(int i, bool isAfterDay)
    {
        if (Word(i).Length != 4 || _words[i].Number is not (< 2400 and var written) || written % 100 > 59 || written % 5 != 0 || _words.Has(PhraseWords.Money)) return null;
        if (!isAfterDay && (Math.Abs(written - _today.Year) <= 15 || !(i == 0 || _words.IsGlued(i) || IsAffair(i - 1)))) return null;
        return new(written / 100 * Hour + written % 100, Half.Exact);
    }

    bool IsBeforeTime(int index) => IsAffair(index) || _words.Is(index, PhraseWords.Timed);

    /// <summary>Дело, названное в начальной форме: «10 врач».</summary>
    bool IsAffair(int index) => AffairOf(index) is var (stem, ending) && Word(index) == stem + ending;

    /// <summary>
    /// Относится ли число к слову после него: «в 5 школе», «до 10 человек», «с 5 друзьями», «к 3 врачам».
    /// </summary>
    /// <param name="index">Где стоит это слово.</param>
    /// <param name="preposition">Что стоит перед числом.</param>
    Bond Counted(int index, int number, string preposition)
    {
        string word = Word(index);
        if (word.Length == 0) return Bond.None;
        if (_words[index].IsQuoted) return Word(index + 1).Length == 1 && _words.IsWord(index + 1) && _words.IsMark(index + 2) ? Bond.Sure : Bond.None; // «в 5 «Б»»
        // «В 15 м…», «в 15 встреч…»: слово ещё набирают.
        if (index == _words.Count - 1 && preposition is "в" or "во" or "к" or "ко" && word != "б" && (word.Length == 1 || s_affairs.Any(affair => word.Length < affair.Stem.Length + affair.Ending.Length && (affair.Stem + affair.Ending).StartsWith(word, StringComparison.Ordinal)))) return Bond.None;
        if (preposition.Length == 0 && PhraseWords.IsNumbered(word) || preposition is "до" or "после" && PhraseWords.IsNumberedOf(word)) return Bond.Sure; // «завтра 12 серия», «до 8 серии»
        if (preposition is "в" or "во" && MonthAt(index) is not null && _words.IsCapitalized(index)) return Bond.None; // «в 5 Марта придёт»
        if (word is "а" or "г" && number <= 11 && ReadDay(index + 1) is not null) return Bond.Sure; // «собрание в 5 а в четверг в 18»
        if (MonthAt(index) is not null) return Bond.Sure;
        if (word == "день") return number % 10 == 1 && number != 11 ? Bond.Sure : Bond.None; // «в 6 день рождения»
        if (PhraseWords.Unit(word) is not null && word != "ч" || PhraseWords.IsMeasure(word)) return Bond.Sure;
        if (word is "-" or "/" or "+" or "%" or "№" or "²") return _words.IsGlued(index) ? Bond.Sure : Bond.None;
        if (word is "б" or "д" or "е" or "ж" || word.Length == 1 && _words.Starts(index + 1, "класс")) return Bond.Sure; // «в 5 б»

        var bond = PhraseWords.PlaceBond(word);
        // «В 10 окна мыть», «в 10 автобусы подадут»: номер стоял бы в единственном числе.
        if (preposition is "в" or "во" && (number % 10 is not (2 or 3 or 4) || number / 10 == 1) && word[^1] is 'ы' or 'и' or 'а' && !word.EndsWith("ии", StringComparison.Ordinal)) bond = Bond.None;
        if (bond is Bond.Maybe or Bond.Likely)
        {
            // «В 10 кабинет 7», «в 14 терминал B»: у места свой номер, и десять — это часы. Но «в 5 подъезд 3 этаж» — два номера подряд.
            // А в «10:40 вагон 7 место 21» свой номер у каждого.
            int next = index;
            while (PhraseWords.PlaceBond(Word(next)) != Bond.None && (_words.Is(next + 1, ".", "№") ? next + 2 : next + 1) is var own && (_words[own].Number >= 0 || Word(own) is [>= 'a' and <= 'z'])) next = own + 1;
            if (next > index && PhraseWords.PlaceBond(Word(next)) == Bond.None && !_words.Is(next, "квартира", "комната", "палата")) return Bond.None;
        }
        if (bond != Bond.None) return bond;

        bool Ends(params ReadOnlySpan<string> endings)
        {
            foreach (string ending in endings)
                if (word.Length > ending.Length + 2 && word.EndsWith(ending, StringComparison.Ordinal)) return true;
            return false;
        }
        bool isInside = preposition is "в" or "во" or "к" or "ко";
        if (isInside && Ends("ах", "ях") || preposition is "к" or "ко" && Ends("ам", "ям") || preposition is "с" or "со" && Ends("ами", "ями", "ьми")) return Bond.Sure;
        if (_words.IsCapitalized(index) || !PhraseWords.IsCounted(word, number, isInside)) return Bond.None; // «в 11 Петров»
        return word == "человек" && isInside ? Bond.Maybe : Bond.Sure;
    }

    /// <summary>Слово, которое может идти сразу после часов: «на 5 завтра».</summary>
    bool IsTimeWord(int index) => ReadDay(index) is not null || ReadPart(index, isAfterDay: false) is not null || ReadLead(index, hasClock: false) is not null || _words.Is(index, "и", "с", "со", "в", "на", "к", "у", "до", "за", "без");

    // ---- Длительность и части дня ----

    /// <summary>«На час», «на 3 дня», «весь день», а рядом с часами и просто «2 часа».</summary>
    /// <param name="before">То, что названо перед самыми этими словами.</param>
    Match? ReadLength(int i, Match? before)
    {
        int j = _words.Is(i, "на") ? i + 1 : i;
        if (_words.Is(j, "весь", "целый") && _words.Is(j + 1, "день")) return new(Kind.Length, i, j + 2, 1) { Days = 1 };
        if (_words.Is(i, "в") && _words.Is(i + 1, "течение") && _words.Is(i + 2, "дня")) return new(Kind.Length, i, i + 3) { Days = 1 };
        // «Отель на 2 ночи»
        int night = j;
        if (j > i && _words.Has(PhraseWords.Lodging) && ReadNumber(ref night) is { } nights and > 0 and < 100 && _words.Is(night, "ночь", "ночи", "ночей")) return new(Kind.Length, i, night + 1, 1) { Days = nights, IsKept = true };

        // «Часа на полтора», «часа три», «минут двадцать»: число после единицы — это примерно столько.
        if (_words.Is(i, "часа", "часов", "часиков", "минут") && !_words.Starts(i - 1, "опозд", "задерж"))
        {
            int about = _words.Is(i + 1, "на") ? i + 2 : i + 1;
            double? several = _words.Is(about, "полтора") ? 1.5 : null;
            if (several is null && ReadNumber(ref about) is { } whole) several = whole;
            else about++;
            if (several is > 0 and <= 300 && PhraseWords.Unit(Word(about)) is null && !_words.Is(about, ":", ".")) return new(Kind.Length, i, about) { Minutes = (int)(several * (_words.Is(i, "минут") ? 1 : Hour)) };
        }

        bool isNamed = _words.Is(i, "на", "длительностью", "продолжительностью", "длиной", "длительность", "продолжительность", "длится", "продлится");
        if (ReadAmount(isNamed ? i + 1 : i) is not { Months: 0 } amount || QualifierOf(Word(amount.To)) is not null) return null;
        amount = amount with { Minutes = amount.Minutes % WholeDay, Days = amount.Days + amount.Minutes / WholeDay }; // «на сутки»
        if (!isNamed)
        {
            // Без предлога — только часы и минуты с числом: «тренировка 2 часа», но не «заплатить за 2 часа», не «не есть 8 часов» и не «классный час».
            if (_words.Is(i - 1, "на", "за", "через", "каждые", "по", "до", "после", "около", "в", "раз", "с", "из", "не") || _words.Is(i - 2, "не") || _words.Is(amount.To, "до", "назад")) return null;
            // «Отпуск 2 недели с 15 марта», «с 15 марта 2 недели»
            if (_words.Is(i, "сутки") && (before is { Kind: Kind.Day } || _words.Is(i + 1, "с"))) return new(Kind.Length, i, i + 1) { Days = 1 };
            if (amount.Days > 0) return amount.Minutes == 0 && (_words.Starts(i - 1, PhraseWords.Lasting) || _words.Is(amount.To, "с", "со") && ReadDay(amount.To) is not null || before is { Kind: Kind.Rule } or { Kind: Kind.Day, Last: null } && (before.Kind == Kind.Rule || _words.Is(before.From, "с", "со"))) ? new(Kind.Length, i, amount.To, 1) { Days = amount.Days } : null;
            if (amount.To == i + 1 && !_words.Is(i, "полчаса")) return null;
            // «Завтра 10ч врач», «14 часов ногти»: если других часов нет, это они и есть.
            bool isHour = amount.Minutes % Hour == 0 && amount.Minutes / Hour is >= 8 and <= 23 && amount.To == i + 2 && (_words.Is(i + 1, "ч") || i == 0 || before is { Kind: Kind.Day or Kind.Rule });
            return new(Kind.Length, i, amount.To) { Minutes = amount.Minutes, Other = isHour ? new(Kind.Clock, i, amount.To) { Clock = new(amount.Minutes) } : null };
        }
        if (_words.Is(amount.To, "раньше", "позже", "позднее", "больше", "меньше", "дольше") || _words.Starts(i - 1, "муж") || _words.Starts(amount.To, "рожд")) return null; // «муж на час», «на 2 дня рождения»
        if (amount.Days > 0 && _words.Has(PhraseWords.Purchases)) return null; // продукты на неделю
        return new(Kind.Length, i, amount.To, 1) { Minutes = amount.Minutes, Days = amount.Days };
    }

    /// <summary>«Утром», «после обеда»: само по себе это время, а рядом с часами говорит только, о какой половине дня речь.</summary>
    /// <param name="isAfterDay">«На пятницу вечер»: сразу после дня предлог бывает и не нужен.</param>
    Match? ReadPart(int i, bool isAfterDay)
    {
        Match Part(int to, int hour, Half half, int weight = 0) => new(Kind.Part, i, to, weight) { Clock = new(hour * Hour, half) };
        int j = _words.Is(i, "рано", "поздно", "ближе", "ранним", "поздним") ? i + 1 : i;
        bool isEarly = j > i && _words.Is(i, "рано", "ранним"), isLate = j > i && _words.Is(i, "поздно", "поздним");
        int morning = _words.Is(j + 1, "самого") ? j + 2 : j + 1;
        if (_words.Is(j, "с", "со") && _words.Is(morning, "утра", "утречка", "утреца")) return _words.Is(morning + 1, "пораньше") ? Part(morning + 2, 7, Half.Morning) : Part(morning + 1, isEarly ? 7 : 9, Half.Morning);
        if (_words.Is(j, "в") && _words.Is(j + 1, "обед")) return Part(j + 2, 13, Half.Day);
        if (_words.Is(j, "до") && _words.Is(j + 1, "обеда")) return Part(j + 2, 12, Half.Day);
        if (_words.Is(j, "до") && _words.Is(j + 1, "вечера")) return Part(j + 2, 18, Half.Evening);
        if (_words.Is(j, "после") && _words.Is(j + 1, "обеда")) return Part(j + 2, 15, Half.Day);
        if (_words.Is(j, "в", "во") && _words.Is(j + 1, "второй", "первой") && _words.Is(j + 2, "половине") && _words.Is(j + 3, "дня")) return _words.Is(j + 1, "первой") ? Part(j + 4, 9, Half.Morning) : Part(j + 4, 15, Half.Day);
        // «Купить торт на вечер завтра в 12»: рядом с часами это говорит не когда, а зачем.
        const int purpose = -1;
        if (_words.Is(j, "к") && _words.Is(j + 1, "утру")) return Part(j + 2, 9, Half.Morning, purpose);
        // «После работы заехать за продуктами»: часы угаданы, поэтому сами слова остаются в названии.
        if (_words.Is(j, "до", "перед") && _words.Is(j + 1, "работы", "работой")) return Part(j + 2, 8, Half.Morning, purpose) with { IsKept = true };
        if (_words.Is(j, "после") && _words.Is(j + 1, "работы")) return Part(j + 2, 19, Half.Day, purpose) with { IsKept = true };
        if (_words.Is(j, "перед") && _words.Is(j + 1, "сном")) return Part(j + 2, 22, Half.Evening, purpose) with { IsKept = true };
        if (_words.Is(j, "к", "на") && _words.Is(j + 1, "обед", "обеду")) return Part(j + 2, 13, Half.Day, purpose);
        if (_words.Is(j, "к", "под", "на") && _words.Is(j + 1, "вечер", "вечеру")) return Part(j + 2, 19, Half.Evening, purpose);
        return Word(j) switch
        {
            "утром" or "утречком" => Part(j + 1, isEarly ? 7 : 9, Half.Morning),
            "днем" when !_words.Is(j - 1, "с", "со") && !_words.Is(j + 1, "рождения", "рожденья", "победы", "города", "защитника", "святого") => Part(j + 1, 14, Half.Day),
            "вечером" or "вечерком" => Part(j + 1, isLate ? 22 : 19, Half.Evening),
            "ночью" => Part(j + 1, 23, Half.Night),
            "утро" when isAfterDay && !_words.IsWord(j + 1) => Part(j + 1, 9, Half.Morning),
            "вечер" when isAfterDay && !_words.IsWord(j + 1) => Part(j + 1, 19, Half.Evening),
            _ => null,
        };
    }
}
