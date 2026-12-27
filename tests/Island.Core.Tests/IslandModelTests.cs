namespace Island.Core.Tests;

public class IslandModelTests
{
    // Крупное дробное начало: на нём видны ошибки округления, которых не бывает при отсчёте от нуля.
    const double T = 1_234_567.891;

    readonly IslandModel _model = new();

    IslandMode At(double seconds) => _model.Update(T + seconds);

    void OpenPanel(double seconds = 0)
    {
        _model.PointerEnter(T + seconds);
        _model.Click();
        Assert.Equal(IslandMode.Panel, At(seconds));
    }

    [Fact]
    public void New_model_rests_and_asks_for_no_wakeups()
    {
        Assert.Equal(IslandMode.Rest, At(0));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    [Fact]
    public void Higher_priority_covers_lower_one()
    {
        _model.SetTimer(true);
        Assert.Equal(IslandMode.Timer, At(0));
        _model.SetMedia(true, true, T);
        Assert.Equal(IslandMode.Media, At(0));
        _model.SetJob(true);
        Assert.Equal(IslandMode.Job, At(0));
        _model.ShowVolume(T);
        Assert.Equal(IslandMode.Volume, At(0));
        _model.ShowTimerDone(T);
        Assert.Equal(IslandMode.TimerDone, At(0));
        OpenPanel();
        _model.SetHidden(true);
        Assert.Equal(IslandMode.Hidden, At(0));
    }

    [Fact]
    public void Old_timer_signal_does_not_cover_what_the_hidden_island_comes_out_with()
    {
        _model.SetHidden(true);
        _model.ShowTimerDone(T);
        Assert.Equal(IslandMode.Hidden, At(1));
        _model.SetHidden(false);
        _model.ForgetTimerDone();
        _model.ShowPeek(T + 5);
        Assert.Equal(IslandMode.Peek, At(5));
        Assert.Equal(IslandMode.Rest, At(5 + IslandModel.PeekDuration));
    }

    [Fact]
    public void Lower_priority_returns_when_higher_one_expires()
    {
        _model.SetTimer(true);
        _model.SetMedia(true, true, T);
        _model.ShowTimerDone(T);
        _model.ShowBattery(T + 19);

        Assert.Equal(IslandMode.TimerDone, At(19.9));
        Assert.Equal(IslandMode.Battery, At(20));
        Assert.Equal(IslandMode.Media, At(22.5));
        _model.SetMedia(false, false, T + 23);
        Assert.Equal(IslandMode.Timer, At(23));
        _model.SetTimer(false);
        Assert.Equal(IslandMode.Rest, At(23));
    }

    [Fact]
    public void Last_indicator_wins()
    {
        _model.ShowVolume(T);
        _model.ShowBattery(T + 1);
        Assert.Equal(IslandMode.Battery, At(1));
        _model.ShowVolume(T + 2);
        Assert.Equal(IslandMode.Volume, At(2));
        // Батарея продержалась бы до 4,5 с, но её уже вытеснили.
        Assert.Equal(IslandMode.Rest, At(3.8));
    }

    [Fact]
    public void Brightness_that_changes_with_the_power_source_does_not_cover_the_charger_notice()
    {
        _model.ShowBattery(T);
        _model.ShowBrightness(T + 0.01);
        Assert.Equal(IslandMode.Battery, At(0.01));
        Assert.Equal(IslandMode.Battery, At(3.4));
        _model.ShowBattery(T + 10);
        _model.ShowBrightness(T + 11); // а это уже клавиша
        Assert.Equal(IslandMode.Brightness, At(11));
        _model.ShowBrightness(T + 20); // сообщение о зарядке давно истекло
        Assert.Equal(IslandMode.Brightness, At(20));
    }

    [Fact]
    public void Repeated_volume_change_prolongs_the_indicator()
    {
        for (double t = 0; t < 5; t += 0.5)
        {
            _model.ShowVolume(T + t);
            Assert.Equal(IslandMode.Volume, At(t));
        }
        Assert.Equal(IslandMode.Volume, At(6.29));
        Assert.Equal(IslandMode.Rest, At(6.31));
    }

    [Fact]
    public void Hover_opens_the_panel_only_after_the_delay()
    {
        _model.PointerEnter(T);
        Assert.True(_model.IsPointerOver);
        Assert.Equal(IslandMode.Rest, At(0));
        Assert.Equal(T + IslandModel.HoverDelay, _model.NextChange);
        Assert.Equal(IslandMode.Rest, At(0.249));
        Assert.Equal(IslandMode.Panel, _model.Update(_model.NextChange));
    }

    [Fact]
    public void What_the_pointer_came_for_does_not_vanish_under_it()
    {
        _model.ShowTimerDone(T);
        _model.PointerEnter(T + 19.9);
        Assert.Equal(IslandMode.TimerDone, At(20.1));
        Assert.Equal(IslandMode.Panel, At(20.16));

        var model = new IslandModel();
        model.ShowPeek(T);
        model.PointerEnter(T + 5.9);
        Assert.Equal(IslandMode.Peek, model.Update(T + 6.1));
        Assert.Equal(IslandMode.Panel, model.Update(T + 6.16));
    }

    [Fact]
    public void Repeated_pointer_enter_does_not_restart_the_delay()
    {
        for (double t = 0; t < 0.25; t += 0.05) _model.PointerEnter(T + t);
        Assert.Equal(IslandMode.Panel, At(0.251));
    }

    [Fact]
    public void Passing_pointer_does_not_open_the_panel()
    {
        _model.PointerEnter(T);
        At(0);
        _model.PointerLeave(T + 0.2);
        Assert.Equal(IslandMode.Rest, At(0.2));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
        Assert.Equal(IslandMode.Rest, At(1));

        _model.PointerEnter(T + 1);
        Assert.Equal(IslandMode.Rest, At(1.2));
        Assert.Equal(IslandMode.Panel, At(1.26));
    }

    [Fact]
    public void Panel_closes_after_the_delay()
    {
        OpenPanel();
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
        _model.PointerLeave(T + 5);
        Assert.Equal(IslandMode.Panel, At(5));
        Assert.Equal(T + 5 + IslandModel.CloseDelay, _model.NextChange);
        Assert.Equal(IslandMode.Panel, At(5.29));
        Assert.Equal(IslandMode.Rest, _model.Update(_model.NextChange));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    [Fact]
    public void Pointer_returning_in_time_keeps_the_panel_open()
    {
        OpenPanel();
        _model.PointerLeave(T + 1);
        At(1);
        _model.PointerEnter(T + 1.2);
        Assert.Equal(IslandMode.Panel, At(1.2));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
        Assert.Equal(IslandMode.Panel, At(100));
    }

    [Fact]
    public void Click_opens_the_panel_at_once()
    {
        _model.PointerEnter(T);
        At(0);
        _model.Click();
        Assert.Equal(IslandMode.Panel, At(0.01));
        // Отложенное открытие от наведения больше не нужно.
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    // Остров спрятали и вернули под неподвижным курсором: модель не знает, что он там, но щелчок проходит.
    [Fact]
    public void Panel_clicked_open_under_a_still_pointer_closes_when_it_leaves()
    {
        _model.PointerEnter(T);
        _model.SetHidden(true);
        At(0);
        _model.SetHidden(false);
        At(1);
        _model.Click();
        Assert.Equal(IslandMode.Panel, At(2));

        _model.PointerLeave(T + 3);
        At(3);
        Assert.NotEqual(IslandMode.Panel, At(3 + IslandModel.CloseDelay + 0.01));
    }

    [Fact]
    public void Indicators_neither_close_an_open_panel_nor_pop_up_after_it()
    {
        OpenPanel();
        _model.ShowVolume(T + 1);
        _model.ShowBattery(T + 1);
        Assert.Equal(IslandMode.Panel, At(1));
        _model.PointerLeave(T + 1);
        Assert.Equal(IslandMode.Rest, At(1.31));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    [Fact]
    public void Opening_the_panel_dismisses_what_was_shown_before()
    {
        _model.ShowTimerDone(T);
        _model.ShowBattery(T);
        OpenPanel(1);
        _model.PointerLeave(T + 1);
        Assert.Equal(IslandMode.Rest, At(1.31));
    }

    [Fact]
    public void Timer_finished_under_an_open_panel_is_signalled_after_it_closes()
    {
        OpenPanel();
        _model.ShowTimerDone(T);
        Assert.Equal(IslandMode.Panel, At(0));
        _model.PointerLeave(T + 5);
        Assert.Equal(IslandMode.TimerDone, At(5.31));
        Assert.Equal(IslandMode.Rest, At(20));
    }

    [Theory]
    [InlineData(5, IslandMode.TimerDone)]
    [InlineData(25, IslandMode.Rest)]
    public void Timer_finished_while_hidden_is_signalled_only_if_still_fresh(double shownAt, IslandMode expected)
    {
        _model.SetHidden(true);
        _model.ShowTimerDone(T);
        Assert.Equal(IslandMode.Hidden, At(0));
        At(shownAt);
        _model.SetHidden(false);
        Assert.Equal(expected, At(shownAt));
    }

    [Fact]
    public void Hiding_drops_the_panel_and_the_pointer()
    {
        OpenPanel();
        _model.PointerLeave(T + 1);
        _model.SetHidden(true);
        Assert.Equal(IslandMode.Hidden, At(1));
        Assert.False(_model.IsPointerOver);
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
        _model.SetHidden(false);
        Assert.Equal(IslandMode.Rest, At(1.1));
    }

    [Fact]
    public void Hiding_cancels_a_pending_hover()
    {
        _model.PointerEnter(T);
        _model.SetHidden(true);
        At(0.1);
        _model.SetHidden(false);
        Assert.Equal(IslandMode.Rest, At(0.2));
        Assert.Equal(IslandMode.Rest, At(1));
    }

    [Fact]
    public void Hidden_island_ignores_pointer_click_and_indicators()
    {
        _model.SetHidden(true);
        _model.PointerEnter(T);
        _model.Click();
        _model.ShowVolume(T);
        Assert.Equal(IslandMode.Hidden, At(1));
        Assert.False(_model.IsPointerOver);
        _model.SetHidden(false);
        Assert.Equal(IslandMode.Rest, At(1));
    }

    [Fact]
    public void Paused_music_stays_for_a_while_and_then_yields()
    {
        _model.SetTimer(true);
        _model.SetMedia(true, true, T);
        Assert.Equal(IslandMode.Media, At(1000));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);

        _model.SetMedia(true, false, T + 1000);
        Assert.Equal(IslandMode.Media, At(1000));
        Assert.Equal(T + 1000 + IslandModel.PausedDuration, _model.NextChange);
        // Плеер на паузе присылает и другие изменения (обложку, название): срок от них не растёт.
        _model.SetMedia(true, false, T + 1010);
        Assert.Equal(IslandMode.Media, At(1019.9));
        Assert.Equal(IslandMode.Timer, At(1020.1));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(500)]
    public void Resumed_music_is_shown_again(double resumedAt)
    {
        _model.SetMedia(true, true, T);
        _model.SetMedia(true, false, T);
        At(resumedAt);
        _model.SetMedia(true, true, T + resumedAt);
        Assert.Equal(IslandMode.Media, At(resumedAt));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
        Assert.Equal(IslandMode.Media, At(resumedAt + 100));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closed_player_disappears_at_once(bool wasPlaying)
    {
        _model.SetMedia(true, true, T);
        _model.SetMedia(true, wasPlaying, T + 1);
        Assert.Equal(IslandMode.Media, At(1));
        _model.SetMedia(false, true, T + 2);
        Assert.Equal(IslandMode.Rest, At(2));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    [Fact]
    public void Player_that_never_played_is_not_shown()
    {
        _model.SetMedia(true, false, T);
        Assert.Equal(IslandMode.Rest, At(0));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20261223)]
    [InlineData(777)]
    public void Random_events_never_break_the_invariants(int seed)
    {
        var random = new Random(seed);
        var model = new IslandModel();
        double now = T;
        bool hidden = false, playing = false, timer = false, over = false;
        double overSince = double.PositiveInfinity;   // с какого времени модель знает о курсоре
        double awaySince = double.NegativeInfinity;

        for (int step = 0; step < 20_000; step++)
        {
            switch (random.Next(12))
            {
                case 0 or 1:
                    if (!hidden) overSince = Math.Min(overSince, now);
                    (over, awaySince) = (true, double.PositiveInfinity);
                    model.PointerEnter(now);
                    break;
                case 2 or 3: Leave(); break;
                // Щелчок бывает только под курсором, но модель могла не заметить его: она забывает курсор, когда остров прячут.
                case 4: if (over) model.Click(); break;
                case 5: model.ShowVolume(now); break;
                case 6: model.ShowBattery(now); break;
                case 7: model.ShowTimerDone(now); break;
                case 8: model.SetTimer(timer = random.Next(2) == 0); break;
                case 9 or 10:
                    bool session = random.Next(4) != 0;
                    model.SetMedia(session, playing = session && random.Next(2) == 0, now);
                    break;
                case 11:
                    model.SetHidden(hidden = random.Next(3) == 0);
                    if (hidden) overSince = double.PositiveInfinity;
                    break;
            }
            Check();
            // Ноль — несколько событий в один момент; короткие шаги спорят с задержками, длинные дают всему истечь.
            double pause = random.Next(4) switch { 0 => 0, 1 => random.NextDouble() * 0.4, 2 => random.NextDouble() * 4, _ => random.NextDouble() * 25 };
            Sleep(now + pause);

            if (step % 50 == 49) CheckComesToRest();
        }

        void Leave()
        {
            model.PointerLeave(now);
            if (over) awaySince = now;
            (over, overSince) = (false, double.PositiveInfinity);
        }

        // Так живёт приложение: спит до NextChange и просыпается ровно в этот момент.
        void Sleep(double until)
        {
            for (int wakeups = 0; model.NextChange <= until; wakeups++)
            {
                Assert.True(wakeups < 10, "Too many wake-ups without events");
                double next = model.NextChange;
                ProbeBefore(next);
                now = next;
                Check();
            }
            ProbeBefore(until);
            now = until;
            Check();
        }

        // До NextChange режим не меняется, иначе спящее приложение пропустило бы смену.
        void ProbeBefore(double end)
        {
            var mode = model.Mode;
            double next = model.NextChange;
            double middle = now + (end - now) * random.NextDouble();
            if (middle >= next) return;
            Assert.Equal(mode, model.Update(middle));
            Assert.Equal(next, model.NextChange);
        }

        void Check()
        {
            var mode = model.Update(now);
            Assert.Equal(mode, model.Mode);
            Assert.True(model.NextChange > now, $"NextChange {model.NextChange} is not after {now}");
            Assert.Equal(hidden, mode == IslandMode.Hidden);
            if (mode == IslandMode.Rest) Assert.False(playing || timer);
            if (mode == IslandMode.Timer) Assert.True(timer && !playing);
            if (now >= overSince + IslandModel.HoverDelay) Assert.Equal(IslandMode.Panel, mode);
            if (now >= awaySince + IslandModel.CloseDelay) Assert.NotEqual(IslandMode.Panel, mode);
        }

        void CheckComesToRest()
        {
            Leave();
            Check();
            Sleep(now + 21);
            Assert.Equal(double.PositiveInfinity, model.NextChange);
            Assert.Equal(hidden ? IslandMode.Hidden : playing ? IslandMode.Media : timer ? IslandMode.Timer : IslandMode.Rest, model.Mode);
        }
    }

    [Fact]
    public void Closed_panel_stays_closed_until_the_pointer_returns_or_clicks()
    {
        OpenPanel();
        _model.Close();
        Assert.Equal(IslandMode.Rest, At(0));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
        _model.PointerEnter(T + 1); // курсор и не уходил
        Assert.Equal(IslandMode.Rest, At(2));

        _model.Click();
        Assert.Equal(IslandMode.Panel, At(2));
        _model.Close();
        _model.PointerLeave(T + 3);
        _model.PointerEnter(T + 4);
        Assert.Equal(IslandMode.Panel, At(4 + IslandModel.HoverDelay + 0.01));
    }

    [Fact]
    public void New_timer_replaces_the_signal_of_the_previous_one()
    {
        OpenPanel();
        _model.SetTimer(false);
        _model.ShowTimerDone(T);
        At(0);
        _model.SetTimer(true); // запустили следующий, не закрывая панель
        _model.PointerLeave(T + 1);
        Assert.Equal(IslandMode.Timer, At(2));
    }

    [Fact]
    public void Island_makes_room_for_a_window_and_comes_out_only_for_a_reason()
    {
        _model.SetTimer(true);
        At(0);
        Assert.False(_model.IsTucked);
        _model.SetCovered(true);
        Assert.True(_model.IsTucked);
        _model.SetMedia(true, true, T);
        Assert.Equal(IslandMode.Media, At(1));
        Assert.True(_model.IsTucked); // музыка сама по себе не повод

        _model.ShowVolume(T + 2);
        At(2);
        Assert.False(_model.IsTucked);
        Assert.True(_model.LetsClicksThrough);
        At(2 + IslandModel.VolumeDuration);
        Assert.True(_model.IsTucked);
        _model.ShowPeek(T + 4); // сообщение ждёт щелчка само
        At(4);
        Assert.False(_model.IsTucked || _model.LetsClicksThrough);
        At(4 + IslandModel.PeekDuration);
        Assert.True(_model.IsTucked && _model.LetsClicksThrough);

        _model.PointerEnter(T + 15); // возможно, курсор идёт к вкладке
        At(15 + IslandModel.HoverDelay);
        Assert.True(_model.IsTucked);
        Assert.Equal(IslandMode.Panel, At(15 + IslandModel.CoveredHoverDelay));
        Assert.False(_model.IsTucked || _model.LetsClicksThrough);
    }

    [Fact]
    public void PeekLastsSixSecondsAndReplacesOtherHints()
    {
        var model = new IslandModel();
        model.ShowVolume(0);
        model.ShowPeek(0.5);
        Assert.Equal(IslandMode.Peek, model.Update(0.5));
        Assert.Equal(6.5, model.NextChange);
        model.ShowBrightness(1);
        Assert.Equal(IslandMode.Brightness, model.Update(1));
        Assert.Equal(IslandMode.Rest, model.Update(1 + IslandModel.VolumeDuration));
    }

    [Fact]
    public void PeekCanBeAskedToStayButNeverPushesOutTheVolume()
    {
        var model = new IslandModel();
        model.ShowPeek(0);
        model.ExtendPeek(9);
        Assert.Equal(IslandMode.Peek, model.Update(8.9));
        Assert.Equal(IslandMode.Rest, model.Update(9));

        model.ShowPeek(10, double.PositiveInfinity); // на звонок ещё не ответили
        model.ExtendPeek(19);
        Assert.Equal(IslandMode.Peek, model.Update(100));

        model.ShowVolume(101);
        model.ExtendPeek(109);
        Assert.Equal(IslandMode.Volume, model.Update(101));
        Assert.Equal(IslandMode.Rest, model.Update(103));

        model.ShowPeek(110);
        model.HidePeek();
        Assert.Equal(IslandMode.Rest, model.Update(110));
    }

    [Fact]
    public void ThereIsRoomForPeekOnlyOnACollapsedVisibleIsland()
    {
        var model = new IslandModel();
        Assert.True(model.CanShowPeek);
        model.Click();
        Assert.False(model.CanShowPeek);
        model.ShowPeek(1);
        Assert.Equal(IslandMode.Panel, model.Update(1));
        model.Close();
        Assert.True(model.CanShowPeek);
        Assert.Equal(IslandMode.Rest, model.Update(2)); // показанное при раскрытой панели не появляется потом
        model.SetHidden(true);
        Assert.False(model.CanShowPeek);
        model.ShowPeek(3);
        model.SetHidden(false);
        Assert.Equal(IslandMode.Rest, model.Update(3));
    }

    [Fact]
    public void Panel_stays_while_somebody_types_wherever_the_pointer_is()
    {
        OpenPanel();
        _model.Hold(true, T + 1);
        _model.PointerLeave(T + 2);
        Assert.Equal(IslandMode.Panel, At(1000));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
        _model.Hold(false, T + 1000);
        Assert.Equal(IslandMode.Panel, At(1000 + IslandModel.CloseDelay - 0.01));
        Assert.Equal(IslandMode.Rest, At(1000 + IslandModel.CloseDelay + 0.01));
    }

    [Fact]
    public void Typing_begun_just_after_the_pointer_left_keeps_the_panel()
    {
        OpenPanel();
        _model.PointerLeave(T + 1);
        _model.Hold(true, T + 1.1);
        Assert.Equal(IslandMode.Panel, At(10));
    }

    [Fact]
    public void Finished_typing_does_not_close_the_panel_under_the_pointer()
    {
        OpenPanel();
        _model.Hold(true, T + 1);
        _model.Hold(false, T + 2);
        Assert.Equal(IslandMode.Panel, At(1000));
        _model.PointerLeave(T + 1000);
        Assert.Equal(IslandMode.Rest, At(1001));
    }

    [Fact]
    public void Result_of_typing_is_shown_a_little_longer()
    {
        OpenPanel();
        _model.Hold(true, T + 1);
        _model.PointerLeave(T + 2);
        _model.Hold(false, T + 3, IslandModel.ResultDelay);
        Assert.Equal(IslandMode.Panel, At(3 + IslandModel.ResultDelay - 0.01));
        Assert.Equal(IslandMode.Rest, At(3 + IslandModel.ResultDelay + 0.01));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closed_or_hidden_panel_forgets_about_typing(bool isHidden)
    {
        OpenPanel();
        _model.Hold(true, T + 1);
        if (isHidden) _model.SetHidden(true);
        else _model.Close();
        _model.SetHidden(false);
        Assert.Equal(IslandMode.Rest, At(2));
        OpenPanel(3);
        _model.PointerLeave(T + 4);
        Assert.Equal(IslandMode.Rest, At(5));
    }

    [Fact]
    public void Closed_panel_cannot_be_held()
    {
        _model.Hold(true, T);
        OpenPanel(1);
        _model.PointerLeave(T + 2);
        Assert.Equal(IslandMode.Rest, At(3));
    }

    [Fact]
    public void Card_opened_by_a_key_leaves_by_itself()
    {
        _model.OpenByKey(T);
        Assert.Equal(IslandMode.Panel, At(0));
        Assert.Equal(T + IslandModel.GlanceDuration, _model.NextChange);
        _model.OpenByKey(T + 5); // клавишу нажали снова: например, следующий трек
        Assert.Equal(IslandMode.Panel, At(IslandModel.GlanceDuration + 1));
        Assert.Equal(IslandMode.Rest, At(5 + IslandModel.GlanceDuration));
    }

    [Fact]
    public void Mouse_and_typing_keep_the_card()
    {
        _model.OpenByKey(T);
        _model.PointerEnter(T + 1);
        Assert.Equal(IslandMode.Panel, At(60));
        _model.PointerLeave(T + 60);
        Assert.Equal(IslandMode.Rest, At(60 + IslandModel.CloseDelay));

        _model.OpenByKey(T + 100);
        _model.Hold(true, T + 100);
        _model.OpenByKey(T + 101);
        Assert.Equal(IslandMode.Panel, At(500));
        _model.Hold(false, T + 500);
        Assert.Equal(IslandMode.Rest, At(501));
    }

    [Fact]
    public void Hidden_island_does_not_open_by_a_key()
    {
        _model.SetHidden(true);
        _model.OpenByKey(T);
        _model.SetHidden(false);
        Assert.Equal(IslandMode.Rest, At(0));
    }

    [Fact]
    public void Hover_can_be_switched_off()
    {
        _model.OpensOnHover = false;
        _model.PointerEnter(T);
        Assert.Equal(IslandMode.Rest, At(10));
        Assert.True(_model.IsPointerOver); // капсула всё равно отзывается
        _model.Click();
        Assert.Equal(IslandMode.Panel, At(10));
        _model.PointerLeave(T + 11);
        Assert.Equal(IslandMode.Rest, At(12));

        _model.ShowPeek(T + 20);
        _model.PointerEnter(T + 20 + IslandModel.PeekDuration - 0.1);
        Assert.Equal(IslandMode.Peek, At(20 + IslandModel.PeekDuration + 0.2)); // за сообщением пришли, и дочитать его ещё можно
        Assert.Equal(IslandMode.Rest, At(20 + IslandModel.PeekDuration + 1));
    }

    [Fact]
    public void Files_held_over_the_island_come_first()
    {
        OpenPanel();
        _model.SetDropping(true);
        Assert.Equal(IslandMode.Drop, At(0));
        _model.PointerEnter(T + 1);
        _model.Click();
        _model.ShowVolume(T + 1);
        Assert.Equal(IslandMode.Drop, At(5));
        _model.SetDropping(false);
        Assert.Equal(IslandMode.Rest, At(5));
        _model.SetHidden(true);
        _model.SetDropping(true);
        Assert.Equal(IslandMode.Hidden, At(6));
    }

    [Fact]
    public void Card_does_not_jump_out_from_under_the_hand()
    {
        _model.PointerEnter(T);
        Assert.False(_model.Linger(true, T + 0.1));
        Assert.Equal(IslandMode.Rest, At(10));
        Assert.True(_model.Linger(false, T + 10));
        Assert.False(_model.Linger(false, T + 10.1)); // само движение ожидания не продлевает
        Assert.Equal(IslandMode.Rest, At(10 + IslandModel.HoverDelay - 0.01));
        Assert.Equal(IslandMode.Panel, At(10 + IslandModel.HoverDelay));
    }

    [Fact]
    public void Another_part_of_the_island_starts_the_wait_again()
    {
        _model.PointerEnter(T); // пришли слева, а шли к файлам, которые лежат справа
        _model.Restart(T + 0.2);
        Assert.Equal(IslandMode.Rest, At(0.2 + IslandModel.HoverDelay - 0.01));
        Assert.Equal(IslandMode.Panel, At(0.2 + IslandModel.HoverDelay));

        _model.Close(); // карточку закрыли, а курсор ещё над островом: переход с одной части на другую её не возвращает
        _model.Restart(T + 5);
        Assert.Equal(IslandMode.Rest, At(20));
    }

    [Fact]
    public void Tucked_island_waits_longer_after_the_change_of_part()
    {
        _model.SetCovered(true);
        At(0);
        _model.PointerEnter(T);
        _model.Restart(T + 0.3);
        Assert.Equal(IslandMode.Rest, At(0.3 + IslandModel.CoveredHoverDelay - 0.01));
        Assert.Equal(IslandMode.Panel, At(0.3 + IslandModel.CoveredHoverDelay));
    }

    [Fact]
    public void Closed_card_does_not_return_when_the_mouse_moves()
    {
        OpenPanel();
        _model.Close();
        Assert.False(_model.Linger(false, T + 1));
        Assert.False(_model.Linger(true, T + 2));
        Assert.False(_model.Linger(false, T + 3));
        Assert.Equal(IslandMode.Rest, At(20));
    }

    [Fact]
    public void Result_stays_even_if_the_card_slips_from_under_the_pointer()
    {
        _model.PointerEnter(T);
        _model.Click();
        At(0);
        _model.Hold(true, T + 1);
        _model.Hold(false, T + 2, IslandModel.ResultDelay); // выбрали слово, и карточка стала ниже
        _model.PointerLeave(T + 2);
        Assert.Equal(IslandMode.Panel, At(2 + IslandModel.ResultDelay - 0.01));
        Assert.NotEqual(IslandMode.Panel, At(2 + IslandModel.ResultDelay));

        _model.Click();
        At(10);
        _model.Hold(true, T + 10);
        _model.Hold(false, T + 11); // просто передумали
        _model.PointerLeave(T + 11);
        Assert.NotEqual(IslandMode.Panel, At(11 + IslandModel.CloseDelay));
    }

    [Fact]
    public void Notification_waits_under_the_pointer_and_does_not_turn_into_a_card()
    {
        _model.HoldsPeek = true;
        _model.ShowPeek(T);
        At(0);
        _model.PointerEnter(T + 1);
        for (double at = 1; at < 30; at += 0.5) Assert.Equal(IslandMode.Peek, At(at)); // и карточка не раскрылась, и само не ушло
        _model.PointerLeave(T + 30);
        Assert.Equal(IslandMode.Peek, At(30 + IslandModel.ReadDelay - 0.6));
        Assert.Equal(IslandMode.Rest, At(30 + IslandModel.ReadDelay));

        _model.HoldsPeek = false; // а напоминание под курсором раскрывается календарём
        _model.ShowPeek(T + 40);
        At(40);
        _model.PointerEnter(T + 41);
        Assert.Equal(IslandMode.Panel, At(41 + IslandModel.CoveredHoverDelay));
    }

    [Fact]
    public void Notification_that_comes_under_the_pointer_is_not_covered_by_a_card()
    {
        At(0);
        _model.PointerEnter(T); // остров собрался раскрыться
        At(0.1);
        _model.HoldsPeek = true;
        _model.ShowPeek(T + 0.1);
        for (double at = 0.1; at < 12; at += 0.1) Assert.Equal(IslandMode.Peek, At(at));

        _model.HoldsPeek = false; // мышь давно никто не трогал: сообщение уходит, как обычно, и карточку за собой не открывает
        Assert.Equal(IslandMode.Rest, At(12 + IslandModel.ReadDelay));
        Assert.Equal(IslandMode.Rest, At(60));
    }

    [Fact]
    public void Island_comes_out_for_files_and_stays_a_little()
    {
        _model.SetCovered(true);
        At(0);
        Assert.True(_model.IsTucked);
        _model.AwaitFiles(double.PositiveInfinity); // где-то начали тащить файл
        At(1);
        Assert.False(_model.IsTucked);
        Assert.False(_model.LetsClicksThrough); // иначе бросили бы в окно под ним
        _model.ShowVolume(T + 1);
        At(1.1);
        Assert.Equal(IslandMode.Volume, _model.Mode);
        Assert.False(_model.LetsClicksThrough);
        At(8);
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
        _model.AwaitFiles(T + 10); // положили
        At(9);
        Assert.False(_model.IsTucked);
        Assert.Equal(T + 10, _model.NextChange);
        At(10);
        Assert.True(_model.IsTucked);
    }
}
