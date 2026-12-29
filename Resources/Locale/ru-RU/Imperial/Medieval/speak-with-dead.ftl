ent-MedievalAmuletSpeakWithDead = медальон заблудших голосов
    .desc = Серебряный медальон архимага коллегии с тёмным аметистовым камнем. Он вдыхает подобие жизни в уста мёртвого: выберите труп, а затем задайте вопрос вслух в чате — дух ответит на пять вопросов. Заклинание нельзя применить повторно в течение десяти минут.
ent-SpeakWithDeadAction = Разговор с мёртвыми
    .desc = Выберите труп в пределах досягаемости, чтобы задать его духу пять вопросов. Вопросы задаются вслух в чате. Перезарядка — десять минут.

speak-with-dead-cast-emote = внезапно дёргается, и челюсть медленно приоткрывается.
speak-with-dead-end-emote = затихает, и челюсть снова опускается.
speak-with-dead-silence-emote = молчит, не раскрывая рта.
speak-with-dead-amulet-cast-emote = произносит слова древнего заклинания, и медальон на груди тускло вспыхивает.
speak-with-dead-amulet-end-emote = чувствует, как медальон теплеет, — связь с мёртвым обрывается.
speak-with-dead-amulet-examine-active = Медальон холоден и тихо гудит. Задайте вопрос вслух в чате — осталось вопросов: { $left } из { $max }.

speak-with-dead-waiting = Дух ещё не ответил на прошлый вопрос...
speak-with-dead-verb-stop = Прервать разговор с мёртвым

speak-with-dead-fail-caster-dead = Мёртвые не слышат мёртвых.
speak-with-dead-fail-caster-speech-defect = Вы не можете внятно воззвать к мёртвым — заклинание рассеивается.
speak-with-dead-fail-not-dead = Это ещё не труп.
speak-with-dead-fail-undead = Нежить не отвечает на зов.
speak-with-dead-fail-corpse-speech-defect = Уста этого трупа не способны говорить — заклинание не срабатывает.
speak-with-dead-fail-no-mouth = У этого трупа нет рта, чтобы говорить.
speak-with-dead-fail-busy = Этот труп уже отвечает на чьи-то вопросы.
speak-with-dead-fail-too-far = Труп слишком далеко.

speak-with-dead-ghost-popup = { $caster } взывает к твоему духу...
speak-with-dead-ghost-window-title = Шёпот заблудшего голоса
speak-with-dead-ghost-prompt = { $caster } вопрошает твой дух: «{ $question }»
speak-with-dead-ghost-progress = Вопрос { $number } из { $max }. Осталось времени: { $seconds } сек.
speak-with-dead-ghost-input-placeholder = Ответ духа...
speak-with-dead-ghost-answer = Ответить
speak-with-dead-ghost-refuse = Промолчать
speak-with-dead-ghost-history-header = Прежние вопросы:
speak-with-dead-ghost-history-entry = В: { $question } — О: { $answer }
speak-with-dead-ghost-whispered = Вопрос задан шёпотом.
speak-with-dead-silence = (молчание)
speak-with-dead-ghost-role-header = Голос мёртвого
speak-with-dead-ghost-rules = { $gender ->
    [female] Ты — лишь отголосок того, кем была при жизни. Отвечай коротко, загадочно или уклончиво; ты знаешь только то, что знала при жизни, и не ведаешь, что случилось после смерти.
   *[male] Ты — лишь отголосок того, кем был при жизни. Отвечай коротко, загадочно или уклончиво; ты знаешь только то, что знал при жизни, и не ведаешь, что случилось после смерти.
}
speak-with-dead-ghost-hostile = Ты распознаёшь в этом смертном врага и можешь лгать, уклоняться или промолчать.
speak-with-dead-ghost-killer = Ты распознаёшь в этом смертном своего убийцу и можешь лгать, уклоняться или промолчать.
speak-with-dead-ghost-hints-header = Тебе ведомо:
speak-with-dead-ghost-hint-name = Имя: { $name }
speak-with-dead-ghost-hint-age = Возраст: { $age }
speak-with-dead-ghost-hint-job = Ремесло: { $job }
speak-with-dead-ghost-hint-faction = Служил: { $faction }
speak-with-dead-ghost-hint-god = Вера: { $god }
speak-with-dead-ghost-hint-lastwords = Последние слова: «{ $words }»
speak-with-dead-ghost-hint-killer = Убийца: { $killer }
speak-with-dead-ghost-hint-suicide = { $gender ->
    [female] Ты сама свела счёты с жизнью.
   *[male] Ты сам свёл счёты с жизнью.
}
speak-with-dead-ghost-hint-language = Язык: { $language }
speak-with-dead-ghost-timeout = Ответ не прозвучал вовремя. За тебя ответила тьма.
speak-with-dead-ghost-cancelled = Связь с мёртвым оборвалась — твой ответ больше не нужен.

# Оракул: враждебный режим
speak-with-dead-oracle-hostile-1 = Я не стану отвечать тебе, живой.
speak-with-dead-oracle-hostile-2 = Я узнаю тебя... Уйди.
speak-with-dead-oracle-hostile-3 = Мои губы не произнесут правды для тебя.
speak-with-dead-oracle-hostile-4 = Тьма не делится тайнами с врагами.
speak-with-dead-oracle-hostile-5 = Твой голос оскверняет мою могилу.
speak-with-dead-oracle-hostile-6 = { $gender ->
    [female] Уходи, пока я не запомнила твоё лицо.
   *[male] Уходи, пока я не запомнил твоё лицо.
}
speak-with-dead-oracle-hostile-7 = Слова для тебя — что ветер для камня.
speak-with-dead-oracle-hostile-8 = Не тебе требовать ответа у того, кого уже добили.

# Оракул: ложный убийца
speak-with-dead-oracle-false-killer-unknown-1 = Не ты... но имени я тебе не назову.
speak-with-dead-oracle-false-killer-unknown-2 = Это был кто-то другой. Ты его не знаешь.

# Оракул: что ты знаешь о X
speak-with-dead-oracle-knowledge-empty-1 = О ком или о чём ты спрашиваешь?
speak-with-dead-oracle-knowledge-empty-2 = Уточни, о ком или о чём речь.
speak-with-dead-oracle-knowledge-log-1 = { $gender ->
    [female] Я говорила об этом: «{ $line }».
   *[male] Я говорил об этом: «{ $line }».
}
speak-with-dead-oracle-knowledge-log-2 = { $gender ->
    [female] Помню, я говорила: «{ $line }».
   *[male] Помню, я говорил: «{ $line }».
}
speak-with-dead-oracle-knowledge-killer-1 = Это тот, кто оборвал мою нить.
speak-with-dead-oracle-knowledge-killer-2 = Это тот, кто оборвал мою нить. Не ищи его — если он ещё жив.
speak-with-dead-oracle-knowledge-faction-1 = { $gender ->
    [female] Это те, кому я служила.
   *[male] Это те, кому я служил.
}
speak-with-dead-oracle-knowledge-faction-2 = Это моя фракция.
speak-with-dead-oracle-knowledge-job-1 = Это моё ремесло.
speak-with-dead-oracle-knowledge-job-2 = { $gender ->
    [female] Этим я зарабатывала на жизнь.
   *[male] Этим я зарабатывал на жизнь.
}
speak-with-dead-oracle-knowledge-god-1 = Это моя вера.
speak-with-dead-oracle-knowledge-god-2 = { $gender ->
    [female] Этому я молилась.
   *[male] Этому я молился.
}
speak-with-dead-oracle-knowledge-language-1 = { $gender ->
    [female] На этом языке я говорила.
   *[male] На этом языке я говорил.
}
speak-with-dead-oracle-knowledge-language-2 = { $gender ->
    [female] Это язык, который я знала при жизни.
   *[male] Это язык, который я знал при жизни.
}
speak-with-dead-oracle-knowledge-self-1 = Это я.
speak-with-dead-oracle-knowledge-self-2 = Ты спрашиваешь о том, кто перед тобой.
speak-with-dead-oracle-knowledge-generic-1 = Это осталось со мной до конца.
speak-with-dead-oracle-knowledge-generic-2 = Я помню это... но немного.
speak-with-dead-oracle-knowledge-unknown-1 = Не знаю такого.
speak-with-dead-oracle-knowledge-unknown-2 = { $gender ->
    [female] Ничего не могу сказать — я знала лишь свою жизнь.
   *[male] Ничего не могу сказать — я знал лишь свою жизнь.
}
speak-with-dead-oracle-knowledge-unknown-3 = { $gender ->
    [female] Не слышала об этом при жизни.
   *[male] Не слышал об этом при жизни.
}

# Оракул: посмертие, будущее, новости
speak-with-dead-oracle-afterlife-1 = { $gender ->
    [female] Я мертва. Всё, что было после, скрыто от меня тьмой.
   *[male] Я мёртв. Всё, что было после, скрыто от меня тьмой.
}
speak-with-dead-oracle-afterlife-2 = Там нет ни света, ни времени... только тишина.
speak-with-dead-oracle-afterlife-3 = { $gender ->
    [female] Не спрашивай меня о завтрашнем дне — я осталась во вчера.
   *[male] Не спрашивай меня о завтрашнем дне — я остался во вчера.
}
speak-with-dead-oracle-afterlife-4 = С той стороны нет вестей. Только холод и покой.
speak-with-dead-oracle-afterlife-5 = Говорят, там тихо... Теперь я знаю — это правда.
speak-with-dead-oracle-afterlife-6 = Ни рай, ни пламя. Только покой и холод.

# Оракул: возраст
speak-with-dead-oracle-age-1 = Мой возраст — { $age }.
speak-with-dead-oracle-age-2 = Мне было { $age }. Не так уж много.
speak-with-dead-oracle-age-3 = { $gender ->
    [female] Я прожила { $age } лет... хотя кто их считал.
   *[male] Я прожил { $age } лет... хотя кто их считал.
}
speak-with-dead-oracle-age-unknown-1 = Я не помню, сколько мне было лет.
speak-with-dead-oracle-age-unknown-2 = Возраст остался где-то в прошлом.

# Оракул: оружие и магия
speak-with-dead-oracle-weapon-1 = Оружие, оборвавшее мою жизнь: { $weapon }.
speak-with-dead-oracle-weapon-2 = Меня убило это: { $weapon }.
speak-with-dead-oracle-weapon-3 = В моей смерти повинно: { $weapon }.
speak-with-dead-oracle-fire-1 = Огонь... Он всё ещё жжёт меня изнутри.
speak-with-dead-oracle-fire-2 = Пламя поглотило меня целиком.
speak-with-dead-oracle-fire-3 = { $gender ->
    [female] Жар... Я сгорела быстрее, чем поняла, что горю.
   *[male] Жар... Я сгорел быстрее, чем понял, что горю.
}
speak-with-dead-oracle-lightning-1 = Молния пронзила меня насквозь.
speak-with-dead-oracle-lightning-2 = Небесный разряд — и тьма.
speak-with-dead-oracle-cold-1 = Холод сковал моё тело...
speak-with-dead-oracle-cold-2 = Стужа пробралась до самых костей.
speak-with-dead-oracle-poison-1 = Яд разошёлся по жилам...
speak-with-dead-oracle-poison-2 = Отрава... Она оказалась сильнее меня.
speak-with-dead-oracle-caustic-1 = Кислота разъела меня изнутри.
speak-with-dead-oracle-caustic-2 = { $gender ->
    [female] Едкая жижа... Я не успела отступить.
   *[male] Едкая жижа... Я не успел отступить.
}
speak-with-dead-oracle-radiation-1 = Невидимое свечение выжгло меня изнутри.
speak-with-dead-oracle-radiation-2 = Скверна... Её не видно, но она убивает.
speak-with-dead-oracle-asphyxiation-1 = Воздух кончился... Я задыхался.
speak-with-dead-oracle-asphyxiation-2 = { $gender ->
    [female] Я не смогла вдохнуть. Только тьма.
   *[male] Я не смог вдохнуть. Только тьма.
}
speak-with-dead-oracle-bloodloss-1 = { $gender ->
    [female] Я истекла кровью...
   *[male] Я истёк кровью...
}
speak-with-dead-oracle-bloodloss-2 = Рана оказалась слишком глубокой.
speak-with-dead-oracle-holy-1 = Священный свет обжёг меня...
speak-with-dead-oracle-holy-2 = Божественная сила оказалась сильнее меня.
speak-with-dead-oracle-slash-1 = { $gender ->
    [female] Сталь... Я почувствовала её холод прежде, чем боль.
   *[male] Сталь... Я почувствовал её холод прежде, чем боль.
}
speak-with-dead-oracle-slash-2 = Клинок оборвал мою жизнь.
speak-with-dead-oracle-slash-3 = Острый клинок — и всё кончилось.
speak-with-dead-oracle-piercing-1 = Остриё пронзило меня насквозь.
speak-with-dead-oracle-piercing-2 = Стрела? Копьё? Всё слилось в одну боль.
speak-with-dead-oracle-blunt-1 = Тяжёлый удар — и тьма.
speak-with-dead-oracle-blunt-2 = Меня раздавили... Я помню лишь треск.
speak-with-dead-oracle-weapon-unknown-1 = Не помню, что именно меня убило.
speak-with-dead-oracle-weapon-unknown-2 = Смерть пришла слишком быстро, чтобы разглядеть орудие.
speak-with-dead-oracle-weapon-unknown-3 = Оружие? Магия? Всё слилось в одну боль.

# Оракул: убийца и причина смерти
speak-with-dead-oracle-killer-1 = Моя смерть — дело рук вот кого: { $killer }.
speak-with-dead-oracle-killer-2 = Рука, оборвавшая мою нить, принадлежала { $killer }.
speak-with-dead-oracle-killer-3 = Имя виновного в моей смерти — { $killer }.
speak-with-dead-oracle-suicide-1 = { $gender ->
    [female] Я сама оборвала свою нить.
   *[male] Я сам оборвал свою нить.
}
speak-with-dead-oracle-suicide-2 = { $gender ->
    [female] Моя рука не дрогнула... Я ушла сама.
   *[male] Моя рука не дрогнула... Я ушёл сам.
}
speak-with-dead-oracle-killer-unknown-1 = Лица не помню... Только боль и тьму.
speak-with-dead-oracle-killer-unknown-2 = { $gender ->
    [female] Смерть пришла внезапно — я не разглядела её лица.
   *[male] Смерть пришла внезапно — я не разглядел её лица.
}
speak-with-dead-oracle-killer-unknown-3 = { $gender ->
    [female] Не спрашивай о том, чего я не видела.
   *[male] Не спрашивай о том, чего я не видел.
}

# Оракул: имя
speak-with-dead-oracle-name-1 = Меня звали { $name }.
speak-with-dead-oracle-name-2 = Имя моё — { $name }.
speak-with-dead-oracle-name-3 = Зови меня { $name }, если осмелишься.

# Оракул: ремесло
speak-with-dead-oracle-job-1 = { $gender ->
    [female] При жизни я была { $job }.
   *[male] При жизни я был { $job }.
}
speak-with-dead-oracle-job-2 = Моё ремесло — { $job }.
speak-with-dead-oracle-job-3 = { $gender ->
    [female] Я была { $job }, пока не встретила свою смерть.
   *[male] Я был { $job }, пока не встретил свою смерть.
}
speak-with-dead-oracle-job-unknown-1 = Я не помню своего ремесла.
speak-with-dead-oracle-job-unknown-2 = Пальцы помнят работу, но не её имя.

# Оракул: фракция
speak-with-dead-oracle-faction-1 = { $gender ->
    [female] Я служила { $faction }.
   *[male] Я служил { $faction }.
}
speak-with-dead-oracle-faction-2 = Моя верность принадлежала { $faction }.
speak-with-dead-oracle-faction-3 = Знамя моё — { $faction }.
speak-with-dead-oracle-faction-unknown-1 = { $gender ->
    [female] Я никому не служила.
   *[male] Я никому не служил.
}
speak-with-dead-oracle-faction-unknown-2 = { $gender ->
    [female] Я не принадлежала ни к одному знамени.
   *[male] Я не принадлежал ни к одному знамени.
}

# Оракул: последние слова
speak-with-dead-oracle-lastwords-1 = Последние мои слова были: «{ $words }».
speak-with-dead-oracle-lastwords-2 = { $gender ->
    [female] Напоследок я сказала: «{ $words }».
   *[male] Напоследок я сказал: «{ $words }».
}
speak-with-dead-oracle-lastwords-3 = С губ моих сорвалось: «{ $words }».
speak-with-dead-oracle-lastwords-unknown-1 = { $gender ->
    [female] Я умерла молча.
   *[male] Я умер молча.
}
speak-with-dead-oracle-lastwords-unknown-2 = Последние слова остались где-то в горле.

# Оракул: дата смерти и время
speak-with-dead-oracle-time-unknown-1 = Не считал. Здесь время не течёт.
speak-with-dead-oracle-time-unknown-2 = { $gender ->
    [female] Я не считала дни. Здесь время не течёт.
   *[male] Я не считал дни. Здесь время не течёт.
}
speak-with-dead-oracle-time-today-1 = { $gender ->
    [female] Я умерла совсем недавно. Ещё не успела сосчитать дни.
   *[male] Я умер совсем недавно. Ещё не успел сосчитать дни.
}
speak-with-dead-oracle-time-today-2 = { $gender ->
    [female] Совсем чуть-чуть. Я ещё не успела соскучиться по жизни.
   *[male] Совсем чуть-чуть. Я ещё не успел соскучиться по жизни.
}
speak-with-dead-oracle-time-lying-1 = Я лежу здесь уже { $time }.
speak-with-dead-oracle-time-lying-2 = С той поры прошло уже { $time }.
speak-with-dead-oracle-time-lying-3 = { $gender ->
    [female] Сколько я здесь лежу? Уже { $time }. Я сбилась со счёта.
   *[male] Сколько я здесь лежу? Уже { $time }. Я сбился со счёта.
}
speak-with-dead-oracle-deathday-unknown-1 = Не помню... Дни слились в один.
speak-with-dead-oracle-deathday-unknown-2 = { $gender ->
    [female] Я не считала дни. Здесь время не течёт.
   *[male] Я не считал дни. Здесь время не течёт.
}
speak-with-dead-oracle-deathday-1 = { $gender ->
    [female] Я умерла в { $ordinal } день месяца.
   *[male] Я умер в { $ordinal } день месяца.
}
speak-with-dead-oracle-deathday-2 = Смерть пришла ко мне в { $ordinal } день месяца.
speak-with-dead-oracle-deathday-3 = { $gender ->
    [female] В { $ordinal } день месяца я простилась с жизнью.
   *[male] В { $ordinal } день месяца я простился с жизнью.
}

# Оракул: последний собеседник и кто был рядом
speak-with-dead-oracle-partner-1 = { $gender ->
    [female] В последний раз я говорила с { $name }.
   *[male] В последний раз я говорил с { $name }.
}
speak-with-dead-oracle-partner-2 = Мой последний разговор был с { $name }.
speak-with-dead-oracle-partner-3 = { $gender ->
    [female] Помню, я беседовала с { $name } незадолго до конца.
   *[male] Помню, я беседовал с { $name } незадолго до конца.
}
speak-with-dead-oracle-partner-unknown-1 = Не помню... Вокруг было слишком много голосов.
speak-with-dead-oracle-partner-unknown-2 = { $gender ->
    [female] Кажется, я говорила сама с собой.
   *[male] Кажется, я говорил сам с собой.
}
speak-with-dead-oracle-nearby-unknown-1 = { $gender ->
    [female] Кто-то склонился надо мной... лица не разглядела.
   *[male] Кто-то склонился надо мной... лица не разглядел.
}
speak-with-dead-oracle-nearby-unknown-2 = Рядом никого не было... только тишина.
speak-with-dead-oracle-nearby-1 = { $gender ->
    [female] Я помню { $name } рядом... Больше никого не разглядела.
   *[male] Я помню { $name } рядом... Больше никого не разглядел.
}
speak-with-dead-oracle-nearby-2 = Кто-то склонился надо мной — кажется, { $name }.
speak-with-dead-oracle-nearby-3 = { $gender ->
    [female] Рядом с собой я видела { $first } и { $second }.
   *[male] Рядом с собой я видел { $first } и { $second }.
}
speak-with-dead-oracle-nearby-4 = Я помню рядом { $first } и { $second }. Больше никого.

# Оракул: вещи при себе
speak-with-dead-oracle-items-unknown-1 = При мне ничего не было. Или всё забрали раньше.
speak-with-dead-oracle-items-unknown-2 = { $gender ->
    [female] Я ничего не несла с собой.
   *[male] Я ничего не нёс с собой.
}
speak-with-dead-oracle-items-1 = Со мной были: { $items }. Теперь они у живых.
speak-with-dead-oracle-items-2 = { $gender ->
    [female] Я помню, что несла с собой: { $items }.
   *[male] Я помню, что нёс с собой: { $items }.
}
speak-with-dead-oracle-items-3 = При мне было: { $items }. Теперь всё у живых.

# Оракул: последнее желание и сожаления
speak-with-dead-oracle-regret-generic-1 = { $gender ->
    [female] Не успела простить брата...
   *[male] Не успел простить брата...
}
speak-with-dead-oracle-regret-generic-2 = { $gender ->
    [female] Хотела бы ещё раз увидеть родной дом.
   *[male] Хотел бы ещё раз увидеть родной дом.
}
speak-with-dead-oracle-regret-generic-3 = { $gender ->
    [female] Жалею лишь о том, что мало смеялась.
   *[male] Жалею лишь о том, что мало смеялся.
}
speak-with-dead-oracle-regret-generic-4 = { $gender ->
    [female] Не успела сказать «прощай» тем, кого любила.
   *[male] Не успел сказать «прощай» тем, кого любил.
}
speak-with-dead-oracle-regret-generic-5 = { $gender ->
    [female] Хотела бы ещё раз услышать, как поёт ветер над крышей.
   *[male] Хотел бы ещё раз услышать, как поёт ветер над крышей.
}
speak-with-dead-oracle-regret-job-1 = { $gender ->
    [female] Не успела дописать свой главный труд — { $job }...
   *[male] Не успел дописать свой главный труд — { $job }...
}
speak-with-dead-oracle-regret-job-2 = { $gender ->
    [female] Жалею, что не передала своё ремесло — { $job } — ни одному ученику.
   *[male] Жалею, что не передал своё ремесло — { $job } — ни одному ученику.
}
speak-with-dead-oracle-regret-faction-1 = { $gender ->
    [female] Хотела бы ещё раз увидеть стены { $faction }.
   *[male] Хотел бы ещё раз увидеть стены { $faction }.
}
speak-with-dead-oracle-regret-faction-2 = { $gender ->
    [female] Не успела проститься с теми, кто был рядом под знаменем { $faction }.
   *[male] Не успел проститься с теми, кто был рядом под знаменем { $faction }.
}
speak-with-dead-oracle-regret-god-1 = { $gender ->
    [female] Хотела бы ещё раз помолиться { $god } — по-настоящему, не в спешке.
   *[male] Хотел бы ещё раз помолиться { $god } — по-настоящему, не в спешке.
}
speak-with-dead-oracle-regret-god-2 = { $gender ->
    [female] Не успела вымолить прощение у { $god }.
   *[male] Не успел вымолить прощение у { $god }.
}

# Оракул: кого убил
speak-with-dead-oracle-killed-none-1 = { $gender ->
    [female] Никого. Я никого не убивала.
   *[male] Никого. Я никого не убивал.
}
speak-with-dead-oracle-killed-none-2 = Мои руки не запятнаны кровью.
speak-with-dead-oracle-killed-none-3 = { $gender ->
    [female] Я не поднимала руку на живых.
   *[male] Я не поднимал руку на живых.
}
speak-with-dead-oracle-killed-1 = { $gender ->
    [female] Я убивала: { $names }.
   *[male] Я убивал: { $names }.
}
speak-with-dead-oracle-killed-2 = Мои жертвы: { $names }.
speak-with-dead-oracle-killed-3 = На моих руках смерть: { $names }.
speak-with-dead-oracle-killed-4 = { $gender ->
    [female] Я помню тех, кого убила: { $names }.
   *[male] Я помню тех, кого убил: { $names }.
}

# Оракул: язык
speak-with-dead-oracle-language-1 = { $gender ->
    [female] Я говорила на языке: { $language }.
   *[male] Я говорил на языке: { $language }.
}
speak-with-dead-oracle-language-2 = Мой язык — { $language }.
speak-with-dead-oracle-language-3 = На { $language } звучала моя речь.

# Оракул: правда и ложь
speak-with-dead-oracle-truth-1 = Мёртвые не лгут... или лгут лучше живых.
speak-with-dead-oracle-truth-2 = Правда осталась на дне могилы.
speak-with-dead-oracle-truth-3 = Я скажу лишь то, что пожелаю. Проверить не сможешь.

# Оракул: кто ещё был рядом
speak-with-dead-oracle-company-1 = { $gender ->
    [female] Я была не одна... но лица уже стёрлись.
   *[male] Я был не один... но лица уже стёрлись.
}
speak-with-dead-oracle-company-2 = Среди живых остались и друзья, и враги.
speak-with-dead-oracle-company-3 = Близкие... Я помню лишь тени их лиц.
speak-with-dead-oracle-company-4 = Не спрашивай о живых — они уже не мои.

# Оракул: боль и ощущения
speak-with-dead-oracle-pain-1 = Холод... и тишина.
speak-with-dead-oracle-pain-2 = Боль осталась в прошлом. Здесь только покой.
speak-with-dead-oracle-pain-3 = Мне уже всё равно, живой.
speak-with-dead-oracle-pain-4 = Тело остыло, но память ещё цепляется за него.

# Оракул: сокровища и тайны
speak-with-dead-oracle-treasure-1 = { $gender ->
    [female] Всё, что я прятала, осталось среди живых...
   *[male] Всё, что я прятал, осталось среди живых...
}
speak-with-dead-oracle-treasure-2 = Секреты не покидают могилу.
speak-with-dead-oracle-treasure-3 = Ищи в моих вещах — если они ещё целы.
speak-with-dead-oracle-treasure-4 = Золото не греет мёртвых.

# Оракул: советы
speak-with-dead-oracle-advice-1 = Не верь живым — они забудут тебя раньше, чем опустят в землю.
speak-with-dead-oracle-advice-2 = Берегись того, кто улыбается громче всех.
speak-with-dead-oracle-advice-3 = Совет мой прост: не задерживайся среди мёртвых.
speak-with-dead-oracle-advice-4 = Иди своей дорогой, пока она не привела тебя ко мне.

# Оракул: отказ убийце
speak-with-dead-oracle-killer-refuse-1 = Ты и так знаешь ответ. Я не назову тебе имени.
speak-with-dead-oracle-killer-refuse-2 = Я не стану повторять имя того, кто стоит передо мной.
speak-with-dead-oracle-killer-refuse-3 = Спроси у своих рук — они помнят мою кровь.

# Оракул: сегодняшний день
speak-with-dead-oracle-today-1 = Сегодня { $day }-й день месяца.

# Оракул: имя и прозвище
speak-with-dead-oracle-nickname-1 = Имя как имя. Важнее, что за ним стояло.
speak-with-dead-oracle-nickname-2 = Меня называли по-разному... Но мёртвым новое имя ни к чему.
speak-with-dead-oracle-nickname-3 = В детстве у меня было прозвище, но его знали только близкие.
speak-with-dead-oracle-nickname-4 = Зови меня так, как звали при жизни.

# Оракул: любимое оружие
speak-with-dead-oracle-favorite-weapon-1 = Меч. Он честнее многих людей.
speak-with-dead-oracle-favorite-weapon-2 = Топор. Простой и надёжный.
speak-with-dead-oracle-favorite-weapon-3 = Лук. Можно думать, пока целишься.
speak-with-dead-oracle-favorite-weapon-4 = Кинжал. Быстрый и тихий.
speak-with-dead-oracle-favorite-weapon-5 = Посох. Сила в нём, а не в стали.

# Оракул: любимое место
speak-with-dead-oracle-favorite-place-1 = Старый мост на рассвете.
speak-with-dead-oracle-favorite-place-2 = Кухня — там всегда тепло.
speak-with-dead-oracle-favorite-place-3 = Крыша башни, откуда видно весь город.
speak-with-dead-oracle-favorite-place-4 = Лесная тропа после дождя.

# Оракул: любимое время суток
speak-with-dead-oracle-time-of-day-1 = Рассвет. Мир ещё не успел испортиться.
speak-with-dead-oracle-time-of-day-2 = Полдень, когда всё видно.
speak-with-dead-oracle-time-of-day-3 = Закат. Красиво и честно.
speak-with-dead-oracle-time-of-day-4 = Полночь. Тогда тихо.

# Оракул: счастливое число
speak-with-dead-oracle-lucky-number-1 = Число? Наверное, { $number }.

# Оракул: детство
speak-with-dead-oracle-childhood-1 = { $gender ->
    [female] Я была тихой девочкой. Больше слушала, чем говорила.
   *[male] Я был тихим мальчиком. Больше слушал, чем говорил.
}
speak-with-dead-oracle-childhood-2 = Помню запах хлеба и чей-то смех во дворе.
speak-with-dead-oracle-childhood-3 = { $gender ->
    [female] Я часто убегала к реке и возвращалась только к закату.
   *[male] Я часто убегал к реке и возвращался только к закату.
}
speak-with-dead-oracle-childhood-4 = { $gender ->
    [female] Кажется, тогда я верила, что мир устроен справедливо.
   *[male] Кажется, тогда я верил, что мир устроен справедливо.
}

# Оракул: любовь
speak-with-dead-oracle-love-1 = { $gender ->
    [female] Был один человек... Я так и не сказала главного.
   *[male] Был один человек... Я так и не сказал главного.
}
speak-with-dead-oracle-love-2 = Любовь? Она осталась там, среди живых.
speak-with-dead-oracle-love-3 = { $gender ->
    [female] Я любила так, что это до сих пор греет.
   *[male] Я любил так, что это до сих пор греет.
}
speak-with-dead-oracle-love-4 = Лицо уже стёрлось, но тепло осталось.

# Оракул: лучший друг
speak-with-dead-oracle-best-friend-1 = Был друг... Мы делили хлеб и беды.
speak-with-dead-oracle-best-friend-2 = Друг — это тот, кто помнит тебя живым.
speak-with-dead-oracle-best-friend-3 = У меня был близкий человек. Больше некому рассказать.
speak-with-dead-oracle-best-friend-4 = Мы редко виделись в последнее время... а зря.

# Оракул: гордость
speak-with-dead-oracle-proud-1 = { $gender ->
    [female] Тем, что не предала своих.
   *[male] Тем, что не предал своих.
}
speak-with-dead-oracle-proud-2 = { $gender ->
    [female] Тем, что выжила там, где другие не смогли.
   *[male] Тем, что выжил там, где другие не смогли.
}
speak-with-dead-oracle-proud-3 = Своим ремеслом. Оно кормило меня и давало смысл.
speak-with-dead-oracle-proud-4 = { $gender ->
    [female] Тем, что вырастила достойных детей.
   *[male] Тем, что вырастил достойных детей.
}

# Оракул: тоска
speak-with-dead-oracle-miss-1 = По тёплому хлебу и чужому смеху.
speak-with-dead-oracle-miss-2 = По солнцу. Здесь его слишком мало.
speak-with-dead-oracle-miss-3 = По тем, кто ещё жив.
speak-with-dead-oracle-miss-4 = По утру, когда ещё можно что-то изменить.

# Оракул: последняя еда
speak-with-dead-oracle-last-meal-1 = Кусок чёрствого хлеба. Спешить было некогда.
speak-with-dead-oracle-last-meal-2 = Похлёбку. Помню, она была горячей.
speak-with-dead-oracle-last-meal-3 = Яблоко. Последнее, что осталось в сумке.
speak-with-dead-oracle-last-meal-4 = { $gender ->
    [female] Не помню. Кажется, я не успела поесть.
   *[male] Не помню. Кажется, я не успел поесть.
}

# Оракул: последний день
speak-with-dead-oracle-last-day-1 = { $gender ->
    [female] Работала. Как всегда.
   *[male] Работал. Как всегда.
}
speak-with-dead-oracle-last-day-2 = { $gender ->
    [female] Искала кого-то. Так и не нашла.
   *[male] Искал кого-то. Так и не нашёл.
}
speak-with-dead-oracle-last-day-3 = { $gender ->
    [female] Спорила о пустяках. Зря.
   *[male] Спорил о пустяках. Зря.
}
speak-with-dead-oracle-last-day-4 = { $gender ->
    [female] Шла домой. Не дошла.
   *[male] Шёл домой. Не дошёл.
}

# Оракул: секреты
speak-with-dead-oracle-secret-1 = { $gender ->
    [female] Секреты не покидают могилу... но один я всё же скажу: я боялась темноты.
   *[male] Секреты не покидают могилу... но один я всё же скажу: я боялся темноты.
}
speak-with-dead-oracle-secret-2 = { $gender ->
    [female] Я кое-что спрятала. Но не скажу где.
   *[male] Я кое-что спрятал. Но не скажу где.
}
speak-with-dead-oracle-secret-3 = Мой секрет умрёт вместе со мной. Во второй раз.
speak-with-dead-oracle-secret-4 = { $gender ->
    [female] Я не всегда была той, кем меня считали.
   *[male] Я не всегда был тем, кем меня считали.
}

# Оракул: шутки
speak-with-dead-oracle-joke-1 = Почему мёртвые не рассказывают байки? Потому что у них нет чувства юмора. У меня, впрочем, тоже.
speak-with-dead-oracle-joke-2 = Жил-был рыцарь. Он побеждал драконов... пока не встретил одного с хорошей памятью.
speak-with-dead-oracle-joke-3 = Шутка? Вот: я всё ещё отвечаю на твои вопросы.
speak-with-dead-oracle-joke-4 = Спроси у трактирщика, почему похлёбка называется похлёбкой. Он не знает. Никто не знает.

# Оракул: песни
speak-with-dead-oracle-song-1 = Тише... «Спи спокойно, путник усталый, дом твой далеко, но путь не долог...»
speak-with-dead-oracle-song-2 = «Ветер гонит пепел, ветер помнит имена...» Больше не помню.
speak-with-dead-oracle-song-3 = Я не певец. Но если хочешь: «Смерть не страшна тому, кто жил не зря...»
speak-with-dead-oracle-song-4 = Только шёпотом: «Не буди мёртвых, не зови живых...»

# Оракул: загадки
speak-with-dead-oracle-riddle-1 = Днём спит, ночью ходит, кровь пьёт. Кто это? ...Нет, не отгадывай.
speak-with-dead-oracle-riddle-2 = { $gender ->
    [female] Чем больше отдаёшь, тем больше остаётся. Что это? ...Я и сама не знаю.
   *[male] Чем больше отдаёшь, тем больше остаётся. Что это? ...Я и сам не знаю.
}
speak-with-dead-oracle-riddle-3 = У кого есть зубы, но нет рта? У пилы. Следующую загадаю, когда проснусь.
speak-with-dead-oracle-riddle-4 = Что можно сломать, даже не касаясь? Обещание.

# Оракул: тосты
speak-with-dead-oracle-toast-1 = За тех, кто ещё помнит, как меня звали.
speak-with-dead-oracle-toast-2 = За живых. Пусть их дороги будут длиннее моей.
speak-with-dead-oracle-toast-3 = За тех, кто сидит за этим столом. И за тех, кого с нами уже нет.
speak-with-dead-oracle-toast-4 = За тишину после последнего тоста.

# Оракул: благословение
speak-with-dead-oracle-bless-1 = Пусть твоя дорога будет ровнее моей.
speak-with-dead-oracle-bless-2 = Пусть мёртвые не тревожат тебя раньше времени.
speak-with-dead-oracle-bless-3 = Пусть у тебя всегда будет тёплый хлеб и крыша.
speak-with-dead-oracle-bless-4 = Пусть свет не оставит тебя.

# Оракул: предостережения
speak-with-dead-oracle-warning-1 = Не доверяй тишине в полночь — она не всегда пуста.
speak-with-dead-oracle-warning-2 = Берегись того, кто улыбается слишком часто.
speak-with-dead-oracle-warning-3 = Не заглядывай в колодец, если оттуда смотрят в ответ.
speak-with-dead-oracle-warning-4 = Золото не стоит того, что за него просят.
speak-with-dead-oracle-warning-5 = Если тень отстаёт от тебя — не оборачивайся.
speak-with-dead-oracle-warning-6 = Живи так, чтобы о тебе не пришлось говорить с мёртвыми.

# Оракул: почему ты здесь
speak-with-dead-oracle-why-here-1 = { $gender ->
    [female] Смерть привела меня сюда... или я сама пришла к ней.
   *[male] Смерть привела меня сюда... или я сам пришёл к ней.
}
speak-with-dead-oracle-why-here-2 = { $gender ->
    [female] Я жила неподалёку. Отсюда был виден мой дом.
   *[male] Я жил неподалёку. Отсюда был виден мой дом.
}
speak-with-dead-oracle-why-here-3 = Не помню. Помню лишь, как здесь стало холодно.
speak-with-dead-oracle-why-here-4 = Такова воля судьбы. Или чья-то рука.
speak-with-dead-oracle-why-here-5 = { $gender ->
    [female] Я искала ответы... и нашла только тишину.
   *[male] Я искал ответы... и нашёл только тишину.
}

# Оракул: главный враг среди живых
speak-with-dead-oracle-enemy-killer-1 = Тот, кто оборвал мою нить, — { $killer }. И этот человек всё ещё среди живых.
speak-with-dead-oracle-enemy-killer-2 = Мой главный враг? { $killer }. Пока ещё дышит.
speak-with-dead-oracle-enemy-1 = Смерть — мой единственный враг. А среди живых... у каждого свой.
speak-with-dead-oracle-enemy-2 = Тот, кто ещё не знает, что я его ненавижу.
speak-with-dead-oracle-enemy-3 = Живые. Они забывают мёртвых слишком быстро.
speak-with-dead-oracle-enemy-4 = У меня был враг при жизни... но лица его я уже не помню.
speak-with-dead-oracle-enemy-5 = Главный враг? Тот, кто боится задавать вопросы.
speak-with-dead-oracle-enemy-6 = Не ищи врага среди живых — они слишком заняты собой.
speak-with-dead-oracle-enemy-7 = Тот, кто сядет на моё место.

# Оракул: любимое животное
speak-with-dead-oracle-favorite-animal-1 = Любимое животное? Кошка. Она смотрит на мир так же, как мёртвые.
speak-with-dead-oracle-favorite-animal-2 = Собака. Она одна не боялась подходить к могиле.
speak-with-dead-oracle-favorite-animal-3 = Лошадь. Она умеет молчать лучше людей.
speak-with-dead-oracle-favorite-animal-4 = Ворон. Он знает, что смерть — не конец.
speak-with-dead-oracle-favorite-animal-5 = Волк. Он воет о том, о чём я уже не могу.
speak-with-dead-oracle-favorite-animal-6 = Лиса. Хитрая, тихая, всегда уходит первой.

# Оракул: любимая еда и напитки
speak-with-dead-oracle-favorite-food-1 = Хлеб, пока он ещё тёплый.
speak-with-dead-oracle-favorite-food-2 = Мясо с костра... с дымом и солью.
speak-with-dead-oracle-favorite-food-3 = Яблоки из чужого сада — они всегда слаще.
speak-with-dead-oracle-favorite-food-4 = Каша. Простая и честная.
speak-with-dead-oracle-favorite-food-5 = Пироги, какие пекла мать.
speak-with-dead-oracle-favorite-drink-1 = Вода из холодного колодца.
speak-with-dead-oracle-favorite-drink-2 = Эль. Хотя теперь от него нет толку.
speak-with-dead-oracle-favorite-drink-3 = Вино. Особенно если его не жалко.
speak-with-dead-oracle-favorite-drink-4 = Мёд. Тёплый, пряный.
speak-with-dead-oracle-favorite-drink-5 = Чай с травами... если их собрали до заката.

# Оракул: любимый цвет
speak-with-dead-oracle-favorite-color-1 = Багровый, как закат перед битвой.
speak-with-dead-oracle-favorite-color-2 = Чёрный. Он не предаёт.
speak-with-dead-oracle-favorite-color-3 = Зелёный, как лес по весне.
speak-with-dead-oracle-favorite-color-4 = Синий, как небо над морем.
speak-with-dead-oracle-favorite-color-5 = Золотой. Глупо, но честно.
speak-with-dead-oracle-favorite-color-6 = Фиолетовый, как сумерки.

# Оракул: хобби
speak-with-dead-oracle-hobby-1 = { $gender ->
    [female] Я любила читать старые книги и представлять себя их героиней.
   *[male] Я любил читать старые книги и представлять себя их героем.
}
speak-with-dead-oracle-hobby-2 = { $gender ->
    [female] Я любила ходить по рынку и слушать чужие разговоры.
   *[male] Я любил ходить по рынку и слушать чужие разговоры.
}
speak-with-dead-oracle-hobby-3 = { $gender ->
    [female] Я любила сидеть у огня и смотреть, как он живёт.
   *[male] Я любил сидеть у огня и смотреть, как он живёт.
}
speak-with-dead-oracle-hobby-4 = Рыбачить. Вода не задаёт лишних вопросов.
speak-with-dead-oracle-hobby-5 = { $gender ->
    [female] Я любила песни. Только петь их лучше было вдали от людей.
   *[male] Я любил песни. Только петь их лучше было вдали от людей.
}

# Оракул: погода и время года
speak-with-dead-oracle-weather-1 = Люблю грозу. Небо ссорится с землёй — и становится тише.
speak-with-dead-oracle-weather-2 = Первый снег — пока он ещё чистый.
speak-with-dead-oracle-weather-3 = Туман. Он скрывает всё лишнее.
speak-with-dead-oracle-weather-4 = Тёплый дождь. Он пахнет живым.
speak-with-dead-oracle-weather-5 = Осень. Она не врёт о том, что всё проходит.

# Оракул: музыка
speak-with-dead-oracle-music-1 = Старые песни у костра.
speak-with-dead-oracle-music-2 = Тишину. В ней слышно больше, чем в музыке.
speak-with-dead-oracle-music-3 = Колокола. У них честный голос.
speak-with-dead-oracle-music-4 = Флейту. Она умеет плакать без слёз.
speak-with-dead-oracle-music-5 = Барабаны. Они напоминают, что сердце ещё стучит.

# Оракул: страхи
speak-with-dead-oracle-fear-1 = { $gender ->
    [female] Больше всего я боялась забыть лица тех, кого любила.
   *[male] Больше всего я боялся забыть лица тех, кого любил.
}
speak-with-dead-oracle-fear-2 = Темноты, в которой кто-то дышит рядом.
speak-with-dead-oracle-fear-3 = { $gender ->
    [female] Одиночества. Хотя теперь я к нему привыкла.
   *[male] Одиночества. Хотя теперь я к нему привык.
}
speak-with-dead-oracle-fear-4 = Не успеть сказать главное.
speak-with-dead-oracle-fear-5 = Что обо мне забудут раньше, чем остынет тело.

# Оракул: мысли
speak-with-dead-oracle-think-1 = { $gender ->
    [female] О том, что было бы, если бы я свернула на другую дорогу.
   *[male] О том, что было бы, если бы я свернул на другую дорогу.
}
speak-with-dead-oracle-think-2 = О тёплом хлебе. Странно, да?
speak-with-dead-oracle-think-3 = { $gender ->
    [female] О тех, кого я оставила. Они ещё живы?
   *[male] О тех, кого я оставил. Они ещё живы?
}
speak-with-dead-oracle-think-4 = О тишине. Она стала мне почти другом.
speak-with-dead-oracle-think-5 = Ни о чём. Мёртвым не обязательно думать.

# Оракул: ценности
speak-with-dead-oracle-values-1 = Верность. Всё остальное можно купить.
speak-with-dead-oracle-values-2 = Свобода. Даже могила её не отняла.
speak-with-dead-oracle-values-3 = Правда. Даже если она стоит дорого.
speak-with-dead-oracle-values-4 = Те, кто помнит. Память — единственное, что осталось.

# Оракул: характер
speak-with-dead-oracle-character-1 = { $gender ->
    [female] Упрямая. Если бы я была умнее, то, может, ещё была бы жива.
   *[male] Упрямый. Если бы я был умнее, то, может, ещё был бы жив.
}
speak-with-dead-oracle-character-2 = { $gender ->
    [female] Тихая. Я больше слушала, чем говорила.
   *[male] Тихий. Я больше слушал, чем говорил.
}
speak-with-dead-oracle-character-3 = { $gender ->
    [female] Подозрительная. И, как видишь, не зря.
   *[male] Подозрительный. И, как видишь, не зря.
}
speak-with-dead-oracle-character-4 = { $gender ->
    [female] Добрая. Иногда слишком.
   *[male] Добрый. Иногда слишком.
}
speak-with-dead-oracle-character-5 = { $gender ->
    [female] Обычная. Как почти все, кто здесь лежит.
   *[male] Обычный. Как почти все, кто здесь лежит.
}

# Оракул: прощание, благодарность, извинения, оклик
speak-with-dead-oracle-farewell-1 = Ступай. Мёртвым не нужны проводы.
speak-with-dead-oracle-farewell-2 = Прощай. Не задерживайся здесь.
speak-with-dead-oracle-farewell-3 = До встречи... хотя она вряд ли случится.
speak-with-dead-oracle-farewell-4 = Иди. Я останусь там, где мне место.
speak-with-dead-oracle-thanks-1 = Не за что. Мне уже всё равно.
speak-with-dead-oracle-thanks-2 = Поблагодари живых, пока они слышат.
speak-with-dead-oracle-thanks-3 = Слова благодарности оставь для тех, кто ещё может ответить.
speak-with-dead-oracle-forgive-1 = Мёртвые не держат зла. Им нечего терять.
speak-with-dead-oracle-forgive-2 = Прощаю. Что было, то осталось в прошлом.
speak-with-dead-oracle-forgive-3 = Не тревожься. Я уже не помню, за что ты извиняешься.
speak-with-dead-oracle-attention-1 = Я здесь. Говори.
speak-with-dead-oracle-attention-2 = Слушаю тебя.
speak-with-dead-oracle-attention-3 = { $gender ->
    [female] Ты звала? Я внимаю.
   *[male] Ты звал? Я внимаю.
}
speak-with-dead-oracle-attention-4 = Тише. Я слышу.

# Оракул: короткие ответы да/нет
speak-with-dead-oracle-yes-1 = Да.
speak-with-dead-oracle-yes-2 = Да...
speak-with-dead-oracle-no-1 = Нет.
speak-with-dead-oracle-no-2 = Нет...

# Оракул: математика
speak-with-dead-oracle-math-1 = { $number }

# Оракул: уточняющее «когда»
speak-with-dead-oracle-when-1 = Незадолго до конца...
speak-with-dead-oracle-when-2 = Не помню, когда именно.
speak-with-dead-oracle-when-3 = Время здесь рассыпается, как пепел.

# Оракул: что помнишь
speak-with-dead-oracle-memory-1 = { $gender ->
    [female] Помню, как я говорила: «{ $line }».
   *[male] Помню, как я говорил: «{ $line }».
}
speak-with-dead-oracle-memory-2 = В памяти осталось: «{ $line }».
speak-with-dead-oracle-memory-empty-1 = Помню лишь холод и тишину.
speak-with-dead-oracle-memory-empty-2 = Прошлое рассыпается, как пепел.
speak-with-dead-oracle-memory-empty-3 = Помню чей-то голос, но не имя.
speak-with-dead-oracle-memory-empty-4 = { $gender ->
    [female] Помню, что жила... кажется.
   *[male] Помню, что жил... кажется.
}

# Оракул: как выглядел нападавший
speak-with-dead-oracle-attacker-1 = Лицо помню смутно... Но имя я назову: { $killer }.
speak-with-dead-oracle-attacker-2 = Это был кто-то знакомый... { $killer }.
speak-with-dead-oracle-attacker-suicide-1 = Это была моя собственная рука.
speak-with-dead-oracle-attacker-suicide-2 = { $gender ->
    [female] Я сама стала своим палачом.
   *[male] Я сам стал своим палачом.
}
speak-with-dead-oracle-attacker-unknown-1 = { $gender ->
    [female] Лица не разглядела... только тень.
   *[male] Лица не разглядел... только тень.
}
speak-with-dead-oracle-attacker-unknown-2 = { $gender ->
    [female] Тени... кругом одни тени. Лица я не запомнила.
   *[male] Тени... кругом одни тени. Лица я не запомнил.
}
speak-with-dead-oracle-attacker-unknown-3 = Не спрашивай о лице — я помню лишь боль.

# Оракул: семья
speak-with-dead-oracle-family-1 = Мать... Я помню её руки, но лица уже не вижу.
speak-with-dead-oracle-family-2 = Отец учил меня держать слово.
speak-with-dead-oracle-family-3 = У меня была семья... Они остались среди живых.
speak-with-dead-oracle-family-4 = Брат... Мы редко говорили, а зря.
speak-with-dead-oracle-family-5 = Сестра... Она одна знала, как я смеюсь.
speak-with-dead-oracle-family-6 = Детей у меня не было... или я уже не помню.
speak-with-dead-oracle-family-7 = { $gender ->
    [female] Я была не одна на этом свете. Кто-то ещё помнит меня.
   *[male] Я был не один на этом свете. Кто-то ещё помнит меня.
}

# Оракул: местные монстры
speak-with-dead-oracle-monsters-1 = В подземельях полно таких тварей... Лучше не ищи их.
speak-with-dead-oracle-monsters-2 = Говорят, они боятся соли и огня. Проверь, если осмелишься.
speak-with-dead-oracle-monsters-3 = { $gender ->
    [female] Я видела лишь тень... и слышала, как она дышит.
   *[male] Я видел лишь тень... и слышал, как она дышит.
}
speak-with-dead-oracle-monsters-4 = Не ходи туда, где умолкают птицы.
speak-with-dead-oracle-monsters-5 = Местные монстры... Когда-то они были людьми, как и мы.

# Оракул: рассказ о жизни
speak-with-dead-oracle-life-1 = Жизнь моя была недолгой... или мне так кажется.
speak-with-dead-oracle-life-2 = Я помню дом, работу и чей-то смех вдалеке.
speak-with-dead-oracle-life-3 = Обо мне уже некому рассказывать.
speak-with-dead-oracle-life-4 = { $gender ->
    [female] Жила, как умела, и умерла, как пришлось.
   *[male] Жил, как умел, и умер, как пришлось.
}

# Оракул: место
speak-with-dead-oracle-location-1 = Где-то там, где осталась моя кровь.
speak-with-dead-oracle-location-2 = Я помню лишь холодную землю под собой.
speak-with-dead-oracle-location-3 = Место не имеет имени... только эхо.
speak-with-dead-oracle-location-4 = Недалеко от того места, где меня настигла тьма.

# Оракул: что случилось
speak-with-dead-oracle-event-1 = Всё случилось слишком быстро... Я помню лишь боль и холод.
speak-with-dead-oracle-event-2 = Один миг — и вот я уже здесь.
speak-with-dead-oracle-event-3 = Тьма накрыла меня внезапно.
speak-with-dead-oracle-event-4 = { $gender ->
    [female] Я слышала крик... а потом всё стихло.
   *[male] Я слышал крик... а потом всё стихло.
}
speak-with-dead-oracle-event-5 = Не помню подробностей. Только тень, скользнувшую рядом.

# Оракул: приветствие
speak-with-dead-oracle-greet-1 = Я слышу тебя, живой...
speak-with-dead-oracle-greet-2 = Тише... Я слушаю.
speak-with-dead-oracle-greet-3 = Говори. Мёртвые терпеливы.

# Оракул: уклончивые ответы
speak-with-dead-oracle-vague-1 = Тьма... Я помню лишь холод.
speak-with-dead-oracle-vague-2 = Вопросы... Вопросы... Я не знаю.
speak-with-dead-oracle-vague-3 = Прошлое рассыпается, как пепел.
speak-with-dead-oracle-vague-4 = Тени... кругом одни тени.
speak-with-dead-oracle-vague-5 = Слова тонут в земле.
speak-with-dead-oracle-vague-6 = Я не помню такого.

# Оракул: вера
speak-with-dead-oracle-god-1 = Мой бог — { $god }.
speak-with-dead-oracle-god-2 = { $gender ->
    [female] Я молилась богу по имени { $god }.
   *[male] Я молился богу по имени { $god }.
}
speak-with-dead-oracle-god-3 = Моя вера — { $god }.
speak-with-dead-oracle-god-unknown-1 = { $gender ->
    [female] Я не верила в богов.
   *[male] Я не верил в богов.
}
speak-with-dead-oracle-god-unknown-2 = Молиться было некогда.
speak-with-dead-oracle-god-unknown-3 = Богов я не звал — они всё равно не ответили.

# Животные
speak-with-dead-animal-generic-1 = издаёт невнятный звериный звук.

speak-with-dead-animal-cat-1 = мяукает: «Мяу...»
speak-with-dead-animal-cat-2 = мурлычет: «Мрр-р-р...»
speak-with-dead-animal-cat-3 = протяжно мяукает: «Мя-а-ау...»
speak-with-dead-animal-cat-angry-1 = шипит: «Фш-ш-ш!»
speak-with-dead-animal-cat-angry-2 = завывает: «Мя-а-а-у!»

speak-with-dead-animal-dog-1 = лает: «Гав! Гав-гав!»
speak-with-dead-animal-dog-2 = тявкает: «Тяф-тяф!»
speak-with-dead-animal-dog-3 = скулит: «У-у-у...»
speak-with-dead-animal-dog-angry-1 = рычит: «Р-р-р...»
speak-with-dead-animal-dog-angry-2 = злобно лает: «Гав! Гав!»

speak-with-dead-animal-cow-1 = мычит: «Му-у-у...»
speak-with-dead-animal-cow-2 = тяжело вздыхает: «Му-у...»
speak-with-dead-animal-cow-3 = фыркает: «Пф-ф-ф...»
speak-with-dead-animal-cow-angry-1 = тревожно мычит: «М-м-му-у!»
speak-with-dead-animal-cow-angry-2 = бьёт копытом: «Тук-тук... Му-у!»

speak-with-dead-animal-goat-1 = блеет: «Мэ-э-э...»
speak-with-dead-animal-goat-2 = протяжно блеет: «Бе-е-е...»
speak-with-dead-animal-goat-angry-1 = сердито блеет: «Мэ-э-эх!»

speak-with-dead-animal-chicken-1 = кудахчет: «Ко-ко-ко...»
speak-with-dead-animal-chicken-2 = кулдычет: «Ко-ко-ко-ко!»
speak-with-dead-animal-chicken-angry-1 = испуганно кудахчет: «Куд-кудах!»

speak-with-dead-animal-horse-1 = ржёт: «И-го-го!»
speak-with-dead-animal-horse-2 = фыркает: «Фрр-р-р...»
speak-with-dead-animal-horse-3 = бьёт копытом: «Тук-тук...»
speak-with-dead-animal-horse-angry-1 = испуганно ржёт: «И-и-и-го-го!»

speak-with-dead-animal-wolf-1 = воет: «У-у-у-у...»
speak-with-dead-animal-wolf-2 = рычит: «Р-р-р...»
speak-with-dead-animal-wolf-3 = скулит: «У-у...»
speak-with-dead-animal-wolf-angry-1 = грозно рычит: «Р-р-р-р!»

speak-with-dead-animal-fox-1 = тявкает: «Тяф-тяф!»
speak-with-dead-animal-fox-2 = урчит: «Мр-р-р...»
speak-with-dead-animal-fox-angry-1 = шипит: «Фш-ш-ш...»

speak-with-dead-animal-bear-1 = ревёт: «Р-р-р-а-а-а!»
speak-with-dead-animal-bear-2 = рычит: «Р-р-р...»
speak-with-dead-animal-bear-angry-1 = оглушительно ревёт: «Р-р-ра-а-а-а!»

speak-with-dead-animal-rabbit-1 = пищит: «Пи-и-и!»
speak-with-dead-animal-rabbit-2 = сопит: «Пф-ф-ф...»
speak-with-dead-animal-rabbit-angry-1 = испуганно барабанит лапой: «Тук-тук-тук!»

speak-with-dead-animal-hog-1 = хрюкает: «Хрю-хрю!»
speak-with-dead-animal-hog-2 = визжит: «И-и-и!»
speak-with-dead-animal-hog-angry-1 = злобно хрюкает: «Хрю-у! Хрю!»

speak-with-dead-animal-mouse-1 = пищит: «Пи-пи-пи!»
speak-with-dead-animal-mouse-2 = шуршит: «Ш-ш-ш...»
speak-with-dead-animal-mouse-angry-1 = отчаянно пищит: «Пи-и-и-и!»

speak-with-dead-animal-crab-1 = щёлкает клешнями: «Клац-клац!»
speak-with-dead-animal-crab-2 = шипит: «Ш-ш-ш...»
speak-with-dead-animal-crab-angry-1 = щёлкает клешнями: «Клац-клац-клац!»

speak-with-dead-animal-duck-1 = крякает: «Кря-кря!»
speak-with-dead-animal-duck-2 = крякает: «Кря-кря-кря!»
speak-with-dead-animal-duck-angry-1 = возмущённо крякает: «Кряк! Кряк!»

speak-with-dead-animal-goose-1 = гогочет: «Га-га-га!»
speak-with-dead-animal-goose-2 = шипит: «Ш-ш-ш!»
speak-with-dead-animal-goose-angry-1 = с гоготом хлопает крыльями: «Га-га-га!»

speak-with-dead-animal-parrot-1 = кричит: «Кар-р-р!»
speak-with-dead-animal-parrot-2 = свистит: «Фью-ить!»
speak-with-dead-animal-parrot-angry-1 = громко кричит: «Кар-р-ра!»

speak-with-dead-animal-bat-1 = пищит: «Ви-и-и!»
speak-with-dead-animal-bat-2 = трепещет крыльями: «Фр-р-р...»
speak-with-dead-animal-bat-angry-1 = визжит: «Ви-и-и-и!»

speak-with-dead-animal-spider-1 = шипит: «Ш-ш-ш-с-с...»
speak-with-dead-animal-spider-2 = щёлкает жвалами: «Клик-клик...»
speak-with-dead-animal-spider-angry-1 = громко шипит: «Ш-ш-ш-ссс!»

speak-with-dead-animal-kangaroo-1 = глухо урчит: «Хр-р-р...»
speak-with-dead-animal-kangaroo-2 = топает задними лапами: «Топ-топ!»
speak-with-dead-animal-kangaroo-angry-1 = громко топает: «Топ-топ-топ!»

speak-with-dead-animal-gorilla-1 = ухает: «Ух-ух!»
speak-with-dead-animal-gorilla-2 = ревёт: «У-у-ух!»
speak-with-dead-animal-gorilla-angry-1 = грозно ревёт: «У-у-у-ух!»

speak-with-dead-animal-monkey-1 = ухает: «У-у-у!»
speak-with-dead-animal-monkey-2 = визжит: «И-и-и!»
speak-with-dead-animal-monkey-angry-1 = визжит и скалит зубы: «И-и-и-и!»

speak-with-dead-animal-possum-1 = шипит: «Ш-ш-ш...»
speak-with-dead-animal-possum-2 = свистит: «Фью-ю...»
speak-with-dead-animal-possum-angry-1 = щёлкает зубами: «Клац-клац!»

speak-with-dead-animal-raccoon-1 = фыркает: «Фрр-фрр!»
speak-with-dead-animal-raccoon-2 = стрекочет: «Тр-р-р...»
speak-with-dead-animal-raccoon-angry-1 = шипит: «Фш-ш-ш!»

speak-with-dead-animal-slime-1 = булькает: «Буль-буль...»
speak-with-dead-animal-slime-2 = чавкает: «Чвок-чвок...»
speak-with-dead-animal-slime-angry-1 = бурно булькает: «Буль-буль-буль!»

speak-with-dead-animal-ant-1 = стрекочет: «Тр-р-р...»
speak-with-dead-animal-ant-2 = шелестит лапками: «Шурх-шурх...»
speak-with-dead-animal-ant-angry-1 = щёлкает жвалами: «Клац-клац!»

# Средневековые твари
speak-with-dead-animal-lakecrab-1 = щёлкает клешнями: «Клац-клац...»
speak-with-dead-animal-lakecrab-2 = тихо булькает: «Буль-буль...»
speak-with-dead-animal-lakecrab-3 = шуршит панцирем по дну.
speak-with-dead-animal-lakecrab-angry-1 = угрожающе щёлкает клешнями: «Клац-клац-клац!»
speak-with-dead-animal-lakecrab-angry-2 = шипит и пузырится: «Ш-ш-ш...»

speak-with-dead-animal-devilcrab-1 = щёлкает клешнями и злобно стрекочет.
speak-with-dead-animal-devilcrab-2 = клокочет: «Кр-р-р...»
speak-with-dead-animal-devilcrab-3 = скрежещет панцирем.
speak-with-dead-animal-devilcrab-angry-1 = яростно щёлкает клешнями: «Крак-крак!»
speak-with-dead-animal-devilcrab-angry-2 = издаёт низкое зловещее шипение.

speak-with-dead-animal-angler-1 = глухо урчит из темноты: «У-у-у...»
speak-with-dead-animal-angler-2 = чавкает и пускает пузыри.
speak-with-dead-animal-angler-3 = щёлкает зубами в воде.
speak-with-dead-animal-angler-angry-1 = раздувается и низко гудит.
speak-with-dead-animal-angler-angry-2 = щёлкает зубами и шипит.

speak-with-dead-animal-devilmouse-1 = пронзительно пищит: «И-и-и!»
speak-with-dead-animal-devilmouse-2 = сердито фыркает и скребёт когтями.
speak-with-dead-animal-devilmouse-angry-1 = визжит и скалит зубы: «И-и-и-и!»

speak-with-dead-animal-stump-1 = скрипит корой: «Кр-р-р...»
speak-with-dead-animal-stump-2 = шелестит сухими ветвями.
speak-with-dead-animal-stump-angry-1 = громко трещит и скрипит.

speak-with-dead-animal-slug-1 = чавкает, оставляя слизь: «Чвок-чвок...»
speak-with-dead-animal-slug-2 = тихо шипит.
speak-with-dead-animal-slug-angry-1 = раздувается и булькает.

speak-with-dead-animal-growth-1 = шелестит отростками.
speak-with-dead-animal-growth-2 = издаёт влажный треск.
speak-with-dead-animal-growth-angry-1 = хлещет ветвями и шипит.

speak-with-dead-animal-shadow-1 = шелестит крыльями во тьме.
speak-with-dead-animal-shadow-2 = издаёт тихий потусторонний шёпот.
speak-with-dead-animal-shadow-angry-1 = резко взмахивает крыльями и шипит.

speak-with-dead-animal-vendigo-1 = хрипло рычит: «Р-р-р...»
speak-with-dead-animal-vendigo-2 = щёлкает зубами и тяжело дышит.
speak-with-dead-animal-vendigo-angry-1 = издаёт протяжный голодный вой.
speak-with-dead-animal-vendigo-angry-2 = яростно ревёт.
