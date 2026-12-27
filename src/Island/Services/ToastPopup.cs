using System.Runtime.InteropServices;
using System.Text;
using Island.Interop;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Diagnostics.Debug;
using Windows.Win32.UI.Accessibility;

namespace Island.Services;

/// <summary>
/// Окошко уведомления самой Windows, пусть и невидимое: что в нём написано и как на него нажать. И то и другое делают специальные возможности,
/// поэтому работает здесь помощник: в самом острове они заняли бы место навсегда.
/// </summary>
static unsafe class ToastPopup
{
    /// <summary>Параметр, с которым помощника запускают прочесть окошки.</summary>
    public const string Argument = "--read-toasts";

    /// <summary>Дольше ждать незачем: окошко уже уйдёт.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    const int MaxPopups = 10;

    /// <param name="Sender">Чьё оно: так подписывает его Windows.</param>
    public sealed record Words(string Sender, string Title, string Text);

    /// <summary>Что написано в окошках, которые сейчас на экране. Потоку интерфейса звать нельзя: это десятые доли секунды.</summary>
    public static Words[] Read()
    {
        using var helper = Helper.Start(Argument);
        if (helper is null) return [];
        try
        {
            using var reader = new BinaryReader(helper.Output, Encoding.UTF8);
            var all = new Words[Math.Clamp(reader.ReadInt32(), 0, MaxPopups)];
            for (int i = 0; i < all.Length; i++) all[i] = new(reader.ReadString(), reader.ReadString(), reader.ReadString());
            return all;
        }
        catch (Exception e) when (e is IOException or FormatException) { return []; } // помощник не справился
    }

    /// <summary>Вся работа помощника.</summary>
    public static void Serve()
    {
        Log.Start("помощник");
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOGPFAULTERRORBOX);
        using var patience = new Timer(_ => PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 1), null, Patience, Timeout.InfiniteTimeSpan);
        Words[] all = [];
        try
        {
            // Не в главном потоке: из однопоточной модели COM чужие окна отвечают вдвое медленнее.
            all = Task.Run(() => Views().Select(view => new Words(Part(view, "SenderName"), Part(view, "Title"), Part(view, "MessageText"))).Where(its => its.Title.Length > 0 || its.Text.Length > 0).Take(MaxPopups).ToArray()).GetAwaiter().GetResult();
        }
        catch (Exception e) { Log.Write("окошки", $"прочесть не вышло: {Log.Code(e)}"); } // отвечает чужой процесс
        using var output = new BinaryWriter(Console.OpenStandardOutput(), Encoding.UTF8);
        output.Write(all.Length);
        foreach (var its in all)
        {
            output.Write(its.Sender);
            output.Write(its.Title);
            output.Write(its.Text);
        }
    }

    /// <summary>Нажимает на окошко, как нажал бы человек.</summary>
    /// <param name="text">Само сообщение; null — годится любое с таким заголовком.</param>
    /// <returns>false, если такого окошка на экране нет.</returns>
    public static bool Press(string title, string? text)
    {
        var its = Views().Find(view => Part(view, "Title") == title && (text is null || Part(view, "MessageText") == text));
        if (its.Element == 0) return false;
        try
        {
            var pattern = ((IUIAutomationElement*)its.Element)->GetCurrentPattern(UIA_PATTERN_ID.UIA_InvokePatternId);
            if (pattern is null) return false;
            pattern->QueryInterface(out IUIAutomationInvokePattern* button).ThrowOnFailure();
            button->Invoke();
            return true;
        }
        catch (Exception e) when (IsGone(e)) { return false; }
    }

    static string Part((nint Element, Dictionary<string, string> Parts) view, string name) => view.Parts.GetValueOrDefault(name, "");

    /// <summary>Окошек бывает несколько, одно под другим. Идут они по порядку: само уведомление, а за ним его части.</summary>
    static List<(nint Element, Dictionary<string, string> Parts)> Views()
    {
        var all = new List<(nint Element, Dictionary<string, string> Parts)>();
        if (ToastWindow.Find() is not { IsNull: false } window) return all;
        PInvoke.CoCreateInstance(typeof(CUIAutomation).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out IUIAutomation* automation).ThrowOnFailure();
        try
        {
            var found = automation->ElementFromHandle(window)->FindAll(TreeScope.TreeScope_Descendants, automation->CreateTrueCondition());
            for (int i = 0; i < found->Length; i++)
            {
                var element = found->GetElement(i);
                string id = Text(element->CurrentAutomationId);
                if (id.EndsWith("ToastView")) all.Add(((nint)element, []));
                else if (all.Count > 0) all[^1].Parts[id] = NotificationService.OneLine(Text(element->CurrentName));
            }
        }
        catch (Exception e) when (IsGone(e)) { }
        return all;
    }

    /// <summary>Окошко как раз исчезло.</summary>
    static bool IsGone(Exception error) => error is COMException or InvalidCastException or InvalidOperationException or TimeoutException;

    static string Text(BSTR text)
    {
        string its = text.ToString() ?? "";
        Marshal.FreeBSTR((nint)text.Value);
        return its;
    }
}
