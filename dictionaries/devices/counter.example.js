const n = { v: 0 }, el = document.querySelector('.price-num');
tl.to(n, { v: 1000, duration: 1.2, ease: 'power2.out', onUpdate: () => { el.textContent = Math.round(n.v).toLocaleString('ru-RU'); } }, 6);
