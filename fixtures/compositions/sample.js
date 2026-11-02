Creative.timeline((tl, ctx) => {
  const hook = SplitText.create('.hook', { type: 'lines', mask: 'lines' });
  const num = document.querySelector('.price .num');
  const counter = { value: 990 };
  tl.to('.track', { xPercent: -50, duration: ctx.duration, ease: 'none' }, 0)
    .to('.hook', { scale: 1.04, duration: 0.3, yoyo: true, repeat: 3, transformOrigin: 'left center' }, 0.6)
    .to('.photo', { opacity: 1, duration: 0.8 }, 2.5)
    .fromTo('.photo', { scale: 1.2 }, { scale: 1, duration: 6, ease: 'none' }, 2.5)
    .to('.shade', { opacity: 1, duration: 0.8 }, 2.5)
    .to(hook.lines, { yPercent: -110, duration: 0.5, stagger: 0.08, ease: 'power3.in' }, 3.5)
    .to('.price', { opacity: 1, duration: 0.4 }, 4.2)
    .to(counter, { value: 490, duration: 1, ease: 'power2.out', onUpdate: () => { num.textContent = Math.round(counter.value); } }, 4.2)
    .to('.price', { scale: 1.08, duration: 0.2, yoyo: true, repeat: 3, transformOrigin: 'left center' }, 5.4)
    .to('.shade', { opacity: 0.85, duration: 1 }, 8)
    .fromTo('.brand', { opacity: 0, y: 40 }, { opacity: 1, y: 0, duration: 0.5, ease: 'power3.out' }, 10.5)
    .fromTo('.cta', { opacity: 0, scale: 0.6 }, { opacity: 1, scale: 1, duration: 0.5, ease: 'back.out(2)' }, 11)
    .to('.cta', { scale: 1.06, duration: 0.25, yoyo: true, repeat: 5 }, 12);
});
