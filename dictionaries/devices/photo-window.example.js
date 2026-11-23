tl.fromTo('.window', { y: 300, rotationY: -18, rotate: 4, transformPerspective: 1200, opacity: 0 }, { y: 0, rotationY: -8, rotate: -2, opacity: 1, duration: 0.9, ease: 'expo.out' }, 5)
  .fromTo('.window img', { scale: 1.15, yPercent: 4 }, { scale: 1.03, yPercent: -2, duration: 4, ease: 'none' }, 5);
