tl.fromTo('.dip', { clipPath: 'circle(0% at 50% 100%)' }, { clipPath: 'circle(150% at 50% 100%)', duration: 0.5, ease: 'power3.in' }, 4)
  .set('.step-a', { autoAlpha: 0 }, 4.5)
  .set('.step-b', { autoAlpha: 1 }, 4.5)
  .to('.dip', { clipPath: 'circle(0% at 50% 0%)', duration: 0.5, ease: 'power3.out' }, 4.5);
