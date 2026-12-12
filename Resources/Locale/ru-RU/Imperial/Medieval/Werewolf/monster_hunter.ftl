calendar-event-lycantropy-monster-hunter-name = Охотник на монстров
calendar-event-lycantropy-monster-hunter-desc = На остров прибывает наёмный охотник на чудовищ со связями в гильдиях серебряного дела и алхимии.

roles-antag-lycantropy-monster-hunter-objective = Избавиться от болезни ликантропии любым доступным вам способом с приоритетом минимизации жертв.

ghost-role-information-lycantropy-monster-hunter-description = Вы — опытный охотник на монстров. Найдите укромное место, установите свою торговую яму и избавьтесь от болезни ликантропии любым доступным вам способом с приоритетом минимизации жертв.
ghost-role-information-lycantropy-monster-hunter-rules = Вы должны избавиться от болезни ликантропии любым доступным вам способом с приоритетом минимизации жертв. Носите крест постоянно; если вас заразили — вы обязаны пройти курс лечения. Вас обучали охоте на нечисть, вы не можете сбиться с пути.

ghost-role-information-lycantropy-direwolf-name = Лютоволк
ghost-role-information-lycantropy-direwolf-description = Вы — порождённый проклятой кровью лютоволк. Защищайте логово и стаю от смертных.
ghost-role-information-lycantropy-direwolf-rules = Вы подчиняетесь стае лютоволков и защищаете своё логово. Не атакуйте Прародителя, вервульфов и ликантропов.

ent-MedievalMobMonsterHunterWerewolf = {ent-MedievalMobMonsterHunterBase}
    .desc = {ent-MedievalMobMonsterHunterBase.desc}
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalMonsterHunterWerewolfGhostRoleSpawner = {ent-MedievalMonsterHunterGhostRoleSpawner}
    .desc = Спавнит роль охотника на монстров для режима ликантропии.
    .suffix = { "Средневековье, Ликантропы" }

ent-LycantropyMonsterHunterSpawnMarker = маркер спавна Охотника на монстров
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalHunterShopHole = торговая яма охотника
    .desc = Тайный канал снабжения ордена зверобоев. При разрушении обращается в разорённую яму.
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalHunterShopHoleRuined = разрушенная торговая яма охотника
    .desc = Разбитый канал снабжения зверобоев. Если её ударит ликантроп, на этом месте прорвётся логово лютоволков.
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalHealSlashPotionBottle = флакон зелья лечения порезов
    .desc = Небольшой флакон с 15 ед. эликсира, заживляющего порезы.

ent-MedievalHealBluntPotionBottle = флакон зелья лечения ушибов
    .desc = Небольшой флакон с 15 ед. эликсира, снимающего ушибы и гематомы.

health-examinable-hunter-pit-none = Видимые повреждения ямы отсутствуют.
health-examinable-hunter-pit-Blunt-8 = [color=orange]Края ямы слегка помяты.[/color]
health-examinable-hunter-pit-Blunt-15 = [color=red]Стенки ямы заметно проломлены.[/color]
health-examinable-hunter-pit-Blunt-30 = [color=crimson]Яма сильно помята и осыпается![/color]
health-examinable-hunter-pit-Blunt-50 = [color=crimson]Конструкция ямы почти раздроблена![/color]
health-examinable-hunter-pit-Slash-8 = [color=orange]Балки ямы слегка поцарапаны.[/color]
health-examinable-hunter-pit-Slash-15 = [color=red]На яме видны глубокие порезы.[/color]
health-examinable-hunter-pit-Slash-30 = [color=crimson]Яма сильно порезана и треснула![/color]
health-examinable-hunter-pit-Slash-50 = [color=crimson]Яма едва держится, изорванная когтями![/color]
health-examinable-hunter-pit-Piercing-8 = [color=orange]В обшивке ямы заметны мелкие пробоины.[/color]
health-examinable-hunter-pit-Piercing-15 = [color=red]Обшивка ямы изрешечена ударами.[/color]
health-examinable-hunter-pit-Piercing-30 = [color=crimson]В яме зияют крупные проломы![/color]
health-examinable-hunter-pit-Piercing-50 = [color=crimson]Яма разворочена колющими ударами![/color]
health-examinable-hunter-pit-Heat-8 = [color=orange]Края ямы слегка опалены.[/color]
health-examinable-hunter-pit-Heat-15 = [color=red]Яма почернела и обуглилась.[/color]
health-examinable-hunter-pit-Heat-30 = [color=crimson]Яма сильно обгорела![/color]
health-examinable-hunter-pit-Heat-50 = [color=crimson]Яма почти выгорела дотла![/color]
health-examinable-hunter-pit-Structural-8 = [color=orange]Несущие крепления слегка расшатаны.[/color]
health-examinable-hunter-pit-Structural-15 = [color=red]Несущие балки заметно повреждены.[/color]
health-examinable-hunter-pit-Structural-30 = [color=crimson]Каркас ямы серьёзно разрушен![/color]
health-examinable-hunter-pit-Structural-50 = [color=crimson]Яма на грани обрушения![/color]

ent-MedievalHunterShopPlacer = сфера торга охотника
    .desc = Сфера, позволяющая открыть торговую яму охотника на выбранном свободном месте.
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalMobDirewolf = лютоволк
    .desc = Огромный свирепый зверь, порождённый проклятой кровью. Не трогает ликантропов.
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalLycantropyDirewolfLair = логово лютоволков
    .desc = Проклятое логово, выросшее на месте разорённой торговой ямы. Порождает лютоволков, пока не будет уничтожено.
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalLycantropyCureBottle = флакон лекарства от ликантропии
    .desc = Содержит 15 ед. очищающего эликсира. Полный курс: 3 приёма по 5 ед. (1-й — старт курса, 2-й — во второй половине кулдауна от 50%, 3-й — в конце кулдауна от 75%). Излечение наступает при 2-м наступлении исходной стадии дня/ночи.
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalArrowBundle5 = связка железных стрел (5 шт.)
    .desc = Перевязанная связка из 5 железных стрел. Используйте в руке, чтобы развязать.
    .suffix = { "Средневековье" }

ent-MedievalBoltBundle5 = связка арбалетных болтов (5 шт.)
    .desc = Перевязанная связка из 5 железных болтов для арбалета. Используйте в руке, чтобы развязать.
    .suffix = { "Средневековье" }

ent-MedievalQuiverHunterBolt6 = простой кожаный колчан
    .desc = Кожаный колчан охотника на 6 железных болтов.
    .suffix = { "Средневековье, Ликантропы" }

reagent-name-medieval-lycan-cure = эликсир очищения от ликантропии
reagent-desc-medieval-lycan-cure = Алхимическое лекарство, выжигающее проклятие Зайго из крови. Курс из 3 приёмов по 5 ед.: 1-й запускает таймер, 2-й — после середины кулдауна (от 50%), 3-й — ближе к концу кулдауна (от 75%).

reagent-effect-guidebook-lycantropy-cure = Очищает кровь от ликантропии за 3 приёма по 5 ед. (начало, с 50% и с 75% кулдауна) к 2-му наступлению исходной стадии

alerts-medieval-lycantropy-cure-active-name = Курс излечения от ликантропии
alerts-medieval-lycantropy-cure-active-desc = Курс из 3 приёмов по 5 ед. (запуск на 2 цикла): 1-я доза уже принята; 2-ю примите после половины кулдауна (от 50% таймера); 3-ю — в последней четверти (от 75% таймера, ближе к концу). Критическое состояние снимает защиту от Кровавой луны, а любое обращение в волка срывает лечение!

popup-lycantropy-cure-need-human = Лекарство не усваивается в зверином облике. Примите его в человеческом виде!
popup-lycantropy-cure-useless = Вы не заражены ликантропией — эликсир оказался бесполезен.
popup-lycantropy-cure-immune = Ваша кровь уже выработала невосприимчивость к повторному излечению.
popup-lycantropy-cure-need-more = После усвоения не хватило {$amount} ед. эликсира для запуска курса (требуется 5 ед.).
popup-lycantropy-cure-started = Курс лечения начат (приём 1/3)! 2-ю дозу (5 ед.) нужно принять после половины кулдауна (от 50%), а 3-ю (5 ед.) — ближе к концу (от 75%).
popup-lycantropy-cure-too-early-dose2 = Ещё рано для 2-го приёма — дождитесь середины кулдауна (отметки 50%)!
popup-lycantropy-cure-dose2-ready = Пройдена половина кулдауна (50%)! Пора принять 2-ю дозу эликсира (5 ед.).
popup-lycantropy-cure-dose2-complete = Приём 2/3 засчитан! Финальную 3-ю дозу (5 ед.) нужно принять в последней четверти кулдауна (от 75%, ближе к концу).
popup-lycantropy-cure-too-early-dose3 = Ещё рано для финального 3-го приёма — дождитесь последней четверти кулдауна (75%)!
popup-lycantropy-cure-dose3-ready = Идёт последняя четверть кулдауна (75%)! Примите финальную 3-ю дозу эликсира (5 ед.) до окончания таймера.
popup-lycantropy-cure-dose3-complete = Приём 3/3 засчитан! Дождитесь 2-го наступления исходной стадии для полного исцеления.
popup-lycantropy-cure-all-doses-taken = Все 3 приёма курса уже приняты — ожидайте завершения лечения.
popup-lycantropy-cure-crit-protection-lost = Критическое состояние лишило вас защиты лечения от Кровавой луны!
popup-lycantropy-cure-interrupted-morph = Обращение в волка сорвало курс лечения от ликантропии!
popup-lycantropy-cure-failed-incomplete = Курс лечения не был завершён в полном объёме и сорвался!
popup-lycantropy-cure-success = Проклятие Зайго полностью выжжено из вашей крови — вы исцелены!
popup-lycantropy-cross-protected = Надетый крест сдерживает проклятие обращения!

popup-lycantropy-hunter-shop-hunter-only = Установить торговую яму может только охотник на монстров.
popup-lycantropy-hunter-shop-invalid-tile = Нельзя установить торговую яму здесь.
popup-lycantropy-hunter-shop-blocked = Выбранное место занято или заблокировано.
popup-lycantropy-hunter-shop-placed = Вы открываете тайную торговую яму охотника.
popup-lycantropy-hunter-shop-access-denied = К этой торговой яме имеет доступ только её владелец-охотник.
popup-lycantropy-hunter-shop-need-full-hp = Подобрать торговую яму можно только при полном здоровье!
popup-lycantropy-hunter-shop-move-cooldown = Перенести торговую яму можно только раз в 10 минут (осталось {$minutes} мин.).
popup-lycantropy-hunter-shop-collect-items-first = Сначала заберите купленные товары и отмените свои заявки в яме!
popup-lycantropy-hunter-shop-packed = Вы  забрали торговую сферу.
verb-lycantropy-hunter-shop-move = Перенести торговую яму
examine-lycantropy-hunter-shop-hp = [color={$color}]Прочность: {$current} / {$max}[/color]
examine-lycantropy-hunter-shop-ruined-hint = [color=crimson]Если по разорённой яме ударит ликантроп — прорвётся логово лютоволков![/color]
popup-lycantropy-infection-blocked-medallion = Медальон защиты от тёмных сил отразил проклятие заражения!

store-currency-display-hunt-point = Очки охоты

event-shop-monster-hunter-title = Торговая яма Охотника на монстров
event-shop-category-monster-hunter-weapons = Оружие
event-shop-category-monster-hunter-armor = Броня
event-shop-category-monster-hunter-misc = Прочее

construction-recipe-chaplain-wood-cross = Деревянный крест
construction-recipe-chaplain-wood-cross-desc = Простой деревянный крест, сдерживающий ликантропию и способный впитывать очки охоты.

guide-entry-medieval-monster-hunter-name = Руководство Охотника на монстров

ent-MedievalHunterGuidebook = руководство охотника на монстров
    .desc = Потёртая памятка ордена о задачах охотника, добыче очков охоты и борьбе с ликантропией.
    .suffix = { "Средневековье, Ликантропы" }

ent-MedievalHunterReinforcementParchment = пергамент о запросе подкрепления
    .desc = Официальная грамота ордена. Использование в руке запускает событие прибытия нового охотника на монстров.
    .suffix = { "Средневековье, Ликантропы" }

popup-lycantropy-hunter-reinforcement-sent = Вы отправили грамоту — на остров прибудет подкрепление охотников!
popup-lycantropy-hunter-reinforcement-no-targets = Живых ликантропов не осталось — подкрепление сейчас не требуется.

ent-MedievalHunterWeaponKit = свёрток снаряжения охотника
    .desc = Позволяет выбрать лук со стрелами в колчане, арбалет с 6 болтами в колчане или стальной длинный меч с 2 зельями от порезов.
    .suffix = { "Средневековье, Ликантропы" }

hunter-kit-weapon-title = Снаряжение охотника
hunter-kit-weapon-hint = Выберите стартовый комплект оружия на правой странице и подтвердите выбор. После получения свёрток исчезнет.
hunter-kit-weapon-falshion-desc = Надёжный стальной длинный меч с высоким уроном в ближнем бою и 2 флакона зелья лечения порезов.
hunter-kit-ranged-crossbow-name = Арбалет и колчан с болтами
hunter-kit-ranged-crossbow-desc = Выдаёт арбалет и кожаный колчан с 6 железными болтами.
hunter-kit-ranged-bow-name = Лук и колчан со стрелами
hunter-kit-ranged-bow-desc = Выдаёт короткий лук и простой кожаный колчан (24 железные стрелы).

popup-lycantropy-hunter-shop-need-revents = Для покупки 1 очка охоты требуется минимум {$cost} ревентов.
popup-lycantropy-hunter-shop-bought-points = Обменено {$revents} рев. на {$points} очк. охоты (баланс: {$balance}).
popup-lycantropy-hunter-cross-empty = В этом кресте ещё нет накопленных очков охоты.
popup-lycantropy-hunter-cross-turned-in = Крест сдан в яму: +{$points} очк. охоты (баланс: {$balance}).

popup-lycantropy-cross-execute-start = Вы начинаете казнь ликантропа крестом (7 сек.)...
popup-lycantropy-cross-execute-reward = Удар крестом очистил тело! +{$points} очк. охоты (в кресте: {$total}). Тело больше нельзя воскресить.
popup-lycantropy-cross-execute-no-reward = Удар крестом сделал тело невоскрешаемым, но очки за этого персонажа уже получены.
popup-lycantropy-cross-kiss-reward = Вы поцеловали крест с благодарностью исцелённого: +{$points} очк. охоты (в кресте: {$total}).
popup-lycantropy-cross-kiss-already = Вы уже даровали очки за поцелуй креста ранее.
popup-lycantropy-cross-infection-reward = Надетый крест впитал попытку заражения: +{$points} очк. охоты (в кресте: {$total}).

verb-lycantropy-cross-kiss = Поцеловать крест
examine-lycantropy-cross-hunt-points = [color={$color}]Накоплено очков охоты: {$points}[/color]
unrevivable-lycantropy-hunter-cross = Тело сожжено освящённым крестом и не подлежит воскрешению.

cmd-lycancure-duration-desc = Задаёт тестовую длительность курса лечения от ликантропии в секундах (0 — сброс).
cmd-lycancure-duration-help = Использование: lycancure_duration <секунды|0>
cmd-lycancure-duration-set = Установлена тестовая длительность лечения: {$seconds} сек. (обновлено активных курсов: {$count}).
cmd-lycancure-duration-reset = Тестовая длительность лечения сброшена на стандартный цикл.
cmd-lycancure-step-desc = Переводит все активные курсы лечения на следующий этап (50%, 75%, завершение).
cmd-lycancure-step-help = Использование: lycancure_step
cmd-lycancure-step-done = Продвинуто активных курсов лечения: {$count}.
