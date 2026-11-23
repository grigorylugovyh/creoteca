(t, p, ctx) => {
  const [dx, dy] = { left: [-1, 0], right: [1, 0], up: [0, -1], down: [0, 1] }[p.direction];
  const w = p.distance * ctx.width, h = p.distance * ctx.height;
  return { out: { x: dx * w * t, y: dy * h * t, opacity: 1 - t }, in: { x: -dx * w * (1 - t), y: -dy * h * (1 - t), opacity: t } };
}
