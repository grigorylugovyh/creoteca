document.querySelectorAll('.piece').forEach(p =>
  tl.fromTo(p, { x: (ctx.random() - 0.5) * 600, y: (ctx.random() - 0.5) * 900, rotate: (ctx.random() - 0.5) * 90, scale: 0.4, opacity: 0 },
    { x: 0, y: 0, rotate: 0, scale: 1, opacity: 1, duration: 1, ease: 'expo.out' }, 11 + ctx.random() * 0.25));
