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
    gsap.registerPlugin(SplitText, MorphSVGPlugin);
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
    style.textContent = `${composition.css}
[data-svg-origin] { transform-origin: 0 0 !important; transform-box: view-box !important; }`;
    document.head.append(style);
    const stage = document.getElementById('stage');
    stage.innerHTML = composition.html;
    void stage.offsetHeight;
    await document.fonts.ready;
    await Promise.all([...stage.querySelectorAll('img')].map(img =>
      img.decode().catch(() => errors.push({ code: 'composition.error', message: `image ${img.getAttribute('src')} failed to load` }))));

    total = target.duration;
    master = gsap.timeline({ paused: true });
    for (const part of stage.querySelectorAll('svg *')) {
      const style = getComputedStyle(part);
      const origin = style.transformOrigin.split(' ').slice(0, 2).map(parseFloat);
      if (origin.length < 2 || (origin[0] === 0 && origin[1] === 0)) continue;
      const box = style.transformBox === 'fill-box' ? part.getBBox() : { x: 0, y: 0 };
      part.setAttribute('data-svg-origin', `${box.x + origin[0]} ${box.y + origin[1]}`);
    }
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

  function luminanceOf(color) {
    const parts = color.match(/[\d.]+/g)?.map(Number) ?? [];
    if (parts.length < 3 || (parts.length > 3 && parts[3] === 0)) return null;
    return channelsLuminance(parts[0], parts[1], parts[2]);
  }

  function channelsLuminance(r, g, b) {
    const linear = v => {
      const c = v / 255;
      return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
    };
    return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
  }

  function ancestorsOf(owner, stage) {
    const ids = [];
    for (let node = owner.parentElement; node && node !== stage; node = node.parentElement)
      if (node.dataset.id) ids.push(node.dataset.id);
    return ids;
  }

  function wrappedNumbers(owner) {
    const walker = document.createTreeWalker(owner, NodeFilter.SHOW_TEXT);
    const nodes = [];
    let text = '';
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      nodes.push({ node, start: text.length });
      text += node.textContent;
    }
    const locate = (offset, end) => {
      const found = nodes.findLast(n => end ? n.start < offset : n.start <= offset);
      return [found.node, offset - found.start];
    };
    const wrapped = [];
    for (const match of text.matchAll(/\d(?:[\d.,]|[\s ](?=\d))*(?:[\s ]?(?:₽|%|€|\$|руб))?/g)) {
      if (match[0].length < 2) continue;
      const range = document.createRange();
      range.setStart(...locate(match.index, false));
      range.setEnd(...locate(match.index + match[0].length, true));
      const rects = [...range.getClientRects()].filter(r => r.width > 0).sort((a, b) => a.top - b.top);
      let lines = 0, bottom = -Infinity;
      for (const r of rects) {
        if ((r.top + r.bottom) / 2 > bottom) { lines++; bottom = r.bottom; } else bottom = Math.max(bottom, r.bottom);
      }
      if (lines > 1) wrapped.push(match[0].replace(/\s+/g, ' '));
    }
    return wrapped;
  }

  function signature() {
    const stage = document.getElementById('stage');
    let hash = 2166136261;
    const add = text => {
      for (let i = 0; i < text.length; i++) hash = Math.imul(hash ^ text.charCodeAt(i), 16777619);
    };
    for (const el of stage.querySelectorAll('*')) {
      if (opacityOf(el, stage) < 0.01) continue;
      for (const attribute of el.attributes) add(attribute.value);
      for (const node of el.childNodes) if (node.nodeType === Node.TEXT_NODE) add(node.textContent);
    }
    return (hash >>> 0).toString(16);
  }

  async function roles(seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    return [...stage.querySelectorAll('[data-role]')]
      .filter(el => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && opacityOf(el, stage) >= 0.95; })
      .map(el => el.dataset.role);
  }

  function hideText(hidden) {
    document.getElementById('hide-text')?.remove();
    if (!hidden) return;
    const style = document.createElement('style');
    style.id = 'hide-text';
    style.textContent = '#stage, #stage * { color: transparent !important; -webkit-text-fill-color: transparent !important; text-shadow: none !important; -webkit-text-stroke: 0 !important; }';
    document.head.append(style);
  }

  async function measure(png, boxes) {
    const bytes = Uint8Array.from(atob(png), c => c.charCodeAt(0));
    const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/png' }));
    const canvas = new OffscreenCanvas(bitmap.width, bitmap.height);
    const context = canvas.getContext('2d', { willReadFrequently: true });
    context.drawImage(bitmap, 0, 0);
    return boxes.map(([x, y, width, height]) => {
      const left = Math.max(0, Math.floor(x)), top = Math.max(0, Math.floor(y));
      const w = Math.min(bitmap.width - left, Math.ceil(width)), h = Math.min(bitmap.height - top, Math.ceil(height));
      if (w < 1 || h < 1) return null;
      const data = context.getImageData(left, top, w, h).data;
      let sum = 0, count = 0;
      for (let i = 0; i < data.length; i += 8) {
        sum += channelsLuminance(data[i], data[i + 1], data[i + 2]);
        count++;
      }
      return sum / count;
    });
  }

  async function sheet(frames, labels, columns, width) {
    const bitmaps = await Promise.all(frames.map(png => createImageBitmap(new Blob([Uint8Array.from(atob(png), c => c.charCodeAt(0))], { type: 'image/png' }))));
    const height = Math.round(width * bitmaps[0].height / bitmaps[0].width);
    const rows = Math.ceil(bitmaps.length / columns);
    const canvas = new OffscreenCanvas(width * columns, height * rows);
    const context = canvas.getContext('2d');
    context.fillStyle = '#000';
    context.fillRect(0, 0, canvas.width, canvas.height);
    context.font = '700 20px Inter, sans-serif';
    bitmaps.forEach((bitmap, i) => {
      const x = (i % columns) * width, y = Math.floor(i / columns) * height;
      context.drawImage(bitmap, x, y, width, height);
      context.fillStyle = 'rgba(0, 0, 0, 0.7)';
      context.fillRect(x, y, 72, 30);
      context.fillStyle = '#fff';
      context.fillText(labels[i], x + 8, y + 22);
    });
    const blob = await canvas.convertToBlob({ type: 'image/png' });
    const bytes = new Uint8Array(await blob.arrayBuffer());
    let binary = '';
    for (let i = 0; i < bytes.length; i += 0x8000) binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
    return btoa(binary);
  }

  function describe(node) {
    const owner = node.closest('[data-id]');
    return owner ? `#${owner.dataset.id}` : `${node.tagName.toLowerCase()}${node.classList.length ? '.' + [...node.classList].join('.') : ''}`;
  }

  function coveredBy(el, stage) {
    for (const text of [...el.childNodes].filter(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim())) {
      const range = document.createRange();
      range.selectNodeContents(text);
      for (const r of range.getClientRects()) {
        if (r.width < 1 || r.height < 1) continue;
        for (const node of document.elementsFromPoint(r.left + r.width / 2, r.top + r.height / 2)) {
          if (node === el || el.contains(node) || node.contains(el) || !stage.contains(node)) break;
          const graphic = ['IMG', 'CANVAS', 'VIDEO'].includes(node.tagName) || node instanceof SVGElement;
          if (graphic && opacityOf(node, stage) >= 0.3) return describe(node);
        }
      }
    }
    return null;
  }

  function painted(el) {
    if (['IMG', 'CANVAS', 'VIDEO'].includes(el.tagName) || el instanceof SVGSVGElement) return true;
    const style = getComputedStyle(el);
    return style.backgroundImage !== 'none' || luminanceOf(style.backgroundColor) !== null
      || parseFloat(style.borderTopWidth) > 0 && luminanceOf(style.borderTopColor) !== null;
  }

  function elements(stage) {
    const frame = stage.getBoundingClientRect();
    const min = frame.width * frame.height * 0.002;
    const owners = new Set();
    for (const el of stage.querySelectorAll('*')) {
      if (el instanceof SVGElement && !(el instanceof SVGSVGElement)) continue;
      const text = [...el.childNodes].some(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim());
      if (!text && !painted(el) || opacityOf(el, stage) < 0.3) continue;
      const r = el.getBoundingClientRect();
      const w = Math.min(r.right, frame.right) - Math.max(r.left, frame.left);
      const h = Math.min(r.bottom, frame.bottom) - Math.max(r.top, frame.top);
      if (w <= 0 || h <= 0 || !text && w * h < min) continue;
      owners.add(text ? el.closest('[data-id]') ?? el : el);
    }
    return owners.size;
  }

  const keys = new WeakMap();
  let nextKey = 0;

  async function boxes(seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const frame = stage.getBoundingClientRect();
    const min = frame.width * frame.height * 0.002;
    const list = [];
    for (const el of stage.querySelectorAll('*')) {
      if (el instanceof SVGElement && !(el instanceof SVGSVGElement)) continue;
      const text = [...el.childNodes].some(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim());
      if (!text && !painted(el)) continue;
      const opacity = opacityOf(el, stage);
      const r = el.getBoundingClientRect();
      if (r.width * r.height < min && !text) continue;
      if (!keys.has(el)) keys.set(el, nextKey++);
      list.push({ key: keys.get(el), target: describe(el), x: r.left + r.width / 2 - frame.left, y: r.top + r.height / 2 - frame.top, width: r.width, height: r.height, opacity });
    }
    return list;
  }

  async function visible(ids, seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const result = {};
    for (const id of ids) {
      const el = stage.querySelector(`[data-id="${CSS.escape(id)}"]`);
      result[id] = el ? opacityOf(el, stage) : 0;
    }
    return result;
  }

  async function photos(seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const area = r => Math.max(0, r.right - r.left) * Math.max(0, r.bottom - r.top);
    const list = [];
    for (const img of stage.querySelectorAll('img')) {
      if (!img.naturalWidth || opacityOf(img, stage) < 0.3) continue;
      const r = img.getBoundingClientRect();
      if (area(r) === 0) continue;
      const nw = img.naturalWidth, nh = img.naturalHeight;
      const fit = getComputedStyle(img).objectFit;
      const sx = r.width / nw, sy = r.height / nh;
      const scale = fit === 'contain' || fit === 'scale-down' ? Math.min(sx, sy) : fit === 'none' ? 1 : Math.max(sx, sy);
      let shown = fit === 'cover' ? Math.min(1, (r.width / scale) * (r.height / scale) / (nw * nh)) : 1;
      let clip = { left: r.left, top: r.top, right: r.right, bottom: r.bottom };
      for (let node = img.parentElement; node && node !== stage.parentElement; node = node.parentElement) {
        if (node !== stage && getComputedStyle(node).overflow === 'visible') continue;
        const c = node.getBoundingClientRect();
        clip = { left: Math.max(clip.left, c.left), top: Math.max(clip.top, c.top), right: Math.min(clip.right, c.right), bottom: Math.min(clip.bottom, c.bottom) };
      }
      shown *= area(clip) / area(r);
      list.push({ target: describe(img), naturalWidth: nw, naturalHeight: nh, scale, shown });
    }
    return list;
  }

  async function strays(ids, seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const frame = stage.getBoundingClientRect();
    const min = frame.width * frame.height * 0.002;
    const planned = new Set(ids);
    const found = new Set();
    for (const el of stage.querySelectorAll('*')) {
      if (el instanceof SVGElement && !(el instanceof SVGSVGElement)) continue;
      const text = [...el.childNodes].some(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim());
      if (!text && !painted(el)) continue;
      if (opacityOf(el, stage) < 0.3) continue;
      const r = el.getBoundingClientRect();
      if (r.width * r.height < min && !text) continue;
      if (r.right <= frame.left || r.left >= frame.right || r.bottom <= frame.top || r.top >= frame.bottom) continue;
      let owner = el.closest('[data-id]');
      while (owner && !planned.has(owner.dataset.id)) owner = owner.parentElement?.closest('[data-id]');
      if (!owner) found.add(describe(el));
    }
    return [...found];
  }

  async function subjects(seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const frame = stage.getBoundingClientRect();
    const content = el => {
      if (['IMG', 'CANVAS', 'VIDEO'].includes(el.tagName) || el instanceof SVGSVGElement || painted(el)) return [el.getBoundingClientRect()];
      const rects = [];
      for (const node of el.childNodes) {
        if (node.nodeType === Node.TEXT_NODE && node.textContent.trim()) {
          const range = document.createRange();
          range.selectNodeContents(node);
          rects.push(...range.getClientRects());
        } else if (node instanceof Element && !(node instanceof SVGElement && !(node instanceof SVGSVGElement)) && opacityOf(node, stage) >= 0.3) rects.push(...content(node));
      }
      return rects;
    };
    return [...stage.querySelectorAll('[data-subject]')].filter(el => opacityOf(el, stage) >= 0.3).map(el => {
      const rects = content(el).filter(r => r.width > 0 && r.height > 0);
      const left = Math.max(frame.left, Math.min(...rects.map(r => r.left))), right = Math.min(frame.right, Math.max(...rects.map(r => r.right)));
      return { step: el.dataset.subject, target: describe(el), width: rects.length ? Math.max(0, right - left) : 0 };
    }).filter(s => s.width > 0);
  }

  const control = new Set(['ease', 'duration', 'delay', 'stagger', 'repeat', 'yoyo', 'yoyoEase', 'repeatDelay', 'onUpdate', 'onComplete', 'onStart', 'onRepeat',
    'immediateRender', 'overwrite', 'transformOrigin', 'paused', 'id', 'callbackScope', 'startAt', 'runBackwards', 'lazy', 'inherit', 'data']);

  async function motion(step) {
    const zero = master.globalTime(0);
    const tweens = master.getChildren(true, true, false).filter(t => t.totalDuration() > 0).map(t => {
      const first = t.targets()[0];
      const ease = t.vars.ease;
      return {
        target: first instanceof Element ? describe(first) : 'object',
        start: t.globalTime(0) - zero,
        duration: t.totalDuration(),
        ease: typeof ease === 'string' ? ease : ease ? 'custom' : 'power1.out',
        properties: Object.keys(t.vars).filter(k => !control.has(k)),
      };
    });
    const stage = document.getElementById('stage');
    const density = [];
    for (let i = 0; i * step < total - 1e-9; i++) {
      await seek(i * step);
      density.push({ time: i * step, elements: elements(stage) });
    }
    return { tweens, density };
  }

  const skeleton = d => String(d ?? '').replace(/[-+]?(\d*\.\d+|\d+\.?)(e[-+]?\d+)?/gi, '#').replace(/[\s,]+/g, '');

  async function shapes() {
    const zero = master.globalTime(0);
    const list = [];
    for (const t of master.getChildren(true, true, false)) {
      const el = t.targets()[0];
      const morph = t.vars.morphSVG !== undefined;
      const to = t.vars.attr?.d;
      if (!(el instanceof Element) || t.totalDuration() <= 0 || (!morph && to === undefined)) continue;
      const start = t.globalTime(0) - zero;
      let compatible = true;
      if (!morph) {
        await seek(start);
        compatible = skeleton(t.vars.startAt?.attr?.d ?? el.getAttribute('d')) === skeleton(to);
      }
      list.push({ target: describe(el), start, method: morph ? 'morph' : 'attr', compatible });
    }
    return list;
  }

  async function inspect(seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const origin = stage.getBoundingClientRect();
    const groups = new Map();
    const loose = [];
    for (const el of stage.querySelectorAll('*')) {
      const text = [...el.childNodes].filter(n => n.nodeType === Node.TEXT_NODE).map(n => n.textContent).join('').trim();
      if (!text || el.closest('[aria-hidden="true"]') && !el.closest('[aria-label]')) continue;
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
      const shown = opacity >= 0.3 ? text.replace(/\s+/g, '').length : 0;
      const covered = opacity >= 0.3 ? coveredBy(el, stage) : null;
      const part = { text, x: entry.left, y: entry.top, width: entry.right - entry.left, height: entry.bottom - entry.top, luminance: luminanceOf(getComputedStyle(el).color), fontSize };
      const group = groups.get(id);
      if (!group) {
        groups.set(id, {
          id, role: owner.dataset.role ?? null, text: (owner.innerText ?? owner.textContent).replace(/\s+/g, ' ').trim(), ...entry,
          luminance: luminanceOf(getComputedStyle(el).color), ancestors: ancestorsOf(owner, stage), wrapped: wrappedNumbers(owner),
          position: getComputedStyle(owner).position, coveredBy: covered, shown, total: (owner.innerText ?? owner.textContent).replace(/\s+/g, '').length, parts: [part],
        });
        continue;
      }
      group.left = Math.min(group.left, entry.left); group.top = Math.min(group.top, entry.top);
      group.right = Math.max(group.right, entry.right); group.bottom = Math.max(group.bottom, entry.bottom);
      group.fontSize = Math.max(group.fontSize, fontSize);
      group.opacity = Math.max(group.opacity, opacity);
      group.coveredBy ??= covered;
      group.shown += shown;
      group.parts.push(part);
    }
    return [...groups.values(), ...loose].map(({ left, top, right, bottom, shown, total, ...rest }) =>
      ({ ...rest, x: left, y: top, width: right - left, height: bottom - top, partial: total > 0 && shown < total * 0.9 }));
  }

  window.__creoteca = { load, seek, inspect, motion, shapes, subjects, visible, strays, photos, boxes, roles, hideText, measure, signature, sheet, errors: () => errors };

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
