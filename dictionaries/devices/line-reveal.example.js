const split = SplitText.create('.title', { type: 'lines', mask: 'lines' });
tl.from(split.lines, { yPercent: 110, duration: 0.7, stagger: 0.1, ease: 'expo.out' }, 3.2)
  .to(split.lines, { yPercent: -110, duration: 0.45, stagger: 0.06, ease: 'power3.in' }, 6.4);
