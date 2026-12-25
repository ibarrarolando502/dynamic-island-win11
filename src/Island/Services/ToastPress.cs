using System.Runtime.InteropServices;
using System.Text;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Accessibility;

namespace Island.Services;

/// <summary>
/// Открывает уведомление так, будто щёлкнули по самому окошку Windows: программа получает его вместе с тем, о чём оно, и показывает нужный чат или письмо.
/// Слушатель уведомлений такого не умеет, поэтому на окошко, пока оно ещё есть, нажимают через специальные возможности. Делает это помощник:
/// в самом острове они заняли бы место навсегда.
/// </summary>
static class ToastPress
{
    /// <summary>Параметр, с которым запускается помощник; за ним заголовок в base64, чтобы кавычки в нём ничего не значили.</summary>
    public const string Argument = "--press-toast";

    /// <summary>Потоку интерфейса звать нельзя: это десятые доли секунды.</summary>
    /// <returns>false, если такого уведомления на экране уже нет.</returns>
    public static bool Press(string title)
    {
        if (title.Length == 0 || !ToastWindow.IsAnyOnScreen) return false;
        using var helper = Helper.Start($"{Argument} {System.Convert.ToBase64String(Encoding.UTF8.GetBytes(title))}");
        return helper?.Output.ReadByte() == 1;
    }

    /// <summary>Вся работа помощника.</summary>
    public static void Serve(string title)
    {
        using var output = Console.OpenStandardOutput();
        bool isPressed = false;
        try { isPressed = Find(Encoding.UTF8.GetString(System.Convert.FromBase64String(title))); }
        catch (Exception e) when (e is COMException or InvalidCastException) { } // окошко как раз исчезло
        output.WriteByte((byte)(isPressed ? 1 : 0));
    }

    static unsafe bool Find(string title)
    {
        if (ToastWindow.Find() is not { IsNull: false } window) return false;
        PInvoke.CoCreateInstance(typeof(CUIAutomation).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out IUIAutomation* automation).ThrowOnFailure();
        IUIAutomationElement* view = null;
        var all = automation->ElementFromHandle(window)->FindAll(TreeScope.TreeScope_Descendants, automation->CreateTrueCondition());
        // Окошек бывает несколько, одно под другим. Идут они по порядку: само уведомление, а за ним его части.
        for (int i = 0; i < all->Length; i++)
        {
            var element = all->GetElement(i);
            string id = Text(element->CurrentAutomationId);
            if (id.EndsWith("ToastView")) view = element;
            else if (view is not null && id == "Title" && string.Join(' ', Text(element->CurrentName).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) == title)
            {
                var pattern = view->GetCurrentPattern(UIA_PATTERN_ID.UIA_InvokePatternId);
                if (pattern is null) return false;
                pattern->QueryInterface(out IUIAutomationInvokePattern* button).ThrowOnFailure();
                button->Invoke();
                return true;
            }
        }
        return false;
    }

    static unsafe string Text(BSTR text)
    {
        string its = text.ToString() ?? "";
        Marshal.FreeBSTR((nint)text.Value);
        return its;
    }
}
