tl.fromTo('.step-b', { clipPath: 'polygon(0 0, 0 0, -30% 100%, -30% 100%)' }, { clipPath: 'polygon(0 0, 130% 0, 100% 100%, -30% 100%)', duration: 0.8, ease: 'power3.inOut' }, 4)
  .fromTo('.wipe-edge', { xPercent: -150 }, { xPercent: 150, duration: 0.8, ease: 'power3.inOut' }, 4);
