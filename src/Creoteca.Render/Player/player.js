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

  const directions = { up: [0, 1], down: [0, -1], left: [1, 0], right: [-1, 0] };

  const presets = {
    fadeIn: () => [{ opacity: 0 }, { opacity: 1 }],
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
  };

  const blocks = {
    'logo-cta': (scene, ctx) => {
      const root = element('div', 'block logo-cta');
      const { logo, headline, cta } = scene.slots;
      const direction = scene.params?.direction ?? 'up';

      const img = ctx.image(logo, 'logo');
      root.append(img);
      ctx.animate(img, 'scaleIn', { start: 0, duration: 0.6 });

      if (headline) {
        const h = ctx.text(headline, 'headline');
        root.append(h);
        ctx.animate(h, 'slideIn', { start: 0.3, duration: 0.6, direction });
      }

      const button = ctx.text(cta, 'cta');
      if (scene.params?.accent) button.style.background = scene.params.accent;
      root.append(button);
      ctx.animate(button, 'fadeIn', { start: 0.8, duration: 0.5 });

      return root;
    },
  };

  const easeOut = 'cubic-bezier(0.22, 1, 0.36, 1)';
  const transitionDurations = { cut: 0, crossfade: 0.5, flyTo: 0.6 };

  let animations = [];
  let timeline = [];

  function element(tag, className) {
    const el = document.createElement(tag);
    el.className = className;
    return el;
  }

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

  async function load(doc, target) {
    const stage = document.getElementById('stage');
    animations = [];
    timeline = [];
    stage.replaceChildren();

    const unit = Math.min(target.width, target.height) / 100;
    const fonts = fontPairs[doc.brand.fonts];
    const palette = doc.brand.palette;
    stage.className = `format-${target.format}`;
    stage.style.width = `${target.width}px`;
    stage.style.height = `${target.height}px`;
    stage.style.setProperty('--u', `${unit}px`);
    stage.style.setProperty('--safe-top', `${target.safe.top * target.height}px`);
    stage.style.setProperty('--safe-bottom', `${target.safe.bottom * target.height}px`);
    stage.style.setProperty('--safe-left', `${target.safe.left * target.width}px`);
    stage.style.setProperty('--safe-right', `${target.safe.right * target.width}px`);
    stage.style.setProperty('--bg', palette.background);
    stage.style.setProperty('--text', palette.text);
    stage.style.setProperty('--accent', palette.accent);
    stage.style.setProperty('--font-heading', `"${fonts.heading}", "${fonts.body}"`);
    stage.style.setProperty('--font-body', `"${fonts.body}"`);

    const assets = new Map(doc.assets.map(a => [a.id, a]));
    const images = [];
    const pending = [];
    const sceneEls = [];
    const durations = sceneDurations(doc.scenes, target.duration);
    let start = 0;

    doc.scenes.forEach((scene, i) => {
      const sceneStart = start;
      const flyTarget = scene.transitionIn.type === 'flyTo' ? scene.transitionIn.toElementId : null;
      const ctx = {
        animate(el, preset, params) {
          if (el.dataset.elementId === flyTarget) return;
          pending.push(() => addAnimation(el, presets[preset](params, unit), {
            delay: (sceneStart + params.start) * 1000,
            duration: params.duration * 1000,
            easing: params.easing ?? easeOut,
            fill: 'both',
          }));
        },
        text(slot, className) {
          const el = element('div', className);
          el.dataset.elementId = slot.id;
          el.textContent = slot.text;
          return el;
        },
        image(slot, className) {
          const el = element('img', className);
          el.dataset.elementId = slot.id;
          el.src = `doc/${assets.get(slot.asset).path}`;
          images.push(el);
          return el;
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

  function seek(seconds) {
    for (const anim of animations) anim.currentTime = seconds * 1000;
    return new Promise(resolve => requestAnimationFrame(() => resolve()));
  }

  window.__creoteca = { load, seek, timeline: () => timeline, fontPairs, headingWeights, bodyWeights };
})();
