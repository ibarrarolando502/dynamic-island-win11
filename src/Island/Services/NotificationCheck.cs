using System.Diagnostics;
using Island.Core;
using Island.Interop;
using Island.Settings;
using Island.Shell;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Island.Services;

/// <summary>
/// Остров посылает уведомление самому себе и смотрит, на каком шаге оно пропадёт. Нужно это, когда «уведомления включены, а не приходят»: чаще всего мессенджер рисует
/// собственные окошки или Windows велено молчать, и со стороны этого не видно. Идёт проверка в окне настроек, а показать уведомление должен работающий остров.
/// </summary>
static class NotificationCheck
{
    /// <summary>От чьего имени оно приходит.</summary>
    public const string App = Program.Name + ".Check";
    /// <summary>Ответы острова: показал; не показал, потому что его спрятали.</summary>
    public const int Shown = 1, Hidden = 2;

    const string AppKey = @"Software\Classes\AppUserModelId\" + App, Senders = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    /// <summary>Столько секунд ждём. Обычно весь путь занимает четверть секунды.</summary>
    const double Patience = 4;

    /// <returns>Что вышло, одной фразой. Подробности — в журнале, проверка его и включает.</returns>
    public static async Task<string> Run()
    {
        var settings = new AppSettings();
        if (!settings.KeepsLog)
        {
            settings.KeepsLog = true;
            Signals.Send(Signal.SettingsChanged); // чтобы и остров написал свою часть
        }
        Log.Start("настройки");
        string answer;
        try
        {
            answer = await Task.Run(() =>
            {
                SystemReport.Write();
                return Test(settings);
            });
        }
        catch (Exception e)
        {
            Log.Write("проверка", $"не вышла: {Log.Describe(e)}");
            answer = "Windows не приняла уведомление. Пришлите журнал автору";
        }
        Log.Write("проверка", $"ответ: {answer}");
        return answer;
    }

    static async Task<string> Test(AppSettings settings)
    {
        if (!Signals.IsIslandRunning) return "Остров сейчас не запущен";
        if (!settings.ReadNotifications || !settings.ShowNotifications) return "Сначала включите «Уведомления на острове»";
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", null) is 0) return "В Windows выключены все уведомления: Параметры, Система, Уведомления";
        var listener = UserNotificationListener.Current;
        if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) return "Windows закрыла доступ: Параметры, Конфиденциальность, Уведомления";

        using (var key = Registry.CurrentUser.CreateSubKey(AppKey)) key.SetValue("DisplayName", Program.Title);
        settings.CheckAnswer = 0;
        double shown = double.NaN, listed = double.NaN, told = double.NaN;
        try
        {
            var markup = new XmlDocument();
            markup.LoadXml("<toast><visual><binding template=\"ToastGeneric\"><text>Проверка уведомлений</text><text>Если вы видите это на острове, он работает</text></binding></visual><audio silent=\"true\"/></toast>");
            ToastNotificationManager.CreateToastNotifier(App).Show(new ToastNotification(markup) { Tag = "check", ExpirationTime = DateTimeOffset.Now.AddMinutes(1) }); // окно настроек могут закрыть и посреди проверки
            double start = Clock.Now;
            for (double now = 0; now < Patience && (double.IsNaN(told) || double.IsNaN(listed)); now = Clock.Now - start)
            {
                if (double.IsNaN(shown) && ToastWindow.IsAnyOnScreen) shown = now;
                if (double.IsNaN(listed) && await IsListed(listener)) listed = now;
                if (double.IsNaN(told) && settings.CheckAnswer != 0) told = now;
                await Task.Delay(40);
            }
            if (settings.CheckAnswer == Hidden) return "Остров спрятан. Покажите его: правый щелчок по значку у часов";
            var mode = ToastNotificationManager.GetDefault().NotificationMode;
            Log.Write("проверка", $"окошко Windows через {shown:0.00} с, слушатель через {listed:0.00} с, остров через {told:0.00} с, режим {mode}");
            if (!double.IsNaN(told)) return DrawsItself() ? "Остров работает. В Telegram включите «Использовать уведомления Windows»" : "Работает. Если мессенджер молчит, включите в нём уведомления Windows";
            if (mode != ToastNotificationMode.Unrestricted) return "Включено «Не беспокоить»: молчат и Windows, и остров";
            if (double.IsNaN(listed)) return double.IsNaN(shown) ? "Windows не показала уведомление. Пришлите журнал автору" : "Windows не сообщила о нём острову. Пришлите журнал автору";
            return "Уведомление пришло, но остров его не показал. Пришлите журнал автору";
        }
        finally
        {
            settings.CheckAnswer = 0;
            Forget();
        }
    }

    /// <summary>Убирает за проверкой.</summary>
    public static void Forget()
    {
        try { ToastNotificationManager.History.Clear(App); }
        catch (Exception) { } // служба уведомлений Windows не работает
        Registry.CurrentUser.DeleteSubKeyTree(AppKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(Senders + '\\' + App, throwOnMissingSubKey: false); // иначе в параметрах Windows остался бы отправитель, от которого больше ничего не придёт
    }

    static async Task<bool> IsListed(UserNotificationListener listener)
    {
        try
        {
            foreach (var its in await listener.GetNotificationsAsync(NotificationKinds.Toast))
            {
                try
                {
                    if (its.AppInfo.AppUserModelId == App) return true;
                }
                catch (Exception) { } // программа не представилась Windows, см. NotificationService
            }
        }
        catch (Exception e) { Log.Write("проверка", $"слушатель не ответил: {Log.Describe(e)}"); }
        return false;
    }

    /// <summary>Telegram для Windows рисует собственные окошки, пока в нём не попросят иного. Если уведомлений от него Windows не видела ни разу, так оно и есть.</summary>
    static bool DrawsItself()
    {
        using var senders = Registry.CurrentUser.OpenSubKey(Senders);
        return Process.GetProcessesByName("Telegram").Length > 0 && senders?.GetSubKeyNames().Any(app => app.StartsWith("Telegram.TelegramDesktop")) != true;
    }
}
