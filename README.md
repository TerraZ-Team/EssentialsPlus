# EssentialsPlus для Vega

В ветке `vega` плагин собирается из [vega/EssentialsPlus.csproj](vega/EssentialsPlus.csproj). Для версии 3.2 нужны .NET 11 SDK и сборка Vega с `PluginPlayer.TogglePvpAsync`, `WorldEnvironmentPatch.ToggleTimeFreeze` и `PluginCommandContext.PrepareDeferredCommand`. В RC24 этих операций ещё нет. По умолчанию проект ищет SDK в соседнем репозитории `../Vega`. Другой путь можно указать через `-p:VegaRoot=C:\src\Vega`.

```powershell
dotnet build vega/EssentialsPlus.csproj -c Release
dotnet run --project vega-tests/EssentialsPlus.Tests.csproj -c Release
```

Скопируйте `vega/bin/Release/net11.0/EssentialsPlus.dll` в `ServerPlugins` сервера, собранного с той же версией SDK. В DLL встроены английские, русские, немецкие, французские и испанские сообщения. Плагин не изменяет группы и права.

| Команда | Право | Что делает |
| --- | --- | --- |
| `/find`, `/f` | `essentials.find` | `/find <c\|i\|n\|t\|w\|pa> <текст> [страница]` ищет команды с правами, предметы для размещения, NPC, блоки, стены и краски. Также работают полные имена категорий и варианты с дефисом. |
| `/send` | `essentials.send` | `/send [r,g,b] <текст>` публикует сообщение в текущем мире. При отсутствии RGB использует цвет группы аккаунта или белый. |
| `/freezetime`, `/ft` | `essentials.freezetime` | Останавливает или возобновляет течение времени в текущем мире. |
| `/pvp [игрок]`, `/togglepvp`, `/togpvp` | `essentials.pvp` | Переключает PvP. При указании имени или номера слота дополнительно требуется `essentials.pvp.other`. |
| `/timecmd [-r\|-repeat] <время> <команда...>` | `essentials.timecmd` | Выполняет команду от имени текущего игрока через заданное время. Аргументы `-r` и `-repeat` включают повтор. |
| `/timecmd cancel` | `essentials.timecmd` | Отменяет будущие запуски для текущего игрока. Уже начатые действия могут завершиться. |
| `/kickall [причина]` | `essentials.kickall` | Отключает обычных авторизованных игроков текущего мира через штатный механизм Vega. |
| `/more [all]` | `essentials.more` | Пополняет выбранную стопку до лимита предмета. С аргументом `all` пополняет все подходящие стопки в основном инвентаре, кроме монет. |
| `/ruler` | `essentials.ruler` | После `/ruler 1` и `/ruler 2` щёлкните по выбранным блокам инструментом или поставьте провод. `/ruler` покажет размеры с учётом крайних блоков и длину диагонали. |
| `/back`, `/b` | `essentials.tp.back` | `/back [шаги]` возвращает к прежней позиции после смерти, перехода через преграду или успешной команды телепортации. Неудачный возврат сохраняет историю. |
| `/up [уровни]` | `essentials.tp.up` | Перенос через преграду вверх. |
| `/down [уровни]` | `essentials.tp.down` | Перенос на нижний этаж. |
| `/left [уровни]` | `essentials.tp.left` | Перенос влево. |
| `/right [уровни]` | `essentials.tp.right` | Перенос вправо. |

Конфигурация `config/plugins/EssentialsPlus/Essentials.json` создаётся при первом запуске. `BackPositionHistory` задаёт число сохранённых позиций от 0 до 1000. По умолчанию сохраняются 10 позиций. Точки и история принадлежат игровой сессии и очищаются при выходе или завершении авторизации. История команд не ведётся.

`/find n 50` ищет NPC по ID. При поиске по имени сначала проверяется точное совпадение, затем начало имени. `/find i` охватывает только предметы из `World.Materials`. Полный каталог предметов, префиксов и эффектов в этом интерфейсе отсутствует.

`/more` работает только для самого авторизованного игрока. Как в исходном EssentialsPlus, вручную выбранные монеты пополняются. Команда учитывает запрет подбора предметов и `/itemban`. Режим `all` пропускает запрещённые предметы. При изменении инвентаря или выбранного слота до выполнения операции команда прерывается без автоматического повтора. Синхронизация выполняется с SSC и без него. Постоянное сохранение персонажа зависит от настроек сервера.

`/back` отслеживает команды `tp`, `tppos`, `tphere`, `tpnpc`, `tpall`, `warp`, `home`, `spawn`, `return` и `rtp` при наличии права у вошедшего игрока. Телепортации через предметы напрямую не отслеживаются. Выбор места проверяет свободный объём 2×3 без жидкости на снимке мира. Мир может измениться между снимком и телепортацией.

`/kickall` доступен серверу и авторизованному игроку с полным правом `essentials.kickall`. Отключение разрешено только для групп `default` и `vip` со штатной цепочкой наследования. Команда пропускает инициатора, гостей, игроков с временными ролями, административными правами, иммунитетом `vega.admin.nokick`, равным уровнем `essentials.kickall` или непроверенной сессией. При недоступности проверки прав игрок остаётся на сервере. Ключ `-nosave` отклоняется до обработки игроков. Сохранением SSC при выходе управляет Vega.

Команда `/pvp` учитывает режим мира, готовность персонажа, ограничения экипировки и запреты плагинов. В режиме с принудительным включением или отключением PvP изменить состояние командой нельзя. Для `/ft` используется общее состояние заморозки Terraria, в том числе при ручном переключении в Journey.

### Отложенные команды

`/timecmd 1m30s /help` вызовет справку через полторы минуты. `/timecmd -r 5m /playing` будет выводить список игроков каждые пять минут до отмены. Допустимы целые значения в секундах (`s`), минутах (`m`), часах (`h`) и днях (`d`). Интервал от 1 до 2 147 483 секунд. Вложенную команду можно указать без префикса, с `/` или с `.`.

- Задание принадлежит авторизованному игровому подключению. Выход из аккаунта или мира, обрыв связи и выгрузка плагина отменяют будущие запуски. Таймеры не записываются на диск.
- При выполнении Vega повторно проверяет группу, права на обе команды и политики сервера. Смена обработчика, потеря доступа или ошибка прекращают повторы. Имя и аргументы проверяются после разбора кавычек. Разрешены до 64 слов и 2 048 символов без управляющих знаков.
- Вложенный таймер, изменение учётных записей, повышение прав, остановка сервера и другие административные операции с конфигурацией недоступны. Права консоли, временное повышение через `/su` и `/sudo` не переносятся.
- В одной сессии можно отложить до четырёх команд. На экземпляр плагина действует лимит в 64 задания. За один проход раз в 250 мс стартуют до двух команд. Повтор ожидает завершения предыдущего вызова без накопления пропущенных запусков.

Модуль не переопределяет штатный `/sudo` Vega. Выполнение команд за других игроков и `/=` из исходника в порт не входят. Старая настройка `CommandHistory` не используется. Прежний проект TShock сохранён в `src`.

### Проверка на локальном сервере

После сборки плагина, тестов и сервера под Windows выполните команду из корня EssentialsPlus. Укажите чистую сборку Vega и тестовый мир.

```powershell
python vega-tests/player_smoke.py ../Vega/src/Vega.Runtime/bin/Release/net11.0 C:\fixtures\test.wld
```

Тест запускает два экземпляра по очереди на `127.0.0.1`, каждый на своей копии мира с временной SQLite. Клиент протокола Terraria329 проверяет права, переключение PvP, заморозку времени через таймер, отмену повторов, отклонение отложенного `/sudo`, поиск NPC, запрет предмета и обновления инвентаря с SSC и без SSC.

## Оригинальная версия для TShock

![](https://img.shields.io/badge/Version-2.0.0.0-blue.svg) ![](https://img.shields.io/badge/API-2.1-green.svg)

Essentials+ is a combination of things from Essentials and things from MoreAdminCommands made better. All commands run asynchronously.
It does not include Sign Commands.

## Commands ##

    /find -> takes a variety of subcommands:
        -command -> Searches for a specific command based on input, returning matching commands and their permissions.
        -item -> Searches for a specific item based on input, returning matching items and their IDs.
        -tile -> Searches for a specific tile based on input, returning matching tiles and their IDs.
        -wall -> Searches for a specific wall based on input, returning matching walls and their IDs.
    /freezetime -> Freezes and unfreezes time.
    /kickall <flag> <reason> -> Kicks every player for <reason>. Valid flag: -nosave -> kick doesn't save SSC inventory.
    /= -> Repeats your last entered command (not including other iterations of /=).
	/more -> Maximizes item stack of held item. Subcommands:
		all -> Maximizes all stackable items in the player's inventory
    /pvp [player name] -> Enables/disables your or another player's PvP status.
    /ruler [1|2] -> Measures distance between points 1 and 2.
    /sudo [flag] <player> <command> -> Attempts to make <player> execute <command>. Valid flag: -force -> forces the command to be run, independent of <player>'s permissions. Players with the essentials.sudo.super permission can use /sudo on anyone.
    /timecmd [flag] <time> <command> -> Makes <command> execute after <time>. Valid flag: -repeat -> Makes <command> repeat every <time>
    /back [steps] -> Takes you back to your previous position. If [steps] is supplied, attempts to take you back to your positions [steps] steps ago.
    /down [levels] -> Attempts to move you down the map. If [levels] is specified, attempts to move you down [levels] times.
    /left [levels] -> Same as /down [levels], but to the left.
    /right [levels] -> Same as /down [levels], but to the right.
    /up [levels] -> Same as /down [levels], but upwards.

## Permissions ##

	essentials.find -> Grants access to the /find command.
	essentials.freezetime -> Grants access to the /freezetime command.
	essentials.kickall -> Grants access to the /kickall command.
	essentials.lastcommand -> Grants access to the /= command.
	essentials.more -> Grants access to the /more command.
	essentials.pvp -> Grants access to the /pvp command.
	essentials.pvp.other -> Grants access to the /pvp [player name] command.
	essentials.ruler -> Grants access to the /ruler command.
	essentials.send -> Grants access to the /send command.
	essentials.sudo -> Grants access to the /sudo command.
	essentials.sudo.force -> Extends the capabilities of sudo.
	essentials.sudo.super -> Allows sudo to be used on anyone.
	essentials.sudo.invisible -> Causes sudo'd commands to be executed invisibly.
	essentials.timecmd -> Grants access to the /timecmd command.
	essentials.tp.back -> Grants access to the /back command.
	essentials.tp.down -> Grants access to the /down command.
	essentials.tp.left -> Grants access to the /left command.
	essentials.tp.right -> Grants access to the /right command.
	essentials.tp.up -> Grants access to the /up command.
