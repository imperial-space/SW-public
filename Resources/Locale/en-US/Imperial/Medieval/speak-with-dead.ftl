ent-MedievalAmuletSpeakWithDead = medallion of lost voices
    .desc = A silver medallion of the Collegium Archmage with a dark amethyst stone. It breathes a semblance of life into the mouth of the dead: choose a corpse, then ask your question aloud in chat — the spirit will answer five questions. The spell cannot be cast again for ten minutes.
ent-SpeakWithDeadAction = Speak with Dead
    .desc = Choose a corpse within reach to ask its spirit five questions. Questions are asked aloud in chat. Cooldown: ten minutes.

speak-with-dead-cast-emote = suddenly twitches, and its jaw slowly falls open.
speak-with-dead-end-emote = goes still, and its jaw drops shut again.
speak-with-dead-silence-emote = stays silent, never opening its mouth.
speak-with-dead-amulet-cast-emote = utters the words of an ancient spell, and the medallion at their chest glows faintly.
speak-with-dead-amulet-end-emote = feels the medallion grow warm as the link to the dead breaks.
speak-with-dead-amulet-examine-active = The medallion is cold and hums quietly. Ask your question aloud in chat — questions left: { $left } of { $max }.

speak-with-dead-waiting = The spirit has not answered your previous question yet...
speak-with-dead-verb-stop = Break the Speak with Dead link

speak-with-dead-fail-caster-dead = The dead do not hear the dead.
speak-with-dead-fail-caster-speech-defect = You cannot clearly call out to the dead — the spell fades.
speak-with-dead-fail-not-dead = That is not a corpse yet.
speak-with-dead-fail-undead = The undead do not answer the call.
speak-with-dead-fail-corpse-speech-defect = This corpse's lips cannot form words — the spell fails.
speak-with-dead-fail-no-mouth = This corpse has no mouth to speak with.
speak-with-dead-fail-busy = This corpse is already answering someone's questions.
speak-with-dead-fail-too-far = The corpse is too far away.

speak-with-dead-ghost-popup = { $caster } calls out to your spirit...
speak-with-dead-ghost-window-title = Whisper of the Lost Voice
speak-with-dead-ghost-prompt = { $caster } questions your spirit: "{ $question }"
speak-with-dead-ghost-progress = Question { $number } of { $max }. Time left: { $seconds }s.
speak-with-dead-ghost-input-placeholder = The spirit's answer...
speak-with-dead-ghost-answer = Answer
speak-with-dead-ghost-refuse = Stay silent
speak-with-dead-ghost-role-header = Voice of the Dead
speak-with-dead-ghost-rules = You are but an echo of who you were in life. Answer briefly, cryptically or evasively; you know only what you knew in life and have no idea what happened after your death.
speak-with-dead-ghost-hostile = You recognize an enemy in this mortal and may lie, evade or stay silent.
speak-with-dead-ghost-killer = You recognize your own killer in this mortal and may lie, evade or stay silent.
speak-with-dead-ghost-hints-header = You remember:
speak-with-dead-ghost-hint-name = Name: { $name }
speak-with-dead-ghost-hint-age = Age: { $age }
speak-with-dead-ghost-hint-job = Trade: { $job }
speak-with-dead-ghost-hint-faction = Served: { $faction }
speak-with-dead-ghost-hint-god = Faith: { $god }
speak-with-dead-ghost-hint-lastwords = Last words: "{ $words }"
speak-with-dead-ghost-hint-killer = Killer: { $killer }
speak-with-dead-ghost-hint-suicide = You took your own life.
speak-with-dead-ghost-hint-language = Language: { $language }
speak-with-dead-ghost-timeout = You did not answer in time. Darkness answered for you.
speak-with-dead-ghost-cancelled = The link to the dead has broken — your answer is no longer needed.

# Oracle: hostile mode
speak-with-dead-oracle-hostile-1 = I will not answer you, living one.
speak-with-dead-oracle-hostile-2 = I know you... Leave me.
speak-with-dead-oracle-hostile-3 = My lips will not speak truth for you.
speak-with-dead-oracle-hostile-4 = Darkness shares no secrets with enemies.
speak-with-dead-oracle-hostile-5 = Your voice defiles my grave.
speak-with-dead-oracle-hostile-6 = Begone before I remember your face.
speak-with-dead-oracle-hostile-7 = Your words are as wind against stone.
speak-with-dead-oracle-hostile-8 = I owe no words to the one who came to finish me.

# Oracle: afterlife, future, news
speak-with-dead-oracle-afterlife-1 = I am dead. Whatever came after is hidden from me by darkness.
speak-with-dead-oracle-afterlife-2 = There is neither light nor time there... only silence.
speak-with-dead-oracle-afterlife-3 = Do not ask me of tomorrow — I remained in yesterday.
speak-with-dead-oracle-afterlife-4 = No tidings come from the other side. Only cold and rest.
speak-with-dead-oracle-afterlife-5 = They say it is quiet there... Now I know it is true.
speak-with-dead-oracle-afterlife-6 = Neither paradise nor flame. Only rest and cold.

# Oracle: age
speak-with-dead-oracle-age-1 = My age is { $age }.
speak-with-dead-oracle-age-2 = I was { $age }. Not so long a life.
speak-with-dead-oracle-age-3 = I lived { $age } years... though who was counting.
speak-with-dead-oracle-age-unknown-1 = I do not remember how old I was.
speak-with-dead-oracle-age-unknown-2 = My age remained somewhere in the past.

# Oracle: weapon and magic
speak-with-dead-oracle-weapon-1 = The weapon that cut my life short: { $weapon }.
speak-with-dead-oracle-weapon-2 = This is what killed me: { $weapon }.
speak-with-dead-oracle-weapon-3 = My death was caused by: { $weapon }.
speak-with-dead-oracle-fire-1 = Fire... It still burns me from within.
speak-with-dead-oracle-fire-2 = The flames swallowed me whole.
speak-with-dead-oracle-fire-3 = Heat... I burned before I knew I was burning.
speak-with-dead-oracle-lightning-1 = Lightning pierced me through.
speak-with-dead-oracle-lightning-2 = A heavenly discharge — and darkness.
speak-with-dead-oracle-cold-1 = Cold bound my body...
speak-with-dead-oracle-cold-2 = The frost crept into my very bones.
speak-with-dead-oracle-poison-1 = Poison spread through my veins...
speak-with-dead-oracle-poison-2 = Venom... It proved stronger than me.
speak-with-dead-oracle-caustic-1 = Acid ate me from the inside.
speak-with-dead-oracle-caustic-2 = Caustic filth... I had no time to step back.
speak-with-dead-oracle-radiation-1 = An unseen blight burned me from within.
speak-with-dead-oracle-radiation-2 = A creeping blight... You cannot see it, but it kills.
speak-with-dead-oracle-asphyxiation-1 = The air ran out... I was suffocating.
speak-with-dead-oracle-asphyxiation-2 = I could not breathe. Only darkness.
speak-with-dead-oracle-bloodloss-1 = I bled out...
speak-with-dead-oracle-bloodloss-2 = The wound was too deep.
speak-with-dead-oracle-holy-1 = Sacred light scorched me...
speak-with-dead-oracle-holy-2 = Divine power proved stronger than me.
speak-with-dead-oracle-slash-1 = Steel... I felt its cold before the pain.
speak-with-dead-oracle-slash-2 = A blade cut my life short.
speak-with-dead-oracle-slash-3 = A sharp blade — and it was over.
speak-with-dead-oracle-piercing-1 = A point pierced me through.
speak-with-dead-oracle-piercing-2 = An arrow? A spear? It all blurred into one pain.
speak-with-dead-oracle-blunt-1 = A heavy blow — and darkness.
speak-with-dead-oracle-blunt-2 = I was crushed... I remember only the crunch.
speak-with-dead-oracle-weapon-unknown-1 = I do not remember what exactly killed me.
speak-with-dead-oracle-weapon-unknown-2 = Death came too fast to see the tool.
speak-with-dead-oracle-weapon-unknown-3 = A weapon? Magic? It all blurred into one pain.

# Oracle: faith
speak-with-dead-oracle-god-1 = My god is { $god }.
speak-with-dead-oracle-god-2 = I prayed to a god named { $god }.
speak-with-dead-oracle-god-3 = My faith is { $god }.
speak-with-dead-oracle-god-unknown-1 = I did not believe in gods.
speak-with-dead-oracle-god-unknown-2 = There was no time for prayer.
speak-with-dead-oracle-god-unknown-3 = I never called on the gods — they would not have answered anyway.

# Oracle: killer and cause of death
speak-with-dead-oracle-killer-1 = { $killer } killed me.
speak-with-dead-oracle-killer-2 = The hand that cut my thread belonged to { $killer }.
speak-with-dead-oracle-killer-3 = My killer's name is { $killer }.
speak-with-dead-oracle-suicide-1 = I cut my own thread.
speak-with-dead-oracle-suicide-2 = My hand did not falter... I chose to leave.
speak-with-dead-oracle-killer-unknown-1 = I cannot recall the face... only pain and darkness.
speak-with-dead-oracle-killer-unknown-2 = Death came too suddenly — I never saw its face.
speak-with-dead-oracle-killer-unknown-3 = Do not ask about what I did not see.

# Oracle: name
speak-with-dead-oracle-name-1 = My name was { $name }.
speak-with-dead-oracle-name-2 = I am called { $name }.
speak-with-dead-oracle-name-3 = Call me { $name }, if you dare.

# Oracle: trade
speak-with-dead-oracle-job-1 = In life I was { $job }.
speak-with-dead-oracle-job-2 = My trade was { $job }.
speak-with-dead-oracle-job-3 = I was { $job } until I met my death.
speak-with-dead-oracle-job-unknown-1 = I do not remember my trade.
speak-with-dead-oracle-job-unknown-2 = My hands remember the work, but not its name.

# Oracle: faction
speak-with-dead-oracle-faction-1 = I served { $faction }.
speak-with-dead-oracle-faction-2 = My loyalty belonged to { $faction }.
speak-with-dead-oracle-faction-3 = My banner was { $faction }.
speak-with-dead-oracle-faction-unknown-1 = I served no one.
speak-with-dead-oracle-faction-unknown-2 = I belonged to no banner.

# Oracle: last words
speak-with-dead-oracle-lastwords-1 = My last words were: "{ $words }".
speak-with-dead-oracle-lastwords-2 = In the end I said: "{ $words }".
speak-with-dead-oracle-lastwords-3 = From my lips slipped: "{ $words }".
speak-with-dead-oracle-lastwords-unknown-1 = I died in silence.
speak-with-dead-oracle-lastwords-unknown-2 = My last words stayed somewhere in my throat.

# Oracle: death date and time
speak-with-dead-oracle-time-unknown-1 = I did not count. Time does not flow here.
speak-with-dead-oracle-time-unknown-2 = I did not count the days. Time does not flow here.
speak-with-dead-oracle-time-today-1 = I died quite recently. I have not had time to count the days yet.
speak-with-dead-oracle-time-today-2 = Only a little while. I have not yet had time to miss life.
speak-with-dead-oracle-time-lying-1 = I have been lying here for { $days } day(s).
speak-with-dead-oracle-time-lying-2 = { $days } day(s) have passed since then.
speak-with-dead-oracle-time-lying-3 = How long have I been lying here? Already { $days } day(s). I have lost count.
speak-with-dead-oracle-deathday-unknown-1 = I do not remember... The days blurred into one.
speak-with-dead-oracle-deathday-unknown-2 = I did not count the days. Time does not flow here.
speak-with-dead-oracle-deathday-1 = I died on day { $day } of the month.
speak-with-dead-oracle-deathday-2 = Death came to me on day { $day } of the month.
speak-with-dead-oracle-deathday-3 = On day { $day } of the month I took my leave of life.

# Oracle: last conversation partner and who was nearby
speak-with-dead-oracle-partner-1 = The last person I spoke with was { $name }.
speak-with-dead-oracle-partner-2 = My last conversation was with { $name }.
speak-with-dead-oracle-partner-3 = I remember talking with { $name } shortly before the end.
speak-with-dead-oracle-partner-unknown-1 = I do not remember... There were too many voices around.
speak-with-dead-oracle-partner-unknown-2 = I think I was talking to myself.
speak-with-dead-oracle-nearby-unknown-1 = Someone leaned over me... I could not make out the face.
speak-with-dead-oracle-nearby-unknown-2 = There was no one near me... only silence.
speak-with-dead-oracle-nearby-1 = I remember { $name } near me... I could not make out anyone else.
speak-with-dead-oracle-nearby-2 = Someone leaned over me — { $name }, I think.
speak-with-dead-oracle-nearby-3 = I saw { $first } and { $second } beside me.
speak-with-dead-oracle-nearby-4 = I remember { $first } and { $second } nearby. No one else.

# Oracle: belongings
speak-with-dead-oracle-items-unknown-1 = I had nothing on me. Or it was all taken earlier.
speak-with-dead-oracle-items-unknown-2 = I carried nothing with me.
speak-with-dead-oracle-items-1 = I had: { $items }. Now they belong to the living.
speak-with-dead-oracle-items-2 = I remember carrying: { $items }.
speak-with-dead-oracle-items-3 = There was { $items } on me. Now it is all with the living.

# Oracle: last wish and regrets
speak-with-dead-oracle-regret-generic-1 = I never had time to forgive my brother...
speak-with-dead-oracle-regret-generic-2 = I wish I could see my home one more time.
speak-with-dead-oracle-regret-generic-3 = My only regret is that I did not laugh enough.
speak-with-dead-oracle-regret-generic-4 = I never had time to say goodbye to those I loved.
speak-with-dead-oracle-regret-generic-5 = I wish I could hear the wind singing over the roof one more time.
speak-with-dead-oracle-regret-job-1 = I never had time to finish my great work — { $job }...
speak-with-dead-oracle-regret-job-2 = I regret that I never passed my trade — { $job } — on to a single apprentice.
speak-with-dead-oracle-regret-faction-1 = I wish I could see the walls of { $faction } one more time.
speak-with-dead-oracle-regret-faction-2 = I never had time to say farewell to those beside me under the banner of { $faction }.
speak-with-dead-oracle-regret-god-1 = I wish I could pray to { $god } one more time — truly, without haste.
speak-with-dead-oracle-regret-god-2 = I never had time to pray for forgiveness from { $god }.

# Oracle: whom the dead killed
speak-with-dead-oracle-killed-none-1 = No one. I killed no one.
speak-with-dead-oracle-killed-none-2 = My hands are not stained with blood.
speak-with-dead-oracle-killed-none-3 = I never raised a hand against the living.
speak-with-dead-oracle-killed-1 = I killed: { $names }.
speak-with-dead-oracle-killed-2 = My victims: { $names }.
speak-with-dead-oracle-killed-3 = Death is on my hands: { $names }.
speak-with-dead-oracle-killed-4 = I remember those I killed: { $names }.

# Oracle: language
speak-with-dead-oracle-language-1 = I spoke the language: { $language }.
speak-with-dead-oracle-language-2 = My tongue was { $language }.
speak-with-dead-oracle-language-3 = My speech sounded in { $language }.

# Oracle: truth and lies
speak-with-dead-oracle-truth-1 = The dead do not lie... or they lie better than the living.
speak-with-dead-oracle-truth-2 = The truth remained at the bottom of the grave.
speak-with-dead-oracle-truth-3 = I will say only what I wish. You cannot check.

# Oracle: who else was there
speak-with-dead-oracle-company-1 = I was not alone... but the faces have already faded.
speak-with-dead-oracle-company-2 = Among the living I left both friends and enemies.
speak-with-dead-oracle-company-3 = My loved ones... I remember only the shadows of their faces.
speak-with-dead-oracle-company-4 = Do not ask about the living — they are no longer mine.

# Oracle: pain and feelings
speak-with-dead-oracle-pain-1 = Cold... and silence.
speak-with-dead-oracle-pain-2 = Pain stayed in the past. Here there is only rest.
speak-with-dead-oracle-pain-3 = I no longer care, living one.
speak-with-dead-oracle-pain-4 = The body has gone cold, but memory still clings to it.

# Oracle: treasure and secrets
speak-with-dead-oracle-treasure-1 = Everything I hid remained among the living...
speak-with-dead-oracle-treasure-2 = Secrets do not leave the grave.
speak-with-dead-oracle-treasure-3 = Search my belongings — if they are still intact.
speak-with-dead-oracle-treasure-4 = Gold does not warm the dead.

# Oracle: advice
speak-with-dead-oracle-advice-1 = Do not trust the living — they will forget you before they lower you into the ground.
speak-with-dead-oracle-advice-2 = Beware the one who smiles the loudest.
speak-with-dead-oracle-advice-3 = My advice is simple: do not linger among the dead.
speak-with-dead-oracle-advice-4 = Walk your own road before it leads you to me.

# Oracle: refusal to the killer
speak-with-dead-oracle-killer-refuse-1 = You already know the answer. I will not give you a name.
speak-with-dead-oracle-killer-refuse-2 = I will not repeat the name of the one standing before me.
speak-with-dead-oracle-killer-refuse-3 = Ask your own hands — they remember my blood.

# Oracle: today's date
speak-with-dead-oracle-today-1 = Today is day { $day } of the month.

# Oracle: name and nickname
speak-with-dead-oracle-nickname-1 = A name is a name. What mattered was what stood behind it.
speak-with-dead-oracle-nickname-2 = I was called different things... But the dead have no need of a new name.
speak-with-dead-oracle-nickname-3 = I had a nickname as a child, but only those close to me knew it.
speak-with-dead-oracle-nickname-4 = Call me what I was called in life.

# Oracle: favorite weapon
speak-with-dead-oracle-favorite-weapon-1 = A sword. It is more honest than many people.
speak-with-dead-oracle-favorite-weapon-2 = An axe. Simple and reliable.
speak-with-dead-oracle-favorite-weapon-3 = A bow. You can think while you aim.
speak-with-dead-oracle-favorite-weapon-4 = A dagger. Fast and quiet.
speak-with-dead-oracle-favorite-weapon-5 = A staff. Its strength is not in the steel.

# Oracle: favorite place
speak-with-dead-oracle-favorite-place-1 = The old bridge at dawn.
speak-with-dead-oracle-favorite-place-2 = The kitchen — it is always warm there.
speak-with-dead-oracle-favorite-place-3 = The tower roof, where the whole city can be seen.
speak-with-dead-oracle-favorite-place-4 = A forest path after rain.

# Oracle: favorite time of day
speak-with-dead-oracle-time-of-day-1 = Dawn. The world has not yet had time to spoil.
speak-with-dead-oracle-time-of-day-2 = Noon, when everything is visible.
speak-with-dead-oracle-time-of-day-3 = Sunset. Beautiful and honest.
speak-with-dead-oracle-time-of-day-4 = Midnight. It is quiet then.

# Oracle: lucky number
speak-with-dead-oracle-lucky-number-1 = A number? Probably { $number }.

# Oracle: childhood
speak-with-dead-oracle-childhood-1 = I was a quiet child. I listened more than I spoke.
speak-with-dead-oracle-childhood-2 = I remember the smell of bread and someone's laughter in the yard.
speak-with-dead-oracle-childhood-3 = I often ran away to the river and came back only at sunset.
speak-with-dead-oracle-childhood-4 = I think back then I believed the world was fair.

# Oracle: love
speak-with-dead-oracle-love-1 = There was someone... I never said what mattered.
speak-with-dead-oracle-love-2 = Love? It remained there, among the living.
speak-with-dead-oracle-love-3 = I loved so much that it still warms me.
speak-with-dead-oracle-love-4 = The face has faded, but the warmth remains.

# Oracle: best friend
speak-with-dead-oracle-best-friend-1 = I had a friend... We shared bread and hardship.
speak-with-dead-oracle-best-friend-2 = A friend is someone who remembers you alive.
speak-with-dead-oracle-best-friend-3 = I had someone close. There is no one left to tell.
speak-with-dead-oracle-best-friend-4 = We rarely saw each other lately... and that was a mistake.

# Oracle: pride
speak-with-dead-oracle-proud-1 = That I never betrayed my own.
speak-with-dead-oracle-proud-2 = That I survived where others could not.
speak-with-dead-oracle-proud-3 = My trade. It fed me and gave me meaning.
speak-with-dead-oracle-proud-4 = That I raised worthy children.

# Oracle: longing
speak-with-dead-oracle-miss-1 = Warm bread and someone else's laughter.
speak-with-dead-oracle-miss-2 = The sun. There is too little of it here.
speak-with-dead-oracle-miss-3 = Those who are still alive.
speak-with-dead-oracle-miss-4 = Morning, when something can still be changed.

# Oracle: last meal
speak-with-dead-oracle-last-meal-1 = A piece of stale bread. There was no time to linger.
speak-with-dead-oracle-last-meal-2 = Some stew. I remember it was hot.
speak-with-dead-oracle-last-meal-3 = An apple. The last thing left in my bag.
speak-with-dead-oracle-last-meal-4 = I do not remember. I do not think I had time to eat.

# Oracle: last day
speak-with-dead-oracle-last-day-1 = I worked. As always.
speak-with-dead-oracle-last-day-2 = I was looking for someone. I never found them.
speak-with-dead-oracle-last-day-3 = I argued over trifles. For nothing.
speak-with-dead-oracle-last-day-4 = I was going home. I never made it.

# Oracle: secrets
speak-with-dead-oracle-secret-1 = Secrets do not leave the grave... but I will tell one: I was afraid of the dark.
speak-with-dead-oracle-secret-2 = I hid something. But I will not say where.
speak-with-dead-oracle-secret-3 = My secret will die with me. For the second time.
speak-with-dead-oracle-secret-4 = I was not always who people thought I was.

# Oracle: jokes
speak-with-dead-oracle-joke-1 = Why do the dead never tell jokes? Because they have no sense of humor. Neither do I, for that matter.
speak-with-dead-oracle-joke-2 = Once there was a knight. He slew dragons... until he met one with a good memory.
speak-with-dead-oracle-joke-3 = A joke? Here: I am still answering your questions.
speak-with-dead-oracle-joke-4 = Ask the innkeeper why the stew is called stew. He does not know. Nobody knows.

# Oracle: songs
speak-with-dead-oracle-song-1 = Hush... "Sleep well, weary traveler, your home is far, but the road is not long..."
speak-with-dead-oracle-song-2 = "The wind drives the ashes, the wind remembers the names..." I remember no more.
speak-with-dead-oracle-song-3 = I am no singer. But if you wish: "Death holds no fear for one who lived not in vain..."
speak-with-dead-oracle-song-4 = Only in a whisper: "Do not wake the dead, do not call the living..."

# Oracle: riddles
speak-with-dead-oracle-riddle-1 = Sleeps by day, walks by night, drinks blood. What is it? ...No, do not answer.
speak-with-dead-oracle-riddle-2 = The more you give, the more remains. What is it? ...I do not know either.
speak-with-dead-oracle-riddle-3 = What has teeth but no mouth? A saw. I will ask another when I wake.
speak-with-dead-oracle-riddle-4 = What can be broken without touching it? A promise.

# Oracle: toasts
speak-with-dead-oracle-toast-1 = To those who still remember my name.
speak-with-dead-oracle-toast-2 = To the living. May their roads be longer than mine.
speak-with-dead-oracle-toast-3 = To those at this table. And to those no longer with us.
speak-with-dead-oracle-toast-4 = To the silence after the last toast.

# Oracle: blessing
speak-with-dead-oracle-bless-1 = May your road be smoother than mine.
speak-with-dead-oracle-bless-2 = May the dead not trouble you before your time.
speak-with-dead-oracle-bless-3 = May you always have warm bread and a roof.
speak-with-dead-oracle-bless-4 = May the light not forsake you.

# Oracle: warnings
speak-with-dead-oracle-warning-1 = Do not trust the silence at midnight — it is not always empty.
speak-with-dead-oracle-warning-2 = Beware of those who smile too often.
speak-with-dead-oracle-warning-3 = Do not look into a well if something looks back.
speak-with-dead-oracle-warning-4 = Gold is not worth what is asked for it.
speak-with-dead-oracle-warning-5 = If your shadow lags behind you, do not look back.
speak-with-dead-oracle-warning-6 = Live so that no one has to speak of you with the dead.

# Oracle: why are you here
speak-with-dead-oracle-why-here-1 = Death brought me here... or I came to it myself.
speak-with-dead-oracle-why-here-2 = I lived nearby. My home could be seen from here.
speak-with-dead-oracle-why-here-3 = I do not remember. I only remember how cold it became here.
speak-with-dead-oracle-why-here-4 = Such is the will of fate. Or someone's hand.
speak-with-dead-oracle-why-here-5 = I was looking for answers... and found only silence.

# Oracle: main enemy among the living
speak-with-dead-oracle-enemy-killer-1 = The one who cut my thread is { $killer }. And that person still walks among the living.
speak-with-dead-oracle-enemy-killer-2 = My main enemy? { $killer }. Still breathing.
speak-with-dead-oracle-enemy-1 = Death is my only enemy. Among the living... everyone has their own.
speak-with-dead-oracle-enemy-2 = The one who does not yet know I hate them.
speak-with-dead-oracle-enemy-3 = The living. They forget the dead too quickly.
speak-with-dead-oracle-enemy-4 = I had an enemy in life... but I no longer remember their face.
speak-with-dead-oracle-enemy-5 = My main enemy? Anyone afraid to ask questions.
speak-with-dead-oracle-enemy-6 = Do not look for an enemy among the living — they are too busy with themselves.
speak-with-dead-oracle-enemy-7 = Whoever takes my place.

# Oracle: favorite animal
speak-with-dead-oracle-favorite-animal-1 = Favorite animal? A cat. It looks at the world the same way the dead do.
speak-with-dead-oracle-favorite-animal-2 = A dog. It alone was not afraid to come close to the grave.
speak-with-dead-oracle-favorite-animal-3 = A horse. It knows how to stay silent better than people do.
speak-with-dead-oracle-favorite-animal-4 = A raven. It knows death is not the end.
speak-with-dead-oracle-favorite-animal-5 = A wolf. It howls about what I no longer can.
speak-with-dead-oracle-favorite-animal-6 = A fox. Cunning, quiet, always the first to leave.

# Oracle: favorite food and drink
speak-with-dead-oracle-favorite-food-1 = Bread, while it is still warm.
speak-with-dead-oracle-favorite-food-2 = Meat from the fire... with smoke and salt.
speak-with-dead-oracle-favorite-food-3 = Apples from someone else's garden — they are always sweeter.
speak-with-dead-oracle-favorite-food-4 = Porridge. Simple and honest.
speak-with-dead-oracle-favorite-food-5 = The pies my mother used to bake.
speak-with-dead-oracle-favorite-drink-1 = Water from a cold well.
speak-with-dead-oracle-favorite-drink-2 = Ale. Though it is no use to me now.
speak-with-dead-oracle-favorite-drink-3 = Wine. Especially when no one begrudges it.
speak-with-dead-oracle-favorite-drink-4 = Mead. Warm and spiced.
speak-with-dead-oracle-favorite-drink-5 = Herbal tea... if the herbs were gathered before sunset.

# Oracle: favorite color
speak-with-dead-oracle-favorite-color-1 = Crimson, like a sunset before a battle.
speak-with-dead-oracle-favorite-color-2 = Black. It never betrays.
speak-with-dead-oracle-favorite-color-3 = Green, like a forest in spring.
speak-with-dead-oracle-favorite-color-4 = Blue, like the sky above the sea.
speak-with-dead-oracle-favorite-color-5 = Gold. Foolish, but honest.
speak-with-dead-oracle-favorite-color-6 = Violet, like twilight.

# Oracle: hobbies
speak-with-dead-oracle-hobby-1 = I loved reading old books and imagining myself as their hero.
speak-with-dead-oracle-hobby-2 = I loved walking through the market and listening to other people's conversations.
speak-with-dead-oracle-hobby-3 = I loved sitting by the fire and watching it live.
speak-with-dead-oracle-hobby-4 = Fishing. Water asks no unnecessary questions.
speak-with-dead-oracle-hobby-5 = I loved songs. Though it was better to sing them far from people.

# Oracle: weather and season
speak-with-dead-oracle-weather-1 = I love a thunderstorm. The sky argues with the earth — and then grows quieter.
speak-with-dead-oracle-weather-2 = The first snow — while it is still clean.
speak-with-dead-oracle-weather-3 = Fog. It hides everything unnecessary.
speak-with-dead-oracle-weather-4 = Warm rain. It smells of life.
speak-with-dead-oracle-weather-5 = Autumn. It does not lie about everything passing.

# Oracle: music
speak-with-dead-oracle-music-1 = Old songs by a campfire.
speak-with-dead-oracle-music-2 = Silence. You can hear more in it than in music.
speak-with-dead-oracle-music-3 = Bells. They have an honest voice.
speak-with-dead-oracle-music-4 = A flute. It knows how to weep without tears.
speak-with-dead-oracle-music-5 = Drums. They remind you the heart is still beating.

# Oracle: fears
speak-with-dead-oracle-fear-1 = Forgetting the faces of those I loved.
speak-with-dead-oracle-fear-2 = The darkness where someone breathes beside you.
speak-with-dead-oracle-fear-3 = Loneliness. Though I have grown used to it now.
speak-with-dead-oracle-fear-4 = Not having time to say what matters.
speak-with-dead-oracle-fear-5 = Being forgotten before my body grows cold.

# Oracle: thoughts
speak-with-dead-oracle-think-1 = About what would have happened if I had taken another road.
speak-with-dead-oracle-think-2 = About warm bread. Strange, isn't it?
speak-with-dead-oracle-think-3 = About those I left behind. Are they still alive?
speak-with-dead-oracle-think-4 = About silence. It has become almost a friend to me.
speak-with-dead-oracle-think-5 = About nothing. The dead do not have to think.

# Oracle: values
speak-with-dead-oracle-values-1 = Loyalty. Everything else can be bought.
speak-with-dead-oracle-values-2 = Freedom. Even the grave did not take it away.
speak-with-dead-oracle-values-3 = Truth. Even when it costs dearly.
speak-with-dead-oracle-values-4 = Those who remember. Memory is the only thing left.

# Oracle: personality
speak-with-dead-oracle-character-1 = Stubborn. If I had been smarter, perhaps I would still be alive.
speak-with-dead-oracle-character-2 = Quiet. I listened more than I spoke.
speak-with-dead-oracle-character-3 = Suspicious. And, as you can see, not without reason.
speak-with-dead-oracle-character-4 = Kind. Sometimes too kind.
speak-with-dead-oracle-character-5 = Ordinary. Like almost everyone lying here.

# Oracle: farewell, thanks, apologies, attention
speak-with-dead-oracle-farewell-1 = Go. The dead need no farewells.
speak-with-dead-oracle-farewell-2 = Farewell. Do not linger here.
speak-with-dead-oracle-farewell-3 = Until we meet again... though that is unlikely.
speak-with-dead-oracle-farewell-4 = Go. I will remain where I belong.
speak-with-dead-oracle-thanks-1 = You are welcome. It matters nothing to me now.
speak-with-dead-oracle-thanks-2 = Thank the living while they can still hear you.
speak-with-dead-oracle-thanks-3 = Keep your thanks for those who can still answer.
speak-with-dead-oracle-forgive-1 = The dead hold no grudges. They have nothing to lose.
speak-with-dead-oracle-forgive-2 = I forgive you. What is done remains in the past.
speak-with-dead-oracle-forgive-3 = Do not worry. I no longer remember what you are apologizing for.
speak-with-dead-oracle-attention-1 = I am here. Speak.
speak-with-dead-oracle-attention-2 = I am listening.
speak-with-dead-oracle-attention-3 = You called? I am listening.
speak-with-dead-oracle-attention-4 = Hush. I hear you.

# Oracle: short yes/no answers
speak-with-dead-oracle-yes-1 = Yes.
speak-with-dead-oracle-yes-2 = Yes...
speak-with-dead-oracle-no-1 = No.
speak-with-dead-oracle-no-2 = No...

# Oracle: math
speak-with-dead-oracle-math-1 = { $number }

# Oracle: clarifying "when"
speak-with-dead-oracle-when-1 = Not long before the end...
speak-with-dead-oracle-when-2 = I do not remember exactly when.
speak-with-dead-oracle-when-3 = Time crumbles to ash here.

# Oracle: what do you remember
speak-with-dead-oracle-memory-1 = I remember saying: "{ $line }".
speak-with-dead-oracle-memory-2 = What remains in memory: "{ $line }".
speak-with-dead-oracle-memory-empty-1 = I remember only cold and silence.
speak-with-dead-oracle-memory-empty-2 = The past crumbles to ash.
speak-with-dead-oracle-memory-empty-3 = I remember a voice, but not a name.
speak-with-dead-oracle-memory-empty-4 = I remember living... I think.

# Oracle: what the attacker looked like
speak-with-dead-oracle-attacker-1 = I remember the face vaguely... But I will give the name: { $killer }.
speak-with-dead-oracle-attacker-2 = It was someone familiar... { $killer }.
speak-with-dead-oracle-attacker-suicide-1 = It was my own hand.
speak-with-dead-oracle-attacker-suicide-2 = I was my own executioner.
speak-with-dead-oracle-attacker-unknown-1 = I could not make out the face... only a shadow.
speak-with-dead-oracle-attacker-unknown-2 = Shadows... nothing but shadows. I do not remember the face.
speak-with-dead-oracle-attacker-unknown-3 = Do not ask about the face — I remember only pain.

# Oracle: family
speak-with-dead-oracle-family-1 = My mother... I remember her hands, but I can no longer see her face.
speak-with-dead-oracle-family-2 = My father taught me to keep my word.
speak-with-dead-oracle-family-3 = I had a family... They remained among the living.
speak-with-dead-oracle-family-4 = My brother... We rarely spoke, and that was a mistake.
speak-with-dead-oracle-family-5 = My sister... She alone knew how I laughed.
speak-with-dead-oracle-family-6 = I had no children... or I no longer remember.
speak-with-dead-oracle-family-7 = I was not alone in this world. Someone still remembers me.

# Oracle: local monsters
speak-with-dead-oracle-monsters-1 = The dungeons are full of such creatures... Better not look for them.
speak-with-dead-oracle-monsters-2 = They say they fear salt and fire. Test that, if you dare.
speak-with-dead-oracle-monsters-3 = I saw only a shadow... and heard it breathing.
speak-with-dead-oracle-monsters-4 = Do not go where the birds fall silent.
speak-with-dead-oracle-monsters-5 = Local monsters... Once they were people, like us.

# Oracle: life story
speak-with-dead-oracle-life-1 = My life was short... or so it seems to me.
speak-with-dead-oracle-life-2 = I remember a home, work, and someone's laughter in the distance.
speak-with-dead-oracle-life-3 = There is no one left to tell about me.
speak-with-dead-oracle-life-4 = I lived as I could and died as I had to.

# Oracle: place
speak-with-dead-oracle-location-1 = Somewhere where my blood was left behind.
speak-with-dead-oracle-location-2 = I remember only the cold ground beneath me.
speak-with-dead-oracle-location-3 = The place has no name... only an echo.
speak-with-dead-oracle-location-4 = Not far from where darkness overtook me.

# Oracle: what happened
speak-with-dead-oracle-event-1 = It all happened too fast... I remember only pain and cold.
speak-with-dead-oracle-event-2 = One moment — and here I am.
speak-with-dead-oracle-event-3 = Darkness covered me all at once.
speak-with-dead-oracle-event-4 = I heard a scream... and then everything went quiet.
speak-with-dead-oracle-event-5 = I do not remember the details. Only a shadow slipping past.

# Oracle: greeting
speak-with-dead-oracle-greet-1 = I hear you, living one...
speak-with-dead-oracle-greet-2 = Hush... I am listening.
speak-with-dead-oracle-greet-3 = Speak. The dead are patient.

# Oracle: vague answers
speak-with-dead-oracle-vague-1 = Darkness... I remember only the cold.
speak-with-dead-oracle-vague-2 = Questions... questions... I do not know.
speak-with-dead-oracle-vague-3 = The past crumbles like ash.
speak-with-dead-oracle-vague-4 = Shadows... nothing but shadows all around.
speak-with-dead-oracle-vague-5 = Words sink into the earth.
speak-with-dead-oracle-vague-6 = I do not remember that.

# Animals
speak-with-dead-animal-generic-1 = makes an indistinct animal sound.

speak-with-dead-animal-cat-1 = meows: "Meow..."
speak-with-dead-animal-cat-2 = purrs: "Mrrr..."
speak-with-dead-animal-cat-3 = yowls: "Meooow..."
speak-with-dead-animal-cat-angry-1 = hisses: "Fssss!"
speak-with-dead-animal-cat-angry-2 = yowls: "Meeeow!"

speak-with-dead-animal-dog-1 = barks: "Woof! Woof-woof!"
speak-with-dead-animal-dog-2 = yaps: "Yap-yap!"
speak-with-dead-animal-dog-3 = whines: "Whiiine..."
speak-with-dead-animal-dog-angry-1 = growls: "Grrrr..."
speak-with-dead-animal-dog-angry-2 = barks angrily: "Woof! Woof!"

speak-with-dead-animal-cow-1 = moos: "Mooooo..."
speak-with-dead-animal-cow-2 = sighs heavily: "Mooo..."
speak-with-dead-animal-cow-3 = snorts: "Pfff..."
speak-with-dead-animal-cow-angry-1 = bellows anxiously: "Mmmmoo!"
speak-with-dead-animal-cow-angry-2 = stamps a hoof: "Thud-thud... Moo!"

speak-with-dead-animal-goat-1 = bleats: "Maaa..."
speak-with-dead-animal-goat-2 = bleats longly: "Baaaa..."
speak-with-dead-animal-goat-angry-1 = bleats angrily: "Maaah!"

speak-with-dead-animal-chicken-1 = clucks: "Cluck-cluck..."
speak-with-dead-animal-chicken-2 = cackles: "Bawk-bawk-bawk!"
speak-with-dead-animal-chicken-angry-1 = clucks in alarm: "Bwak! Bwak!"

speak-with-dead-animal-horse-1 = neighs: "Neigh!"
speak-with-dead-animal-horse-2 = snorts: "Hrrrf..."
speak-with-dead-animal-horse-3 = stamps a hoof: "Thud-thud..."
speak-with-dead-animal-horse-angry-1 = neighs in alarm: "Neeeigh!"

speak-with-dead-animal-wolf-1 = howls: "Awooooo..."
speak-with-dead-animal-wolf-2 = growls: "Grrrr..."
speak-with-dead-animal-wolf-3 = whines: "Whine..."
speak-with-dead-animal-wolf-angry-1 = growls menacingly: "GRRRR!"

speak-with-dead-animal-fox-1 = yelps: "Yip-yip!"
speak-with-dead-animal-fox-2 = purrs: "Mrrr..."
speak-with-dead-animal-fox-angry-1 = hisses: "Fssss..."

speak-with-dead-animal-bear-1 = roars: "ROOOAR!"
speak-with-dead-animal-bear-2 = growls: "Grrrr..."
speak-with-dead-animal-bear-angry-1 = roars deafeningly: "RRRROOOAR!"

speak-with-dead-animal-rabbit-1 = squeaks: "Squeak!"
speak-with-dead-animal-rabbit-2 = sniffs: "Snff-snff..."
speak-with-dead-animal-rabbit-angry-1 = thumps a paw: "Thump-thump-thump!"

speak-with-dead-animal-hog-1 = grunts: "Oink-oink!"
speak-with-dead-animal-hog-2 = squeals: "Wheeeek!"
speak-with-dead-animal-hog-angry-1 = grunts angrily: "OINK! Oink!"

speak-with-dead-animal-mouse-1 = squeaks: "Squeak-squeak!"
speak-with-dead-animal-mouse-2 = rustles: "Shhh-shhh..."
speak-with-dead-animal-mouse-angry-1 = squeaks desperately: "SQUEEEAAK!"

speak-with-dead-animal-crab-1 = clicks its claws: "Clack-clack!"
speak-with-dead-animal-crab-2 = hisses: "Fssss..."
speak-with-dead-animal-crab-angry-1 = clicks its claws: "Clack-clack-clack!"

speak-with-dead-animal-duck-1 = quacks: "Quack-quack!"
speak-with-dead-animal-duck-2 = quacks: "Quack-quack-quack!"
speak-with-dead-animal-duck-angry-1 = quacks indignantly: "QUACK! QUACK!"

speak-with-dead-animal-goose-1 = honks: "Honk-honk-honk!"
speak-with-dead-animal-goose-2 = hisses: "Fssss!"
speak-with-dead-animal-goose-angry-1 = flaps its wings with a honk: "HONK-HONK!"

speak-with-dead-animal-parrot-1 = squawks: "SQUAWK!"
speak-with-dead-animal-parrot-2 = whistles: "Fweeet!"
speak-with-dead-animal-parrot-angry-1 = screams loudly: "SQWAAAAK!"

speak-with-dead-animal-bat-1 = squeaks: "Eee-eee!"
speak-with-dead-animal-bat-2 = flutters its wings: "Frrrr..."
speak-with-dead-animal-bat-angry-1 = shrieks: "EEEEEE!"

speak-with-dead-animal-spider-1 = hisses: "Hssssss..."
speak-with-dead-animal-spider-2 = clicks its mandibles: "Click-click..."
speak-with-dead-animal-spider-angry-1 = hisses loudly: "HSSSSSS!"

speak-with-dead-animal-kangaroo-1 = rumbles: "Grrrm..."
speak-with-dead-animal-kangaroo-2 = thumps its hind legs: "Thump-thump!"
speak-with-dead-animal-kangaroo-angry-1 = thumps loudly: "THUMP-THUMP-THUMP!"

speak-with-dead-animal-gorilla-1 = hoots: "Ooh-ooh!"
speak-with-dead-animal-gorilla-2 = roars: "Ooooh!"
speak-with-dead-animal-gorilla-angry-1 = roars menacingly: "OOOOH!"

speak-with-dead-animal-monkey-1 = hoots: "Ooh-ooh!"
speak-with-dead-animal-monkey-2 = screeches: "Eee-eee!"
speak-with-dead-animal-monkey-angry-1 = screeches and bares its teeth: "EEEEEE!"

speak-with-dead-animal-possum-1 = hisses: "Fssss..."
speak-with-dead-animal-possum-2 = whistles: "Fweee..."
speak-with-dead-animal-possum-angry-1 = snaps its teeth: "Clack-clack!"

speak-with-dead-animal-raccoon-1 = snorts: "Hrrf-hrrf!"
speak-with-dead-animal-raccoon-2 = chitters: "Trrrrr..."
speak-with-dead-animal-raccoon-angry-1 = hisses: "Fssss!"

speak-with-dead-animal-slime-1 = burbles: "Blub-blub..."
speak-with-dead-animal-slime-2 = squelches: "Squelch-squelch..."
speak-with-dead-animal-slime-angry-1 = bubbles furiously: "BLUB-BLUB-BLUB!"

speak-with-dead-animal-ant-1 = chirrs: "Trrrrr..."
speak-with-dead-animal-ant-2 = rustles its legs: "Rustle-rustle..."
speak-with-dead-animal-ant-angry-1 = clicks its mandibles: "Clack-clack!"

# Medieval creatures
speak-with-dead-animal-lakecrab-1 = clicks its claws: "Clack-clack..."
speak-with-dead-animal-lakecrab-2 = bubbles quietly: "Blub-blub..."
speak-with-dead-animal-lakecrab-3 = scrapes its shell along the bottom.
speak-with-dead-animal-lakecrab-angry-1 = snaps its claws menacingly: "Clack-clack-clack!"
speak-with-dead-animal-lakecrab-angry-2 = hisses and foams: "Hsss..."

speak-with-dead-animal-devilcrab-1 = clicks its claws and chitters angrily.
speak-with-dead-animal-devilcrab-2 = gurgles: "Grrr..."
speak-with-dead-animal-devilcrab-3 = grinds its shell.
speak-with-dead-animal-devilcrab-angry-1 = furiously snaps its claws: "Crack-crack!"
speak-with-dead-animal-devilcrab-angry-2 = lets out a low ominous hiss.

speak-with-dead-animal-angler-1 = growls hollowly from the dark: "Ooooh..."
speak-with-dead-animal-angler-2 = chomps and releases bubbles.
speak-with-dead-animal-angler-3 = snaps its teeth underwater.
speak-with-dead-animal-angler-angry-1 = swells up and hums low.
speak-with-dead-animal-angler-angry-2 = snaps its teeth and hisses.

speak-with-dead-animal-devilmouse-1 = squeals shrilly: "Eeeek!"
speak-with-dead-animal-devilmouse-2 = snorts angrily and scrapes its claws.
speak-with-dead-animal-devilmouse-angry-1 = squeals and bares its teeth: "Eeeeeek!"

speak-with-dead-animal-stump-1 = creaks with its bark: "Crrr..."
speak-with-dead-animal-stump-2 = rustles its dry branches.
speak-with-dead-animal-stump-angry-1 = cracks and creaks loudly.

speak-with-dead-animal-slug-1 = squelches, leaving slime: "Squelch-squelch..."
speak-with-dead-animal-slug-2 = hisses softly.
speak-with-dead-animal-slug-angry-1 = swells and bubbles.

speak-with-dead-animal-growth-1 = rustles its tendrils.
speak-with-dead-animal-growth-2 = makes a wet cracking sound.
speak-with-dead-animal-growth-angry-1 = lashes its branches and hisses.

speak-with-dead-animal-shadow-1 = rustles its wings in the dark.
speak-with-dead-animal-shadow-2 = emits a quiet otherworldly whisper.
speak-with-dead-animal-shadow-angry-1 = flaps its wings sharply and hisses.

speak-with-dead-animal-vendigo-1 = growls hoarsely: "Rrrr..."
speak-with-dead-animal-vendigo-2 = snaps its teeth and breathes heavily.
speak-with-dead-animal-vendigo-angry-1 = lets out a long hungry howl.
speak-with-dead-animal-vendigo-angry-2 = roars furiously.

speak-with-dead-silence = (silence)
speak-with-dead-ghost-history-header = Previous questions:
speak-with-dead-ghost-history-entry = Q: { $question } ? A: { $answer }
speak-with-dead-ghost-whispered = The question was whispered.
speak-with-dead-oracle-false-killer-unknown-1 = Not you... but I will not give you a name.
speak-with-dead-oracle-false-killer-unknown-2 = It was someone else. You do not know them.
speak-with-dead-oracle-knowledge-empty-1 = Who or what are you asking about?
speak-with-dead-oracle-knowledge-empty-2 = Be more specific about who or what you mean.
speak-with-dead-oracle-knowledge-log-1 = I spoke of it: "{ $line }".
speak-with-dead-oracle-knowledge-log-2 = I remember saying: "{ $line }".
speak-with-dead-oracle-knowledge-killer-1 = They are the one who cut my thread.
speak-with-dead-oracle-knowledge-killer-2 = They are my killer. Do not seek them ? if they still live.
speak-with-dead-oracle-knowledge-faction-1 = They are the ones I served.
speak-with-dead-oracle-knowledge-faction-2 = That is my faction.
speak-with-dead-oracle-knowledge-job-1 = That is my trade.
speak-with-dead-oracle-knowledge-job-2 = That is how I earned my living.
speak-with-dead-oracle-knowledge-god-1 = That is my faith.
speak-with-dead-oracle-knowledge-god-2 = That is whom I prayed to.
speak-with-dead-oracle-knowledge-language-1 = I spoke that language.
speak-with-dead-oracle-knowledge-language-2 = It is a language I knew in life.
speak-with-dead-oracle-knowledge-self-1 = That is me.
speak-with-dead-oracle-knowledge-self-2 = You are asking about the one before you.
speak-with-dead-oracle-knowledge-generic-1 = It stayed with me to the end.
speak-with-dead-oracle-knowledge-generic-2 = I remember it... a little.
speak-with-dead-oracle-knowledge-unknown-1 = I do not know them.
speak-with-dead-oracle-knowledge-unknown-2 = I cannot say anything about it ? I knew only my own life.
speak-with-dead-oracle-knowledge-unknown-3 = I never heard of it in life.
