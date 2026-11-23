(t, p, ctx) => {
  const [dx, dy] = { left: [-1, 0], right: [1, 0], up: [0, -1], down: [0, 1] }[p.direction];
  return { scale: 1 + (p.zoom - 1) * t, x: dx * p.shift / 100 * ctx.elWidth * t, y: dy * p.shift / 100 * ctx.elHeight * t };
}
