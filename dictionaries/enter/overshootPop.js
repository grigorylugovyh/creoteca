(t, p, ctx) => {
  const x = t - 1;
  const back = 1 + (p.overshoot + 1) * x * x * x + p.overshoot * x * x;
  const side = ctx.random('tilt') < 0.5 ? -1 : 1;
  return { scale: p.from + (1 - p.from) * back, rotate: side * p.tilt * (1 - t), opacity: p.fade ? Math.min(1, t * 1.5) : 1 };
}
