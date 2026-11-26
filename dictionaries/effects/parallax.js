(t, p, ctx) => {
  const [dx, dy] = { left: [-1, 0], right: [1, 0], up: [0, -1], down: [0, 1] }[p.direction];
  const distance = p.depth * 0.12 * ctx.width * t * ctx.duration / ctx.base;
  return { x: dx * distance, y: dy * distance };
}
