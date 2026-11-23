tl.fromTo('.blind', { scaleY: 0 }, { scaleY: 1, transformOrigin: 'top', duration: 0.5, stagger: 0.08, ease: 'sine.in' }, 4)
  .set('.step-a', { autoAlpha: 0 }, 4.9)
  .set('.step-b', { autoAlpha: 1 }, 4.9)
  .to('.blind', { scaleY: 0, transformOrigin: 'bottom', duration: 0.5, stagger: 0.08, ease: 'sine.out' }, 4.9);
