# Задачи Google на острове

**[In English below.](#google-tasks-on-the-island)**

Google не включает задачи в ссылку на календарь. Но их может отдать маленький сценарий в вашей же учётной записи: он ответит острову списком невыполненных задач. Настроить его нужно один раз, это несколько минут.

## Как подключить

1. Откройте [script.new](https://script.new). Появится новый пустой проект. Если в браузере несколько учётных записей Google, откроется первая из них; когда задачи в другой, сделайте это в приватном окне и войдите только в неё.
2. Сотрите всё, что есть в редакторе, вставьте [сценарий](#сценарий) и сохраните: Ctrl+S.
3. Слева, рядом со словом «Сервисы» (Services), нажмите «+», выберите в списке Tasks API и нажмите «Добавить» (Add).
4. Справа вверху нажмите «Начать развертывание» (Deploy), «Новое развертывание» (New deployment), потом шестерёнку и «Веб-приложение» (Web app). Запускать от вашего имени (Execute as: Me), доступ «Все» (Who has access: Anyone). Вариант «Все, у кого есть аккаунт Google» не подойдёт: остров в Google не входит. Внизу ещё раз «Начать развертывание» (Deploy).
5. Google попросит доступ к задачам и предупредит, что не проверял это приложение. Так и должно быть: его автор — вы. Нажмите «Дополнительные настройки» (Advanced), «Перейти на страницу…» (Go to…) и разрешите доступ.
6. Скопируйте ссылку на веб-приложение, она кончается на `/exec`, и вставьте её в настройках острова: «Календарь», «По ссылке».

Google иногда меняет названия кнопок, поэтому у вас они могут звучать чуть иначе.

## Сценарий

```js
// Задачи Google для острова: все невыполненные, у которых есть день или крайний срок.
// Google Tasks for the island: every open task that has a date or a deadline.
function doGet() {
  const lines = ['BEGIN:VCALENDAR', 'VERSION:2.0', 'PRODID:-//Dynamic Island//Google Tasks//EN'];
  for (const list of readAll(pageToken => Tasks.Tasklists.list({ maxResults: 100, pageToken }))) {
    for (const task of readAll(pageToken => Tasks.Tasks.list(list.id, { maxResults: 100, showCompleted: false, showAssigned: true, pageToken }))) {
      const last = task.deadline && task.deadline.date;
      if (!task.due && !last) continue;
      lines.push('BEGIN:VTODO', 'UID:' + task.id);
      if (task.due) lines.push('DTSTART;VALUE=DATE:' + task.due.slice(0, 10).replace(/-/g, ''));
      if (last) lines.push('DUE;VALUE=DATE:' + (last.year * 10000 + last.month * 100 + last.day));
      lines.push('SUMMARY:' + (task.title || '').replace(/\s+/g, ' ').replace(/[\\;,]/g, '\\$&'), 'END:VTODO');
    }
  }
  lines.push('END:VCALENDAR', '');
  return ContentService.createTextOutput(lines.join('\r\n')).setMimeType(ContentService.MimeType.ICAL);
}

function readAll(readPage) {
  const items = [];
  let pageToken;
  do {
    const page = readPage(pageToken);
    items.push(...(page.items || []));
    pageToken = page.nextPageToken;
  } while (pageToken);
  return items;
}
```

## Что будет видно

- Задача стоит на своём дне, после событий с часами, а если у неё есть крайний срок, то и на нём. Пропущенные, за этот и прошлый месяц, идут в конце сегодняшнего списка. Задачи без даты в календарь не попадают.
- **Часов у задачи не будет**, и напоминать о ней остров не станет: программам Google [сообщает только день](https://developers.google.com/workspace/tasks/reference/rest/v1/tasks). Если важно время, создайте в Google Календаре не задачу, а мероприятие: оно придёт по ссылке на календарь вместе с часами.
- Повторяющаяся задача видна только ближайшим разом: следующий Google заводит, когда сделан этот. Бывает, что после нескольких повторений он перестаёт отдавать такую задачу программам. Надёжнее повторяющееся мероприятие.
- Выполненная исчезает через несколько секунд после того, как вы откроете календарь, а сама собой — в течение получаса.

## Если не получилось

| Остров пишет | Почему |
|---|---|
| Сценарий не ответил, проверьте доступ «Все» | Доступ открыт не всем или не добавлен сервис Tasks (шаг 3). Нажмите «Управление развертываниями» (Manage deployments) и карандаш, там же выберите доступ «Все» и «Новая версия» (New version), потом «Начать развертывание» (Deploy). Ссылка останется прежней, и остров спросит её снова, когда вы вернётесь в его настройки. В учётной записи организации доступ «Все» может запрещать администратор. |
| Нужна ссылка, которая кончается на /exec | Вставлен адрес редактора, самих задач или пробная ссылка, которая кончается на `/dev`. |
| Ссылка не работает | Она скопирована не целиком, или развёртывание удалено. |
| Подключены, но на два месяца вперёд их нет | У задач нет даты, или сценарий создан не в той учётной записи, где они лежат. |

**Ссылка тайная:** названия ваших задач по ней прочтёт любой, кому вы её дадите. Остров хранит её зашифрованной, а сценарий задачи только читает. Закрыть доступ можно в любой момент: «Управление развертываниями», «В архив» (Archive).

---

# Google Tasks on the island

Google leaves tasks out of the calendar link. A small script in your own account can hand them over: it answers the island with the list of open tasks. You set it up once, and it takes a few minutes.

## How to connect

1. Open [script.new](https://script.new). A new empty project appears. If your browser is signed in to several Google accounts, it opens in the first one; when the tasks are in another, do this in a private window and sign in only there.
2. Delete everything in the editor, paste the [script](#сценарий) and save it with Ctrl+S.
3. On the left, next to Services, click “+”, choose Tasks API in the list and click Add.
4. At the top right click Deploy, New deployment, then the gear and Web app. Execute as: Me. Who has access: Anyone. “Anyone with Google account” won't do, because the island doesn't sign in to Google. Then click Deploy at the bottom.
5. Google asks for access to your tasks and warns that it hasn't verified this app. That is expected: you are its author. Click Advanced, Go to…, and allow access.
6. Copy the web app link, it ends in `/exec`, and paste it in the island settings: Calendar, By link.

## What you'll see

- A task stands on its day, after the events that have hours, and on its deadline if it has one. Missed ones from this month and the last come at the end of today's list. Tasks without a date don't get into the calendar.
- **Tasks have no hours**, and the island doesn't remind you of them: Google [tells programs only the day](https://developers.google.com/workspace/tasks/reference/rest/v1/tasks). When the hour matters, create an event in Google Calendar instead of a task: it comes with the calendar link, hours included.
- Only the nearest occurrence of a repeating task is visible: Google creates the next one when this one is done. Sometimes, after a few repetitions, it stops handing such a task to programs. A repeating event is more reliable.
- A completed task disappears a few seconds after you open the calendar, or within half an hour by itself.

## If it didn't work

| The island says | Why |
|---|---|
| The script didn't answer, check that anyone has access | Access isn't open to anyone, or the Tasks service isn't added (step 3). Click Manage deployments and the pencil, choose access for Anyone and New version there, then Deploy. The link stays the same, and the island asks it again when you return to its settings. In a company account the administrator may forbid access for anyone. |
| The right link ends in /exec | You pasted the address of the editor, of the tasks themselves, or a test link, which ends in `/dev`. |
| The link doesn't work | It wasn't copied in full, or the deployment is gone. |
| Connected, but there are none for the next two months | The tasks have no date, or the script was created in another account, not the one that holds them. |

**The link is secret:** anyone you give it to can read the titles of your tasks. The island keeps it encrypted, and the script only reads your tasks. You can close the access at any time: Manage deployments, Archive.
