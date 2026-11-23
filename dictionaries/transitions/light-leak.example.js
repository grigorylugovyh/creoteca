tl.fromTo('.leak', { xPercent: -80, autoAlpha: 0 }, { xPercent: 0, autoAlpha: 0.45, duration: 0.8, ease: 'sine.in' }, 4)
  .to('.step-a', { autoAlpha: 0, duration: 0.6, ease: 'sine.inOut' }, 4.5)
  .fromTo('.step-b', { autoAlpha: 0 }, { autoAlpha: 1, duration: 0.6, ease: 'sine.inOut' }, 4.5)
  .to('.leak', { xPercent: 80, autoAlpha: 0, duration: 0.9, ease: 'sine.out' }, 4.8);
