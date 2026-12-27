namespace Island.Core.Tests;

public class NotificationHistoryTests
{
    const string Telegram = "https://web.telegram.org/";
    static readonly DateTime s_now = new(2026, 12, 25, 21, 0, 0, DateTimeKind.Utc);

    readonly NotificationHistory _history = new();

    static AppNotification Item(string title, double minutesAgo, string text = "текст", string app = "Edge", string link = "", uint id = 1, Picture? face = null) =>
        new(id, app, title, text, s_now.AddMinutes(-minutesAgo), null, app, link, face);

    static Picture Dot(byte shade) => new([shade, shade, shade, 255], 1);

    string Titles => string.Join(' ', _history.Items.Select(item => item.Title));

    [Fact]
    public void Remembers_what_Windows_has_already_forgotten()
    {
        Assert.True(_history.Merge([Item("бро", 10)], s_now));
        Assert.True(_history.Merge([Item("мама", 5)], s_now)); // первое прочли, и мессенджер его убрал
        Assert.Equal("мама бро", Titles);
        Assert.False(_history.Merge([Item("мама", 5)], s_now));
        Assert.False(_history.Merge([], s_now));
        Assert.True(_history.Remove(Item("бро", 10, id: 0))); // так выглядит прочитанное из файла
        Assert.Equal("мама", Titles);
    }

    [Theory]
    [InlineData("бро", "привет", true)]
    [InlineData("бро", "привет web.telegram.org", true)] // подпись сайта в окошке стоит отдельно
    [InlineData("бро", "приветище", false)]
    [InlineData("бро", "другое", false)]
    [InlineData("мама", "привет", false)]
    public void Is_told_apart_by_what_the_Windows_popup_says(string title, string text, bool isIt) =>
        Assert.Equal(isIt, Item(title, 0, text).Says("бро", "привет"));

    [Fact]
    public void What_was_read_from_a_popup_is_kept_once_and_survives_a_restart()
    {
        var read = Item("Совет", 0, "Попробуйте новое", app: "", id: uint.MaxValue - 1);
        Assert.True(_history.Merge([read], s_now));
        Assert.False(_history.Merge([read], s_now));
        Assert.True(_history.Merge([read with { Id = uint.MaxValue - 2, Time = s_now.AddSeconds(20) }], s_now.AddSeconds(20))); // то же окошко прочли ещё раз
        Assert.Equal("Совет", Titles);
        Assert.Equal("Совет", NotificationHistory.Read(_history.Write())!.Items.Single().Title);
    }

    [Fact]
    public void Popup_with_a_picture_only_is_known_by_its_title() => Assert.True(Item("бро", 0, "Фотография").Says("бро", ""));

    [Fact]
    public void Learns_the_site_later_and_does_not_forget_it()
    {
        _history.Merge([Item("бро", 1) with { IsReady = false }], s_now);
        Assert.True(_history.Merge([Item("бро", 1, link: Telegram)], s_now));
        Assert.False(_history.Merge([Item("бро", 1) with { IsReady = false }], s_now)); // список прочитан заново, и сайт в нём ещё не известен
        Assert.Equal(Telegram, _history.Items[0].Link);
    }

    [Fact]
    public void Same_words_from_namesakes_are_two_messages()
    {
        const string site = "https://web.whatsapp.com/", chat = "n#https://web.whatsapp.com#";
        _history.Merge([Item("Саша", 1.2, "Привет", link: site, id: 1) with { Chat = chat + "u1" }, Item("Саша", 1, "Привет", link: site, id: 2) with { Chat = chat + "u2" }], s_now);
        Assert.Equal(2, _history.Items.Count);
        _history.Merge([Item("Саша", 0.8, "Привет", link: site, id: 3) with { Chat = chat + "u2" }], s_now); // а это уже повтор
        Assert.Equal([3u, 1u], _history.Items.Select(item => item.Id));
    }

    [Fact]
    public void Namesake_is_not_lost_while_the_chat_is_unknown()
    {
        const string site = "https://web.whatsapp.com/", chat = "n#https://web.whatsapp.com#";
        _history.Merge([Item("Саша", 1.2, "Привет", link: site, id: 1) with { Chat = chat + "u1" }], s_now); // мессенджер его уже убрал
        var second = Item("Саша", 1, "Привет", link: site, id: 2);
        _history.Merge([second], s_now); // чей это чат, помощник ещё не ответил
        Assert.Equal(2, _history.Items.Count);
        _history.Merge([second with { Chat = chat + "u2" }], s_now);
        Assert.Equal([2u, 1u], _history.Items.Select(item => item.Id));

        _history.Merge([Item("Саша", 0.8, "Привет", link: site, id: 3)], s_now);
        _history.Merge([Item("Саша", 0.8, "Привет", link: site, id: 3) with { Chat = chat + "u2" }], s_now); // а этот оказался повтором
        Assert.Equal([3u, 1u], _history.Items.Select(item => item.Id));
    }

    [Fact]
    public void Remembers_where_the_click_leads()
    {
        const string chat = Telegram + "k/#111";
        _history.Merge([Item("бро", 1, link: Telegram)], s_now);
        Assert.True(_history.Merge([Item("бро", 1, link: Telegram) with { Chat = chat, Profile = "Profile 1" }], s_now));
        Assert.False(_history.Merge([Item("бро", 1, link: Telegram)], s_now)); // мессенджер его уже убрал
        var again = NotificationHistory.Read(_history.Write())!.Items[0];
        Assert.Equal((chat, "Profile 1"), (again.Chat, again.Profile));
        Assert.True(_history.Settle(Item("бро", 1, link: Telegram) with { Chat = "" })); // догадка не подтвердилась
        Assert.Equal("", _history.Items[0].Chat);
    }

    [Fact]
    public void Reads_the_file_of_the_previous_version() // в нём чатов ещё не было
    {
        using var memory = new MemoryStream();
        using (var writer = new BinaryWriter(memory))
        {
            writer.Write(2);
            writer.Write(1);
            writer.Write(1);
            writer.Write([(byte)7, 7, 7, 255]);
            writer.Write(1);
            writer.Write(s_now.Ticks);
            foreach (string text in (string[])["Edge", "бро", "привет", "Edge", Telegram]) writer.Write(text);
            writer.Write(0);
        }
        var its = Assert.Single(NotificationHistory.Read(memory.ToArray())!.Items);
        Assert.Equal(("бро", "привет", Telegram, "", true), (its.Title, its.Text, its.Link, its.Chat, its.Face!.IsSame(Dot(7))));
    }

    [Fact]
    public void Icons_are_not_kept() // их пятьдесят, а нужны они, только пока историю смотрят
    {
        _history.Merge([Item("бро", 1) with { Icon = new([1, 1, 1, 255], 1) }], s_now);
        Assert.Null(_history.Items[0].Icon);
    }

    [Fact]
    public void Messages_that_came_at_once_are_different()
    {
        _history.Merge([Item("бро", 1, "ты где?", id: 6), Item("бро", 1, "привет", id: 5)], s_now);
        Assert.Equal(2, _history.Items.Count);
        var again = NotificationHistory.Read(_history.Write())!;
        again.Merge([Item("бро", 1, "ты где?", id: 6), Item("бро", 1, "привет", id: 5)], s_now);
        Assert.Equal([5u, 6u], again.Items.Select(item => item.Id).Order());

        again = NotificationHistory.Read(_history.Write())!;
        again.Merge([Item("бро", 1, "привет", id: 5)], s_now); // у Windows осталось только одно из них
        Assert.Equal(["привет", "ты где?"], again.Items.Select(item => item.Text).Order());
        Assert.True(again.Remove(again.Items.First(item => item.Text == "ты где?")));
        Assert.Equal("привет", Assert.Single(again.Items).Text);
    }

    [Fact]
    public void Face_comes_later_and_is_not_forgotten()
    {
        var (face, other) = (Dot(1), Dot(2));
        _history.Merge([Item("бро", 1)], s_now);
        Assert.True(_history.Merge([Item("бро", 1, face: face)], s_now));
        Assert.False(_history.Merge([Item("бро", 1, face: face)], s_now));
        Assert.Same(face, _history.Items[0].Face);

        // После перезапуска Windows ещё держит сообщение у себя, но файл с фотографией браузер уже стёр.
        var again = NotificationHistory.Read(_history.Write())!;
        Assert.True(again.Merge([Item("бро", 1, id: 9)], s_now));
        Assert.Equal((9u, face), (again.Items[0].Id, again.Items[0].Face! with { Pixels = face.Pixels }));
        Assert.Equal(face.Pixels, again.Items[0].Face!.Pixels);
        Assert.True(again.Merge([Item("бро", 1, id: 9, face: other)], s_now)); // узнанное точно важнее прежнего
        Assert.Same(other, again.Items[0].Face);
    }

    [Fact]
    public void One_person_has_one_picture_however_much_they_write()
    {
        for (int i = 0; i < 40; i++) _history.Merge([Item($"№{i % 25}", 60 - i, $"{i}", id: (uint)i + 1, face: Dot((byte)(i % 25)))], s_now); // двадцать пять человек
        Picture[] faces = [.. _history.Items.Select(item => item.Face).OfType<Picture>().Distinct(ReferenceEqualityComparer.Instance).Cast<Picture>()];
        Assert.Equal(NotificationHistory.MaxFaces, faces.Length);
        Assert.Equal(faces.Length, faces.Select(face => face.Pixels[0]).Distinct().Count());
        Assert.NotNull(_history.Items[0].Face);
        Assert.Null(_history.Items[^1].Face); // у самых старых остаётся значок программы

        var again = NotificationHistory.Read(_history.Write())!;
        Assert.Equal(_history.Items.Select(item => item.Face?.Pixels[0]), again.Items.Select(item => item.Face?.Pixels[0]));
        Assert.Equal(NotificationHistory.MaxFaces, again.Items.Select(item => item.Face).OfType<Picture>().Distinct(ReferenceEqualityComparer.Instance).Count());
    }

    [Fact]
    public void Sender_is_recalled_from_a_recent_message()
    {
        var face = Dot(1);
        _history.Merge([Item("бро", 5, "раз", link: Telegram, face: face), Item("мама", 4, "два"), Item("друг", 4, "два", app: "Discord", face: face), Item("", 3, link: Telegram)], s_now);
        Assert.Equal((Telegram, face), (_history.Recall(Item("бро", 0, "три"))!.Link, _history.Recall(Item("бро", 0, "три"))!.Face));
        Assert.Same(face, _history.Recall(Item("друг", 0, app: "Discord"))!.Face); // у программы сайта нет
        Assert.Null(_history.Recall(Item("мама", 0, "три")));                      // кто она, не узнали и тогда
        Assert.Null(_history.Recall(Item("бро", 0, "три", app: "Почта")));
        Assert.Null(_history.Recall(Item("бро", -20, "через двадцать минут")));
        Assert.Null(_history.Recall(Item("", 0)));                                 // без заголовка пишет кто угодно
        Assert.Null(_history.Recall(Item("бро", 0, "три", link: "https://web.whatsapp.com/"))); // тёзка с другого сайта
    }

    [Fact]
    public void Message_remembers_its_own_face_and_not_that_of_a_namesake()
    {
        var (first, second) = (Dot(1), Dot(2)); // в одной группе пишут двое, и картинка у каждого сообщения своя
        _history.Merge([Item("Группа", 8, "раз", id: 1, face: first), Item("Группа", 3, "два", id: 2, face: second)], s_now);
        var again = NotificationHistory.Read(_history.Write())!;
        Assert.Equal(first.Pixels, again.Recall(Item("Группа", 8, "раз", id: 1))!.Face!.Pixels); // остров перезапустили
        Assert.Equal(second.Pixels, again.Recall(Item("Группа", 1, "три", id: 3))!.Face!.Pixels);
    }

    [Fact]
    public void Guess_is_forgotten_when_the_truth_is_known()
    {
        var face = Dot(1);
        _history.Merge([Item("Группа", 1, "два", id: 2, link: Telegram, face: face)], s_now); // чьё-то лицо по памяти
        Assert.True(_history.Settle(Item("Группа", 1, "два", id: 2, link: Telegram)));          // а у этого сообщения картинки нет
        Assert.Null(_history.Items[0].Face);
        Assert.False(_history.Merge([Item("Группа", 1, "два", id: 2, link: Telegram)], s_now));
        Assert.Null(_history.Items[0].Face);
        Assert.False(_history.Settle(Item("Группа", 1, "два", id: 2, link: Telegram)));
        Assert.False(_history.Settle(Item("кто-то ещё", 1)));
    }

    [Fact]
    public void Knows_who_goes_on_writing()
    {
        Assert.True(NotificationHistory.IsSameChat(Item("бро", 1, link: Telegram), Item("бро", 0, "ещё", id: 2)));
        Assert.False(NotificationHistory.IsSameChat(Item("бро", 1), Item("мама", 0)));
        Assert.False(NotificationHistory.IsSameChat(Item("бро", 1), Item("бро", 0, app: "Почта")));
        Assert.False(NotificationHistory.IsSameChat(Item("бро", 1, link: Telegram), Item("бро", 0, link: "https://web.whatsapp.com/")));
        Assert.False(NotificationHistory.IsSameChat(Item("", 1), Item("", 0))); // без заголовка приходит что угодно
    }

    [Fact]
    public void One_message_that_the_program_repeats_stays_one()
    {
        _history.Merge([Item("Загрузка", 3, "файл.zip")], s_now);
        _history.Merge([Item("Загрузка", 2.5, "файл.zip", id: 2)], s_now);
        Assert.Equal(2u, Assert.Single(_history.Items).Id); // последний из повторов
        for (int i = 0; i < 3; i++) _history.Merge([Item("Загрузка", 2.5, "файл.zip", id: 2), Item("Загрузка", 3, "файл.zip")], s_now); // Windows держит у себя оба
        Assert.Equal(2u, Assert.Single(_history.Items).Id);
        _history.Merge([Item("Загрузка", 1, "файл.zip", id: 3)], s_now); // а через полторы минуты это уже новое
        Assert.Equal(2, _history.Items.Count);
        _history.Merge([Item("Загрузка", 0.9, "другой.zip", id: 4)], s_now);
        Assert.Equal(3, _history.Items.Count);
    }

    [Fact]
    public void Same_input_twice_changes_nothing()
    {
        AppNotification[] three = [Item("Загрузка", 1, "файл.zip", id: 3), Item("Загрузка", 1 + 50 / 60.0, "файл.zip", id: 2), Item("Загрузка", 1 + 100 / 60.0, "файл.zip", id: 1)];
        for (int i = 1; i <= 3; i++) _history.Merge(three[^i..], s_now); // пришли одно за другим, и Windows держит все
        string after = string.Join(' ', _history.Items.Select(item => item.Id));
        Assert.False(_history.Merge(three, s_now));
        Assert.False(_history.Merge(three.Reverse(), s_now));
        Assert.Equal(after, string.Join(' ', _history.Items.Select(item => item.Id)));
    }

    [Fact]
    public void Keeps_the_last_fifty_of_one_week()
    {
        for (int i = 0; i < 60; i++) _history.Merge([Item($"№{i}", 100 - i, $"{i}")], s_now);
        Assert.Equal(NotificationHistory.Capacity, _history.Items.Count);
        Assert.Equal("№59", _history.Items[0].Title);
        Assert.Equal("№10", _history.Items[^1].Title);
        Assert.True(_history.Merge([], s_now.AddDays(7).AddMinutes(-60))); // тем, что пришли раньше часа назад, больше недели
        Assert.Equal("№40", _history.Items[^1].Title);
        _history.Merge([], s_now.AddDays(8));
        Assert.Empty(_history.Items);
    }

    [Fact]
    public void Survives_a_restart()
    {
        _history.Merge([Item("бро", 3, "231", link: Telegram), Item("бро", 2, "ку"), Item("Почта", 1, new string('я', 5000))], s_now);
        var again = NotificationHistory.Read(_history.Write())!;
        Assert.Equal(["Почта", "бро", "бро"], again.Items.Select(item => item.Title));
        Assert.Equal(2000, again.Items[0].Text.Length);
        Assert.Equal((0u, "Edge", "231", Telegram, s_now.AddMinutes(-3)), (again.Items[2].Id, again.Items[2].AppId, again.Items[2].Text, again.Items[2].Link, again.Items[2].Time));

        Assert.True(again.Merge([Item("бро", 2, "ку", id: 55)], s_now)); // Windows всё ещё держит его у себя
        Assert.Equal(55u, again.Items[1].Id);
        Assert.Equal(3, again.Items.Count);
        Assert.Empty(NotificationHistory.Read(new NotificationHistory().Write())!.Items);
    }

    [Fact]
    public void Damaged_file_is_not_a_problem()
    {
        _history.Merge([Item("бро", 3, link: Telegram, face: Dot(1)), Item("мама", 2, face: Dot(2))], s_now);
        byte[] good = _history.Write();
        for (int length = 0; length < good.Length; length++) Assert.Null(NotificationHistory.Read(good[..length]));
        var random = new Random(1);
        for (int i = 0; i < 2000; i++)
        {
            byte[] bad = [.. good];
            bad[random.Next(bad.Length)] = (byte)random.Next(256);
            NotificationHistory.Read(bad); // не падает
        }
    }
}
