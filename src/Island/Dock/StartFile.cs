using System.Text;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;

namespace Island.Dock;

/// <summary>
/// Программы вместе со значками, какими они были в прошлый раз. Помощник просыпается треть секунды и ещё секунду рисовал бы значки, а «Пуск» должен открываться сразу и целиком. Держать всё это в памяти между открытиями незачем: прочитать файл быстрее, чем моргнуть.
/// </summary>
static class StartFile
{
    const int Version = 1, MostPrograms = 5000, MostSide = 512;
    static readonly Lock s_writing = new();

    public sealed record Content(List<Found> Programs, Dictionary<string, Picture> Pictures, DateTime At);

    /// <summary>Файлов столько, сколько размеров у значков: у экранов бывает разный масштаб.</summary>
    static string FileOf(int side) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Name, $"start-{side}.bin");

    public static bool Has(int side) => File.Exists(FileOf(side));

    /// <param name="rowSide">Размер значков в списке.</param>
    /// <returns>null, если файла ещё нет или он испорчен.</returns>
    public static Content? Load(int rowSide)
    {
        try
        {
            if (!Has(rowSide)) return null;
            using var reader = new BinaryReader(new MemoryStream(File.ReadAllBytes(FileOf(rowSide))), Encoding.UTF8);
            if (reader.ReadInt32() != Version) return null;
            var at = new DateTime(reader.ReadInt64());
            List<Found> programs = [];
            for (int left = Count(reader, MostPrograms); left > 0; left--) if (FoundLine.Read(reader.ReadString()) is { } its) programs.Add(its);
            Dictionary<string, Picture> pictures = new(StringComparer.OrdinalIgnoreCase);
            for (int left = Count(reader, 4 * MostPrograms); left > 0; left--)
            {
                string key = reader.ReadString();
                int side = Count(reader, MostSide);
                var pixels = reader.ReadBytes(side * side * 4);
                if (pixels.Length < side * side * 4) return null;
                pictures[key] = new(pixels, side);
            }
            return new(programs, pictures, at);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or FormatException)
        {
            Log.Write("пуск", $"файл не прочитан: {Log.Code(e)}");
            return null;
        }
    }

    static int Count(BinaryReader reader, int most) => reader.ReadInt32() is var its && its >= 0 && its <= most ? its : throw new InvalidDataException();

    public static void Save(Content content, int rowSide)
    {
        lock (s_writing)
        {
            string file = FileOf(rowSide), draft = file + ".new";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using (var writer = new BinaryWriter(File.Create(draft), Encoding.UTF8))
                {
                    writer.Write(Version);
                    writer.Write(content.At.Ticks);
                    writer.Write(content.Programs.Count);
                    foreach (var its in content.Programs) writer.Write(FoundLine.Write(its));
                    writer.Write(content.Pictures.Count);
                    foreach (var (key, picture) in content.Pictures)
                    {
                        writer.Write(key);
                        writer.Write(picture.Size);
                        writer.Write(picture.Pixels);
                    }
                }
                File.Move(draft, file, overwrite: true); // разом: прежний файл цел, пока новый не готов
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("пуск", $"файл не записан: {Log.Code(e)}"); }
        }
    }
}
