tl.fromTo('.world', { scale: 1, x: 0, y: 0 }, { scale: 1.03, x: -12, duration: 4, ease: 'sine.inOut' }, 0)
  .to('.world', { scale: 1.3, x: -180, y: -240, duration: 0.9, ease: 'power3.inOut' }, 4)
  .to('.world', { scale: 1, x: 0, y: 0, duration: 0.8, ease: 'power3.inOut' }, 7.5);
