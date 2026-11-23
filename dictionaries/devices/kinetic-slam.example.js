tl.fromTo('.slam-1', { scale: 1.25, opacity: 0 }, { scale: 1, opacity: 1, duration: 0.55, ease: 'power3.out' }, 1.0)
  .fromTo('.slam-2', { x: -160, rotate: -6, opacity: 0 }, { x: 0, rotate: -3, opacity: 1, duration: 0.55, ease: 'power3.out' }, 1.7)
  .fromTo('.slam-3', { y: 120, rotate: 8, opacity: 0 }, { y: 0, rotate: 0, opacity: 1, duration: 0.6, ease: 'back.out(1.4)' }, 2.4);
