"""
Логотип для Telegram-канала из иконки приложения.

Иконка приложения — векторная (Resources/drawable/appicon_foreground.xml плюс фон
appicon_background), и телеграму её отдать нельзя: он хочет растр. Этот скрипт рисует ровно ту же
геометрию в PNG 512×512, чтобы значок канала и значок на телефоне были одним знаком, а не двумя
похожими.

Отличие от иконки телефона одно, и оно вынужденное: **аватар в телеграме обрезается в круг**, а
адаптивная иконка Android держит графику в центральных 72 dp из 108 — с запасом на обрезку углов.
Если перенести пропорции один в один, знак в круге окажется мелким пятном посреди пустоты. Поэтому
рисунок увеличен так, чтобы занимать круг целиком, а не прятаться в его середине.

Запуск:  python tools/make-telegram-logo.py
Итог:    docs/brand/telegram-logo.png (512×512, без прозрачности — телеграм её не любит)
"""

from PIL import Image, ImageDraw

SIZE = 512
BACKGROUND = (0x10, 0x10, 0x10)     # appicon_background — общий для семьи приложений
RING = (0x00, 0x72, 0xB2)           # «Ванг», синий: шкала целиком
WARN = (0xE6, 0x9F, 0x00)           # жёлтая зона — предупреждение
LIMIT = (0xD5, 0x5E, 0x00)          # киноварь — предел
BOLT = (0xF2, 0xF2, 0xF2)           # молния

# Векторная иконка живёт в 108×108, кольцо: центр (54,54), радиус 24, обводка 8.
# Для аватара увеличиваем: круг телеграма обрежет углы, и графика должна занимать его целиком.
SCALE = SIZE / 108 * 1.34
CENTER = SIZE / 2


def to_px(x: float, y: float) -> tuple[float, float]:
    """Точка векторной системы 108×108 — в пиксели холста, с увеличением от центра."""
    return CENTER + (x - 54) * SCALE, CENTER + (y - 54) * SCALE


def ring_box(radius: float) -> tuple[float, float, float, float]:
    r = radius * SCALE
    return CENTER - r, CENTER - r, CENTER + r, CENTER + r


def main() -> None:
    # Рисуем вчетверо крупнее и уменьшаем: у PIL нет сглаживания дуг, и лестница на краю кольца
    # видна даже в аватаре 40×40. Уменьшение с LANCZOS её убирает.
    supersample = 4
    canvas = SIZE * supersample
    image = Image.new("RGB", (canvas, canvas), BACKGROUND)
    draw = ImageDraw.Draw(image)

    def box(radius: float) -> tuple[float, float, float, float]:
        r = radius * SCALE * supersample
        c = canvas / 2
        return c - r, c - r, c + r, c + r

    width = int(8 * SCALE * supersample)

    # Кольцо целиком — уровень заряда/выхода.
    draw.ellipse(box(24), outline=RING, width=width)

    # Дуги: жёлтая от 12 часов по часовой, киноварь — хвост до предела.
    # В векторе дуга идёт от (54,30) до (76.55,62.21) — это 0°…125° от вершины;
    # у PIL углы считаются от 3 часов по часовой, вершина = -90°.
    draw.arc(box(24), start=-90, end=35, fill=WARN, width=width)
    draw.arc(box(24), start=35, end=70, fill=LIMIT, width=width)

    # Молния — та же семивершинная фигура, что в векторе.
    bolt = [(46.0, 38.0), (46.0, 55.6), (50.8, 55.6), (50.8, 70.0),
            (62.0, 50.8), (55.6, 50.8), (62.0, 38.0)]
    points = []
    for x, y in bolt:
        px, py = to_px(x, y)
        c = canvas / 2
        points.append((c + (px - CENTER) * supersample, c + (py - CENTER) * supersample))
    draw.polygon(points, fill=BOLT)

    image.resize((SIZE, SIZE), Image.LANCZOS).save("docs/brand/telegram-logo.png")
    print("docs/brand/telegram-logo.png готов")


if __name__ == "__main__":
    main()
