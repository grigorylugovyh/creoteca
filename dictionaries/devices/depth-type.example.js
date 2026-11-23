document.querySelectorAll('.depth-copy').forEach((el, i) =>
  tl.fromTo(el, { x: 0, y: 0 }, { x: (i + 1) * 5, y: (i + 1) * 5, duration: 0.6, ease: 'power3.out' }, 6.2));
