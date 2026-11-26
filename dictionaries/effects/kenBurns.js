(t, p, ctx) => {
  const [dx, dy] = { left: [-1, 0], right: [1, 0], up: [0, -1], down: [0, 1] }[p.direction];
  const k = t * ctx.duration / ctx.base;
  return { scale: 1 + (p.zoom - 1) * k, x: dx * p.shift / 100 * ctx.elWidth * k, y: dy * p.shift / 100 * ctx.elHeight * k };
}
