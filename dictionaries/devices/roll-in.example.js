const roll = (sel, from, d, t) => tl.fromTo(sel, { x: from, rotation: from / (Math.PI * d) * 360 }, { x: 0, rotation: 0, duration: 2.4, ease: 'power2.out' }, t);
roll('.roll-1', -600, 180, 11);
roll('.roll-2', -600, 180, 11.2);
roll('.roll-3', 600, 180, 11.4);
