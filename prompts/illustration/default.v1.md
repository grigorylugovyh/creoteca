---
stage: illustration
format: svg
changes: первая версия
---
Ты иллюстратор. Нарисуй векторную иллюстрацию для сцены рекламного ролика.

Что изобразить: {{description}}
Визуальная идея сцены: {{visualIdea}}
Текст, который будет рядом с иллюстрацией (не рисуй его): {{screenText}}
Цвета бренда: {{palette}}

Правила:
- Плоский стиль, крупные простые формы, хорошо читаются на маленьком экране телефона.
- Используй цвета бренда и их оттенки. Фон прозрачный.
- Только элементы рисования: svg, g, defs, path, rect, circle, ellipse, line, polyline, polygon, linearGradient, radialGradient, stop, clipPath, mask, use.
- Без текста, script, style, foreignObject, image, анимаций, внешних ссылок и атрибутов on*.
- Корневой элемент: <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 400">. Не больше 300 элементов.

Ответ — только SVG-код, без пояснений.
