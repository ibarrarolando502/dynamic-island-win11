using System.Numerics;
using Island.Core.Dock;
using Island.Rendering;

namespace Island.Preferences;

/// <summary>Своя панель задач: есть ли она, слушает ли клавишу Win и какие кнопки на ней стоят.</summary>
sealed class TaskbarPage : PreferencePage
{
    readonly Desk _desk;
    readonly Row _search;

    public TaskbarPage(Painter painter, Vector2 position, Vector2 size, Desk desk) : base(painter, position, size)
    {
        _desk = desk;
        var settings = desk.Settings;

        var main = AddGroup(L("Панель задач", "Taskbar"));
        AddSwitch(main, L("Своя панель вместо панели Windows", "Island taskbar instead of the Windows one"), L("Под развёрнутым окном уходит вниз и возвращается к курсору", "Slides away under a maximized window and returns to the pointer"), () => settings.OwnTaskbar, value => settings.OwnTaskbar = value).Tag("BETA");
        AddSwitch(main, L("Клавиша Win открывает «Пуск» этой панели", "The Win key opens this taskbar's Start"), L("А Win+S — её поиск. В играх на весь экран клавиши остаются как были", "And Win+S opens its search. Full-screen games keep the keys as they were"), () => settings.CatchesWin, value => settings.CatchesWin = value);

        var buttons = AddGroup(L("Кнопки на панели", "Buttons on it"));
        _search = AddButton(DockButton.Search, L("Значок поиска", "Search icon"), "");
        AddButton(DockButton.TaskView, L("Представление задач", "Task View"), L("Показывает все окна и рабочие столы, как Win+Tab", "Shows all windows and desktops, like Win+Tab"));
        if (Dock.Widgets.AreHere) AddButton(DockButton.Widgets, L("Мини-приложения", "Widgets"), L("Открывает доску с погодой и новостями, как Win+W", "Opens the board with weather and news, like Win+W"));

        Row AddButton(DockButton button, string name, string about) => AddSwitch(buttons, name, about, () => settings.HasButton(button), value => settings.SetButton(button, value));
    }

    public override double Update(double now)
    {
        _search.Set(L("Значок поиска", "Search icon"), _desk.Settings.CatchesWin
            ? L("Без него поиск этой панели открывает Win+S", "Without it, Win+S still opens this taskbar's search")
            : L("Win+S сейчас у Windows. Без значка ищите прямо в «Пуске»", "Win+S belongs to Windows now. Without the icon, type in Start"));
        ShowChosen();
        return Never;
    }
}
