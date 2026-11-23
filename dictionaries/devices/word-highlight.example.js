tl.fromTo('.mark', { scaleX: 0 }, { scaleX: 1, transformOrigin: 'left center', duration: 0.5, ease: 'power2.out' }, 1.0);
tl.fromTo('.circle path', { strokeDasharray: 900, strokeDashoffset: 900 }, { strokeDashoffset: 0, duration: 0.7, ease: 'power1.inOut' }, 1.1);
