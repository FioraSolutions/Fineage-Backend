#!/usr/bin/env python3
"""Generate data/l10n/ru/html for high-level town service NPCs from English HTML."""

from __future__ import annotations

import re
import sys
from pathlib import Path

from high_level_town_ru_translations import (
    LINK_TEXT_RU,
    LOCATION_RU,
    NPC_NAME_RU,
    SKILL_ENCHANTMENT_HELP_RU,
)

ROOT = Path(__file__).resolve().parents[1]
EN_HTML = ROOT / "data" / "html"
RU_HTML = ROOT / "data" / "l10n" / "ru" / "html"

NPC_IDS = (
    30177,
    30848,
    30899,
    31275,
    31320,
    31964,
    30182,
    30183,
    30843,
    30844,
    30895,
    30896,
    31267,
    31268,
    31270,
    31311,
    31312,
    31313,
    31315,
    31956,
    31957,
    31959,
    30678,
    30846,
    30898,
    31271,
    31316,
    31960,
)

ANCHOR_RE = re.compile(
    r'(<a action="[^"]*")(?: msg="811;([^"]*)")?([^>]*>)(.*?)(</a>)',
    re.DOTALL,
)

PRICE_ADENA_RE = re.compile(
    r"^(?P<loc>.+?)\s*-\s*(?P<price>[\d,]+)\s*Adena$",
    re.IGNORECASE,
)
PRICE_TOKEN_RE = re.compile(
    r"^(?P<loc>.+?)\s*-\s*(?P<count>\d+)\s*Olympiad Token$",
    re.IGNORECASE,
)
PRICE_TOKEN_LOWER_RE = re.compile(
    r"^(?P<loc>.+?)\s*-\s*(?P<count>\d+)\s*Olympiad token$",
    re.IGNORECASE,
)


def npc_files() -> list[Path]:
    out: list[Path] = []
    for folder in ("teleporter", "warehouse", "trainer"):
        for path in sorted((EN_HTML / folder).glob("*.htm")):
            if any(str(nid) in path.name for nid in NPC_IDS):
                out.append(path)
    return out


def ru_loc(en_loc: str) -> str:
    if en_loc in LOCATION_RU:
        return LOCATION_RU[en_loc]
    # "Garden of Eva - 2nd Level - 1000 Adena" style labels use msg part only
    raise KeyError(f"missing LOCATION_RU for {en_loc!r}")


def translate_price_label(label: str, msg_loc: str | None) -> str:
    loc_ru = ru_loc(msg_loc) if msg_loc else None
    m = PRICE_ADENA_RE.match(label.strip())
    if m:
        loc = loc_ru or ru_loc(m.group("loc").strip())
        price = m.group("price").replace(",", "")
        return f"{loc} — {price} аден"
    m = PRICE_TOKEN_RE.match(label.strip()) or PRICE_TOKEN_LOWER_RE.match(label.strip())
    if m:
        loc = loc_ru or ru_loc(m.group("loc").strip())
        return f"{loc} — {m.group('count')} Жетон Олимпиады"
    if label in LINK_TEXT_RU:
        return LINK_TEXT_RU[label]
    raise KeyError(f"untranslated label: {label!r}")


def translate_teleport_list(body: str) -> str:
  if "Skill Enchantment is a way" in body:
      return SKILL_ENCHANTMENT_HELP_RU

  def repl(match: re.Match[str]) -> str:
      prefix, msg_loc, mid, label, suffix = match.groups()
      if msg_loc is not None:
          ru_msg_loc = ru_loc(msg_loc)
          prefix = f'{prefix} msg="811;{ru_msg_loc}"'
      new_label = translate_price_label(label, msg_loc)
      return f"{prefix}{mid}{new_label}{suffix}"

  return ANCHOR_RE.sub(repl, body)


def replace_links(body: str) -> str:
    for en, ru in sorted(LINK_TEXT_RU.items(), key=lambda x: -len(x[0])):
        body = body.replace(f">{en}</a>", f">{ru}</a>")
    return body


def replace_titles(body: str) -> str:
    body = body.replace("Gatekeeper ", "Хранитель Портала ")
    body = body.replace("Warehouse Freightman ", "Кладовщик ")
    body = body.replace("Warehouse Keeper ", "Кладовщик ")
    body = body.replace("Freighter ", "Кладовщик ")
    body = body.replace("Blacksmith ", "Кузнец ")
    for en, ru in NPC_NAME_RU.items():
        body = body.replace(f":<br>\n", f":<br>\n")  # noop anchor for ordering
        body = body.replace(f" {en}:<br>", f" {ru}:<br>")
        body = body.replace(f" {en}:<br>\n", f" {ru}:<br>\n")
    return body


BODY_OVERRIDES: dict[str, str] = {
    "teleporter/30177.htm": """<html><body>Хранитель Портала Валентина:<br>
Здравствуйте. Я — хранитель портала Валентина, направленная из Башни Слоновой Кости к северу от города. Кто-то думает, что Башня собирается покорить мир, или что там одни безумцы. Конечно, есть и те, кто верит, что Башня спасёт мир.<br>
Итак, один вопрос: кто, по-вашему, из троих хранителей портала помогает путешественникам? Ха-ха...<br>
<a action="bypass npc_%objectId%_showTeleports">Телепорт</a><br>
<a action="bypass -h npc_%objectId%_multisell 002">Обменять Алмазы Измерений.</a><br>
<a action="bypass npc_%objectId%_showNoblesSelect">[Только для дворян] Телепорт</a><br>
<a action="bypass -h Script TeleportToRaceTrack TELEPORT" msg="811;Ипподром для сражений с монстрами">На ипподром для сражений с монстрами (бесплатно).</a><br>
<a action="bypass Script">Квест</a>
</body></html>""",
    "teleporter/30177-pk.htm": """<html><body>Хранитель Портала Валентина:<br>
Мы, хранители портала, можем открыть врата в миры помимо этого. Желаете, чтобы я открыла вам врата? Может, врата в ад?
</body></html>""",
    "teleporter/30848.htm": """<html><body>Хранитель Портала Элиза:<br>
Я — хранитель портала Элизабет. Меня направили из Башни Слоновой Кости охранять Врата Пространства и Времени. Замковый Город Аден известен центром политики, культуры и религии, хотя я мало что видела — я так занята... Ирония для того, кто целыми днями мгновенно отправляет людей в далёкие места... Впрочем, смешно.
<br>
<a action="bypass npc_%objectId%_showTeleports">Телепорт</a><br>
<a action="bypass -h npc_%objectId%_multisell 002">Обменять Алмазы Измерений.</a><br>
<a action="bypass npc_%objectId%_showNoblesSelect">[Только для дворян] Телепорт</a><br>
<a action="bypass -h Script TeleportToRaceTrack TELEPORT" msg="811;Ипподром для сражений с монстрами">На ипподром для сражений с монстрами (бесплатно).</a><br>
<a action="bypass Script">Квест</a>
</body></html>""",
    "teleporter/30848-pk.htm": """<html><body>Хранитель Портала Элиза:<br>
Какая наглость думать, что я вам помогу! Невероятно!.. В этой деревне и правда всё плохо, если таким отбросам позволено шататься!
</body></html>""",
    "teleporter/30899.htm": """<html><body>Хранитель Портала Флауэн:<br>
Уже уходите? Да свет звёзд всегда освещает ваш путь...<br>
Надеюсь, вам понравилось в Хейне! Иннадрил — без сомнения красивейший город Адена. Если вы не видели возвращение торговых судов в сумерках и не слышали песню тростника на ветру — задержитесь. Что скажете?<br>
<a action="bypass npc_%objectId%_showTeleports">Телепорт</a><br>
<a action="bypass -h npc_%objectId%_multisell 002">Обменять Алмазы Измерений.</a><br>
<a action="bypass npc_%objectId%_showNoblesSelect">[Только для дворян] Телепорт</a><br>
<a action="bypass -h Script TeleportToRaceTrack TELEPORT" msg="811;Ипподром для сражений с монстрами">На ипподром для сражений с монстрами (бесплатно).</a><br>
<a action="bypass Script">Квест</a>
</body></html>""",
    "teleporter/30899-pk.htm": """<html><body>Хранитель Портала Флауэн:<br>
Боже мой! Убийца! Не может быть, что вы сделали это намеренно!<br>
Пятна невинной крови с рук не смыть легко... Возможно, остаётся один шанс на искупление — ищите покаяние среди таких же грешников...<br>
Молюсь, что однажды ваше сердце снова станет лёгким в этом прекрасном городе...
</body></html>""",
    "teleporter/31275.htm": """<html><body>Хранитель Портала Татьяна:<br>
Здравствуйте! Рада знакомству. Я Татьяна, хранитель портала Замкового Города Годдард. Я управляю вратами времени и пространства, позволяя мгновенно путешествовать в дальние места! Чтобы научиться ими пользоваться, нужно долго учиться в Башне Слоновой Кости, как я.<br>
Куда хотите отправиться?<br>
<a action="bypass npc_%objectId%_showTeleports">«Хочу телепортироваться.»</a><br>
<a action="bypass -h npc_%objectId%_multisell 002">«Хочу обменять Алмазы Измерений.»</a><br>
<a action="bypass npc_%objectId%_showNoblesSelect">«Хочу воспользоваться телепортом только для дворян.»</a><br>
<a action="bypass -h Script TeleportToRaceTrack TELEPORT" msg="811;Ипподром для сражений с монстрами">«Хочу бесплатно попасть на ипподром для сражений с монстрами.»</a><br>
<a action="bypass Script">Квест</a>
</body></html>""",
    "teleporter/31275-pk.htm": """<html><body>Хранитель Портала Татьяна:<br>
Башня Слоновой Кости не позволит мне помогать преступникам. Примите и понесите наказание за свои дела. Когда долг будет уплачен, вы сможете войти во врата времени и пространства.
</body></html>""",
    "teleporter/31320.htm": """<html><body>Хранитель Портала Ильяна:<br>
С древних времён этот город был центром политики, экономики и военной стратегии северной части континента. Как столица королевства Эльмор, он остаётся важным узлом.<br>
Что привело вас в Деревню Руна?<br>
<a action="bypass npc_%objectId%_showTeleports">«Хочу телепортироваться.»</a><br>
<a action="bypass -h npc_%objectId%_multisell 002">«Хочу обменять Алмазы Измерений.»</a><br>
<a action="bypass npc_%objectId%_showNoblesSelect">«Хочу воспользоваться телепортом только для дворян.»</a><br>
<a action="bypass -h Script TeleportToRaceTrack TELEPORT" msg="811;Ипподром для сражений с монстрами">«Хочу бесплатно попасть на ипподром для сражений с монстрами.»</a><br>
<a action="bypass Script">Квест</a>
</body></html>""",
    "teleporter/31320-pk.htm": """<html><body>Хранитель Портала Ильяна:<br>
Хм?! Что вы здесь делаете? Как прошли мимо стражи?!<br>
Я не училась в Башне Слоновой Кости, чтобы помогать таким негодяям! Пока не встречу розового тёмного эльфа — не выйдет!
</body></html>""",
    "teleporter/31964.htm": """<html><body>Хранитель Портала Билия:<br>
Приветствую! Я Билия, хранитель портала Шутгарта. Чтобы воспользоваться вратами, нужно открыть Дверь Времени и Пространства. Не беспокойтесь — я помогу! Сделаю всё, чтобы вы благополучно добрались до цели!<br>
Куда хотите отправиться?<br>
<a action="bypass npc_%objectId%_showTeleports">Телепорт</a><br>
<a action="bypass -h npc_%objectId%_multisell 002">Обменять Алмазы Измерений.</a><br>
<a action="bypass npc_%objectId%_showNoblesSelect">[Только для дворян] Телепорт</a><br>
<a action="bypass -h Script TeleportToRaceTrack TELEPORT" msg="811;Ипподром для сражений с монстрами">На ипподром для сражений с монстрами (бесплатно).</a><br>
<a action="bypass Script">Квест</a>
</body></html>""",
    "teleporter/31964-pk.htm": """<html><body>Хранитель Портала Билия:<br>
Такому, как вы, не суждено пройти через врата, открытые волей богов.
</body></html>""",
}


def translate_body(en_rel: str, en_text: str) -> str:
    if en_rel in BODY_OVERRIDES:
        return BODY_OVERRIDES[en_rel]

    if "Skill Enchantment is a way" in en_text:
        return SKILL_ENCHANTMENT_HELP_RU

    if "&$556;" in en_text or en_rel.endswith(("-1.htm", "-2.htm", "-3.htm")) and "teleporter/" in en_rel:
        try:
            return translate_teleport_list(en_text)
        except KeyError:
            pass

    body = en_text
    body = replace_titles(body)
    body = replace_links(body)

    # Freight / warehouse prose blocks keyed by English opening line
    prose = {
        "Oh, welcome , welcome.": """Ох, добро пожаловать, добро пожаловать. Тяжело, да? Положите вещи...<br>Это надёжный склад под управлением гномьего банковского союза. Сдав предметы, вы получите полную сохранность, пока их не заберёт адресат. Слышали ли вы хоть раз, чтобы ограбили склад, которым управляет гном? Думаю, нет?<br>""",
        "Welcome. Are you here to deposit": """Добро пожаловать. Вы здесь, чтобы сдать или забрать вещи? В нашем сейфе мы храним любые предметы безопасно и сколь угодно долго — всего за 30 аден за предмет.<br>""",
        "Don't think that your proximity to Aden Castle": """Не думайте, что близость к замку Адена вас защитит! Можно погибнуть, если ослабить бдительность хоть на миг. Это пограничье! Никогда не знаешь, что за углом! Ценности будут в безопаснее у нас.<br>""",
        "Warehouse keepers know all the gossip.": """Кладовщики знают всю сплетню. Например, несколько дней назад высокопоставленный чиновник, имя которого нельзя называть, сдал нам милую куклу ручной работы. Игралишка сделана хорошо, но странно платить большую плату за хранение такой мелочи...<br>""",
        "Welcome to the Iron Gate Gulid of Heine": """Добро пожаловать в гильдию Железных Врат Хейна, путешественник! Вы за грузом или чтобы сдать его? Или за новыми умениями? Я сейчас очень занят... Правда! Конечно, из-за расширения гильдии, но...<br>""",
        "Welcome to Mia's Warehouse": """Добро пожаловать на склад Миа — единственный в Иннадриле! Мы же и хейнское отделение гильдии Железных Врат! Храним вещи безопасно и недорого.<br>""",
        '"The best warehouse on the continent!"': """«Лучший склад на континенте!» — наша цель! Что бы ни принесли клиенты, они знают: мы сохраним вещи в безопасности.<br>""",
        '"We Treat The Customers\' Assets As If They Were Our Own!"': """«Относимся к имуществу клиентов как к своему!» — наш девиз! О безопасности ваших вещей можно не беспокоиться!<br>""",
        "Low cost, safe and prompt service!": """Низкие цены, безопасность и скорость! Хотите отправить пирог бабушке? Или ожерелье невесте? Доставим что угодно куда угодно!<br>
Записали имя получателя? Проверьте! Если имя не совпадёт — доставить нельзя!<br>""",
        "Just because I spend my entire day here": """То, что я целый день пишу в книгах, не значит, что мне скучно! Пока веду учёт запасов, я изучаю обстановку в деревне. Даже чувствую, когда грядёт беда...<br>
фон Хеллманн, Ван Хакен... Запомните: избегайте эти два имени. Больше ничего не скажу!<br>""",
        "We haven't had a single incident of theft": """За последние сто лет у нас не было ни одной кражи со склада! Ни одной! Впечатляет? Рекорд — заслуга гильдии Железных Врат. О безопасности вещей не беспокойтесь!<br>""",
        "Over 50 years in the warehouse business": """Более пятидесяти лет в складском деле научили меня: фортуна переменчива. До прошлого года торговлей в Руне правила семья Ван Хальтер, теперь — гильдия Бенедиктин.<br>
Кто думает открыть дело в такой опасной деревне, должен знать хотя бы это. Я знаю, о чём говорю!<br>""",
        "Ah, my cute little brothers": """Ах, мои братишки Хугин, Дурин и Лунин... Редко целая семья попадает в одну гильдию, тем более на один склад! Не будь дяди Донала — не были бы вместе.<br>
Семья важнее всего, не правда ли? Не принимайте её как должное. Отправьте родным подарок нашей грузовой службой — доставляем быстро!<br>""",
        "It's become fashionable among Dwarves": """Среди гномов в моде поклоняться одному из местных монстров! Какие идиоты! Слишком легко на них влияют! Узнают имя — падают и молятся!<br>""",
        "Welcome! You've chosen well": """Добро пожаловать! Вы правильно выбрали склад Чербала! Оставьте тяжёлое и ценное у Чербала и продолжайте приключения без забот!<br>""",
        "Welcome! I deliver packages": """Добро пожаловать! Доставляю посылки любого размера быстро и безопасно. Что отправить?<br>
Проверьте адрес?<br>""",
    }
    for en_open, ru_block in prose.items():
        if en_open in en_text:
            start = en_text.find(en_open)
            end = en_text.find("<a ", start)
            if end == -1:
                end = en_text.find("<center>", start)
            if start >= 0 and end > start:
                body = en_text[:start] + ru_block + en_text[end:]
                body = replace_titles(body)
                body = replace_links(body)
                break

    # noteach / trainer / kluck dialogue snippets
    snippets = {
        "Who are you?\nJust look": """Кто вы такой?<br>
Только посмотрите на себя.<br>
Где же борода?<br>
Вы не гном!""",
        "You have the wrong man!": """Не к тому обратились! Я кладовщик и учу гномов-собирателей и охотников за головами. Вы гном, но лучше обратитесь к кузнецу.""",
        "I only teach Dwarves.": """Я учу только гномов. И даже среди гномов — только бойцов, собирателей и охотников за головами. Ищите другого мастера.""",
        "I train Dwarven Fighters": """Я обучаю гномов-бойцов, собирателей и охотников за головами.<br>
Вы не подходите! Извините, не могу вас учить.""",
        "I only train Dwarven Fighters": """Я обучаю только гномов-бойцов, собирателей и охотников за головами. Ваш учитель ждёт в другом месте.""",
        "Can I see your resume?": """Можно резюме? Так... вы не боец... не собиратель... и не охотник за головами? Зачем регистрируетесь? Вы явно не туда, странник!""",
        "Let me see... the first step is to become a Dwarven fighter": """Посмотрим... сначала гном-боец... потом собиратель, потом охотник за головами! Это не ваш путь. Попробуйте в другом месте?""",
        "Sorry, friend, but I only teach": """Извините, но я учу только гномов-бойцов, собирателей и охотников за головами. Уверен, кто-то другой поможет...""",
        "I'm sorry. Only Dwarven fighters": """Извините. В нашей программе обучения только гномы-бойцы, собиратели или охотники за головами.""",
        "The things I've learned as a guild member": """То, чему я научился в гильдии, могу передать только бойцам, собирателям или охотникам за головами. Вам нечему учить.""",
        "Heh heh... Well, you see": """Хе-хе... Ну, видите ли... Мы обучаем только бойцов, собирателей или охотников за головами. Ищите учёбу в другом месте! Удачи!""",
        "No way! We only teach scavengers": """Ни за что! Мы учим только собирателей и охотников за головами! Разве не знали? Иногда ещё новичков-бойцов.<br>
Вам нечему научить... Извините!""",
        "I've got much more important things": """У меня важнее дела, чем ваше обучение, ясно? Быстрее закончим. Какая профессия? Гном-боец?<br>""",
        "Oh no? Then you must be a Scavenger!": """О нет? Тогда вы собиратель!<br>""",
        "What? Not a Scavenger? Then you must be a Bounty Hunter!": """Что? Не собиратель? Тогда охотник за головами!<br>""",
        "OK, let me get this straight.": """Итак: вы не гном-боец, не собиратель и не охотник за головами. Зачем этот разговор? Я же говорил, как занят! Наглость! Уходите! Ваше обучение — не моя забота!""",
        "Who are you? What's you business here?": """Кто вы? Какое дело? Если не принесли кружку холодного гномьего пива — гостей не ждал.<br>
Аргх! Нагрей, бей, согни, остуди — основы... Но как от этого сделать доспех, выдержавший кулак великана, или клинок, режущий ветер?<br>
Совершенство — суровая госпожа! Что вам нужно?<br>""",
        "Hey, wake up! I only teach Artisans": """Проснитесь! Я учу только ремесленников и мастеров войны. Вы недостойны быть моим учеником!""",
        "Oh-ho-ho! If you thought we blacksmiths": """О-хо-хо! Если вы думали, что кузнецы годятся лишь на доспехи, мечи, копья, топоры и плуги — глубоко ошибаетесь! Вон замок Адена — будто неуязвим? Без мастеров гильдии Чёрной Наковальни он был бы руинами.<br>
Тихо... Говорят, гигантского голема при беспорядках сотворила гильдия Чёрной Наковальни. Плуги и топоры, да! Подтвердить не могу, но кто ещё мог создать такое чудовище? Согласны?<br>""",
        "Mere desire to learn does not entitle you to an education. This is a skills on which": """Одного желания учиться мало. Это ремесло, от которого зависят все гномы. Вы даже не освоили базовые навыки! Идите учить основы!<br>
(Умение только для гномов-мастеров войны и ремесленников)""",
        "Welcome, friend, to the best blacksmithy": """Добро пожаловать в лучшую кузницу Иннадрила! С материалами и платой я починю, сделаю или создам что угодно. Вы похожи на серьёзного покупателя — чем помочь?<br>""",
        "What a nerve! Can't you see how busy I am?": """Какая наглость! Видите, как я занят? Между изготовлением и продажей когда учить?<br>
Подождите, вы гном? Хм... Если ремесленник или мастер войны — найду время... Но недёшево... Дайте 100 миллионов аден — урок, пока главного кузнеца нет...""",
        "What's your business with blacksmith Hilda?": """Какое дело к кузнецу Хильде? Хильда занята! Оглянитесь! Мечи, плуги, копья, доспехи! Пришли только смотреть — не мешайте. Ошибок из-за глупых отвлечений не будет!<br>""",
        "I'm a blacksmith! I only teach blacksmithing": """Я кузнец! Учу только ремесленнику и мастерству войны. Не хотите быть кузнецом — идите к другому!""",
        "Welcome traveler! Welcome to the oldest blacksmith shop": """Добро пожаловать, путник! В старейшую кузницу Деревни Руна, богатую традициями!<br>
Чем помочь? Сделаем от украшений для знати до боевых големов.<br>""",
        "You're intrigued by Dwarven technology": """Вас тянет к гномьей технике? Учить могу только ремесленников и мастеров войны! Даже не-гномы поймут мои умения, став мастером войны у главного кузнеца.""",
        "Welcome! I just finished repairing this claymore": """Добро пожаловать! Только что починил клеймор и собирался проектировать кинжал. Чем помочь? Ищете что-то особенное? Почистить перчатки и сапоги?<br>""",
        "Mere desire to learn does not entitle you to an education. This is a skill on which": """Одного желания учиться мало. Это ремесло, от которого зависят все гномы. Вы не освоили даже базовые навыки! Идите учить основы!""",
        "I only teach Dwarven Fighters, Scavengers and Bounty Hunters!  Does that sound like you?": """Я учу только гномов-бойцов, собирателей и охотников за головами! Похоже на вас? Вряд ли!""",
        "[ Private Warehouse ]": "[ Личный склад ]",
        "[ Clan Warehouse ]": "[ Клановый склад ]",
    }
    for en_s, ru_s in snippets.items():
        if en_s in en_text:
            body = en_text
            body = body.replace(en_s, ru_s)
            body = replace_titles(body)
            body = replace_links(body)
            break
    else:
        body = replace_titles(body)
        body = replace_links(body)

    return body


def main() -> int:
    written = 0
    for en_path in npc_files():
        en_rel = f"{en_path.parent.name}/{en_path.name}"
        en_text = en_path.read_text(encoding="utf-8")
        ru_text = translate_body(en_rel, en_text)
        out_path = RU_HTML / en_path.parent.name / en_path.name
        out_path.parent.mkdir(parents=True, exist_ok=True)
        if ru_text != out_path.read_text(encoding="utf-8") if out_path.exists() else True:
            out_path.write_text(ru_text, encoding="utf-8")
            written += 1
    print(f"Wrote/updated {written} Russian HTML files under {RU_HTML}")
    return 0


if __name__ == "__main__":
    sys.exit(main())