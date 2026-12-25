using System.Runtime.InteropServices;
using System.Text;
using Island.Core;

namespace Island.Interop;

/// <summary>
/// База, в которой Windows держит уведомления. От какого они сайта, видно только здесь: слушатель называет один лишь браузер.
/// База не документирована, поэтому открывается только на чтение, а любой отказ значит «ничего не узнали». Библиотека SQLite есть в самой Windows.
/// </summary>
static unsafe partial class ToastBase
{
    const string Sqlite = "winsqlite3.dll";
    const int ReadOnly = 1, Row = 100, Done = 101;
    const nint Copied = -1; // SQLite снимает копию текста сразу

    static readonly string s_file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");

    [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sqlite3_open_v2(string file, out nint db, int flags, nint vfs);
    [LibraryImport(Sqlite)]
    private static partial int sqlite3_busy_timeout(nint db, int milliseconds);
    [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sqlite3_prepare_v2(nint db, string sql, int length, out nint query, nint tail);
    [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int sqlite3_bind_text(nint query, int index, string text, int length, nint destructor);
    [LibraryImport(Sqlite)]
    private static partial int sqlite3_step(nint query);
    [LibraryImport(Sqlite)]
    private static partial byte* sqlite3_column_blob(nint query, int column);
    [LibraryImport(Sqlite)]
    private static partial int sqlite3_column_bytes(nint query, int column);
    [LibraryImport(Sqlite)]
    private static partial int sqlite3_finalize(nint query);
    [LibraryImport(Sqlite)]
    private static partial int sqlite3_close(nint db);

    /// <param name="id">Номер, который уведомлению дала Windows; у слушателя он тот же.</param>
    /// <returns>Кто прислал и разметка; null, если такого уведомления в базе нет. Отправитель здесь настоящий: у каждого сайта Edge он свой.</returns>
    public static (string Sender, string Xml)? Find(uint id) => Ask("select h.PrimaryId, n.Payload from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Id = cast(? as integer)", $"{id}");

    /// <summary>Выключил ли человек окошки этого отправителя: так это помнит сама служба уведомлений.</summary>
    public static bool IsMuted(string sender) =>
        Ask("select s.Value, '' from HandlerSettings s join NotificationHandler h on h.RecordId = s.HandlerId where s.SettingKey = 's:banner' and h.PrimaryId = ?", sender) is ("0", _);

    /// <param name="link">Сайт, которому Edge завёл свой ящик. Перед адресом в имени ящика бывает ещё метка и пробел.</param>
    /// <returns>Имя ящика и адрес значка; null, если такого ящика нет.</returns>
    public static (string Sender, string Icon)? IconOf(string link) =>
        Ask($"select h.PrimaryId, a.AssetValue from HandlerAssets a join NotificationHandler h on h.RecordId = a.HandlerId where a.AssetKey = 'IconUri' and h.PrimaryId like '{ToastContent.Edge}%' and (substr(h.PrimaryId, instr(h.PrimaryId, '!') + 1) = ?1 or substr(h.PrimaryId, -length(?1) - 1) = ' ' || ?1)", link);

    /// <summary>Для журнала: открывается ли база и сколько в ней чего.</summary>
    public static string Describe() => $"{(File.Exists(s_file) ? "есть" : "нет")}, " + (Ask("select count(*), '' from Notification where ? <> ''", "x") is var (count, _) ? $"уведомлений {count}" : "не читается");

    /// <returns>Первая найденная строка; null, если её нет или база устроена иначе.</returns>
    static (string, string)? Ask(string sql, string value)
    {
        try
        {
            int code = sqlite3_open_v2(s_file, out nint db, ReadOnly, 0);
            if (code != 0)
            {
                Log.Write("база", $"не открылась, ответ {code}");
                return null; // незакрытое заберёт с собой помощник
            }
            sqlite3_busy_timeout(db, 300);
            (string, string)? row = null;
            code = sqlite3_prepare_v2(db, sql, -1, out nint query, 0);
            if (code == 0)
            {
                sqlite3_bind_text(query, 1, value, -1, Copied);
                code = sqlite3_step(query);
                if (code == Row) row = (Text(query, 0), Text(query, 1));
                sqlite3_finalize(query);
            }
            if (code is not (Row or Done)) Log.Write("база", $"на вопрос не ответила, код {code}");
            sqlite3_close(db);
            return row;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write("база", $"{Log.Describe(e)}");
            return null;
        }
    }

    static string Text(nint query, int column)
    {
        byte* text = sqlite3_column_blob(query, column); // вместо пустого SQLite отдаёт ноль
        return text is null ? "" : Encoding.UTF8.GetString(text, sqlite3_column_bytes(query, column));
    }
}
