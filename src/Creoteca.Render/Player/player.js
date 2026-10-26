(() => {
  const fontPairs = {
    modern: { heading: 'Manrope', body: 'Inter' },
  };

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

  let animations = [];

  function element(tag, className) {
    const el = document.createElement(tag);
    el.className = className;
    return el;
  }

  function sceneDurations(scenes, total) {
    const base = scenes.reduce((sum, s) => sum + s.duration.base, 0);
    return scenes.map(s => s.duration.base * total / base);
  }

  async function load(doc, target) {
    const stage = document.getElementById('stage');
    animations = [];
    stage.replaceChildren();

    const unit = Math.min(target.width, target.height) / 100;
    const fonts = fontPairs[doc.brand.fonts];
    const palette = doc.brand.palette;
    stage.style.width = `${target.width}px`;
    stage.style.height = `${target.height}px`;
    stage.style.setProperty('--u', `${unit}px`);
    stage.style.setProperty('--bg', palette.background);
    stage.style.setProperty('--text', palette.text);
    stage.style.setProperty('--accent', palette.accent);
    stage.style.setProperty('--font-heading', `"${fonts.heading}"`);
    stage.style.setProperty('--font-body', `"${fonts.body}"`);

    const assets = new Map(doc.assets.map(a => [a.id, a]));
    const images = [];
    const durations = sceneDurations(doc.scenes, target.duration);
    let start = 0;

    doc.scenes.forEach((scene, i) => {
      const sceneStart = start;
      const ctx = {
        animate(el, preset, params) {
          const anim = el.animate(presets[preset](params, unit), {
            delay: (sceneStart + params.start) * 1000,
            duration: params.duration * 1000,
            easing: params.easing ?? 'cubic-bezier(0.22, 1, 0.36, 1)',
            fill: 'both',
          });
          anim.pause();
          animations.push(anim);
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

      const visible = sceneEl.animate([{ visibility: 'visible' }, { visibility: 'visible' }], {
        delay: sceneStart * 1000,
        duration: durations[i] * 1000,
        fill: 'none',
      });
      visible.pause();
      animations.push(visible);
      start += durations[i];
    });

    const sample = 'Aa Аа 0';
    await Promise.all([
      ...[700, 800].map(w => document.fonts.load(`${w} 16px "${fonts.heading}"`, sample)),
      ...[400, 600].map(w => document.fonts.load(`${w} 16px "${fonts.body}"`, sample)),
    ]);
    await document.fonts.ready;
    await Promise.all(images.map(img => img.decode()));
    await seek(0);
    return { duration: start };
  }

  function seek(seconds) {
    for (const anim of animations) anim.currentTime = seconds * 1000;
    return new Promise(resolve => requestAnimationFrame(() => resolve()));
  }

  window.__creoteca = { load, seek };
})();
