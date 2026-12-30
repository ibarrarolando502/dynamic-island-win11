using System.Runtime.InteropServices;
using Island.Core.Dock;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.NetworkManagement.NetManagement;
using Windows.Win32.Security;
using Windows.Win32.Security.Authentication.Identity;

namespace Island.Dock;

/// <summary>Кто за компьютером: как его зовут, что у него за учётная запись и где лежит её картинка.</summary>
static unsafe class Account
{
    /// <summary>Звать не из потока интерфейса: полное имя рабочей учётной записи Windows иногда спрашивает у сервера.</summary>
    /// <returns>Имя и то, что стоит под ним, см. <see cref="StartUser"/>. Имя пусто, если полного нет или его не узнать.</returns>
    public static StartUser Read()
    {
        const uint length = 256;
        uint size = length;
        char* name = stackalloc char[(int)length];
        string full = PInvoke.GetUserNameEx(EXTENDED_NAME_FORMAT.NameDisplay, name, &size) ? new(name) : ""; // у местной записи его обычно и нет
        return new(full, Mail());
    }

    static string Mail()
    {
        if (!Environment.UserDomainName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return $@"{Environment.UserDomainName}\{Environment.UserName}";
        byte* data = null;
        string mail = "";
        fixed (char* user = Environment.UserName)
            if (PInvoke.NetUserGetInfo(default(PCWSTR), user, 24, &data) == 0 && data is not null)
            {
                var info = (USER_INFO_24*)data;
                if (info->usri24_internet_identity && info->usri24_internet_principal_name.Value is not null) mail = info->usri24_internet_principal_name.ToString();
            }
        if (data is not null) PInvoke.NetApiBufferFree(data);
        return mail;
    }

    /// <summary>Файл с картинкой, которую человек выбрал для учётной записи; пусто, если не выбирал.</summary>
    public static string Picture
    {
        get
        {
            return Sid.Length > 0 && Registry.GetValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{Sid}", "Image96", null) is string path && File.Exists(path) ? path : "";
        }
    }

    static string? s_id;

    /// <summary>SID пользователя: под ним Windows и хранит адреса картинок. Пусто, если она его не говорит.</summary>
    public static string Sid => s_id ??= Id();

    static string Id()
    {
        HANDLE token;
        if (!PInvoke.OpenProcessToken(PInvoke.GetCurrentProcess(), TOKEN_ACCESS_MASK.TOKEN_QUERY, &token)) return "";
        const int length = 256; // SID не длиннее 68 байт, и ещё указатель на него
        byte* data = stackalloc byte[length];
        uint size;
        PWSTR text = default;
        string id = PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenUser, data, length, &size) && PInvoke.ConvertSidToStringSid(((TOKEN_USER*)data)->User.Sid, &text) ? text.ToString() : "";
        if (text.Value is not null) Marshal.FreeHGlobal((nint)text.Value); // её отвели через LocalAlloc
        PInvoke.CloseHandle(token);
        return id;
    }
}
