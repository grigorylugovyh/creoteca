const t = { v: 40 * 60 }, clock = document.querySelector('.timer');
tl.to(t, { v: 3 * 60, duration: ctx.duration, ease: 'none', onUpdate: () => { const s = Math.round(t.v); clock.textContent = `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; } }, 0);
