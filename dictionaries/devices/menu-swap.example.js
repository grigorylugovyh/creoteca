const items = gsap.utils.toArray('.menu-item');
items.forEach((item, i) => {
  const t = 4 + i * 1.5;
  tl.fromTo(item, { xPercent: 60, rotate: 8, autoAlpha: 0 }, { xPercent: 0, rotate: 0, autoAlpha: 1, duration: 0.45, ease: 'power3.out' }, t);
  if (i < items.length - 1) tl.to(item, { xPercent: -60, rotate: -8, autoAlpha: 0, duration: 0.4, ease: 'power2.in' }, t + 1.5);
});
