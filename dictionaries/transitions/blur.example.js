tl.to('.step-a', { filter: 'blur(20px)', autoAlpha: 0, duration: 0.4, ease: 'power2.in' }, 4)
  .fromTo('.step-b', { filter: 'blur(20px)', autoAlpha: 0 }, { filter: 'blur(0px)', autoAlpha: 1, duration: 0.6, ease: 'power3.out' }, 4.25);
