(() => {
  const errors = [];
  const builders = [];
  let master = null;
  let total = 0;

  window.addEventListener('error', e => errors.push({ code: 'composition.error', message: e.message || String(e.error) }));
  window.addEventListener('unhandledrejection', e => errors.push({ code: 'composition.error', message: String(e.reason) }));

  window.Creative = { timeline(fn) { builders.push(fn); } };

  function seeded(seed) {
    let a = seed >>> 0;
    return () => {
      a = (a + 0x6d2b79f5) >>> 0;
      let t = Math.imul(a ^ (a >>> 15), a | 1);
      t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  async function load(composition, target) {
    Math.random = seeded(1);
    const frozen = Date.UTC(2026, 0, 1);
    Date.now = () => frozen;
    gsap.registerPlugin(SplitText);
    gsap.globalTimeline.pause();

    const safe = {
      x0: target.width * target.safe.left,
      x1: target.width * (1 - target.safe.right),
      y0: target.height * target.safe.top,
      y1: target.height * (1 - target.safe.bottom),
    };
    const root = document.documentElement;
    root.classList.add(`format-${target.format}`);
    root.style.setProperty('--W', `${target.width}px`);
    root.style.setProperty('--H', `${target.height}px`);
    for (const [key, value] of Object.entries(safe)) root.style.setProperty(`--safe-${key}`, `${value}px`);

    const style = document.createElement('style');
    style.textContent = composition.css;
    document.head.append(style);
    const stage = document.getElementById('stage');
    stage.innerHTML = composition.html;
    void stage.offsetHeight;
    await document.fonts.ready;
    await Promise.all([...stage.querySelectorAll('img')].map(img =>
      img.decode().catch(() => errors.push({ code: 'composition.error', message: `image ${img.getAttribute('src')} failed to load` }))));

    total = target.duration;
    master = gsap.timeline({ paused: true });
    const script = document.createElement('script');
    script.textContent = composition.js;
    document.body.append(script);
    const ctx = { format: target.format, width: target.width, height: target.height, safe, duration: total, random: Math.random };
    if (builders.length === 0) errors.push({ code: 'composition.error', message: 'Creative.timeline((tl, ctx) => { ... }) was not called' });
    for (const builder of builders) {
      try { builder(master, ctx); } catch (e) { errors.push({ code: 'composition.error', message: e.message || String(e) }); }
    }
    master.set({}, {}, total);

    const stray = gsap.globalTimeline.getChildren(false, true, true).filter(child => child !== master);
    if (stray.length > 0) {
      errors.push({ code: 'composition.stray', message: `${stray.length} animation(s) are outside tl; add every animation to the tl timeline` });
      stray.forEach(child => child.pause(0));
    }
    master.seek(total, false);
    master.seek(0, false);
    await seek(0);
    return { duration: total };
  }

  async function seek(seconds) {
    const t = Math.min(Math.max(seconds, 0), total);
    master.seek(t, false);
    for (const animation of document.getAnimations()) {
      animation.pause();
      animation.currentTime = t * 1000;
    }
    await new Promise(resolve => requestAnimationFrame(() => resolve()));
  }

  function opacityOf(el, stage) {
    let opacity = 1;
    for (let node = el; node && node !== stage.parentElement; node = node.parentElement) {
      const style = getComputedStyle(node);
      if (style.display === 'none' || style.visibility === 'hidden') return 0;
      opacity *= parseFloat(style.opacity || '1');
    }
    return opacity;
  }

  function visibleRect(el, stage) {
    const range = document.createRange();
    range.selectNodeContents(el);
    let r = range.getBoundingClientRect();
    let left = r.left, top = r.top, right = r.right, bottom = r.bottom;
    for (let node = el.parentElement; node && node !== stage.parentElement; node = node.parentElement) {
      const style = getComputedStyle(node);
      if (node !== stage && style.overflow === 'visible' && style.overflowX === 'visible' && style.overflowY === 'visible') continue;
      const clip = node.getBoundingClientRect();
      left = Math.max(left, clip.left); top = Math.max(top, clip.top);
      right = Math.min(right, clip.right); bottom = Math.min(bottom, clip.bottom);
    }
    return right - left >= 1 && bottom - top >= 1 ? { left, top, right, bottom } : null;
  }

  async function inspect(seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const origin = stage.getBoundingClientRect();
    const groups = new Map();
    const loose = [];
    for (const el of stage.querySelectorAll('*')) {
      const text = [...el.childNodes].filter(n => n.nodeType === Node.TEXT_NODE).map(n => n.textContent).join('').trim();
      if (!text) continue;
      const opacity = opacityOf(el, stage);
      if (opacity < 0.05) continue;
      const rect = visibleRect(el, stage);
      if (!rect) continue;
      const box = el.getBoundingClientRect();
      const scale = el.offsetHeight ? box.height / el.offsetHeight : 1;
      const fontSize = parseFloat(getComputedStyle(el).fontSize) * scale;
      const owner = el.closest('[data-id]');
      const entry = { left: rect.left - origin.left, top: rect.top - origin.top, right: rect.right - origin.left, bottom: rect.bottom - origin.top, fontSize, opacity };
      if (!owner || !stage.contains(owner)) {
        loose.push({ id: null, role: null, text, ...entry });
        continue;
      }
      const id = owner.dataset.id;
      const group = groups.get(id);
      if (!group) {
        groups.set(id, { id, role: owner.dataset.role ?? null, text: owner.textContent.replace(/\s+/g, ' ').trim(), ...entry });
        continue;
      }
      group.left = Math.min(group.left, entry.left); group.top = Math.min(group.top, entry.top);
      group.right = Math.max(group.right, entry.right); group.bottom = Math.max(group.bottom, entry.bottom);
      group.fontSize = Math.max(group.fontSize, fontSize);
      group.opacity = Math.max(group.opacity, opacity);
    }
    return [...groups.values(), ...loose].map(({ left, top, right, bottom, ...rest }) => ({ ...rest, x: left, y: top, width: right - left, height: bottom - top }));
  }

  window.__creoteca = { load, seek, inspect, errors: () => errors };

  window.addEventListener('message', async e => {
    if (e.source !== window.parent || !e.data || !['ping', 'load', 'seek'].includes(e.data.method)) return;
    const { id, method, args } = e.data;
    try {
      const result = method === 'ping' ? true : await window.__creoteca[method](...args);
      window.parent.postMessage({ id, result }, '*');
    } catch (error) {
      window.parent.postMessage({ id, error: String(error && error.message || error) }, '*');
    }
  });
})();
