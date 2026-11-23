tl.to('.step-a', { scale: 1.5, filter: 'blur(10px)', autoAlpha: 0, duration: 1.4, ease: 'sine.in' }, 4)
  .fromTo('.step-b', { scale: 0.9, autoAlpha: 0 }, { scale: 1, autoAlpha: 1, duration: 1.2, ease: 'sine.out' }, 4.6);
