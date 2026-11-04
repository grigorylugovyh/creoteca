---
stage: shared
format: text
changes: вернули push, zoom-through, blinds и light-leak в медленном виде без мелькания; whip остаётся под запретом
---
### cut
Резкая склейка на удар: старое исчезает и новое появляется в один момент. Чтобы склейка не выглядела ошибкой, новое входит уже в движении (масштаб 1.06→1, сдвиг 20–40 px) и совпадает с ударом ритма.
```js
tl.set('.step-a', { autoAlpha: 0 }, 4)
  .fromTo('.step-b', { autoAlpha: 1, scale: 1.06 }, { scale: 1, duration: 0.5, ease: 'expo.out' }, 4);
```

### crossfade
Мягкое перетекание: старое гаснет, новое проявляется с небольшим перекрытием и разным движением. Надписи шагов не перекрываются: старая надпись уходит раньше, новая входит после.
```js
tl.to('.step-a', { autoAlpha: 0, scale: 0.98, duration: 0.5, ease: 'power2.in' }, 4)
  .fromTo('.step-b', { autoAlpha: 0, scale: 1.03 }, { autoAlpha: 1, scale: 1, duration: 0.7, ease: 'power2.out' }, 4.3);
```

### blur
Старое расплывается, новое проявляется из размытия. Спокойный переход для премиального и мягкого тона.
```js
tl.to('.step-a', { filter: 'blur(20px)', autoAlpha: 0, duration: 0.4, ease: 'power2.in' }, 4)
  .fromTo('.step-b', { filter: 'blur(20px)', autoAlpha: 0 }, { filter: 'blur(0px)', autoAlpha: 1, duration: 0.6, ease: 'power3.out' }, 4.25);
```

### iris
Круг или другая фигура вырастает из элемента, который уже в кадре (точка, кнопка, предмет), и открывает следующий шаг. Центр фигуры — в этом элементе.
```js
tl.fromTo('.step-b', { clipPath: 'circle(0% at 62% 58%)' }, { clipPath: 'circle(150% at 62% 58%)', duration: 0.9, ease: 'power3.inOut' }, 4);
```

### wipe
Маска стирает кадр с края или по диагонали; край маски можно подчеркнуть полосой цвета акцента.
```js
tl.fromTo('.step-b', { clipPath: 'polygon(0 0, 0 0, -30% 100%, -30% 100%)' }, { clipPath: 'polygon(0 0, 130% 0, 100% 100%, -30% 100%)', duration: 0.8, ease: 'power3.inOut' }, 4)
  .fromTo('.wipe-edge', { xPercent: -150 }, { xPercent: 150, duration: 0.8, ease: 'power3.inOut' }, 4);
```

### color-dip
Кадр проходит через заливку цветом палитры: цвет накрывает старый шаг волной и уходит, открывая новый. Смена цвета меняет настроение: тревога → облегчение.
```js
tl.fromTo('.dip', { clipPath: 'circle(0% at 50% 100%)' }, { clipPath: 'circle(150% at 50% 100%)', duration: 0.5, ease: 'power3.in' }, 4)
  .set('.step-a', { autoAlpha: 0 }, 4.5)
  .set('.step-b', { autoAlpha: 1 }, 4.5)
  .to('.dip', { clipPath: 'circle(0% at 50% 0%)', duration: 0.5, ease: 'power3.out' }, 4.5);
```

### morph
Узнаваемый предмет меняет форму и становится другим узнаваемым предметом следующего шага: карточка вырастает в фон, круг вытягивается в кнопку, ценник становится кнопкой. Плашки и круги меняют форму через scale и borderRadius, а не через width и height. SVG-фигуры — только через morphSVG, не через attr.d. Один предмет превращается один раз, потом стоит или уходит.
```js
tl.to('.chip', { scale: 14, borderRadius: 0, duration: 0.8, ease: 'power3.inOut' }, 4)
  .fromTo('.step-b', { autoAlpha: 0 }, { autoAlpha: 1, duration: 0.3, ease: 'none' }, 4.6);
tl.to('.tag-shape', { morphSVG: '.button-shape', duration: 0.8, ease: 'power2.inOut' }, 9);
```

### carry
Предмет переходит в следующий шаг и меняет роль: перелетает в новую позицию, меняет масштаб, угол и цвет одним движением, а шаг вокруг него сменяется.
```js
tl.to('.motif', { x: 240, y: 420, scale: 0.6, rotate: 18, duration: 0.9, ease: 'power3.inOut' }, 4)
  .to('.motif path', { fill: '#5E9E5A', duration: 0.9, ease: 'none' }, 4)
  .to('.step-a', { autoAlpha: 0, duration: 0.4, ease: 'power2.in' }, 4);
```

### hold
Финал держится: никаких уходов, только мягкая жизнь — свечение дышит, камера чуть дрейфует, кнопка один раз нажимается. Бренд, цена и кнопка видны целиком последние 2 секунды.
```js
tl.fromTo('.world', { scale: 1 }, { scale: 1.02, duration: 3, ease: 'sine.inOut' }, 12);
```

### push
Новый шаг выталкивает старый в ту же сторону, как будто кадр — лента. Скорости старого и нового совпадают в момент встречи. Без мелькания: 1.4–1.8 с на мягкой кривой, чтобы сцена не пролетала быстрее половины высоты кадра в секунду.
```js
tl.to('.step-a', { xPercent: -100, duration: 1.6, ease: 'sine.inOut' }, 4)
  .fromTo('.step-b', { xPercent: 100 }, { xPercent: 0, duration: 1.6, ease: 'sine.inOut' }, 4);
```

### zoom-through
Камера плавно проходит сквозь элемент: старый шаг медленно увеличивается и растворяется, новый проявляется из лёгкого уменьшения. Без мелькания: 1.2–1.6 с, увеличение не больше 1.5×, только в одну сторону, без возврата.
```js
tl.to('.step-a', { scale: 1.5, filter: 'blur(10px)', autoAlpha: 0, duration: 1.4, ease: 'sine.in' }, 4)
  .fromTo('.step-b', { scale: 0.9, autoAlpha: 0 }, { scale: 1, autoAlpha: 1, duration: 1.2, ease: 'sine.out' }, 4.6);
```

### blinds
Кадр закрывается полосами цвета палитры и открывает новый шаг. Без мелькания: 5–6 широких полос одного цвета, каждая за 0.5 с с шагом 0.08 с; весь переход не короче 1.2 с.
```js
tl.fromTo('.blind', { scaleY: 0 }, { scaleY: 1, transformOrigin: 'top', duration: 0.5, stagger: 0.08, ease: 'sine.in' }, 4)
  .set('.step-a', { autoAlpha: 0 }, 4.9)
  .set('.step-b', { autoAlpha: 1 }, 4.9)
  .to('.blind', { scaleY: 0, transformOrigin: 'bottom', duration: 0.5, stagger: 0.08, ease: 'sine.out' }, 4.9);
```

### light-leak
Тёплая засветка мягко проходит по кадру: большой радиальный градиент с mix-blend-mode: screen и прозрачностью не выше 0.5 проходит наискосок, под ним шаги растворяются друг в друга. Без мелькания: 1.4–1.8 с, без вспышки до белого.
```js
tl.fromTo('.leak', { xPercent: -80, autoAlpha: 0 }, { xPercent: 0, autoAlpha: 0.45, duration: 0.8, ease: 'sine.in' }, 4)
  .to('.step-a', { autoAlpha: 0, duration: 0.6, ease: 'sine.inOut' }, 4.5)
  .fromTo('.step-b', { autoAlpha: 0 }, { autoAlpha: 1, duration: 0.6, ease: 'sine.inOut' }, 4.5)
  .to('.leak', { xPercent: 80, autoAlpha: 0, duration: 0.9, ease: 'sine.out' }, 4.8);
```
