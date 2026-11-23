tl.to('.chip', { scale: 14, borderRadius: 0, duration: 0.8, ease: 'power3.inOut' }, 4)
  .fromTo('.step-b', { autoAlpha: 0 }, { autoAlpha: 1, duration: 0.3, ease: 'none' }, 4.6);
tl.to('.tag-shape', { morphSVG: '.button-shape', duration: 0.8, ease: 'power2.inOut' }, 9);
