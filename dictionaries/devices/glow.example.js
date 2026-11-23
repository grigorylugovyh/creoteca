tl.fromTo('.glow', { opacity: 0, scale: 0.6 }, { opacity: 0.4, scale: 1, duration: 0.9, ease: 'power2.out' }, 10)
  .to('.glow', { scale: 1.08, duration: 1.2, yoyo: true, repeat: 3, ease: 'sine.inOut' }, 10.9)
  .fromTo('.sheen', { xPercent: -120 }, { xPercent: 120, duration: 0.8, ease: 'power2.inOut' }, 12);
