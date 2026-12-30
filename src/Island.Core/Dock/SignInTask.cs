namespace Island.Core.Dock;

/// <summary>
/// Задание планировщика Windows, которое запускает остров сразу после входа. Обычный автозапуск проводник начинает только через несколько секунд и запускает программы по одной:
/// до последней очередь доходит и через полминуты, и всё это время на экране стоит панель самой Windows. Задания он не ждёт.
/// </summary>
public static class SignInTask
{
    /// <summary>Меняется вместе с самим заданием: по нему видно, что записанное прежним островом пора заменить.</summary>
    const string Edition = "1";

    /// <summary>Библиотека заданий на компьютере одна, а входят в него и другие люди. Так же называет свои задания OneDrive.</summary>
    /// <param name="user">SID пользователя.</param>
    public static string Name(string program, string user) => $"{program}-{user}";

    /// <summary>
    /// Без прав администратора можно завести только такое: при входе этого же пользователя и с его же обычными правами. Остальное — вместо привычек планировщика: сам он запускал бы
    /// остров вполсилы и только от розетки.
    /// </summary>
    /// <param name="about">Пояснение для того, кто найдёт задание в планировщике.</param>
    public static string Write(string file, string argument, string user, string about, bool isEnabled = true) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Version>{Edition}</Version>
            <Description>{Escape(about)}</Description>
          </RegistrationInfo>
          <Triggers>
            <LogonTrigger>
              <UserId>{Escape(user)}</UserId>
            </LogonTrigger>
          </Triggers>
          <Principals>
            <Principal id="Author">
              <UserId>{Escape(user)}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>LeastPrivilege</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <Enabled>{(isEnabled ? "true" : "false")}</Enabled>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>
            <Priority>4</Priority>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{Escape(file)}</Command>
              <Arguments>{Escape(argument)}</Arguments>
              <WorkingDirectory>{Escape(Path.GetDirectoryName(file) ?? "")}</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;

    /// <summary>То ли это задание, что записал бы нынешний остров. Включено ли оно, не важно: выключить его в планировщике человек вправе.</summary>
    /// <param name="its">Как его пересказывает планировщик: порядок и умолчания у него свои.</param>
    public static bool IsSame(string its, string file, string argument) =>
        Read(its, "Version") == Edition && file.Equals(Read(its, "Command"), StringComparison.OrdinalIgnoreCase) && Read(its, "Arguments") == argument;

    /// <summary>Не выключили ли задание в планировщике.</summary>
    public static bool IsEnabled(string its) => its.IndexOf("<Settings>", StringComparison.Ordinal) is not (>= 0 and var at) || Read(its[at..], "Enabled") != "false"; // у самого повода такая строка тоже бывает

    static string? Read(string its, string name)
    {
        string opening = $"<{name}>";
        int start = its.IndexOf(opening, StringComparison.Ordinal);
        if (start < 0) return null;
        start += opening.Length;
        int end = its.IndexOf($"</{name}>", start, StringComparison.Ordinal);
        return end < 0 ? null : its[start..end].Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'").Replace("&amp;", "&").Trim();
    }

    static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>Файл программы в строке обычного автозапуска: он бывает и в кавычках, и с параметрами.</summary>
    public static string ProgramOf(string command)
    {
        string its = command.Trim();
        return its.StartsWith('"') && its.IndexOf('"', 1) is > 0 and var end ? its[1..end] : its.Trim('"');
    }
}
