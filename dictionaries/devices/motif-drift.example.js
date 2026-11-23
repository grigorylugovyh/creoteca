document.querySelectorAll('.petal').forEach(p => {
  tl.fromTo(p, { y: -100, x: ctx.random() * ctx.width, rotate: ctx.random() * 180 }, { y: ctx.height + 100, rotate: '+=200', duration: 6 + ctx.random() * 6, ease: 'none' }, ctx.random() * 4);
});
