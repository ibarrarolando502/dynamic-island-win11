using System.Buffers.Binary;

namespace Island.Core.Dock;

/// <summary>Программа на панели задач.</summary>
/// <param name="Id">Имя, под которым Windows собирает её окна вместе (AppUserModelID).</param>
/// <param name="Launch">Чем запустить ещё одну: путь к ярлыку, shell:AppsFolder\ и имя или путь к файлу программы.</param>
/// <param name="File">Файл, которым программу запускают без параметров, если он известен. По нему узнают друг друга ярлык и окно, которые зовут её по-разному, см. <see cref="TaskbarPin.IsSame"/>.</param>
public sealed record AppInfo(string Id, string Name, string Launch, Picture? Icon, string File = "");

/// <summary>Задача из меню программы на панели: «Новое окно», «Новое приватное окно».</summary>
public sealed record AppTask(string Title, string File, string Arguments, string Folder);

/// <summary>
/// Закреплённое на панели задач Windows. Лежит в реестре одним куском, слева направо: байт 0, длина, предмет оболочки (PIDL); в конце — байт 255.
/// Предмет — цепочка звеньев: длина звена вместе с ней самой, содержимое; в конце — звено нулевой длины.
/// </summary>
public static class Taskband
{
    const byte End = 0xFF;

    /// <summary>
    /// Предметы по порядку. Оболочка верит длинам звеньев на слово и по испорченным ушла бы читать чужую память, поэтому каждая здесь проверена, а негодный предмет пропущен.
    /// </summary>
    public static List<byte[]> Parse(ReadOnlySpan<byte> favorites)
    {
        var items = new List<byte[]>();
        while (favorites.Length >= 5 && favorites[0] != End)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(favorites[1..]);
            favorites = favorites[5..];
            if (size > favorites.Length) break;
            if (Measure(favorites[..(int)size]) is > 0 and int length)
            {
                var item = new byte[length + 2]; // с пустым звеном в конце
                favorites[..length].CopyTo(item);
                items.Add(item);
            }
            favorites = favorites[(int)size..];
        }
        return items;
    }

    /// <returns>Длина цепочки без пустого звена; 0, если это не цепочка.</returns>
    static int Measure(ReadOnlySpan<byte> item)
    {
        int at = 0;
        while (at + 2 <= item.Length)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(item[at..]);
            if (size == 0) return at;
            if (size < 3 || at + size > item.Length) return 0;
            at += size;
        }
        return at == item.Length ? at : 0;
    }
}
