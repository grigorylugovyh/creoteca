(t, p, ctx) => {
  const keys = [0, p.angle, -p.angle, p.angle, -p.angle, 0];
  const turns = t * ctx.duration / ctx.base;
  const phase = (turns - Math.floor(turns)) * 5;
  const k = Math.min(4, Math.floor(phase));
  const u = phase - k;
  return { rotate: keys[k] + (keys[k + 1] - keys[k]) * (1 - Math.cos(Math.PI * u)) / 2 };
}
