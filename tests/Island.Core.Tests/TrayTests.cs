using System.Buffers.Binary;
using System.Text;
using Island.Core.Dock;

namespace Island.Core.Tests;

public class TrayTests
{
    const uint Callback = 1, Icon = 2, Tip = 4, State = 8, Info = 0x10, ByGuid = 0x20, ShowTip = 0x80;
    static readonly Guid s_guid = new("00112233-4455-6677-8899-aabbccddeeff");

    readonly TrayList _list = new();
    bool _isChanged;

    /// <summary>Тело WM_COPYDATA, каким его присылает Windows: восемь байт и NOTIFYICONDATA с 32-битными дескрипторами.</summary>
    static byte[] Body(TrayCommand command, uint flags = 0, uint window = 0x50, uint id = 7, string tip = "", uint callback = 0x8001, uint state = 0, uint version = 0, Guid guid = default, int size = 956, uint signature = 0x34753423)
    {
        var body = new byte[1484];
        void Put(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(at), value);
        Put(0, signature);
        Put(4, (uint)command);
        Put(8, (uint)size);
        Put(12, window);
        Put(16, id);
        Put(20, flags);
        Put(24, callback);
        Put(28, 0x1234);
        Encoding.Unicode.GetBytes(tip, body.AsSpan(32));
        Put(288, state);
        Put(292, 1);
        Put(808, version);
        guid.TryWriteBytes(body.AsSpan(944));
        return body;
    }

    static TrayNote Note(TrayCommand command, uint flags = 0, uint window = 0x50, uint id = 7, string tip = "", uint state = 0, uint version = 0, Guid guid = default) =>
        TrayNote.Read(Body(command, flags, window, id, tip, state: state, version: version, guid: guid))!.Value;

    bool Apply(TrayNote note, Picture? icon = null) => _list.Apply(note, icon, out _isChanged);

    static Picture Dot(byte shade) => new([shade, shade, shade, 255], 1);

    [Fact]
    public void Message_is_read()
    {
        var note = Note(TrayCommand.Add, Callback | Icon | Tip | ByGuid, tip: "Телеграм", guid: s_guid);
        Assert.Equal(new TrayKey(0x50, 7, s_guid), note.Key);
        Assert.Equal((TrayCommand.Add, 0x8001u, (nint)0x1234, "Телеграм"), (note.Command, note.Callback, note.Icon, note.Tip));
        Assert.Equal(4u, Note(TrayCommand.SetVersion, version: 4).Version);
        Assert.Equal(default, Note(TrayCommand.Add, guid: s_guid).Key.Guid); // без флага там может лежать что угодно
        Assert.Equal(new string('я', 128), Note(TrayCommand.Add, Tip, tip: new string('я', 128)).Tip); // нуля в конце нет
    }

    [Fact]
    public void Old_structure_is_shorter()
    {
        string tip = new('x', 100);
        Assert.Equal(64, TrayNote.Read(Body(TrayCommand.Add, Tip, tip: tip, size: 152))!.Value.Tip.Length);
        Assert.Equal(100, TrayNote.Read(Body(TrayCommand.Add, Tip, tip: tip, size: 936))!.Value.Tip.Length);
        Assert.Equal(default, TrayNote.Read(Body(TrayCommand.Add, ByGuid, guid: s_guid, size: 936))!.Value.Key.Guid);
        Assert.Equal(s_guid, TrayNote.Read(Body(TrayCommand.Add, ByGuid, guid: s_guid, size: 952))!.Value.Key.Guid);
        Assert.Equal(0u, TrayNote.Read(Body(TrayCommand.SetVersion, version: 4, size: 152))!.Value.Version);
    }

    [Fact]
    public void Foreign_and_broken_messages_are_refused()
    {
        Assert.Null(TrayNote.Read([]));
        Assert.Null(TrayNote.Read(Body(TrayCommand.Add, signature: 1)));
        Assert.Null(TrayNote.Read(Body((TrayCommand)5)));
        Assert.Null(TrayNote.Read(Body(TrayCommand.Add, size: 10)));
        var body = Body(TrayCommand.Add, Callback | Icon | Tip | State | ByGuid, tip: "подсказка", size: int.MaxValue);
        for (int length = 0; length < body.Length; length++) TrayNote.Read(body.AsSpan(0, length)); // обрезанное где угодно не роняет разбор
        Assert.Equal((nint)(-1), Note(TrayCommand.Add, window: uint.MaxValue).Key.Window);
    }

    [Fact]
    public void Question_about_place_is_read()
    {
        var body = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(body, 0x34753423);
        (body[4], body[8], body[16], body[20]) = (2, 32, 0x50, 7);
        Assert.Equal(new TrayQuestion(new(0x50, 7, default), true), TrayQuestion.Read(body));
        body[4] = 1;
        Assert.False(TrayQuestion.Read(body)!.Value.IsAboutSize);
        body[4] = 3;
        Assert.Null(TrayQuestion.Read(body));
        Assert.Null(TrayQuestion.Read(body.AsSpan(0, 39)));
    }

    [Fact]
    public void Only_named_fields_change()
    {
        Assert.True(Apply(Note(TrayCommand.Add, Callback | Icon | Tip, tip: "Один"), Dot(1)));
        Assert.True(_isChanged);
        Assert.True(Apply(Note(TrayCommand.Modify, Tip, tip: "Два")));
        var item = Assert.Single(_list.Visible);
        Assert.Equal(("Два", 0x8001u, (byte)1), (item.Tip, item.Callback, item.Icon!.Pixels[0]));
        Apply(Note(TrayCommand.Modify, Icon), null);
        Assert.Null(_list.Visible[0].Icon);
        Apply(Note(TrayCommand.Modify, Info));
        Assert.False(_isChanged);
    }

    [Fact]
    public void Repeated_picture_is_not_a_change()
    {
        Apply(Note(TrayCommand.Add, Icon | Tip, tip: "Один"), Dot(1));
        Apply(Note(TrayCommand.Modify, Icon | Tip, tip: "Один"), Dot(1));
        Assert.False(_isChanged);
        Apply(Note(TrayCommand.Modify, Icon), Dot(2));
        Assert.True(_isChanged);
    }

    [Fact]
    public void Unknown_icon_is_neither_changed_nor_removed()
    {
        Assert.False(Apply(Note(TrayCommand.Modify, Tip, tip: "Один")));
        Assert.False(Apply(Note(TrayCommand.Delete)));
        Assert.False(_isChanged);
        Assert.Empty(_list.Visible);
    }

    /// <summary>Программа добавила значок до острова и по его просьбе не повторила, а теперь меняет его. Проводник такой знает.</summary>
    [Fact]
    public void Icon_added_before_us_is_adopted()
    {
        Assert.False(_list.Adopt(Note(TrayCommand.Modify, Icon | Tip, tip: "Как с ней говорить, неизвестно"), Dot(1)));
        Assert.False(_list.Adopt(Note(TrayCommand.Modify, Callback | Tip, tip: "Картинки нет"), null));
        Assert.False(_list.Adopt(Note(TrayCommand.Delete, Callback | Icon), Dot(1)));
        Assert.Empty(_list.Visible);

        Assert.True(_list.Adopt(Note(TrayCommand.Modify, Callback | Icon | Tip, tip: "Старый"), Dot(1)));
        var item = Assert.Single(_list.Visible);
        Assert.Equal(("Старый", 0x8001u), (item.Tip, item.Callback));
        Assert.False(_list.Adopt(Note(TrayCommand.Modify, Callback | Icon | Tip, tip: "Второй раз"), Dot(1)));
        Assert.True(Apply(Note(TrayCommand.Delete)));
    }

    /// <summary>Как говорить с программой о мыши, она назвала ещё до острова. Остаётся судить по тому, что лежит в её записи.</summary>
    [Theory]
    [InlineData(0u, 0u, 0u)]
    [InlineData(0u, 3u, 3u)]
    [InlineData(0u, 4u, 4u)]
    [InlineData(0u, 10000u, 0u)] // срок показа, оставшийся от окошка
    [InlineData(Info, 4u, 0u)]
    [InlineData(ShowTip, 0u, 3u)]
    [InlineData(ShowTip | Info, 4u, 3u)]
    public void Version_of_an_adopted_icon_is_guessed(uint flags, uint version, uint expected)
    {
        Assert.True(_list.Adopt(Note(TrayCommand.Modify, Callback | Icon | flags, version: version), Dot(1)));
        Assert.Equal(expected, Assert.Single(_list.Visible).Version);
        Apply(Note(TrayCommand.Modify, Tip, tip: "Правка", version: 4));
        Assert.Equal(expected, _list.Visible[0].Version); // в правках версия ничего не значит
    }

    [Fact]
    public void Program_corrects_the_guess()
    {
        _list.Adopt(Note(TrayCommand.Modify, Callback | Icon, id: 1, version: 4), Dot(1));
        _list.Adopt(Note(TrayCommand.Modify, Callback | Icon, id: 2, version: 4), Dot(2));
        Apply(Note(TrayCommand.Add, Callback | Icon, id: 1), Dot(1)); // добавила себя заново, а версию не назвала: значит, её и нет
        Apply(Note(TrayCommand.SetVersion, id: 2, version: 3));
        Assert.Equal([0u, 3u], _list.Visible.Select(item => item.Version));
        Apply(Note(TrayCommand.Add, Callback | Icon, id: 2), Dot(2));
        Assert.Equal(3u, _list.Visible[1].Version); // а названное самой программой второе добавление не отменяет
    }

    [Fact]
    public void Second_add_updates_the_same_icon()
    {
        Apply(Note(TrayCommand.Add, Tip, id: 1, tip: "Первый"));
        Apply(Note(TrayCommand.Add, Tip, id: 2, tip: "Второй"));
        Apply(Note(TrayCommand.SetVersion, id: 1, version: 4));
        Assert.True(Apply(Note(TrayCommand.Add, Tip, id: 1, tip: "Снова")));
        Assert.Equal(["Снова", "Второй"], _list.Visible.Select(item => item.Tip));
        Assert.Equal(4u, _list.Visible[0].Version);
    }

    [Fact]
    public void Hidden_icon_is_remembered_but_not_shown()
    {
        Apply(Note(TrayCommand.Add, Tip | State, tip: "Тайный", state: 1));
        Assert.False(_isChanged);
        Assert.Empty(_list.Visible);
        Apply(Note(TrayCommand.Modify, Tip, tip: "Всё ещё тайный"));
        Assert.False(_isChanged);
        Apply(Note(TrayCommand.Modify, State, state: 0));
        Assert.True(_isChanged);
        Assert.Equal("Всё ещё тайный", _list.Visible[0].Tip);
        Apply(Note(TrayCommand.Modify, State, state: 1));
        Assert.True(_isChanged);
        Assert.True(Apply(Note(TrayCommand.Delete)));
        Assert.False(_isChanged);
    }

    [Fact]
    public void Guid_outlives_the_window()
    {
        Apply(Note(TrayCommand.Add, Tip | ByGuid, window: 1, id: 0, tip: "Было", guid: s_guid));
        Apply(Note(TrayCommand.Add, Tip | ByGuid, window: 2, id: 5, tip: "Стало", guid: s_guid));
        var item = Assert.Single(_list.Visible);
        Assert.Equal(new TrayKey(2, 5, s_guid), item.Key);
        Assert.Same(item, _list[new(9, 9, s_guid)]);
        Assert.True(Apply(Note(TrayCommand.Delete, ByGuid, window: 0, guid: s_guid)));
        Assert.Empty(_list.Visible);
    }

    [Fact]
    public void Volume_network_and_battery_are_not_programs() =>
        Assert.False(Apply(Note(TrayCommand.Add, Tip | ByGuid, tip: "Динамики", guid: new("7820ae73-23e3-4229-82c1-e41cb67d5b9c"))));

    [Fact]
    public void Own_tip_is_known_whatever_comes_first()
    {
        Apply(Note(TrayCommand.Add, Tip | ShowTip, id: 1, tip: "Обычная"));
        Apply(Note(TrayCommand.Add, Tip, id: 2, tip: "Своя"));
        Assert.All(_list.Visible, item => Assert.False(item.HasOwnTip));
        Apply(Note(TrayCommand.SetVersion, id: 1, version: 4));
        Apply(Note(TrayCommand.SetVersion, id: 2, version: 4));
        Assert.Equal([false, true], _list.Visible.Select(item => item.HasOwnTip));
        Assert.False(Apply(Note(TrayCommand.SetVersion, id: 2, version: 9)));
    }

    [Fact]
    public void Icons_of_dead_windows_are_swept()
    {
        Apply(Note(TrayCommand.Add, window: 1));
        Apply(Note(TrayCommand.Add, window: 2));
        Apply(Note(TrayCommand.Add, State, window: 3, state: 1));
        Assert.False(_list.Sweep(window => window != 3)); // скрытого никто и не видел
        Assert.True(_list.Sweep(window => window == 2));
        Assert.Equal(2, Assert.Single(_list.Visible).Key.Window);
        Assert.False(_list.Sweep(window => window == 2));
    }

    [Theory]
    [InlineData(0u, TrayPress.Click, new uint[] { 0x201, 0x202 })]
    [InlineData(3u, TrayPress.Click, new uint[] { 0x201, 0x202, 0x400 })]
    [InlineData(4u, TrayPress.Click, new uint[] { 0x201, 0x202, 0x400 })]
    [InlineData(4u, TrayPress.DoubleClick, new uint[] { 0x203, 0x202 })]
    [InlineData(0u, TrayPress.RightClick, new uint[] { 0x204, 0x205 })]
    [InlineData(3u, TrayPress.RightClick, new uint[] { 0x204, 0x205, 0x7B })]
    [InlineData(4u, TrayPress.MiddleClick, new uint[] { 0x207, 0x208 })]
    [InlineData(0u, TrayPress.Enter, new uint[] { 0x200 })]
    [InlineData(4u, TrayPress.Enter, new uint[] { 0x200, 0x406 })]
    [InlineData(4u, TrayPress.Leave, new uint[] { 0x407 })]
    [InlineData(0u, TrayPress.Leave, new uint[0])]
    public void Program_hears_what_explorer_would_say(uint version, TrayPress press, uint[] expected)
    {
        var said = TrayMessages.For(new(new(1, 7, default), 0x8001, version, "", null, false), press, new(-5, 1400));
        Assert.Equal(expected, said.Select(one => (uint)one.L & 0xFFFF));
        Assert.All(said, one => Assert.Equal(version == 4 ? (0x0578FFFBu, 7u) : (7u, 0u), ((uint)one.W, (uint)one.L >> 16)));
    }

    /// <summary>Одна строка из точек: каждая — четыре байта.</summary>
    static byte[] Row(params uint[] points) => [.. points.SelectMany(BitConverter.GetBytes)];

    [Fact]
    public void Alpha_is_multiplied_and_its_absence_is_made_up_by_the_mask()
    {
        Assert.Equal(new byte[] { 100, 50, 25, 128 }, TrayPicture.Compose([200, 100, 50, 128], Row(0), 1, 1)!.Pixels);
        var old = TrayPicture.Compose(Row(0x00102030, 0x00102030, 0, 0), Row(0, 0xFFFFFF, 0, 0), 2, 2)!;
        Assert.Equal([0x30, 0x20, 0x10, 255, 0, 0, 0, 0], old.Pixels[..8]);
    }

    [Fact]
    public void Monochrome_icon_keeps_its_colour_in_the_mask()
    {
        // Чёрная, белая, прозрачная и обращающая точки.
        var icon = TrayPicture.Compose(null, Row(0, 0, 0xFFFFFF, 0xFFFFFF, 0, 0xFFFFFF, 0, 0xFFFFFF), 2, 2)!;
        Assert.Equal(Row(0xFF000000, 0xFFFFFFFF, 0, 0xFFFFFFFF), icon.Pixels);
    }

    [Fact]
    public void Picture_is_square_and_not_larger_than_needed()
    {
        var wide = TrayPicture.Compose(Row(0xFF0000FF, 0xFF0000FF), Row(0, 0), 2, 1)!;
        Assert.Equal(Row(0xFF0000FF, 0xFF0000FF, 0, 0), wide.Pixels);
        var large = TrayPicture.Compose([.. Enumerable.Repeat(new byte[] { 200, 100, 50, 128 }, 48 * 48).SelectMany(point => point)], new byte[4 * 48 * 48], 48, 48)!;
        Assert.Equal(32, large.Size);
        for (int i = 0; i < large.Pixels.Length; i += 4) Assert.Equal([100, 50, 25, 128], large.Pixels[i..(i + 4)]);
        Assert.Null(TrayPicture.Compose(null, [], 0, 0));
    }
}
