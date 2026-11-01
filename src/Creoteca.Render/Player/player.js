(() => {
  const fontPairs = {
    modern: { heading: 'Manrope', body: 'Inter' },
    bold: { heading: 'Unbounded', body: 'Golos Text' },
    premium: { heading: 'Cormorant Garamond', body: 'Inter' },
    elegant: { heading: 'Playfair Display', body: 'Manrope' },
    promo: { heading: 'Oswald', body: 'Montserrat' },
    soft: { heading: 'Comfortaa', body: 'Onest' },
  };
  const headingWeights = [700];
  const bodyWeights = [400, 600];

  const fontFiles = {
    'Inter': { dir: 'inter', weights: [400, 600, 700] },
    'Manrope': { dir: 'manrope', weights: [400, 600, 700] },
    'Golos Text': { dir: 'golos-text', weights: [400, 600, 700] },
    'Onest': { dir: 'onest', weights: [400, 600, 700] },
    'Montserrat': { dir: 'montserrat', weights: [400, 600, 700] },
    'Unbounded': { dir: 'unbounded', weights: [700] },
    'Cormorant Garamond': { dir: 'cormorant-garamond', weights: [700] },
    'Playfair Display': { dir: 'playfair-display', weights: [700] },
    'PT Serif': { dir: 'pt-serif', weights: [400, 700] },
    'Oswald': { dir: 'oswald', weights: [700] },
    'Comfortaa': { dir: 'comfortaa', weights: [700] },
  };

  const subsets = {
    'latin': 'U+0000-00FF, U+0131, U+0152-0153, U+02BB-02BC, U+02C6, U+02DA, U+02DC, U+0304, U+0308, U+0329, U+2000-206F, U+20AC, U+2122, U+2191, U+2193, U+2212, U+2215, U+FEFF, U+FFFD',
    'latin-ext': 'U+0100-02BA, U+02BD-02C5, U+02C7-02CC, U+02CE-02D7, U+02DD-02FF, U+0304, U+0308, U+0329, U+1D00-1DBF, U+1E00-1E9F, U+1EF2-1EFF, U+2020, U+20A0-20AB, U+20AD-20C0, U+2113, U+2C60-2C7F, U+A720-A7FF',
    'cyrillic': 'U+0301, U+0400-045F, U+0490-0491, U+04B0-04B1, U+2116',
  };

  const fontFaces = document.createElement('style');
  fontFaces.textContent = Object.entries(fontFiles).flatMap(([family, { dir, weights }]) =>
    weights.flatMap(weight => Object.entries(subsets).map(([subset, range]) =>
      `@font-face { font-family: "${family}"; font-weight: ${weight}; font-display: block; src: url("fonts/${dir}/${dir}-${subset}-${weight}-normal.woff2") format("woff2"); unicode-range: ${range}; }`))).join('\n');
  document.head.append(fontFaces);

  CSS.registerProperty({ name: '--sweep', syntax: '<percentage>', inherits: false, initialValue: '0%' });

  const directions = { up: [0, 1], down: [0, -1], left: [1, 0], right: [-1, 0] };
  const easeOut = 'cubic-bezier(0.22, 1, 0.36, 1)';
  const easings = { 'linear': 'linear', 'ease-in': 'cubic-bezier(0.55, 0, 1, 0.45)', 'ease-out': easeOut, 'ease-in-out': 'cubic-bezier(0.65, 0, 0.35, 1)' };
  const transitionDurations = { cut: 0, crossfade: 0.5, flyTo: 0.6 };
  const paints = { background: 'var(--bg)', text: 'var(--text)', accent: 'var(--accent)' };

  const presets = {
    fadeIn: () => [{ opacity: 0 }, { opacity: 1 }],
    fadeOut: () => [{ opacity: 1 }, { opacity: 0 }],
    slideIn: (p, unit) => {
      const [x, y] = directions[p.direction ?? 'up'];
      const d = (p.distance ?? 8) * unit;
      return [
        { opacity: 0, transform: `translate(${x * d}px, ${y * d}px)` },
        { opacity: 1, transform: 'translate(0px, 0px)' },
      ];
    },
    scaleIn: p => [
      { opacity: 0, transform: `scale(${p.from ?? 0.6})` },
      { opacity: 1, transform: 'scale(1)' },
    ],
    sway: p => {
      const a = p.angle ?? 4;
      return [0, a, -a, a, -a, 0].map(angle => ({ transform: `rotate(${angle}deg)`, easing: 'ease-in-out' }));
    },
    colorSweep: () => [{ '--sweep': '0%' }, { '--sweep': '50%' }],
    kenBurns: p => {
      const [x, y] = directions[p.direction ?? 'left'];
      const shift = p.shift ?? 3;
      return [
        { transform: 'scale(1) translate(0%, 0%)' },
        { transform: `scale(${p.zoom ?? 1.12}) translate(${-x * shift}%, ${-y * shift}%)` },
      ];
    },
    parallax: (p, unit) => {
      const [x, y] = directions[p.direction ?? 'left'];
      const d = (p.depth ?? 0.5) * 12 * unit;
      return [{ transform: 'translate(0px, 0px)' }, { transform: `translate(${-x * d}px, ${-y * d}px)` }];
    },
  };
  const linearPresets = new Set(['sway', 'kenBurns', 'parallax']);
  const entrancePresets = new Set(['fadeIn', 'slideIn', 'scaleIn']);
  const firstFrameWindow = 0.5;
  const videoFps = 30;

  function paint(value) {
    return paints[value] ?? value;
  }

  function element(tag, className, children = []) {
    const el = document.createElement(tag);
    el.className = className;
    el.append(...children.filter(Boolean));
    return el;
  }

  const blocks = {
    'big-text': (scene, ctx) => {
      const { headline, subline } = scene.slots;
      const h = ctx.text(headline, 'headline', { fit: true });
      const s = subline && ctx.text(subline, 'subline');
      ctx.animate(h, 'slideIn', { start: 0, duration: 0.7, direction: scene.params?.direction ?? 'up' });
      if (s) ctx.animate(s, 'fadeIn', { start: 0.5, duration: 0.5 });
      return element('div', 'block big-text', [h, s]);
    },

    'number-highlight': (scene, ctx) => {
      const { value, label, caption } = scene.slots;
      const v = ctx.text(value, 'value', { fit: true });
      if (scene.params?.accent) v.style.color = scene.params.accent;
      const l = ctx.text(label, 'label');
      const c = caption && ctx.text(caption, 'caption');
      ctx.animate(v, 'scaleIn', { start: 0, duration: 0.6 });
      ctx.animate(l, 'slideIn', { start: 0.3, duration: 0.5, direction: scene.params?.direction ?? 'up' });
      if (c) ctx.animate(c, 'fadeIn', { start: 0.6, duration: 0.5 });
      return element('div', 'block number-highlight', [v, l, c]);
    },

    'quote': (scene, ctx) => {
      const { text, author } = scene.slots;
      const mark = element('div', 'mark');
      mark.textContent = '“';
      const t = ctx.text(text, 'text', { fit: true });
      const a = author && ctx.text(author, 'author');
      ctx.animate(mark, 'scaleIn', { start: 0, duration: 0.5 });
      ctx.animate(t, 'slideIn', { start: 0.2, duration: 0.7, direction: scene.params?.direction ?? 'up' });
      if (a) ctx.animate(a, 'fadeIn', { start: 0.7, duration: 0.5 });
      return element('div', 'block quote', [mark, t, a]);
    },

    'icon-list': (scene, ctx) => {
      const { title, items } = scene.slots;
      const t = title && ctx.text(title, 'title');
      if (t) ctx.animate(t, 'fadeIn', { start: 0, duration: 0.4 });
      const rows = items.items.map((item, k) => {
        const row = element('div', 'item', [
          item.icon ? element('div', 'icon', [ctx.icon(item.icon)]) : element('div', 'bullet'),
          element('div', 'label', [item.text]),
        ]);
        row.dataset.elementId = item.id;
        ctx.animate(row, 'slideIn', { start: 0.3 + k * 0.15, duration: 0.5, direction: 'left', distance: 6 });
        return row;
      });
      const list = element('div', 'items', rows);
      list.dataset.elementId = items.id;
      return element('div', 'block icon-list', [t, list]);
    },

    'split-compare': (scene, ctx) => {
      const { leftTitle, leftText, rightTitle, rightText } = scene.slots;
      const left = element('div', 'side left', [ctx.text(leftTitle, 'title'), leftText && ctx.text(leftText, 'text')]);
      const right = element('div', 'side right', [ctx.text(rightTitle, 'title'), rightText && ctx.text(rightText, 'text')]);
      const vertical = ctx.format === '9x16';
      ctx.animate(left, 'slideIn', { start: 0, duration: 0.6, direction: vertical ? 'down' : 'right' });
      ctx.animate(right, 'slideIn', { start: 0.4, duration: 0.6, direction: vertical ? 'up' : 'left' });
      ctx.animate(right, 'colorSweep', { start: 1.0, duration: 0.8, color: scene.params?.accent ?? 'accent', from: 'text' });
      return element('div', 'block split-compare', [left, right]);
    },

    'image-caption': (scene, ctx) => {
      const { image, caption } = scene.slots;
      const img = ctx.image(image, 'photo');
      const c = caption && ctx.text(caption, 'caption');
      ctx.animate(img, 'fadeIn', { start: 0, duration: 0.5 });
      if (c) ctx.animate(c, 'slideIn', { start: 0.4, duration: 0.6, direction: 'up' });
      return element('div', 'block image-caption', [img, c]);
    },

    'illustration': (scene, ctx) => {
      const { illustration, caption } = scene.slots;
      const img = ctx.image(illustration, 'art');
      const c = caption && ctx.text(caption, 'caption');
      ctx.animate(img, 'scaleIn', { start: 0, duration: 0.6, from: 0.8 });
      ctx.animate(img, 'sway', { start: 0.6, duration: Math.max(ctx.duration - 0.6, 0.5), angle: 3 });
      if (c) ctx.animate(c, 'slideIn', { start: 0.4, duration: 0.6, direction: scene.params?.direction ?? 'up' });
      return element('div', 'block illustration', [img, c]);
    },

    'gallery': (scene, ctx) => {
      const { images, caption } = scene.slots;
      const share = ctx.duration / images.items.length;
      const photos = images.items.map((item, k) => {
        const img = ctx.image(item, 'photo');
        if (k > 0) ctx.animate(img, 'fadeIn', { start: k * share, duration: Math.min(0.5, share / 3), easing: 'linear' });
        ctx.animate(img, 'kenBurns', { start: k * share, duration: share + 0.5, direction: k % 2 ? 'right' : 'left' });
        return img;
      });
      let wrap = null;
      if (caption) {
        const c = ctx.text(caption, 'caption');
        wrap = element('div', 'caption-wrap', [c]);
        ctx.animate(c, 'slideIn', { start: 0.3, duration: 0.6, direction: 'up' });
        ctx.animate(wrap, 'parallax', { start: 0, duration: ctx.duration, depth: 0.3, direction: 'left' });
      }
      return element('div', 'block gallery', [...photos, wrap]);
    },

    'video-clip': (scene, ctx) => {
      const { video, caption } = scene.slots;
      const v = ctx.video(video, 'clip', scene.params?.speed ?? 1);
      const c = caption && ctx.text(caption, 'caption');
      if (c) ctx.animate(c, 'slideIn', { start: 0.4, duration: 0.6, direction: 'up' });
      return element('div', 'block video-clip', [v, c]);
    },

    'logo-cta': (scene, ctx) => {
      const { logo, headline, cta } = scene.slots;
      const img = ctx.image(logo, 'logo');
      const h = headline && ctx.text(headline, 'headline', { fit: true });
      const button = ctx.text(cta, 'cta');
      if (scene.params?.accent) button.style.background = scene.params.accent;
      ctx.animate(img, 'scaleIn', { start: 0, duration: 0.6 });
      if (h) ctx.animate(h, 'slideIn', { start: 0.3, duration: 0.6, direction: scene.params?.direction ?? 'up' });
      ctx.animate(button, 'fadeIn', { start: 0.8, duration: 0.5 });
      return element('div', 'block logo-cta', [img, h, button]);
    },

    'freeform': (scene, ctx) => {
      const area = element('div', 'area');
      for (const layer of scene.layers) {
        const box = { left: layer.x * ctx.area.width, top: layer.y * ctx.area.height, width: layer.width * ctx.area.width, height: layer.height * ctx.area.height };
        let el;
        if (layer.kind === 'text') {
          el = ctx.text(layer, `layer ${layer.font ?? 'body'}`, { fit: 'box' });
          el.style.fontSize = `calc(var(--u) * ${layer.size ?? 5})`;
          el.style.fontWeight = layer.weight ?? 400;
          el.style.textAlign = layer.align ?? 'left';
          el.style.justifyContent = { left: 'flex-start', center: 'center', right: 'flex-end' }[layer.align ?? 'left'];
          el.style.color = paint(layer.color ?? 'text');
        } else if (layer.kind === 'image') {
          el = ctx.image(layer, 'layer image');
        } else {
          el = element('div', `layer shape ${layer.shape ?? 'rect'}`);
          el.dataset.elementId = layer.id;
          el.style.background = paint(layer.color ?? 'accent');
          if (layer.shape === 'circle') {
            const side = Math.min(box.width, box.height);
            box.left += (box.width - side) / 2;
            box.top += (box.height - side) / 2;
            box.width = box.height = side;
          }
        }
        Object.assign(el.style, { left: `${box.left}px`, top: `${box.top}px`, width: `${box.width}px`, height: `${box.height}px` });
        for (const anim of layer.animations)
          ctx.animate(el, anim.preset, { ...anim, from: layer.color ?? (layer.kind === 'text' ? 'text' : 'accent') });
        area.append(el);
      }
      return element('div', 'block freeform', [area]);
    },
  };

  let animations = [];
  let videos = [];
  let timeline = [];

  function addAnimation(el, keyframes, options) {
    const anim = el.animate(keyframes, options);
    anim.pause();
    animations.push(anim);
  }

  function sceneDurations(scenes, total) {
    const durations = scenes.map(() => null);
    for (;;) {
      const free = scenes.map((_, i) => i).filter(i => durations[i] === null);
      const fixed = durations.reduce((sum, d) => sum + (d ?? 0), 0);
      const k = (total - fixed) / free.reduce((sum, i) => sum + scenes[i].duration.base, 0);
      let clamped = false;
      for (const i of free) {
        const { base, min, max } = scenes[i].duration;
        if (base * k < min) { durations[i] = min; clamped = true; }
        else if (base * k > max) { durations[i] = max; clamped = true; }
      }
      if (!clamped) {
        for (const i of free) durations[i] = scenes[i].duration.base * k;
        return durations;
      }
    }
  }

  function transitionDuration(transition) {
    return transition.duration ?? transitionDurations[transition.type];
  }

  function rectOf(id) {
    const r = document.querySelector(`[data-element-id="${id}"]`).getBoundingClientRect();
    return { x: r.x + r.width / 2, y: r.y + r.height / 2, width: r.width, height: r.height };
  }

  function fitText({ el, box }) {
    const size = parseFloat(getComputedStyle(el).fontSize);
    for (let scale = 1; scale >= 0.5; scale -= 0.02) {
      el.style.fontSize = `${size * scale}px`;
      if (el.scrollWidth <= el.clientWidth + 1 && (!box || el.scrollHeight <= el.clientHeight + 1)) return;
    }
  }

  async function loadIcons(doc) {
    const names = new Set(doc.scenes.flatMap(s => Object.values(s.slots).flatMap(e => (e.items ?? []).map(i => i.icon).filter(Boolean))));
    return new Map(await Promise.all([...names].map(async name => [name, await (await fetch(`icons/lucide/${name}.svg`)).text()])));
  }

  async function load(doc, target) {
    const stage = document.getElementById('stage');
    animations = [];
    videos = [];
    timeline = [];
    stage.replaceChildren();

    const unit = Math.min(target.width, target.height) / 100;
    const fonts = fontPairs[doc.brand.fonts];
    const palette = doc.brand.palette;
    const safe = {
      top: target.safe.top * target.height,
      bottom: target.safe.bottom * target.height,
      left: target.safe.left * target.width,
      right: target.safe.right * target.width,
    };
    stage.className = `format-${target.format}`;
    stage.style.width = `${target.width}px`;
    stage.style.height = `${target.height}px`;
    stage.style.setProperty('--u', `${unit}px`);
    stage.style.setProperty('--safe-top', `${safe.top}px`);
    stage.style.setProperty('--safe-bottom', `${safe.bottom}px`);
    stage.style.setProperty('--safe-left', `${safe.left}px`);
    stage.style.setProperty('--safe-right', `${safe.right}px`);
    stage.style.setProperty('--bg', palette.background);
    stage.style.setProperty('--text', palette.text);
    stage.style.setProperty('--accent', palette.accent);
    stage.style.setProperty('--font-heading', `"${fonts.heading}", "${fonts.body}"`);
    stage.style.setProperty('--font-body', `"${fonts.body}"`);

    const area = {
      width: target.width - safe.left - safe.right - 12 * unit,
      height: target.height - safe.top - safe.bottom - 8 * unit,
    };
    const icons = await loadIcons(doc);
    const assets = new Map(doc.assets.map(a => [a.id, a]));
    const images = [];
    const fits = [];
    const pending = [];
    const sceneEls = [];
    const durations = sceneDurations(doc.scenes, target.duration);
    let start = 0;

    doc.scenes.forEach((scene, i) => {
      const sceneStart = start;
      const flyTarget = scene.transitionIn.type === 'flyTo' ? scene.transitionIn.toElementId : null;
      const animated = new Map();
      const ctx = {
        format: target.format,
        duration: durations[i],
        area,
        animate(el, preset, params) {
          if (el.dataset.elementId === flyTarget) return;
          if (i === 0 && entrancePresets.has(preset) && params.start < firstFrameWindow) return;
          const count = animated.get(el) ?? 0;
          animated.set(el, count + 1);
          if (preset === 'colorSweep') {
            el.classList.add(el.classList.contains('is-text') ? 'sweep-text' : 'sweep-fill');
            el.style.setProperty('--sweep-from', paint(params.from ?? 'text'));
            el.style.setProperty('--sweep-to', paint(params.color ?? 'accent'));
          }
          pending.push(() => addAnimation(el, presets[preset](params, unit), {
            delay: (sceneStart + params.start) * 1000,
            duration: params.duration * 1000,
            easing: linearPresets.has(preset) ? 'linear' : easings[params.easing] ?? easeOut,
            fill: count === 0 ? 'both' : 'forwards',
          }));
        },
        text(slot, className, options = {}) {
          const el = element('div', `${className} is-text`);
          el.dataset.elementId = slot.id;
          el.textContent = slot.text;
          if (options.fit) fits.push({ el, box: options.fit === 'box' });
          return el;
        },
        image(slot, className) {
          const el = element('img', className);
          el.dataset.elementId = slot.id;
          el.src = `doc/${assets.get(slot.asset).path}`;
          images.push(el);
          return el;
        },
        video(slot, className, speed) {
          const el = element('video', className);
          el.dataset.elementId = slot.id;
          el.muted = true;
          el.playsInline = true;
          el.preload = 'auto';
          const asset = assets.get(slot.asset);
          el.src = `doc/${asset.path}`;
          videos.push({ el, sceneStart, start: asset.video.start, end: asset.video.end, speed });
          return el;
        },
        icon(name) {
          const holder = element('span', 'glyph');
          holder.innerHTML = icons.get(name);
          return holder;
        },
      };

      const sceneEl = element('div', 'scene');
      sceneEl.dataset.sceneId = scene.id;
      sceneEl.append(blocks[scene.block](scene, ctx));
      stage.append(sceneEl);
      sceneEls.push(sceneEl);
      timeline.push({ id: scene.id, start: sceneStart, duration: durations[i] });
      start += durations[i];
    });

    const sample = 'Aa Аа ₽ 0';
    await Promise.all([
      ...headingWeights.map(w => document.fonts.load(`${w} 16px "${fonts.heading}"`, sample)),
      ...headingWeights.map(w => document.fonts.load(`${w} 16px "${fonts.body}"`, sample)),
      ...bodyWeights.map(w => document.fonts.load(`${w} 16px "${fonts.body}"`, sample)),
    ]);
    await document.fonts.ready;
    await Promise.all(images.map(img => img.decode()));
    await Promise.all(videos.map(({ el }) => el.readyState >= 2 ? null : new Promise((resolve, reject) => {
      el.addEventListener('loadeddata', resolve, { once: true });
      el.addEventListener('error', () => reject(new Error(`Video ${el.src} failed to load`)), { once: true });
    })));
    fits.forEach(fitText);

    doc.scenes.forEach((scene, i) => {
      const { start: sceneStart, duration } = timeline[i];
      const transition = scene.transitionIn;
      const next = doc.scenes[i + 1]?.transitionIn;
      const overlap = next?.type === 'crossfade' ? transitionDuration(next) : 0;

      addAnimation(sceneEls[i], [{ visibility: 'visible' }, { visibility: 'visible' }], {
        delay: sceneStart * 1000,
        duration: (duration + overlap) * 1000,
        fill: 'none',
      });

      if (transition.type === 'crossfade') {
        addAnimation(sceneEls[i], [{ opacity: 0 }, { opacity: 1 }], {
          delay: sceneStart * 1000,
          duration: transitionDuration(transition) * 1000,
          easing: 'linear',
          fill: 'both',
        });
        sceneEls[i - 1]?.querySelectorAll('.is-text').forEach(el => pending.push(() => addAnimation(el, [{ opacity: 1 }, { opacity: 0 }], {
          delay: sceneStart * 1000,
          duration: transitionDuration(transition) * 500,
          easing: 'linear',
          fill: 'forwards',
        })));
      }

      if (transition.type === 'flyTo') {
        const from = rectOf(transition.fromElementId);
        const to = rectOf(transition.toElementId);
        const el = document.querySelector(`[data-element-id="${transition.toElementId}"]`);
        addAnimation(el, [
          { transform: `translate(${from.x - to.x}px, ${from.y - to.y}px) scale(${from.width / to.width}, ${from.height / to.height})` },
          { transform: 'none' },
        ], {
          delay: sceneStart * 1000,
          duration: transitionDuration(transition) * 1000,
          easing: easeOut,
          fill: 'both',
        });
      }
    });

    pending.forEach(create => create());
    await seek(0);
    return { duration: start };
  }

  function videoTime(video, seconds) {
    const local = Math.max(seconds - video.sceneStart, 0);
    const lastFrame = Math.floor(video.end * videoFps + 1e-6) - 1;
    const frame = Math.min(Math.floor((video.start + local * video.speed) * videoFps + 1e-6), lastFrame);
    return (frame + 0.5) / videoFps;
  }

  function seekVideo(el, time) {
    if (Math.abs(el.currentTime - time) < 1e-4 && !el.seeking) return null;
    return new Promise(resolve => {
      el.addEventListener('seeked', resolve, { once: true });
      el.currentTime = time;
    });
  }

  async function seek(seconds) {
    for (const anim of animations) anim.currentTime = seconds * 1000;
    await Promise.all(videos.map(video => seekVideo(video.el, videoTime(video, seconds))));
    await new Promise(resolve => requestAnimationFrame(() => resolve()));
  }

  function layout() {
    const stage = document.getElementById('stage');
    const offset = el => {
      let x = 0, y = 0;
      for (let e = el; e && e !== stage; e = e.offsetParent) { x += e.offsetLeft; y += e.offsetTop; }
      return { x, y };
    };
    return [...stage.querySelectorAll('[data-element-id]')]
      .filter(el => el.textContent.trim() && !el.querySelector('[data-element-id]'))
      .map(el => ({ elementId: el.dataset.elementId, ...offset(el), width: el.offsetWidth, height: el.offsetHeight }));
  }

  window.__creoteca = { load, seek, layout, timeline: () => timeline, fontPairs, headingWeights, bodyWeights };
})();
