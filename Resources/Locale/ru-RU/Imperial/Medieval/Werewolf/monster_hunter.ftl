calendar-event-lycantropy-monster-hunter-name = Охотник на монстров
calendar-event-lycantropy-monster-hunter-desc = На остров прибывает наёмный охотник на чудовищ со связями в гильдиях серебряного дела и алхимии.

roles-antag-monster-hunter-name = Охотник на монстров
roles-antag-monster-hunter-objective = Выслеживайте ликантропов, снабжайте людей серебряным оружием и лекарством, а также берегите свою торговую яму.

ghost-role-information-lycantropy-monster-hunter-name = Охотник на монстров
ghost-role-information-lycantropy-monster-hunter-description = Вы — опытный охотник на нечисть. Найдите укромное место, установите свою торговую яму и помогите искоренить проклятие ликантропии.
ghost-role-information-lycantropy-monster-hunter-rules = Вы действуете в интересах выживших, снабжаете их серебром и зельями, но защищайте свою торговую яму от оборотней.

ghost-role-information-lycantropy-direwolf-name = Лютоволк
ghost-role-information-lycantropy-direwolf-description = Вы — порождённый проклятой кровью лютоволк. Защищайте логово и стаю от смертных.
ghost-role-information-lycantropy-direwolf-rules = Вы подчиняетесь стае лютоволков и защищаете своё логово. Не атакуйте Прародителя, вервульфов и ликантропов.

ent-MedievalMobMonsterHunter = охотник на монстров
    .desc = Закалённый в боях наёмник, вооружённый знаниями о нечисти и связями со снабженцами.

ent-MedievalLycantropyMonsterHunterGhostRoleSpawner = спавнер гост-роли Охотника на монстров
    .desc = Спавнит роль охотника на монстров для призраков.

ent-LycantropyMonsterHunterSpawnMarker = маркер спавна Охотника на монстров

ent-MedievalHunterShopHole = торговая яма охотника
    .desc = Тайный канал снабжения ордена зверобоев. Если её разрушит порождение Зайго, место захватит проклятое логово.

ent-MedievalHunterShopPlacer = свиток тайного торга охотника
    .desc = Одноразовый знак, позволяющий открыть торговую яму охотника на выбранном свободном месте.

ent-MedievalMobDirewolf = лютоволк
    .desc = Огромный свирепый зверь, порождённый проклятой кровью. Не трогает ликантропов, вервульфов и Прародителя.

ent-MedievalLycantropyDirewolfLair = логово лютоволков
    .desc = Проклятое логово, выросшее на месте разорённой торговой ямы. Порождает лютоволков, пока не будет уничтожено.

ent-MedievalLycantropyCureBottle = флакон лекарства от ликантропии
    .desc = Содержит 15 ед. очищающего эликсира. Полный курс: 3 приёма по 5 ед. (1-й — старт курса, 2-й — во второй половине кулдауна от 50%, 3-й — в конце кулдауна от 75%). Излечение наступает при 2-м наступлении исходной стадии дня/ночи.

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
