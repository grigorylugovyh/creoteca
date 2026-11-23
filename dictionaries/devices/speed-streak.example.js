tl.fromTo('.courier', { x: -300, filter: 'blur(12px)', opacity: 0 }, { x: 0, filter: 'blur(0px)', opacity: 1, duration: 0.8, ease: 'power3.out' }, 3)
  .fromTo('.courier-echo', { x: -300, opacity: 0.25 }, { x: -40, opacity: 0, duration: 0.9, stagger: 0.08, ease: 'power3.out' }, 3);
