tl.fromTo('.bar', { scaleY: 0 }, { scaleY: 1, transformOrigin: 'bottom', duration: 0.7, stagger: 0.1, ease: 'power3.out' }, 7)
  .fromTo('.ring', { strokeDashoffset: 1000 }, { strokeDashoffset: 20, duration: 1.1, ease: 'power2.out' }, 7);
