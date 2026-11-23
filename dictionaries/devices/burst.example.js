document.querySelectorAll('.ray').forEach((ray, i) => {
  const a = i / 8 * Math.PI * 2;
  tl.fromTo(ray, { x: 0, y: 0, scale: 0.4, opacity: 0 }, { x: Math.cos(a) * 160, y: Math.sin(a) * 160, scale: 1, opacity: 0.9, duration: 0.6, ease: 'sine.out' }, 6.4)
    .to(ray, { opacity: 0, duration: 0.6, ease: 'sine.in' }, 7.0);
});
