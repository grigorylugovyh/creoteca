(() => {
  const errors = [];
  const builders = [];
  let master = null;
  let total = 0;

  window.addEventListener('error', e => errors.push({ code: 'composition.error', message: e.message || String(e.error) }));
  window.addEventListener('unhandledrejection', e => errors.push({ code: 'composition.error', message: String(e.reason) }));

  const presets = { enter: {}, effect: {}, transition: {} };
  const uses = new Map();
  const frame = { width: 0, height: 0 };

  window.Creative = {
    timeline(fn) { builders.push(fn); },
    preset(kind, id, defaults, fn) { presets[kind][id] = { ...defaults, fn }; },
  };

  function hash(text) {
    let h = 2166136261;
    for (const c of text) h = Math.imul(h ^ c.codePointAt(0), 16777619);
    return h >>> 0;
  }

  function use(method, kind) {
    return (selector, id, options = {}) => attach(method, kind, selector, id, options, null);
  }

  function transition(from, into, id, options = {}) {
    attach('transition', 'transition', from, id, options, 'out');
    attach('transition', 'transition', into, id, options, 'in');
  }

  function attach(method, kind, selector, id, options, pick) {
    {
      const preset = presets[kind][id];
      if (!preset) throw new Error(`ctx.${method}: "${id}" is not in the ${kind} dictionary, use one of: ${Object.keys(presets[kind]).join(', ')}`);
      const params = { ...preset.params };
      for (const [key, value] of Object.entries(options.params || {})) {
        if (!(key in preset.params)) throw new Error(`ctx.${method}: ${id} has no parameter "${key}", use one of: ${Object.keys(preset.params).join(', ')}`);
        params[key] = value;
      }
      const elements = typeof selector === 'string' ? [...document.querySelectorAll(`#stage ${selector}`)] : [selector].flat().filter(Boolean);
      if (!elements.length) throw new Error(`ctx.${method}: ${selector} matches nothing in #stage`);
      const at = Number(options.at);
      if (!Number.isFinite(at)) throw new Error(`ctx.${method}: ${id} needs a start time at`);
      const duration = Number(options.duration ?? preset.duration);
      const ease = gsap.parseEase(options.ease ?? preset.ease) || (x => x);
      for (const el of elements) {
        if (!uses.has(el)) uses.set(el, { list: [], text: el.textContent, keys: new Set() });
        const style = getComputedStyle(el);
        const ctx = {
          width: frame.width, height: frame.height, fontSize: parseFloat(style.fontSize), elWidth: el.offsetWidth, elHeight: el.offsetHeight,
          duration, base: preset.duration || duration,
          text: uses.get(el).text, random: salt => seeded(hash(`${el.dataset.id || ''}|${id}|${salt}`))(),
        };
        if (el.children.length && preset.fn(0.5, params, ctx)?.text != null)
          throw new Error(`ctx.${method}: ${id} changes the text, so ${selector} must hold plain text without child elements`);
        const fn = pick ? (t, p, c) => preset.fn(t, p, c)?.[pick] : preset.fn;
        uses.get(el).list.push({ method: pick ? 'effect' : method, fn, params, at, duration, ease, ctx });
      }
    }
  }

  function applyPresets(t) {
    for (const [el, applied] of uses) {
      const s = { x: 0, y: 0, scale: 1, rotate: 0, rotateX: 0, rotateY: 0, opacity: 1, blur: 0, clip: null, letterSpacing: null, text: null, style: {} };
      for (const u of applied.list) {
        const local = u.duration > 0 ? Math.min(Math.max((t - u.at) / u.duration, 0), 1) : t >= u.at ? 1 : 0;
        const eased = u.ease(local);
        const progress = u.method === 'exit' ? 1 - eased : eased;
        if (u.method !== 'effect' && progress >= 1) continue;
        const out = u.fn(progress, u.params, u.ctx) || {};
        s.x += out.x || 0;
        s.y += out.y || 0;
        s.scale *= out.scale ?? 1;
        s.rotate += out.rotate || 0;
        s.rotateX += out.rotateX || 0;
        s.rotateY += out.rotateY || 0;
        s.opacity *= out.opacity ?? 1;
        s.blur += out.blur || 0;
        if (out.clip != null) s.clip = out.clip;
        if (out.letterSpacing != null) s.letterSpacing = out.letterSpacing;
        if (out.text != null) s.text = out.text;
        Object.assign(s.style, out.style);
      }
      const css = el.style;
      css.translate = s.x || s.y ? `${s.x}px ${s.y}px` : '';
      css.scale = s.scale !== 1 ? String(s.scale) : '';
      css.rotate = s.rotateX ? `x ${s.rotateX}deg` : s.rotateY ? `y ${s.rotateY}deg` : s.rotate ? `${s.rotate}deg` : '';
      css.opacity = s.opacity !== 1 ? String(Math.min(Math.max(s.opacity, 0), 1)) : '';
      css.filter = s.blur > 0.01 ? `blur(${s.blur}px)` : '';
      css.clipPath = s.clip ?? '';
      css.letterSpacing = s.letterSpacing != null ? `${s.letterSpacing}em` : '';
      for (const key of applied.keys) if (!(key in s.style)) css.removeProperty(key);
      for (const [key, value] of Object.entries(s.style)) { css.setProperty(key, value); applied.keys.add(key); }
      if (s.text != null) applied.wrote = true;
      const text = s.text ?? applied.text;
      if (applied.wrote && el.textContent !== text) el.textContent = text;
    }
  }

  function seeded(seed) {
    let a = seed >>> 0;
    return () => {
      a = (a + 0x6d2b79f5) >>> 0;
      let t = Math.imul(a ^ (a >>> 15), a | 1);
      t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  const paint = window.requestAnimationFrame.bind(window);
  const frames = new Map();
  const timers = [];
  let now = 0;
  let lastId = 0;

  function installClock() {
    const epoch = Date.UTC(2026, 0, 1);
    performance.now = () => now * 1000;
    Date.now = () => epoch + now * 1000;
    window.requestAnimationFrame = callback => { frames.set(++lastId, callback); return lastId; };
    window.cancelAnimationFrame = id => { frames.delete(id); };
    const schedule = (callback, ms, args, repeat) => {
      const delay = Math.max(repeat ? 1 : 0, Number(ms) || 0);
      timers.push({ id: ++lastId, at: now * 1000 + delay, every: repeat ? delay : 0, callback, args });
      return lastId;
    };
    window.setTimeout = (callback, ms, ...args) => schedule(callback, ms, args, false);
    window.setInterval = (callback, ms, ...args) => schedule(callback, ms, args, true);
    window.clearTimeout = window.clearInterval = id => {
      const index = timers.findIndex(timer => timer.id === id);
      if (index >= 0) timers.splice(index, 1);
    };
  }

  function run(callback, args) {
    try { if (typeof callback === 'function') callback(...args); }
    catch (e) { errors.push({ code: 'composition.error', message: `at ${now.toFixed(2)} s: ${e.message || String(e)}` }); }
  }

  function advance(seconds) {
    now = seconds;
    for (let fired = 0; fired < 100000; fired++) {
      const due = timers.filter(timer => timer.at <= now * 1000).sort((a, b) => a.at - b.at)[0];
      if (!due) break;
      if (due.every) due.at += due.every;
      else timers.splice(timers.indexOf(due), 1);
      run(due.callback, due.args);
    }
    const pending = [...frames.values()];
    frames.clear();
    for (const callback of pending) run(callback, [now * 1000]);
  }

  async function load(composition, target) {
    Math.random = seeded(1);
    installClock();
    gsap.registerPlugin(SplitText, MorphSVGPlugin);
    gsap.globalTimeline.pause();
    const zero = gsap.globalTimeline.time();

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
    const geometry = composition.geometry || {};
    const box = (id, step) => {
      const steps = geometry[id];
      if (!steps) throw new Error(`ctx.box: #${id} has no layout`);
      const found = step ? steps[step] : Object.values(steps)[0];
      if (!found) throw new Error(`ctx.box: #${id} is not laid out in ${step}`);
      return { x: found.x, y: found.y, w: found.w, h: found.h };
    };
    const to = (id, step) => {
      const from = box(id);
      const into = box(id, step);
      return { x: into.x - from.x, y: into.y - from.y, scaleX: into.w / from.w, scaleY: into.h / from.h };
    };
    frame.width = target.width;
    frame.height = target.height;
    const ctx = {
      format: target.format, width: target.width, height: target.height, safe, duration: total, random: Math.random, box, to, steps: id => Object.keys(geometry[id] || {}),
      enter: use('enter', 'enter'), exit: use('exit', 'enter'), effect: use('effect', 'effect'), transition,
    };
    window.__creoteca.ctx = ctx;
    if (builders.length === 0) errors.push({ code: 'composition.error', message: 'Creative.timeline((tl, ctx) => { ... }) was not called' });
    for (const builder of builders) {
      try { builder(master, ctx); } catch (e) { errors.push({ code: 'composition.error', message: e.message || String(e) }); }
    }
    master.set({}, {}, total);

    for (const child of gsap.globalTimeline.getChildren(false, true, true).filter(child => child !== master))
      master.add(child, Math.max(0, child.startTime() - zero - child.delay()));
    scrub(total);
    scrub(0);
    await seek(0);
    return { duration: total };
  }

  function scrub(t) {
    try {
      master.seek(t, false);
      applyPresets(t);
      for (const el of document.getElementById('stage').querySelectorAll('[style*="visibility"]'))
        if (el.style.visibility === 'hidden' && el.style.opacity !== '0' && parseFloat(getComputedStyle(el).opacity) > 0) el.style.visibility = 'inherit';
    } catch (e) {
      const message = `at ${t.toFixed(2)} s: ${e.message || String(e)}`;
      if (!errors.some(x => x.code === 'composition.error' && x.message.endsWith(e.message || String(e)))) errors.push({ code: 'composition.error', message });
    }
  }

  async function seek(seconds) {
    const t = Math.min(Math.max(seconds, 0), total);
    advance(t);
    scrub(t);
    for (const animation of document.getAnimations()) {
      animation.pause();
      animation.currentTime = t * 1000;
    }
    await new Promise(resolve => paint(() => resolve()));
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

  function clipBounds(el, stage) {
    let left = -Infinity, top = -Infinity, right = Infinity, bottom = Infinity;
    for (let node = el; node && node !== stage.parentElement; node = node.parentElement) {
      const style = getComputedStyle(node);
      const shape = clipShape(style.clipPath, node.getBoundingClientRect());
      if (shape) {
        left = Math.max(left, shape.left); top = Math.max(top, shape.top);
        right = Math.min(right, shape.right); bottom = Math.min(bottom, shape.bottom);
      }
      if (node !== stage && style.overflow === 'visible' && style.overflowX === 'visible' && style.overflowY === 'visible') continue;
      const clip = node.getBoundingClientRect();
      left = Math.max(left, clip.left); top = Math.max(top, clip.top);
      right = Math.min(right, clip.right); bottom = Math.min(bottom, clip.bottom);
    }
    return { left, top, right, bottom };
  }

  function clipShape(clip, box) {
    const length = (value, size) => value.endsWith('%') ? parseFloat(value) / 100 * size : parseFloat(value) || 0;
    const inset = /^inset\(([^)]*)\)/.exec(clip || '');
    if (inset) {
      const v = inset[1].split(/\s+round\s+/)[0].trim().split(/\s+/);
      const [t, r, b, l] = [v[0], v[1] ?? v[0], v[2] ?? v[0], v[3] ?? v[1] ?? v[0]];
      return { left: box.left + length(l, box.width), top: box.top + length(t, box.height), right: box.right - length(r, box.width), bottom: box.bottom - length(b, box.height) };
    }
    const circle = /^circle\(\s*([\d.]+(?:px|%))\s*(?:at\s+([\d.]+(?:px|%))\s+([\d.]+(?:px|%)))?\s*\)/.exec(clip || '');
    if (circle) {
      const radius = length(circle[1], Math.hypot(box.width, box.height) / Math.SQRT2);
      const x = box.left + length(circle[2] ?? '50%', box.width), y = box.top + length(circle[3] ?? '50%', box.height);
      return { left: x - radius, top: y - radius, right: x + radius, bottom: y + radius };
    }
    return null;
  }

  function visibleRect(el, stage) {
    const range = document.createRange();
    range.selectNodeContents(el);
    const r = range.getBoundingClientRect();
    const clip = clipBounds(el, stage);
    const left = Math.max(r.left, clip.left), top = Math.max(r.top, clip.top), right = Math.min(r.right, clip.right), bottom = Math.min(r.bottom, clip.bottom);
    return right - left >= 1 && bottom - top >= 1 ? { left, top, right, bottom } : null;
  }

  const inkCanvas = new OffscreenCanvas(1, 1).getContext('2d');

  function inkClipped(el, stage, fontSize) {
    const size = parseFloat(getComputedStyle(el).fontSize);
    const scale = size ? fontSize / size : 1;
    const clip = clipBounds(el, stage);
    const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      if (!node.textContent.trim()) continue;
      const style = getComputedStyle(node.parentElement);
      inkCanvas.font = `${style.fontStyle} ${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
      const ink = inkCanvas.measureText(node.textContent);
      const range = document.createRange();
      range.selectNodeContents(node);
      for (const line of range.getClientRects()) {
        if (line.width < 1 || line.height < 1) continue;
        const baseline = line.top + ink.fontBoundingBoxAscent * scale;
        const top = baseline - ink.actualBoundingBoxAscent * scale, bottom = baseline + ink.actualBoundingBoxDescent * scale;
        const lost = Math.max(0, clip.top - top) + Math.max(0, bottom - clip.bottom);
        if (lost > (bottom - top) * 0.15 && lost < (bottom - top) * 0.8) return true;
        if (Math.max(0, clip.left - line.left) + Math.max(0, line.right - clip.right) > fontSize) return true;
      }
    }
    return false;
  }

  function inks(el, stage, fontSize) {
    const size = parseFloat(getComputedStyle(el).fontSize);
    const scale = size ? fontSize / size : 1;
    const origin = stage.getBoundingClientRect();
    const list = [];
    for (const node of [...el.childNodes].filter(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim())) {
      const style = getComputedStyle(el);
      inkCanvas.font = `${style.fontStyle} ${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
      const ink = inkCanvas.measureText(node.textContent);
      const range = document.createRange();
      range.selectNodeContents(node);
      for (const line of range.getClientRects()) {
        if (line.width < 1 || line.height < 1) continue;
        const baseline = line.top + ink.fontBoundingBoxAscent * scale;
        const top = baseline - ink.actualBoundingBoxAscent * scale;
        list.push({ x: line.left - origin.left, y: top - origin.top, width: line.width, height: (ink.actualBoundingBoxAscent + ink.actualBoundingBoxDescent) * scale });
      }
    }
    return list;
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

  async function differs(first, second, tolerance) {
    const pixels = async png => {
      const bitmap = await createImageBitmap(new Blob([Uint8Array.from(atob(png), c => c.charCodeAt(0))], { type: 'image/png' }));
      const context = new OffscreenCanvas(bitmap.width, bitmap.height).getContext('2d', { willReadFrequently: true });
      context.drawImage(bitmap, 0, 0);
      return context.getImageData(0, 0, bitmap.width, bitmap.height).data;
    };
    const [a, b] = await Promise.all([pixels(first), pixels(second)]);
    if (a.length !== b.length) return Infinity;
    let count = 0;
    for (let i = 0; i < a.length; i += 4)
      if (Math.max(Math.abs(a[i] - b[i]), Math.abs(a[i + 1] - b[i + 1]), Math.abs(a[i + 2] - b[i + 2])) > tolerance) count++;
    return count;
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
    const clip = clipBounds(el, stage);
    const owner = el.closest('[data-id]');
    for (const text of [...el.childNodes].filter(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim())) {
      const range = document.createRange();
      range.selectNodeContents(text);
      for (const r of range.getClientRects()) {
        if (r.width < 1 || r.height < 1) continue;
        for (const [sx, sy] of [[0.03, 0.5], [0.5, 0.5], [0.97, 0.5], [0.03, 0.7], [0.5, 0.7], [0.97, 0.7]]) {
          const x = r.left + r.width * sx, y = r.top + r.height * sy;
          if (x < clip.left || x > clip.right || y < clip.top || y > clip.bottom) continue;
          for (const node of document.elementsFromPoint(x, y)) {
            if (node === el || el.contains(node) || node.contains(el) || !stage.contains(node)) break;
            if (owner && node.closest('[data-id]') === owner) continue;
            const graphic = ['IMG', 'CANVAS', 'VIDEO'].includes(node.tagName) || node instanceof SVGElement || painted(node);
            if (graphic && opacityOf(node, stage) >= 0.3) return describe(node);
          }
        }
      }
    }
    return null;
  }

  function touching(el, stage) {
    const clip = clipBounds(el, stage);
    const owner = el.closest('[data-id]');
    const found = new Set();
    for (const text of [...el.childNodes].filter(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim())) {
      const range = document.createRange();
      range.selectNodeContents(text);
      for (const r of range.getClientRects()) {
        if (r.width < 1 || r.height < 1) continue;
        const step = Math.max(4, r.height / 2);
        for (let x = r.left + step / 2; x < r.right; x += step) {
          for (const y of [r.top + r.height * 0.3, r.top + r.height * 0.55, r.top + r.height * 0.8]) {
            if (x < clip.left || x > clip.right || y < clip.top || y > clip.bottom) continue;
            for (const node of document.elementsFromPoint(x, y)) {
              if (!stage.contains(node) || node === stage) break;
              const other = node.closest('[data-id]');
              if (owner && other && (other === owner || owner.contains(other) || other.contains(owner))) {
                if (node === el && opaque(node)) break;
                continue;
              }
              if (!other || el.contains(node)) continue;
              const drawn = ['IMG', 'CANVAS', 'VIDEO'].includes(node.tagName) || node instanceof SVGGeometryElement || node instanceof SVGImageElement
                || !(node instanceof SVGElement) && painted(node);
              if (drawn && opacityOf(node, stage) >= 0.3) found.add(other.dataset.id);
            }
          }
        }
      }
    }
    return [...found];
  }

  function opaque(el) {
    const c = getComputedStyle(el).backgroundColor.match(/[\d.]+/g);
    return !!c && (c.length < 4 ? 1 : +c[3]) >= 0.9;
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
      if (el.getClientRects().length === 0) continue;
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

  async function inspect(seconds, deep) {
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
      const clipped = opacity >= 0.3 && inkClipped(el, stage, fontSize);
      const owner = el.closest('[data-id]');
      const entry = { left: rect.left - origin.left, top: rect.top - origin.top, right: rect.right - origin.left, bottom: rect.bottom - origin.top, fontSize, opacity };
      if (!owner || !stage.contains(owner)) {
        loose.push({ id: null, role: null, text, ...entry });
        continue;
      }
      const id = owner.dataset.id;
      const shown = opacity >= 0.3 ? text.replace(/\s+/g, '').length : 0;
      const covered = opacity >= 0.3 ? coveredBy(el, stage) : null;
      const touches = deep && opacity >= 0.3 ? touching(el, stage) : [];
      const glyphs = deep ? inks(el, stage, fontSize) : [];
      const part = { text, x: entry.left, y: entry.top, width: entry.right - entry.left, height: entry.bottom - entry.top, luminance: luminanceOf(getComputedStyle(el).color), fontSize };
      const group = groups.get(id);
      if (!group) {
        groups.set(id, {
          id, role: owner.dataset.role ?? null, text: (owner.innerText ?? owner.textContent).replace(/\s+/g, ' ').trim(), ...entry,
          luminance: luminanceOf(getComputedStyle(el).color), ancestors: ancestorsOf(owner, stage), wrapped: wrappedNumbers(owner),
          position: getComputedStyle(owner).position, coveredBy: covered, touches, inks: glyphs, clipped, shown, total: (owner.innerText ?? owner.textContent).replace(/\s+/g, '').length, parts: [part],
        });
        continue;
      }
      group.left = Math.min(group.left, entry.left); group.top = Math.min(group.top, entry.top);
      group.right = Math.max(group.right, entry.right); group.bottom = Math.max(group.bottom, entry.bottom);
      group.fontSize = Math.max(group.fontSize, fontSize);
      group.opacity = Math.max(group.opacity, opacity);
      group.coveredBy ??= covered;
      group.touches = [...new Set([...group.touches, ...touches])];
      group.inks.push(...glyphs);
      group.clipped ||= clipped;
      group.shown += shown;
      group.parts.push(part);
    }
    return [...groups.values(), ...loose].map(({ left, top, right, bottom, shown, total, ...rest }) =>
      ({ ...rest, x: left, y: top, width: right - left, height: bottom - top, partial: total > 0 && shown < total * 0.9 }));
  }

  async function rect(id, seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const el = stage.querySelector(`[data-id="${CSS.escape(id)}"]`);
    if (!el) return null;
    const frame = stage.getBoundingClientRect();
    const r = el.getBoundingClientRect();
    const cx = r.left + r.width / 2 - frame.left;
    const cy = r.top + r.height / 2 - frame.top;
    const w = el instanceof HTMLElement ? el.offsetWidth * Math.abs(gsap.getProperty(el, 'scaleX')) : r.width;
    const h = el instanceof HTMLElement ? el.offsetHeight * Math.abs(gsap.getProperty(el, 'scaleY')) : r.height;
    return { x: cx - w / 2, y: cy - h / 2, width: w, height: h };
  }

  async function placement(id, seconds) {
    await seek(seconds);
    const stage = document.getElementById('stage');
    const el = stage.querySelector(`[data-id="${CSS.escape(id)}"]`);
    if (!el) return null;
    const visible = getComputedStyle(el).visibility === 'visible' ? opacityOf(el, stage) : 0;
    if (!(el instanceof HTMLElement)) {
      const frame = stage.getBoundingClientRect();
      const r = el.getBoundingClientRect();
      return { placed: el.parentElement === stage, x: r.left - frame.left, y: r.top - frame.top, width: r.width, height: r.height, visible };
    }
    let x = 0, y = 0, node = el;
    while (node && node !== stage) {
      x += node.offsetLeft;
      y += node.offsetTop;
      node = node.offsetParent;
    }
    return { placed: node === stage, x, y, width: el.offsetWidth, height: el.offsetHeight, visible };
  }

  async function layout(html, css) {
    const stage = document.getElementById('stage');
    const style = document.createElement('style');
    style.textContent = css;
    document.head.append(style);
    const holder = document.createElement('div');
    holder.innerHTML = html;
    const root = holder.firstElementChild;
    stage.append(root);
    await document.fonts.ready;
    void root.offsetHeight;
    const frame = stage.getBoundingClientRect();
    const textLines = (el, zoom) => {
      const own = [...el.childNodes].filter(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim());
      if (own.length === 0) return { lines: 0, overflow: false };
      const r = el.getBoundingClientRect();
      const s = getComputedStyle(el);
      const range = document.createRange();
      range.setStart(own[0], 0);
      range.setEnd(own[own.length - 1], own[own.length - 1].textContent.length);
      const rects = [...range.getClientRects()].filter(q => q.width > 0);
      const lines = new Set(rects.map(q => Math.round(q.top))).size;
      const lineHeight = (parseFloat(s.lineHeight) || parseFloat(s.fontSize) * 1.2) * zoom;
      return { lines, overflow: lines * lineHeight > r.height + 1 || rects.some(q => q.right > r.right + 1 || q.left < r.left - 1) };
    };
    for (const el of root.querySelectorAll('[data-min-font]')) {
      const min = parseFloat(el.dataset.minFont);
      const max = parseInt(el.dataset.maxLines || '0', 10);
      let size = parseFloat(getComputedStyle(el).fontSize);
      if (size < Math.max(min, parseFloat(el.dataset.goalFont || '0'))) {
        size = Math.max(min, parseFloat(el.dataset.goalFont || '0'));
        el.style.fontSize = `${size}px`;
      }
      const fits = () => {
        const { lines, overflow } = textLines(el, 1);
        return !overflow && (!max || lines <= max);
      };
      while (size > min && !fits()) {
        size = Math.max(min, Math.floor(size * 0.97 * 10) / 10);
        el.style.fontSize = `${size}px`;
      }
      if (!fits()) el.dataset.settled = 'true';
    }
    void root.offsetHeight;
    for (const safe of root.querySelectorAll('.safe')) {
      const zone = safe.getBoundingClientRect();
      const rects = () => [...safe.querySelectorAll('[data-slot]')].map(el => el.getBoundingClientRect()).filter(q => q.width > 0 || q.height > 0);
      const outside = () => rects().some(q => q.top < zone.top - 0.5 || q.bottom > zone.bottom + 0.5 || q.left < zone.left - 0.5 || q.right > zone.right + 0.5);
      if (zone.width <= 0 || zone.height <= 0 || rects().length === 0) continue;
      const zoomTo = k => {
        Object.assign(safe.style, { zoom: String(k), left: `${(zone.left - frame.left) / k}px`, top: `${(zone.top - frame.top) / k}px`, width: `${zone.width / k}px`, height: `${zone.height / k}px` });
        safe.dataset.zoom = String(k);
        void root.offsetHeight;
      };
      if (!outside() && safe.parentElement.querySelector(':scope > .canvas')) {
        continue;
      }
      if (!outside()) {
        const r = rects();
        const fill = (Math.max(...r.map(q => q.right)) - Math.min(...r.map(q => q.left))) * (Math.max(...r.map(q => q.bottom)) - Math.min(...r.map(q => q.top))) / (zone.width * zone.height);
        if (fill >= 0.5) continue;
        const texts = [...safe.querySelectorAll('[data-slot]')].filter(el => textLines(el, 1).lines > 0);
        const lines = texts.map(el => textLines(el, 1).lines);
        let best = 1;
        for (let k = 1.05; k <= 2 + 1e-9; k = Math.round((k + 0.05) * 100) / 100) {
          zoomTo(k);
          if (outside() || texts.some((el, i) => textLines(el, k).lines > lines[i] || textLines(el, k).overflow)
            || [...safe.querySelectorAll('[data-max-width]')].some(el => el.getBoundingClientRect().width > parseFloat(el.dataset.maxWidth) + 0.5)) break;
          best = k;
        }
        if (best > 1) zoomTo(best);
        else {
          safe.removeAttribute('style');
          delete safe.dataset.zoom;
        }
        continue;
      }
      const texts = [...safe.querySelectorAll('[data-min-font]')];
      const floor = Math.max(0.5, ...texts.map(el => parseFloat(el.dataset.minFont) / parseFloat(getComputedStyle(el).fontSize)));
      for (let k = 0.99; k >= floor - 1e-9; k = Math.round((k - 0.01) * 100) / 100) {
        Object.assign(safe.style, { zoom: String(k), left: `${(zone.left - frame.left) / k}px`, top: `${(zone.top - frame.top) / k}px`, width: `${zone.width / k}px`, height: `${zone.height / k}px` });
        safe.dataset.zoom = String(k);
        void root.offsetHeight;
        if (!outside()) break;
      }
      const pictures = [...safe.querySelectorAll('[data-slot]:not([data-min-font])')].filter(el => !el.querySelector('[data-min-font]'));
      for (let k = 0.95; outside() && pictures.length > 0 && k >= 0.4 - 1e-9; k = Math.round((k - 0.05) * 100) / 100) {
        for (const el of pictures) el.style.zoom = String(k);
        void root.offsetHeight;
      }
    }
    void root.offsetHeight;
    const zoomOf = el => {
      let zoom = 1;
      for (let node = el; node && node !== root; node = node.parentElement) zoom *= parseFloat(getComputedStyle(node).zoom) || 1;
      return zoom;
    };
    for (const canvas of root.querySelectorAll('.canvas')) {
      for (const el of canvas.querySelectorAll('[data-min-side]')) {
        const r = el.getBoundingClientRect();
        const side = Math.min(r.width, r.height);
        if (side > 0 && side < parseFloat(el.dataset.minSide)) {
          const zoom = parseFloat(el.dataset.minSide) / side;
          const style = getComputedStyle(el);
          const margins = ['Top', 'Right', 'Bottom', 'Left'].map(edge => parseFloat(style['margin' + edge]) || 0);
          el.style.zoom = String(zoom);
          el.style.margin = margins.map(m => (m / zoom) + 'px').join(' ');
        }
      }
      void root.offsetHeight;
      const zone = canvas.parentElement.querySelector(':scope > .safe').getBoundingClientRect();
      for (const el of canvas.querySelectorAll('[data-min-font]')) {
        const r = el.getBoundingClientRect();
        const dx = r.left < zone.left ? zone.left - r.left : r.right > zone.right ? Math.max(zone.left - r.left, zone.right - r.right) : 0;
        const dy = r.top < zone.top ? zone.top - r.top : r.bottom > zone.bottom ? Math.max(zone.top - r.top, zone.bottom - r.bottom) : 0;
        const zoom = zoomOf(el);
        if (dx || dy) el.style.translate = `${dx / zoom}px ${dy / zoom}px`;
      }
    }
    void root.offsetHeight;
    const boxes = [...root.querySelectorAll('[data-slot]')].map(el => {
      const r = el.getBoundingClientRect();
      const s = getComputedStyle(el);
      const zoom = zoomOf(el);
      const { lines, overflow } = textLines(el, zoom);
      return {
        id: el.dataset.slot,
        step: el.closest('[data-step]').dataset.step,
        x: r.left - frame.left,
        y: r.top - frame.top,
        width: r.width,
        height: r.height,
        fontSize: parseFloat(s.fontSize) * zoom,
        lines,
        overflow,
        settled: el.dataset.settled === 'true',
      };
    });
    root.remove();
    style.remove();
    return boxes;
  }

  window.__creoteca = { load, seek, inspect, placement, layout, rect, motion, shapes, boxes, hideText, measure, differs, sheet, errors: () => errors };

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
