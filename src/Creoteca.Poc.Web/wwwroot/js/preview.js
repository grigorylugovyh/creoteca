const players = new WeakMap();
const pending = new Map();
let nextId = 0;

window.addEventListener('message', e => {
  const call = e.data && pending.get(e.data.id);
  if (!call || e.source !== call.source) return;
  pending.delete(e.data.id);
  if (e.data.error) call.reject(new Error(e.data.error));
  else call.resolve(e.data.result);
});

function post(iframe, method, args, timeout) {
  return new Promise((resolve, reject) => {
    const id = ++nextId;
    pending.set(id, { resolve, reject, source: iframe.contentWindow });
    iframe.contentWindow.postMessage({ id, method, args }, '*');
    if (timeout) setTimeout(() => { if (pending.delete(id)) reject(new Error('timeout')); }, timeout);
  });
}

async function bridge(iframe) {
  for (let i = 0; i < 200; i++) {
    try {
      await post(iframe, 'ping', [], 100);
      return {
        load: (doc, target) => post(iframe, 'load', [doc, target]),
        seek: seconds => post(iframe, 'seek', [seconds]),
      };
    } catch {
      await new Promise(r => setTimeout(r, 50));
    }
  }
  throw new Error('Player did not load');
}

async function player(iframe) {
  if (iframe.hasAttribute('sandbox')) return bridge(iframe);
  for (let i = 0; i < 200; i++) {
    const w = iframe.contentWindow;
    if (w && w.location.href === iframe.src && w.__creoteca && w.document.readyState === 'complete') return w.__creoteca;
    await new Promise(r => setTimeout(r, 50));
  }
  throw new Error('Player did not load');
}

export async function load(iframe, documentJson, targetJson) {
  stop(iframe);
  const p = await player(iframe);
  const result = await p.load(JSON.parse(documentJson), JSON.parse(targetJson));
  return result.duration;
}

export async function seek(iframe, seconds) {
  const p = await player(iframe);
  await p.seek(seconds);
}

export function play(iframe, from, duration, dotnet) {
  stop(iframe);
  const state = { running: true };
  players.set(iframe, state);
  const started = performance.now() - from * 1000;
  let reported = 0;
  const tick = async () => {
    if (!state.running) return;
    let t = (performance.now() - started) / 1000;
    if (t >= duration) {
      t = duration;
      state.running = false;
    }
    await (await player(iframe)).seek(t);
    if (!state.running || performance.now() - reported > 100) {
      reported = performance.now();
      await dotnet.invokeMethodAsync('OnTime', t, state.running);
    }
    if (state.running) requestAnimationFrame(tick);
  };
  requestAnimationFrame(tick);
}

export function stop(iframe) {
  const state = players.get(iframe);
  if (state) state.running = false;
}
