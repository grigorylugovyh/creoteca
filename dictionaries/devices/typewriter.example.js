const line = document.querySelector('.typed'), full = line.dataset.text, state = { n: 0 };
tl.to(state, { n: full.length, duration: full.length / 14, ease: 'none', onUpdate: () => { line.textContent = full.slice(0, Math.round(state.n)); } }, 2);
